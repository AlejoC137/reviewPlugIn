using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using Autodesk.Revit.UI;
using RevitColor = Autodesk.Revit.DB.Color;

namespace RevitToSupabasePlugin
{
    public class Nsr10RoomRow
    {
        public long ElementId { get; set; }
        public string Name { get; set; } = string.Empty;
        public string LevelName { get; set; } = string.Empty;
        public double AreaM2 { get; set; }
        public string GrupoOcupacion { get; set; } = "R";
        public double IndiceM2 { get; set; } = 18.0;
        public int AsientosFijos { get; set; }
        public bool EsAccesorioOmitible { get; set; }
        public int CargaCalculada { get; set; }
    }

    public class Nsr10DoorRow
    {
        public long ElementId { get; set; }
        public string Name { get; set; } = string.Empty;
        public string LevelName { get; set; } = string.Empty;
        public string RoomFlow { get; set; } = "—";
        public double WidthMm { get; set; }
        public double HeightMm { get; set; }
        public bool FacingFlipped { get; set; }
        public bool EsSalida { get; set; }
        public string SentidoEvacuacion { get; set; } = "No Aplica";
        public bool DescargaViaPublica { get; set; }
        public bool BarraAntipanico { get; set; }
    }

    public class Nsr10StairRow
    {
        public long ElementId { get; set; }
        public string Name { get; set; } = string.Empty;
        public string LevelName { get; set; } = string.Empty;
        public double WidthMm { get; set; }
        public double TreadMm { get; set; }
        public double RiserMm { get; set; }
        public double BlondelMm => 2.0 * RiserMm + TreadMm;
        public string Material { get; set; } = string.Empty;
        public bool EsMedioEvacuacion { get; set; } = true;
        public bool PruebaHumo { get; set; }
    }

    public class Nsr10Finding
    {
        public string RuleId { get; set; } = string.Empty;
        public string Severity { get; set; } = "FAIL"; // FAIL | WARN | INFO
        public string Category { get; set; } = string.Empty;
        public long? ElementId { get; set; }
        public string ElementName { get; set; } = string.Empty;
        public string Message { get; set; } = string.Empty;
        public string Actual { get; set; } = string.Empty;
        public string Required { get; set; } = string.Empty;
    }

    public class Nsr10AuditSummary
    {
        public string Tipologia { get; set; } = "C-2-CALLE";
        public bool TieneRociadores { get; set; }
        public int TotalOccupants { get; set; }
        public int LevelsCount { get; set; }
        public int ExitDoorsCount { get; set; }
        public double MaxEvacLineMeters { get; set; }
        public int FailCount { get; set; }
        public int WarnCount { get; set; }
        public List<long> FailingElementIds { get; set; } = new();
        public List<Nsr10Finding> Findings { get; set; } = new();
    }

    public static class Nsr10Service
    {
        public const string ParamTipologia = "NSR10_TipologiaPrincipal";
        public const string ParamRociadores = "NSR10_TieneRociadores";

        public const string ParamRoomGrupo = "NSR10_GrupoOcupacion";
        public const string ParamRoomIndice = "NSR10_IndiceM2";
        public const string ParamRoomCarga = "NSR10_CargaCalculada";
        public const string ParamRoomAsientos = "NSR10_AsientosFijos";
        public const string ParamRoomAccesorio = "NSR10_EsAccesorioOmitible";

        public const string ParamDoorEsSalida = "NSR10_EsSalida";
        public const string ParamDoorSentido = "NSR10_SentidoEvacuacion";
        public const string ParamDoorViaPublica = "NSR10_DescargaViaPublica";
        public const string ParamDoorAntipanico = "NSR10_BarraAntipanico";

        public const string ParamStairEvac = "NSR10_EsMedioEvacuacion";
        public const string ParamStairHumo = "NSR10_PruebaHumo";

        public static readonly string[] OccupancyGroups =
        {
            "A", "C-1", "C-2-CALLE", "C-2-OTROS", "F",
            "I-1", "I-2", "I-3", "I-4", "I-5",
            "L-1", "L-2", "L-3", "L-4", "L-5",
            "P", "R"
        };

        public static readonly string[] SentidoOptions =
        {
            "No Aplica",
            "Hacia Exterior / Salida",
            "Hacia Interior",
            "Bidireccional"
        };

        public static readonly Dictionary<string, double> OccupancyIndexM2 = new(StringComparer.OrdinalIgnoreCase)
        {
            ["A"] = 28.0, ["A-1"] = 28.0, ["A-2"] = 28.0,
            ["C-1"] = 10.0, ["C-2-CALLE"] = 3.0, ["C-2-OTROS"] = 6.0, ["C-2"] = 6.0,
            ["F"] = 9.0, ["F-1"] = 9.0, ["F-2"] = 9.0,
            ["I-1"] = 11.0, ["I-2"] = 7.0, ["I-3"] = 2.0, ["I-4"] = 2.8, ["I-5"] = 0.3,
            ["L-1"] = 0.7, ["L-2"] = 1.3, ["L-3"] = 0.7, ["L-4"] = 0.7, ["L-5"] = 0.3,
            ["P"] = 9.0, ["R"] = 18.0, ["R-1"] = 18.0, ["R-2"] = 18.0, ["R-3"] = 18.0
        };

        private static readonly Regex AccessoryRegex = new(
            @"\b(ba[ñn]o|sanitario|aseo|wc|vestier|closet|hall|lobby|circulacion|pasillo|corredor|cuarto util)\b",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex WoodRegex = new(
            @"\b(madera|wood|roble|pino|teca|cedro|triplex|mdf)\b",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly (string Pattern, string Group)[] RoomKeywords =
        {
            (@"\b(bodega|almacen|deposito|storage|warehouse)\b", "A"),
            (@"\b(local|tienda|comercio|ventas|retail|supermercado)\b", "C-2-CALLE"),
            (@"\b(oficina|consultorio|banco|servicio|office)\b", "C-1"),
            (@"\b(taller|fabrica|industria|planta|produccion)\b", "F"),
            (@"\b(hospital|clinica|urgencias|cirugia|uci|salud)\b", "I-2"),
            (@"\b(aula|salon|clase|colegio|universidad|educa)\b", "I-3"),
            (@"\b(auditorio|teatro|cine)\b", "L-2"),
            (@"\b(restaurante|cafe|cafeteria|gimnasio|salon social|bar|reunion)\b", "L-3"),
            (@"\b(iglesia|templo|capilla|culto)\b", "L-4"),
            (@"\b(vivienda|apartamento|alcoba|habitacion|sala|comedor|cocina|estudio|residencial)\b", "R")
        };

        public static double GetIndexForGroup(string group)
        {
            if (string.IsNullOrWhiteSpace(group)) return 18.0;
            return OccupancyIndexM2.TryGetValue(group.Trim(), out double idx) ? idx : 18.0;
        }

        public static int SetupNsr10Parameters(Document doc)
        {
            var app = doc.Application;
            string originalSpFile = app.SharedParametersFilename;
            string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ARCA_REVIEW");
            Directory.CreateDirectory(dir);
            string spFile = Path.Combine(dir, "ARCA_NSR10_SharedParameters.txt");

            // Si no existe, crear archivo de parámetros compartidos con GUIDs estables por nombre
            if (!File.Exists(spFile))
            {
                using var sw = File.CreateText(spFile);
                sw.WriteLine("# This is a Revit shared parameter file.");
                sw.WriteLine("*META\tVERSION\tMINVERSION");
                sw.WriteLine("META\t2\t1");
                sw.WriteLine("*GROUP\tID\tNAME");
                sw.WriteLine("GROUP\t1\tNSR10_TituloK");
                sw.WriteLine("*PARAM\tGUID\tNAME\tDATATYPE\tDATACATEGORY\tGROUP\tVISIBLE\tDESCRIPTION\tUSERMODIFIABLE\tHIDEWHENNOVALUE");
                void WriteParam(string name, string dataType) =>
                    sw.WriteLine($"PARAM\t{Guid.NewGuid()}\t{name}\t{dataType}\t\t1\t1\tNSR-10 Titulo K\t1\t0");

                WriteParam(ParamTipologia, "TEXT");
                WriteParam(ParamRociadores, "YESNO");
                WriteParam(ParamRoomGrupo, "TEXT");
                WriteParam(ParamRoomIndice, "NUMBER");
                WriteParam(ParamRoomCarga, "INTEGER");
                WriteParam(ParamRoomAsientos, "INTEGER");
                WriteParam(ParamRoomAccesorio, "YESNO");
                WriteParam(ParamDoorEsSalida, "YESNO");
                WriteParam(ParamDoorSentido, "TEXT");
                WriteParam(ParamDoorViaPublica, "YESNO");
                WriteParam(ParamDoorAntipanico, "YESNO");
                WriteParam(ParamStairEvac, "YESNO");
                WriteParam(ParamStairHumo, "YESNO");
            }

            int boundCount = 0;
            try
            {
                app.SharedParametersFilename = spFile;
                DefinitionFile defFile = app.OpenSharedParameterFile();
                if (defFile == null) return 0;

                DefinitionGroup? group = defFile.Groups.get_Item("NSR10_TituloK");
                if (group == null) return 0;

                CategorySet MakeCatSet(BuiltInCategory bic)
                {
                    var cs = app.Create.NewCategorySet();
                    Category? c = doc.Settings.Categories.get_Item(bic);
                    if (c != null) cs.Insert(c);
                    return cs;
                }

                var bindings = new (string Name, BuiltInCategory Cat)[]
                {
                    (ParamTipologia, BuiltInCategory.OST_ProjectInformation),
                    (ParamRociadores, BuiltInCategory.OST_ProjectInformation),
                    (ParamRoomGrupo, BuiltInCategory.OST_Rooms),
                    (ParamRoomIndice, BuiltInCategory.OST_Rooms),
                    (ParamRoomCarga, BuiltInCategory.OST_Rooms),
                    (ParamRoomAsientos, BuiltInCategory.OST_Rooms),
                    (ParamRoomAccesorio, BuiltInCategory.OST_Rooms),
                    (ParamDoorEsSalida, BuiltInCategory.OST_Doors),
                    (ParamDoorSentido, BuiltInCategory.OST_Doors),
                    (ParamDoorViaPublica, BuiltInCategory.OST_Doors),
                    (ParamDoorAntipanico, BuiltInCategory.OST_Doors),
                    (ParamStairEvac, BuiltInCategory.OST_Stairs),
                    (ParamStairHumo, BuiltInCategory.OST_Stairs)
                };

                using var t = new Transaction(doc, "ARCA NSR-10: Crear Parámetros Compartidos");
                t.Start();
                BindingMap map = doc.ParameterBindings;
                foreach (var (name, cat) in bindings)
                {
                    Definition? def = group.Definitions.get_Item(name);
                    if (def == null) continue;
                    CategorySet cs = MakeCatSet(cat);
                    if (cs.IsEmpty) continue;
                    InstanceBinding binding = app.Create.NewInstanceBinding(cs);
                    if (!map.Contains(def))
                    {
                        if (map.Insert(def, binding, GroupTypeId.Data))
                            boundCount++;
                    }
                    else
                    {
                        map.ReInsert(def, binding, GroupTypeId.Data);
                    }
                }
                t.Commit();
            }
            finally
            {
                try { app.SharedParametersFilename = originalSpFile; } catch { }
            }
            return boundCount;
        }

        public static List<string> EnsureEvacuationLineStyles(Document doc)
        {
            var created = new List<string>();
            Category? linesCat = doc.Settings.Categories.get_Item(BuiltInCategory.OST_Lines);
            if (linesCat == null) return created;

            ElementId dashId = new FilteredElementCollector(doc)
                .OfClass(typeof(LinePatternElement))
                .Cast<LinePatternElement>()
                .FirstOrDefault(p => p.Name.IndexOf("Dash", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                     p.Name.IndexOf("Traz", StringComparison.OrdinalIgnoreCase) >= 0)?.Id
                ?? LinePatternElement.GetSolidPatternId();

            var styles = new (string Name, byte R, byte G, byte B, int Weight, ElementId Pattern)[]
            {
                ("NSR10 - Ruta Evacuacion OK", 5, 150, 105, 4, LinePatternElement.GetSolidPatternId()),
                ("NSR10 - Ruta Evacuacion Excede", 186, 26, 26, 5, dashId),
                ("NSR10 - Trayecto Ciego (<=6m)", 217, 119, 6, 4, dashId),
                ("NSR10 - Ancho Corredor Minimo", 2, 132, 199, 3, LinePatternElement.GetSolidPatternId())
            };

            using var t = new Transaction(doc, "ARCA NSR-10: Crear Estilos de Línea Evacuación");
            t.Start();
            foreach (var (name, r, g, b, w, pat) in styles)
            {
                Category? existing = null;
                foreach (Category sub in linesCat.SubCategories)
                {
                    if (string.Equals(sub.Name, name, StringComparison.OrdinalIgnoreCase))
                    {
                        existing = sub;
                        break;
                    }
                }
                if (existing == null)
                {
                    existing = doc.Settings.Categories.NewSubcategory(linesCat, name);
                    created.Add(name);
                }
                existing.LineColor = new RevitColor(r, g, b);
                existing.SetLineWeight(w, GraphicsStyleType.Projection);
                if (pat != ElementId.InvalidElementId)
                    existing.SetLinePatternId(pat, GraphicsStyleType.Projection);
            }
            t.Commit();
            return created;
        }

        public static (string Tipologia, bool Rociadores) GetProjectConfig(Document doc)
        {
            ProjectInfo? pi = doc.ProjectInformation;
            string tip = GetStr(pi, ParamTipologia) ?? "C-2-CALLE";
            bool roc = GetBool(pi, ParamRociadores) ?? false;
            return (tip, roc);
        }

        public static void SaveProjectConfig(Document doc, string tipologia, bool rociadores)
        {
            ProjectInfo? pi = doc.ProjectInformation;
            if (pi == null) return;
            if (pi.LookupParameter(ParamTipologia) == null)
                SetupNsr10Parameters(doc);

            using var t = new Transaction(doc, "ARCA NSR-10: Guardar Configuración Proyecto");
            t.Start();
            SetStr(pi, ParamTipologia, tipologia);
            SetBool(pi, ParamRociadores, rociadores);
            t.Commit();
        }

        public static List<Nsr10RoomRow> LoadRooms(Document doc, string defaultTipologia, bool inferMissing)
        {
            var list = new List<Nsr10RoomRow>();
            var rooms = new FilteredElementCollector(doc)
                .OfCategory(BuiltInCategory.OST_Rooms)
                .WhereElementIsNotElementType()
                .Cast<Room>()
                .ToList();

            foreach (var r in rooms)
            {
                double areaM2 = UnitUtils.ConvertFromInternalUnits(r.Area, UnitTypeId.SquareMeters);
                string name = r.Name ?? $"Room {r.Id.Value}";
                string lvl = (doc.GetElement(r.LevelId) as Level)?.Name ?? "Sin Nivel";

                string? savedGrp = GetStr(r, ParamRoomGrupo);
                bool? savedAcc = GetBool(r, ParamRoomAccesorio);
                int asientos = GetInt(r, ParamRoomAsientos) ?? 0;

                bool esAcc = savedAcc ?? AccessoryRegex.IsMatch(name);
                string grp = !string.IsNullOrWhiteSpace(savedGrp)
                    ? savedGrp!
                    : (inferMissing ? InferGroupFromName(name, defaultTipologia) : defaultTipologia);

                double idx = GetIndexForGroup(grp);
                int carga = esAcc || areaM2 <= 0 ? 0 : (asientos > 0 ? asientos : (int)Math.Ceiling(areaM2 / idx));

                list.Add(new Nsr10RoomRow
                {
                    ElementId = r.Id.Value,
                    Name = name,
                    LevelName = lvl,
                    AreaM2 = Math.Round(areaM2, 2),
                    GrupoOcupacion = grp,
                    IndiceM2 = idx,
                    AsientosFijos = asientos,
                    EsAccesorioOmitible = esAcc,
                    CargaCalculada = carga
                });
            }
            return list;
        }

        public static void SaveRooms(Document doc, IEnumerable<Nsr10RoomRow> rows)
        {
            using var t = new Transaction(doc, "ARCA NSR-10: Guardar Datos de Rooms");
            t.Start();
            foreach (var row in rows)
            {
                Element? el = doc.GetElement(new ElementId(row.ElementId));
                if (el == null) continue;
                row.IndiceM2 = GetIndexForGroup(row.GrupoOcupacion);
                row.CargaCalculada = row.EsAccesorioOmitible || row.AreaM2 <= 0
                    ? 0
                    : (row.AsientosFijos > 0 ? row.AsientosFijos : (int)Math.Ceiling(row.AreaM2 / row.IndiceM2));

                SetStr(el, ParamRoomGrupo, row.GrupoOcupacion);
                SetDouble(el, ParamRoomIndice, row.IndiceM2);
                SetInt(el, ParamRoomCarga, row.CargaCalculada);
                SetInt(el, ParamRoomAsientos, row.AsientosFijos);
                SetBool(el, ParamRoomAccesorio, row.EsAccesorioOmitible);
            }
            t.Commit();
        }

        public static List<Nsr10DoorRow> LoadDoors(Document doc)
        {
            var list = new List<Nsr10DoorRow>();
            var doors = new FilteredElementCollector(doc)
                .OfCategory(BuiltInCategory.OST_Doors)
                .WhereElementIsNotElementType()
                .OfType<FamilyInstance>()
                .ToList();

            foreach (var d in doors)
            {
                string typeName = d.Symbol?.Name ?? d.Name;
                string famName = d.Symbol?.FamilyName ?? "";
                string lvl = (doc.GetElement(d.LevelId) as Level)?.Name ?? "Sin Nivel";

                double wFt = GetDimensionParam(d, BuiltInParameter.DOOR_WIDTH, BuiltInParameter.FAMILY_WIDTH_PARAM);
                double hFt = GetDimensionParam(d, BuiltInParameter.DOOR_HEIGHT, BuiltInParameter.FAMILY_HEIGHT_PARAM);
                double wMm = Math.Round(UnitUtils.ConvertFromInternalUnits(wFt, UnitTypeId.Millimeters), 0);
                double hMm = Math.Round(UnitUtils.ConvertFromInternalUnits(hFt, UnitTypeId.Millimeters), 0);

                string fromRoom = d.FromRoom?.Name ?? "Exterior/Sin Room";
                string toRoom = d.ToRoom?.Name ?? "Exterior/Sin Room";

                list.Add(new Nsr10DoorRow
                {
                    ElementId = d.Id.Value,
                    Name = $"{famName} : {typeName}",
                    LevelName = lvl,
                    RoomFlow = $"{fromRoom} -> {toRoom}",
                    WidthMm = wMm,
                    HeightMm = hMm,
                    FacingFlipped = d.FacingFlipped,
                    EsSalida = GetBool(d, ParamDoorEsSalida) ?? false,
                    SentidoEvacuacion = GetStr(d, ParamDoorSentido) ?? "No Aplica",
                    DescargaViaPublica = GetBool(d, ParamDoorViaPublica) ?? false,
                    BarraAntipanico = GetBool(d, ParamDoorAntipanico) ?? false
                });
            }
            return list;
        }

        public static void SaveDoors(Document doc, IEnumerable<Nsr10DoorRow> rows)
        {
            using var t = new Transaction(doc, "ARCA NSR-10: Guardar Datos de Puertas");
            t.Start();
            foreach (var row in rows)
            {
                Element? el = doc.GetElement(new ElementId(row.ElementId));
                if (el == null) continue;
                SetBool(el, ParamDoorEsSalida, row.EsSalida);
                SetStr(el, ParamDoorSentido, row.SentidoEvacuacion);
                SetBool(el, ParamDoorViaPublica, row.DescargaViaPublica);
                SetBool(el, ParamDoorAntipanico, row.BarraAntipanico);
            }
            t.Commit();
        }

        public static bool FlipDoorFacing(Document doc, long doorId)
        {
            if (doc.GetElement(new ElementId(doorId)) is not FamilyInstance fi) return false;
            if (!fi.CanFlipFacing) return false;
            using var t = new Transaction(doc, "ARCA NSR-10: Voltear Giro Puerta");
            t.Start();
            fi.flipFacing();
            t.Commit();
            return true;
        }

        public static List<Nsr10StairRow> LoadStairs(Document doc)
        {
            var list = new List<Nsr10StairRow>();
            var stairs = new FilteredElementCollector(doc)
                .OfCategory(BuiltInCategory.OST_Stairs)
                .WhereElementIsNotElementType()
                .OfType<Stairs>()
                .ToList();

            foreach (var s in stairs)
            {
                string lvl = (doc.GetElement(s.get_Parameter(BuiltInParameter.STAIRS_BASE_LEVEL_PARAM)?.AsElementId() ?? ElementId.InvalidElementId) as Level)?.Name ?? "—";
                double riserFt = s.ActualRiserHeight;
                double treadFt = s.ActualTreadDepth;
                double widthFt = 0;
                foreach (ElementId runId in s.GetStairsRuns())
                {
                    if (doc.GetElement(runId) is StairsRun run)
                    {
                        widthFt = Math.Max(widthFt, run.ActualRunWidth);
                    }
                }
                string mat = string.Join(", ", s.GetMaterialIds(false)
                    .Select(id => doc.GetElement(id)?.Name)
                    .Where(n => !string.IsNullOrWhiteSpace(n)));

                list.Add(new Nsr10StairRow
                {
                    ElementId = s.Id.Value,
                    Name = s.Name,
                    LevelName = lvl,
                    WidthMm = Math.Round(UnitUtils.ConvertFromInternalUnits(widthFt, UnitTypeId.Millimeters), 0),
                    TreadMm = Math.Round(UnitUtils.ConvertFromInternalUnits(treadFt, UnitTypeId.Millimeters), 0),
                    RiserMm = Math.Round(UnitUtils.ConvertFromInternalUnits(riserFt, UnitTypeId.Millimeters), 0),
                    Material = string.IsNullOrWhiteSpace(mat) ? "No definido" : mat,
                    EsMedioEvacuacion = GetBool(s, ParamStairEvac) ?? true,
                    PruebaHumo = GetBool(s, ParamStairHumo) ?? false
                });
            }
            return list;
        }

        public static void SaveStairs(Document doc, IEnumerable<Nsr10StairRow> rows)
        {
            using var t = new Transaction(doc, "ARCA NSR-10: Guardar Datos de Escaleras");
            t.Start();
            foreach (var row in rows)
            {
                Element? el = doc.GetElement(new ElementId(row.ElementId));
                if (el == null) continue;
                SetBool(el, ParamStairEvac, row.EsMedioEvacuacion);
                SetBool(el, ParamStairHumo, row.PruebaHumo);
            }
            t.Commit();
        }

        public static double MeasureEvacuationLinesMaxMeters(Document doc)
        {
            double maxMeters = 0;
            var curves = new FilteredElementCollector(doc)
                .OfClass(typeof(CurveElement))
                .Cast<CurveElement>()
                .Where(c => c.LineStyle?.Name?.StartsWith("NSR10 - Ruta", StringComparison.OrdinalIgnoreCase) == true);

            foreach (var c in curves)
            {
                if (c.GeometryCurve != null)
                {
                    double m = UnitUtils.ConvertFromInternalUnits(c.GeometryCurve.Length, UnitTypeId.Meters);
                    if (m > maxMeters) maxMeters = m;
                }
            }
            return Math.Round(maxMeters, 2);
        }

        public static Nsr10AuditSummary RunAudit(
            Document doc,
            string tipologia,
            bool rociadores,
            List<Nsr10RoomRow> rooms,
            List<Nsr10DoorRow> doors,
            List<Nsr10StairRow> stairs)
        {
            var summary = new Nsr10AuditSummary
            {
                Tipologia = tipologia,
                TieneRociadores = rociadores,
                TotalOccupants = rooms.Where(r => !r.EsAccesorioOmitible).Sum(r => r.CargaCalculada),
                LevelsCount = new FilteredElementCollector(doc).OfClass(typeof(Level)).GetElementCount(),
                ExitDoorsCount = doors.Count(d => d.EsSalida),
                MaxEvacLineMeters = MeasureEvacuationLinesMaxMeters(doc)
            };

            var findings = summary.Findings;

            if (summary.LevelsCount >= 6 && !stairs.Any(s => s.EsMedioEvacuacion && s.PruebaHumo))
            {
                findings.Add(new Nsr10Finding
                {
                    RuleId = "K.3.8.7.2",
                    Severity = "FAIL",
                    Category = "Stairs",
                    ElementName = $"{summary.LevelsCount} niveles",
                    Message = "Edificación de >= 6 pisos sin ninguna escalera marcada a prueba de humo (NSR10_PruebaHumo).",
                    Actual = "0 a prueba de humo",
                    Required = ">= 1 escalera a prueba de humo"
                });
            }

            int minExits = summary.TotalOccupants <= 100 ? 1 : summary.TotalOccupants <= 500 ? 2 : summary.TotalOccupants <= 1000 ? 3 : 4;
            if (tipologia.StartsWith("C-", StringComparison.OrdinalIgnoreCase) ||
                tipologia.StartsWith("F", StringComparison.OrdinalIgnoreCase) ||
                tipologia.Equals("I-3", StringComparison.OrdinalIgnoreCase) ||
                tipologia.Equals("R-3", StringComparison.OrdinalIgnoreCase))
            {
                minExits = Math.Max(minExits, 2);
            }
            if (summary.ExitDoorsCount < minExits)
            {
                findings.Add(new Nsr10Finding
                {
                    RuleId = "K.3.4.2",
                    Severity = "FAIL",
                    Category = "Doors",
                    ElementName = "Salidas marcadas",
                    Message = $"Puertas marcadas como salida ({summary.ExitDoorsCount}) menores al mínimo requerido para {summary.TotalOccupants} ocupantes ({tipologia}).",
                    Actual = $"{summary.ExitDoorsCount}",
                    Required = $">= {minExits} (Tabla K.3.4-1 / K.3.12-18)"
                });
            }

            // Capacidad agregada Tabla K.3.3-2
            var (corrMmPerPerson, stairMmPerPerson) = GetWidthPerPersonMm(tipologia);
            double factor = rociadores ? 0.5 : 1.0;
            double reqTotalDoorWidthMm = Math.Max(900.0, summary.TotalOccupants * corrMmPerPerson * factor);
            double actualTotalDoorWidthMm = doors.Where(d => d.EsSalida).Sum(d => d.WidthMm);
            if (summary.ExitDoorsCount > 0 && actualTotalDoorWidthMm < reqTotalDoorWidthMm)
            {
                findings.Add(new Nsr10Finding
                {
                    RuleId = "K.3.3.3",
                    Severity = "FAIL",
                    Category = "Doors",
                    ElementName = "Capacidad acumulada puertas",
                    Message = $"Suma de anchos de puertas de salida ({actualTotalDoorWidthMm:F0} mm) insuficiente para {summary.TotalOccupants} ocupantes.",
                    Actual = $"{actualTotalDoorWidthMm:F0} mm",
                    Required = $">= {reqTotalDoorWidthMm:F0} mm (Tabla K.3.3-2)"
                });
            }

            // Validación de líneas de ruta de evacuación (Tabla K.3.6-1) y trayectos ciegos (K.3.5.1.3)
            double maxAllowedRouteM = GetMaxTravelDistanceM(tipologia, rociadores);
            if (summary.MaxEvacLineMeters > maxAllowedRouteM)
            {
                findings.Add(new Nsr10Finding
                {
                    RuleId = "K.3.6.5",
                    Severity = "FAIL",
                    Category = "Rutas",
                    ElementName = "Líneas NSR10 - Ruta",
                    Message = $"Longitud máxima de ruta ({summary.MaxEvacLineMeters:F2} m) excede el límite de Tabla K.3.6-1.",
                    Actual = $"{summary.MaxEvacLineMeters:F2} m",
                    Required = $"<= {maxAllowedRouteM:F0} m"
                });
            }
            double maxDeadEndM = MeasureLinesByPrefixMaxMeters(doc, "NSR10 - Trayecto Ciego");
            if (maxDeadEndM > 6.0)
            {
                findings.Add(new Nsr10Finding
                {
                    RuleId = "K.3.5.1.3",
                    Severity = "FAIL",
                    Category = "Rutas",
                    ElementName = "Líneas NSR10 - Trayecto Ciego",
                    Message = $"Trayecto ciego ({maxDeadEndM:F2} m) excede el máximo de 6.0 m.",
                    Actual = $"{maxDeadEndM:F2} m",
                    Required = "<= 6.0 m"
                });
            }

            double minDoorW = string.Equals(tipologia, "I-2", StringComparison.OrdinalIgnoreCase) ? 1100 : 800;
            foreach (var d in doors.Where(x => x.EsSalida))
            {
                if (d.WidthMm > 0 && d.WidthMm < minDoorW)
                {
                    findings.Add(new Nsr10Finding
                    {
                        RuleId = "K.3.8.2.3",
                        Severity = "FAIL",
                        Category = "Doors",
                        ElementId = d.ElementId,
                        ElementName = d.Name,
                        Message = $"Puerta de salida con ancho ({d.WidthMm} mm) menor al mínimo.",
                        Actual = $"{d.WidthMm} mm",
                        Required = $">= {minDoorW} mm"
                    });
                }
                if (d.HeightMm > 0 && d.HeightMm < 2000)
                {
                    findings.Add(new Nsr10Finding
                    {
                        RuleId = "K.3.8.2.3",
                        Severity = "FAIL",
                        Category = "Doors",
                        ElementId = d.ElementId,
                        ElementName = d.Name,
                        Message = $"Puerta de salida con altura ({d.HeightMm} mm) menor a 2000 mm.",
                        Actual = $"{d.HeightMm} mm",
                        Required = ">= 2000 mm"
                    });
                }
                if (d.SentidoEvacuacion == "No Aplica")
                {
                    findings.Add(new Nsr10Finding
                    {
                        RuleId = "K.3.8.2",
                        Severity = "WARN",
                        Category = "Doors",
                        ElementId = d.ElementId,
                        ElementName = d.Name,
                        Message = "Puerta marcada como salida sin definir Sentido de Evacuación.",
                        Actual = d.SentidoEvacuacion,
                        Required = "Definir sentido de giro"
                    });
                }
                else if ((summary.TotalOccupants > 100 || tipologia.StartsWith("P") || tipologia == "R-2") &&
                         d.SentidoEvacuacion == "Hacia Interior")
                {
                    findings.Add(new Nsr10Finding
                    {
                        RuleId = "K.3.8.2.2",
                        Severity = "FAIL",
                        Category = "Doors",
                        ElementId = d.ElementId,
                        ElementName = d.Name,
                        Message = "Puerta de salida abate hacia el interior; debe girar en sentido de la evacuación.",
                        Actual = d.SentidoEvacuacion,
                        Required = "Hacia Exterior / Salida"
                    });
                }
            }

            double minStairW = summary.TotalOccupants > 50 ? 1200 : 900;
            foreach (var s in stairs.Where(x => x.EsMedioEvacuacion))
            {
                if (WoodRegex.IsMatch(s.Material) || WoodRegex.IsMatch(s.Name))
                {
                    findings.Add(new Nsr10Finding
                    {
                        RuleId = "K.3.8.3.8",
                        Severity = "FAIL",
                        Category = "Stairs",
                        ElementId = s.ElementId,
                        ElementName = s.Name,
                        Message = "Escalera de madera prohibida como medio de evacuación.",
                        Actual = s.Material,
                        Required = "Material rígido no combustible"
                    });
                }
                if (s.WidthMm > 0 && s.WidthMm < minStairW)
                {
                    findings.Add(new Nsr10Finding
                    {
                        RuleId = "K.3.8.3.3",
                        Severity = "FAIL",
                        Category = "Stairs",
                        ElementId = s.ElementId,
                        ElementName = s.Name,
                        Message = $"Ancho de escalera ({s.WidthMm} mm) menor al mínimo.",
                        Actual = $"{s.WidthMm} mm",
                        Required = $">= {minStairW} mm"
                    });
                }
                if (s.TreadMm > 0 && s.TreadMm < 280)
                {
                    findings.Add(new Nsr10Finding
                    {
                        RuleId = "K.3.8.3.4",
                        Severity = "FAIL",
                        Category = "Stairs",
                        ElementId = s.ElementId,
                        ElementName = s.Name,
                        Message = $"Huella ({s.TreadMm} mm) menor a 280 mm.",
                        Actual = $"{s.TreadMm} mm",
                        Required = ">= 280 mm"
                    });
                }
                if (s.RiserMm > 0 && (s.RiserMm < 100 || s.RiserMm > 180))
                {
                    findings.Add(new Nsr10Finding
                    {
                        RuleId = "K.3.8.3.4",
                        Severity = "FAIL",
                        Category = "Stairs",
                        ElementId = s.ElementId,
                        ElementName = s.Name,
                        Message = $"Contrahuella ({s.RiserMm} mm) fuera de [100, 180] mm.",
                        Actual = $"{s.RiserMm} mm",
                        Required = "100 - 180 mm"
                    });
                }
                if (s.TreadMm > 0 && s.RiserMm > 0 && (s.BlondelMm < 620 || s.BlondelMm > 640))
                {
                    findings.Add(new Nsr10Finding
                    {
                        RuleId = "K.3.8.3.4",
                        Severity = "FAIL",
                        Category = "Stairs",
                        ElementId = s.ElementId,
                        ElementName = s.Name,
                        Message = $"Relación 2C + H = {s.BlondelMm:F0} mm fuera de [620, 640] mm.",
                        Actual = $"{s.BlondelMm:F0} mm",
                        Required = "620 - 640 mm"
                    });
                }
            }

            AuditRamps(doc, tipologia, findings);

            summary.FailCount = findings.Count(f => f.Severity == "FAIL");
            summary.WarnCount = findings.Count(f => f.Severity == "WARN");
            summary.FailingElementIds = findings
                .Where(f => f.Severity == "FAIL" && f.ElementId.HasValue)
                .Select(f => f.ElementId!.Value)
                .Distinct()
                .ToList();

            return summary;
        }

        private static double MeasureLinesByPrefixMaxMeters(Document doc, string prefix)
        {
            double maxMeters = 0;
            var curves = new FilteredElementCollector(doc)
                .OfClass(typeof(CurveElement))
                .Cast<CurveElement>()
                .Where(c => c.LineStyle?.Name?.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) == true);

            foreach (var c in curves)
            {
                if (c.GeometryCurve != null)
                {
                    double m = UnitUtils.ConvertFromInternalUnits(c.GeometryCurve.Length, UnitTypeId.Meters);
                    if (m > maxMeters) maxMeters = m;
                }
            }
            return Math.Round(maxMeters, 2);
        }

        private static (double CorrMm, double StairMm) GetWidthPerPersonMm(string tipologia)
        {
            string t = tipologia.ToUpperInvariant();
            if (t.StartsWith("A")) return (5, 8);
            if (t.StartsWith("F") || t == "I-1") return (6, 10);
            if (t.StartsWith("I-")) return (13, 15);
            if (t.StartsWith("P")) return (10, 18);
            return (5, 10);
        }

        private static double GetMaxTravelDistanceM(string tipologia, bool rociadores)
        {
            string t = tipologia.ToUpperInvariant();
            if (t.StartsWith("P")) return 22.0;
            if (t.StartsWith("I")) return rociadores ? 60.0 : 45.0;
            if (t == "C-1") return rociadores ? 90.0 : 60.0;
            if (t == "A-2" || t == "F-2") return rociadores ? 120.0 : 90.0;
            return rociadores ? 75.0 : 60.0;
        }

        private static void AuditRamps(Document doc, string tipologia, List<Nsr10Finding> findings)
        {
            double minW = tipologia.Equals("I-2", StringComparison.OrdinalIgnoreCase) ? 2400
                        : tipologia.Equals("I-3", StringComparison.OrdinalIgnoreCase) ? 1800 : 1100;

            var ramps = new FilteredElementCollector(doc)
                .OfCategory(BuiltInCategory.OST_Ramps)
                .WhereElementIsNotElementType()
                .ToList();

            foreach (var r in ramps)
            {
                Element? rType = doc.GetElement(r.GetTypeId());
                Parameter? pw = r.LookupParameter("Width") ?? r.LookupParameter("Anchura") ?? r.LookupParameter("Ancho")
                             ?? rType?.LookupParameter("Width") ?? rType?.LookupParameter("Anchura") ?? rType?.LookupParameter("Ancho");
                if (pw != null && pw.StorageType == StorageType.Double)
                {
                    double wMm = Math.Round(UnitUtils.ConvertFromInternalUnits(pw.AsDouble(), UnitTypeId.Millimeters), 0);
                    if (wMm > 0 && wMm < minW)
                    {
                        findings.Add(new Nsr10Finding
                        {
                            RuleId = "K.3.8.6.4",
                            Severity = "FAIL",
                            Category = "Ramps",
                            ElementId = r.Id.Value,
                            ElementName = r.Name,
                            Message = $"Ancho de rampa ({wMm:F0} mm) inferior al mínimo.",
                            Actual = $"{wMm:F0} mm",
                            Required = $">= {minW:F0} mm"
                        });
                    }
                }

                Parameter? ps = r.LookupParameter("Ramp Max Slope (1/x)") ?? r.LookupParameter("Pendiente máxima de rampa (1/x)")
                             ?? rType?.LookupParameter("Ramp Max Slope (1/x)") ?? rType?.LookupParameter("Pendiente máxima de rampa (1/x)");
                if (ps != null && ps.StorageType == StorageType.Double)
                {
                    double invSlope = ps.AsDouble();
                    if (invSlope > 0)
                    {
                        double pct = invSlope > 1.5 ? (100.0 / invSlope) : (invSlope * 100.0);
                        if (pct > 8.05)
                        {
                            findings.Add(new Nsr10Finding
                            {
                                RuleId = "K.3.8.6.2",
                                Severity = "FAIL",
                                Category = "Ramps",
                                ElementId = r.Id.Value,
                                ElementName = r.Name,
                                Message = $"Pendiente de rampa ({pct:F2} %) supera el 8 % máximo en medio de salida.",
                                Actual = $"{pct:F2} %",
                                Required = "<= 8.0 % (1:12)"
                            });
                        }
                    }
                }
            }
        }

        private static string InferGroupFromName(string name, string fallback)
        {
            foreach (var (pattern, grp) in RoomKeywords)
            {
                if (Regex.IsMatch(name, pattern, RegexOptions.IgnoreCase))
                    return grp;
            }
            return fallback;
        }

        private static double GetDimensionParam(FamilyInstance fi, BuiltInParameter instParam, BuiltInParameter typeParam)
        {
            Parameter? p = fi.get_Parameter(instParam) ?? fi.Symbol?.get_Parameter(typeParam) ?? fi.Symbol?.get_Parameter(instParam);
            return p != null && p.StorageType == StorageType.Double ? p.AsDouble() : 0.0;
        }

        private static string? GetStr(Element? el, string name) =>
            el?.LookupParameter(name)?.AsString();

        private static bool? GetBool(Element? el, string name)
        {
            Parameter? p = el?.LookupParameter(name);
            if (p == null || !p.HasValue) return null;
            return p.AsInteger() == 1;
        }

        private static int? GetInt(Element? el, string name)
        {
            Parameter? p = el?.LookupParameter(name);
            if (p == null || !p.HasValue) return null;
            return p.AsInteger();
        }

        private static void SetStr(Element el, string name, string val)
        {
            Parameter? p = el.LookupParameter(name);
            if (p != null && !p.IsReadOnly) p.Set(val ?? "");
        }

        private static void SetBool(Element el, string name, bool val)
        {
            Parameter? p = el.LookupParameter(name);
            if (p != null && !p.IsReadOnly) p.Set(val ? 1 : 0);
        }

        private static void SetInt(Element el, string name, int val)
        {
            Parameter? p = el.LookupParameter(name);
            if (p != null && !p.IsReadOnly) p.Set(val);
        }

        private static void SetDouble(Element el, string name, double val)
        {
            Parameter? p = el.LookupParameter(name);
            if (p != null && !p.IsReadOnly) p.Set(val);
        }
    }
}
