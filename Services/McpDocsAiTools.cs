using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Newtonsoft.Json.Linq;
using View = Autodesk.Revit.DB.View;

namespace RevitToSupabasePlugin
{
    /// <summary>
    /// Herramientas MCP para Tablas & Plumbing, Ensambles, Ambientador de Cotas,
    /// Gestor de Detalles, Revisor de Sheets en lote, Generador de Familias IA y Métricas BIM.
    /// </summary>
    public static class McpDocsAiTools
    {
        private static readonly Dictionary<string, Func<UIDocument, Document, JObject, JObject>> Handlers = new()
        {
            ["revit_manage_schedules"] = ManageSchedules,
            ["revit_manage_assemblies"] = ManageAssemblies,
            ["revit_auto_dimension"] = AutoDimension,
            ["revit_execute_details"] = ExecuteDetails,
            ["revit_batch_sheets_revisor"] = BatchSheetsRevisor,
            ["revit_generate_family_from_json"] = GenerateFamilyFromJson,
            ["revit_model_metrics"] = GetModelMetrics
        };

        public static bool Handles(string toolName) => Handlers.ContainsKey(toolName);

        public static JObject Execute(UIDocument uidoc, Document doc, string toolName, JObject args)
            => Handlers[toolName](uidoc, doc, args);

        public static JArray Manifest()
        {
            return JArray.Parse(@"[
              {
                ""name"": ""revit_manage_schedules"",
                ""description"": ""Gestor Central de Tablas & Plumbing Sheet: listar tablas, abrir en Revit, duplicar, renombrar, eliminar o generar el paquete completo de tablas hidráulicas/fontanería (Plumbing Sheet)."",
                ""inputSchema"": {
                  ""type"": ""object"",
                  ""properties"": {
                    ""action"": { ""type"": ""string"", ""enum"": [""list"", ""open"", ""duplicate"", ""rename"", ""delete"", ""create_plumbing_schedules""] },
                    ""schedule_id"": { ""type"": ""integer"" },
                    ""schedule_name"": { ""type"": ""string"" },
                    ""new_name"": { ""type"": ""string"" }
                  },
                  ""required"": [""action""]
                }
              },
              {
                ""name"": ""revit_manage_assemblies"",
                ""description"": ""Gestor avanzado de Ensamblajes (AssemblyInstance): listar ensamblajes, desensamblar por IDs, purgar tipos de ensamble huérfanos o auto-marcar carpinterías (Puertas/Ventanas)."",
                ""inputSchema"": {
                  ""type"": ""object"",
                  ""properties"": {
                    ""action"": { ""type"": ""string"", ""enum"": [""list"", ""disassemble"", ""purge_orphans"", ""auto_mark_doors""] },
                    ""assembly_ids"": { ""type"": ""array"", ""items"": { ""type"": ""integer"" } },
                    ""element_ids"": { ""type"": ""array"", ""items"": { ""type"": ""integer"" }, ""description"": ""IDs de puertas/ventanas para auto_mark_doors (si se omite usa todas las del modelo)."" }
                  },
                  ""required"": [""action""]
                }
              },
              {
                ""name"": ""revit_auto_dimension"",
                ""description"": ""Ambientador de Cotas para Puertas y Ensamblajes: acota automáticamente la vista activa o un lote de vistas de ensamblajes de puertas (DoorAssemblyDimensionService), con opción de reemplazar cotas previas."",
                ""inputSchema"": {
                  ""type"": ""object"",
                  ""properties"": {
                    ""action"": { ""type"": ""string"", ""enum"": [""dimension_active_view"", ""dimension_batch_assemblies"", ""list_door_assemblies""] },
                    ""assembly_ids"": { ""type"": ""array"", ""items"": { ""type"": ""integer"" }, ""description"": ""IDs opcionales de AssemblyInstance para acotar sus vistas."" },
                    ""replace_existing"": { ""type"": ""boolean"", ""description"": ""Si es true, limpia cotas previas de puerta antes de acotar."" }
                  },
                  ""required"": [""action""]
                }
              },
              {
                ""name"": ""revit_execute_details"",
                ""description"": ""Gestor de Detalles Constructivos: aplica instrucciones JSON de detalle (DetailExecutionEngine) sobre el documento activo para generar líneas, regiones o componentes de detalle."",
                ""inputSchema"": {
                  ""type"": ""object"",
                  ""properties"": {
                    ""actions_json"": { ""type"": ""string"", ""description"": ""JSON estructurado con las acciones de detalle a ejecutar."" }
                  },
                  ""required"": [""actions_json""]
                }
              },
              {
                ""name"": ""revit_batch_sheets_revisor"",
                ""description"": ""Revisor de Sheets en lote: lista láminas agrupadas por prefijo, renombra/renumera múltiples láminas en un solo paso o desplaza numeración correlativa (Shift +N / -N)."",
                ""inputSchema"": {
                  ""type"": ""object"",
                  ""properties"": {
                    ""action"": { ""type"": ""string"", ""enum"": [""list"", ""batch_rename"", ""shift_numbers""] },
                    ""updates"": {
                      ""type"": ""array"",
                      ""items"": {
                        ""type"": ""object"",
                        ""properties"": {
                          ""sheet_id"": { ""type"": ""integer"" },
                          ""new_number"": { ""type"": ""string"" },
                          ""new_name"": { ""type"": ""string"" }
                        },
                        ""required"": [""sheet_id""]
                      }
                    },
                    ""sheet_ids"": { ""type"": ""array"", ""items"": { ""type"": ""integer"" }, ""description"": ""IDs de láminas para shift_numbers."" },
                    ""delta"": { ""type"": ""integer"", ""description"": ""Desplazamiento numérico (+1, -1, etc.) para shift_numbers."" }
                  },
                  ""required"": [""action""]
                }
              },
              {
                ""name"": ""revit_generate_family_from_json"",
                ""description"": ""Generador de Familias IA: dentro de un documento de familia (.rfa), crea parámetros de familia y extrusiones 3D paramétricas con control de Niveles de Detalle (coarse/medium/fine) a partir de una definición JSON."",
                ""inputSchema"": {
                  ""type"": ""object"",
                  ""properties"": {
                    ""parameters"": {
                      ""type"": ""array"",
                      ""items"": {
                        ""type"": ""object"",
                        ""properties"": {
                          ""name"": { ""type"": ""string"" },
                          ""type"": { ""type"": ""string"" },
                          ""value_mm"": { ""type"": ""number"" },
                          ""is_instance"": { ""type"": ""boolean"" }
                        }
                      }
                    },
                    ""extrusions"": {
                      ""type"": ""array"",
                      ""items"": {
                        ""type"": ""object"",
                        ""properties"": {
                          ""plane"": { ""type"": ""string"", ""enum"": [""XY"", ""XZ"", ""YZ""] },
                          ""depth_mm"": { ""type"": ""number"" },
                          ""is_solid"": { ""type"": ""boolean"" },
                          ""coarse"": { ""type"": ""boolean"" },
                          ""medium"": { ""type"": ""boolean"" },
                          ""fine"": { ""type"": ""boolean"" },
                          ""top_bottom"": { ""type"": ""boolean"" },
                          ""front_back"": { ""type"": ""boolean"" },
                          ""left_right"": { ""type"": ""boolean"" },
                          ""points_mm"": {
                            ""type"": ""array"",
                            ""items"": {
                              ""type"": ""object"",
                              ""properties"": { ""x"": { ""type"": ""number"" }, ""y"": { ""type"": ""number"" } }
                            }
                          }
                        }
                      }
                    }
                  }
                }
              },
              {
                ""name"": ""revit_model_metrics"",
                ""description"": ""Panel de Control BIM: devuelve métricas agregadas en vivo del modelo (muros, pisos, estructural, fontanería, habitaciones, tablas, láminas, niveles y áreas totales en m2)."",
                ""inputSchema"": { ""type"": ""object"", ""properties"": {} }
              }
            ]");
        }

        // ------------------------------------------------------------------
        // 1. Gestor Central de Tablas & Plumbing
        // ------------------------------------------------------------------

        private static JObject ManageSchedules(UIDocument uidoc, Document doc, JObject args)
        {
            string action = args["action"]?.ToString()?.ToLowerInvariant() ?? "list";

            if (action == "list")
            {
                var schedules = AssemblyScheduleService.GetSchedulesList(doc);
                var arr = new JArray(schedules.Select(s => new JObject
                {
                    ["schedule_id"] = s.Id.Value,
                    ["name"] = s.Name,
                    ["category"] = s.CategoryName,
                    ["field_count"] = s.FieldCount
                }));
                return Ok(new JObject { ["count"] = arr.Count, ["schedules"] = arr });
            }

            if (action == "create_plumbing_schedules")
            {
                using Transaction tx = new Transaction(doc, "MCP: Crear Tablas HIDRO - Plumbing Sheet");
                tx.Start();
                CommandPlumbingSheet.CreatePlumbingSchedules(doc);
                tx.Commit();
                return Ok(new JObject { ["message"] = "Tablas de cómputo hidráulico/plomería creadas o actualizadas." });
            }

            ViewSchedule? vs = ResolveSchedule(doc, args);
            if (vs == null) return Err("No se encontró la tabla especificada por 'schedule_id' o 'schedule_name'.");

            if (action == "open")
            {
                AssemblyScheduleService.OpenScheduleInRevit(uidoc, vs);
                return Ok(new JObject { ["opened_schedule"] = vs.Name, ["schedule_id"] = vs.Id.Value });
            }

            if (action == "duplicate")
            {
                ViewSchedule dup = AssemblyScheduleService.DuplicateSchedule(doc, vs);
                if (args["new_name"] != null)
                {
                    using Transaction txRen = new Transaction(doc, "MCP: Renombrar tabla duplicada");
                    txRen.Start();
                    dup.Name = args["new_name"]!.ToString();
                    txRen.Commit();
                }
                return Ok(new JObject { ["duplicated_id"] = dup.Id.Value, ["new_name"] = dup.Name });
            }

            if (action == "rename")
            {
                string newName = args["new_name"]?.ToString() ?? "";
                if (string.IsNullOrWhiteSpace(newName)) return Err("Debes indicar 'new_name'.");
                using Transaction tx = new Transaction(doc, $"MCP: Renombrar tabla {vs.Name}");
                tx.Start();
                vs.Name = newName;
                tx.Commit();
                return Ok(new JObject { ["schedule_id"] = vs.Id.Value, ["new_name"] = vs.Name });
            }

            if (action == "delete")
            {
                string oldName = vs.Name;
                AssemblyScheduleService.DeleteSchedule(doc, vs);
                return Ok(new JObject { ["deleted_schedule"] = oldName });
            }

            return Err($"Acción '{action}' no soportada.");
        }

        private static ViewSchedule? ResolveSchedule(Document doc, JObject args)
        {
            if (args["schedule_id"] != null)
                return doc.GetElement(new ElementId(args["schedule_id"]!.Value<long>())) as ViewSchedule;
            string name = args["schedule_name"]?.ToString() ?? "";
            if (!string.IsNullOrWhiteSpace(name))
                return new FilteredElementCollector(doc).OfClass(typeof(ViewSchedule)).Cast<ViewSchedule>()
                    .FirstOrDefault(v => v.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
            return null;
        }

        // ------------------------------------------------------------------
        // 2. Gestor de Ensambles
        // ------------------------------------------------------------------

        private static JObject ManageAssemblies(UIDocument uidoc, Document doc, JObject args)
        {
            string action = args["action"]?.ToString()?.ToLowerInvariant() ?? "list";

            if (action == "list")
            {
                var assemblies = AssemblyScheduleService.GetAssemblies(doc);
                var arr = new JArray(assemblies.Select(a => new JObject
                {
                    ["assembly_id"] = a.Id.Value,
                    ["name"] = a.Name,
                    ["member_count"] = a.GetMemberIds().Count,
                    ["type_id"] = a.GetTypeId().Value
                }));
                return Ok(new JObject { ["count"] = arr.Count, ["assemblies"] = arr });
            }

            if (action == "disassemble")
            {
                var ids = (args["assembly_ids"] as JArray)?.Select(t => new ElementId(t.Value<long>())).ToList() ?? new List<ElementId>();
                if (ids.Count == 0) return Err("Debes indicar 'assembly_ids'.");

                int disassembled = 0;
                using Transaction tx = new Transaction(doc, "MCP: Desensamblar AssemblyInstance");
                tx.Start();
                foreach (var id in ids)
                {
                    if (doc.GetElement(id) is AssemblyInstance ai)
                    {
                        ai.Disassemble();
                        disassembled++;
                    }
                }
                tx.Commit();
                return Ok(new JObject { ["disassembled_count"] = disassembled });
            }

            if (action == "purge_orphans")
            {
                var logs = new List<string>();
                int purged = DoorAssemblyManagerService.PurgeOrphanAssemblyTypes(doc, logs);
                return Ok(new JObject { ["purged_types"] = purged, ["logs"] = new JArray(logs) });
            }

            if (action == "auto_mark_doors")
            {
                var ids = (args["element_ids"] as JArray)?.Select(t => new ElementId(t.Value<long>())).ToList();
                if (ids == null || ids.Count == 0)
                {
                    ids = new FilteredElementCollector(doc)
                        .OfCategory(BuiltInCategory.OST_Doors)
                        .WhereElementIsNotElementType()
                        .ToElementIds()
                        .ToList();
                }
                var (marked, logs) = DoorAutoMarkService.AutoMark(doc, ids);
                return Ok(new JObject { ["marked_count"] = marked, ["logs"] = new JArray(logs) });
            }

            return Err($"Acción '{action}' no soportada.");
        }

        // ------------------------------------------------------------------
        // 3. Ambientador de Cotas
        // ------------------------------------------------------------------

        private static JObject AutoDimension(UIDocument uidoc, Document doc, JObject args)
        {
            string action = args["action"]?.ToString()?.ToLowerInvariant() ?? "dimension_active_view";
            bool replace = args["replace_existing"]?.Value<bool>() ?? true;
            var opts = new DoorDimensionOptions { ReplaceExistingDimensions = replace };

            if (action == "list_door_assemblies")
            {
                var list = DoorAssemblyDimensionService.GetDoorAssemblies(doc);
                var arr = new JArray(list.Select(a => new JObject
                {
                    ["assembly_id"] = a.AssemblyId.Value,
                    ["name"] = a.AssemblyName
                }));
                return Ok(new JObject { ["count"] = arr.Count, ["door_assemblies"] = arr });
            }

            if (action == "dimension_active_view")
            {
                View active = doc.ActiveView;
                var (created, logs) = DoorAssemblyDimensionService.DimensionView(doc, active, null, opts);
                return Ok(new JObject { ["view_name"] = active.Name, ["created_dimensions"] = created, ["logs"] = new JArray(logs) });
            }

            if (action == "dimension_batch_assemblies")
            {
                var filterIds = (args["assembly_ids"] as JArray)?.Select(t => t.Value<long>()).ToHashSet();
                var assemblies = DoorAssemblyDimensionService.GetDoorAssemblies(doc)
                    .Where(a => filterIds == null || filterIds.Count == 0 || filterIds.Contains(a.AssemblyId.Value))
                    .ToList();

                int totalDims = 0;
                var allLogs = new JArray();
                foreach (var a in assemblies)
                {
                    var asmViews = new FilteredElementCollector(doc).OfClass(typeof(View)).Cast<View>()
                        .Where(v => !v.IsTemplate && v.AssociatedAssemblyInstanceId == a.AssemblyId && v.ViewType != ViewType.ThreeD && v is not ViewSchedule)
                        .ToList();
                    foreach (var v in asmViews)
                    {
                        var (created, logs) = DoorAssemblyDimensionService.DimensionView(doc, v, null, opts);
                        totalDims += created;
                        foreach (string l in logs) allLogs.Add(l);
                    }
                }
                return Ok(new JObject { ["processed_assemblies"] = assemblies.Count, ["created_dimensions"] = totalDims, ["logs"] = allLogs });
            }

            return Err($"Acción '{action}' no soportada.");
        }

        // ------------------------------------------------------------------
        // 4. Gestor de Detalles Constructivos
        // ------------------------------------------------------------------

        private static JObject ExecuteDetails(UIDocument uidoc, Document doc, JObject args)
        {
            string json = args["actions_json"]?.ToString() ?? "";
            if (string.IsNullOrWhiteSpace(json)) return Err("Debes proporcionar 'actions_json'.");

            var response = Newtonsoft.Json.JsonConvert.DeserializeObject<DetailAiResponse>(json);
            if (response == null) return Err("El JSON de detalle no pudo deserializarse como DetailAiResponse.");
            DetailExecutionReport report = DetailExecutionEngine.ApplyJsonActions(doc, doc.ActiveView, response);
            return Ok(new JObject
            {
                ["types_adjusted"] = report.TypesAdjusted,
                ["components_placed"] = report.ComponentsPlaced,
                ["warnings"] = new JArray(report.Warnings),
                ["messages"] = new JArray(report.Messages)
            });
        }

        // ------------------------------------------------------------------
        // 5. Revisor de Sheets en Lote
        // ------------------------------------------------------------------

        private static JObject BatchSheetsRevisor(UIDocument uidoc, Document doc, JObject args)
        {
            string action = args["action"]?.ToString()?.ToLowerInvariant() ?? "list";
            var sheets = new FilteredElementCollector(doc).OfClass(typeof(ViewSheet)).Cast<ViewSheet>()
                .Where(s => !s.IsPlaceholder)
                .OrderBy(s => s.SheetNumber)
                .ToList();

            if (action == "list")
            {
                var arr = new JArray(sheets.Select(s => new JObject
                {
                    ["sheet_id"] = s.Id.Value,
                    ["sheet_number"] = s.SheetNumber,
                    ["sheet_name"] = s.Name
                }));
                return Ok(new JObject { ["count"] = arr.Count, ["sheets"] = arr });
            }

            if (action == "batch_rename")
            {
                if (args["updates"] is not JArray updates || updates.Count == 0)
                    return Err("Debes enviar 'updates'.");

                int updated = 0;
                using Transaction tx = new Transaction(doc, "MCP: Renombrar Sheets en lote");
                tx.Start();
                // Doble pase para evitar colisiones de SheetNumber
                foreach (JObject u in updates.OfType<JObject>())
                {
                    if (doc.GetElement(new ElementId(u["sheet_id"]!.Value<long>())) is ViewSheet vs && u["new_number"] != null)
                        vs.SheetNumber = $"__TMP_{vs.Id.Value}__";
                }
                foreach (JObject u in updates.OfType<JObject>())
                {
                    if (doc.GetElement(new ElementId(u["sheet_id"]!.Value<long>())) is ViewSheet vs)
                    {
                        if (u["new_number"] != null) vs.SheetNumber = u["new_number"]!.ToString();
                        if (u["new_name"] != null) vs.Name = u["new_name"]!.ToString();
                        updated++;
                    }
                }
                tx.Commit();
                return Ok(new JObject { ["updated_sheets"] = updated });
            }

            if (action == "shift_numbers")
            {
                int delta = args["delta"]?.Value<int>() ?? 1;
                var filterIds = (args["sheet_ids"] as JArray)?.Select(t => t.Value<long>()).ToHashSet();
                var targets = sheets.Where(s => filterIds == null || filterIds.Count == 0 || filterIds.Contains(s.Id.Value)).ToList();

                int shifted = 0;
                using Transaction tx = new Transaction(doc, $"MCP: Desplazar numeración de Sheets ({delta:+#;-#;0})");
                tx.Start();
                var computed = new List<(ViewSheet Sheet, string NewNum)>();
                foreach (var s in targets)
                {
                    string num = s.SheetNumber;
                    int idx = num.Length - 1;
                    while (idx >= 0 && char.IsDigit(num[idx])) idx--;
                    string prefix = num.Substring(0, idx + 1);
                    string digits = num.Substring(idx + 1);
                    if (int.TryParse(digits, out int n))
                    {
                        int next = Math.Max(0, n + delta);
                        string formatted = next.ToString(new string('0', digits.Length));
                        computed.Add((s, prefix + formatted));
                    }
                }
                foreach (var item in computed) item.Sheet.SheetNumber = $"__TMP_{item.Sheet.Id.Value}__";
                foreach (var item in computed) { item.Sheet.SheetNumber = item.NewNum; shifted++; }
                tx.Commit();
                return Ok(new JObject { ["shifted_sheets"] = shifted, ["delta"] = delta });
            }

            return Err($"Acción '{action}' no soportada.");
        }

        // ------------------------------------------------------------------
        // 6. Generador de Familias IA desde JSON
        // ------------------------------------------------------------------

        private static JObject GenerateFamilyFromJson(UIDocument uidoc, Document doc, JObject args)
        {
            if (!doc.IsFamilyDocument)
                return Err("Esta herramienta requiere que el documento activo sea un documento de familia (.rfa).");

            FamilyManager fm = doc.FamilyManager;
            int paramsCreated = 0, extrusionsCreated = 0;

            using Transaction tx = new Transaction(doc, "MCP: Generar Familia IA desde JSON");
            tx.Start();

            if (args["parameters"] is JArray pArr)
            {
                if (fm.CurrentType == null && fm.Types.Size > 0)
                    foreach (FamilyType ft in fm.Types) { fm.CurrentType = ft; break; }

                foreach (JObject p in pArr.OfType<JObject>())
                {
                    string pName = p["name"]?.ToString() ?? "";
                    if (string.IsNullOrWhiteSpace(pName)) continue;
                    bool isInst = p["is_instance"]?.Value<bool>() ?? true;
                    FamilyParameter fp = fm.get_Parameter(pName) ?? fm.AddParameter(pName, GroupTypeId.Geometry, SpecTypeId.Length, isInst);
                    if (p["value_mm"] != null && fp.StorageType == StorageType.Double)
                        fm.Set(fp, p["value_mm"]!.Value<double>() / 304.8);
                    paramsCreated++;
                }
            }

            if (args["extrusions"] is JArray eArr)
            {
                foreach (JObject extObj in eArr.OfType<JObject>())
                {
                    if (extObj["points_mm"] is not JArray pts || pts.Count < 3) continue;
                    double depthFt = (extObj["depth_mm"]?.Value<double>() ?? 100.0) / 304.8;
                    string planeStr = extObj["plane"]?.ToString()?.ToUpperInvariant() ?? "XY";

                    Plane plane = planeStr switch
                    {
                        "XZ" => Plane.CreateByNormalAndOrigin(XYZ.BasisY, XYZ.Zero),
                        "YZ" => Plane.CreateByNormalAndOrigin(XYZ.BasisX, XYZ.Zero),
                        _ => Plane.CreateByNormalAndOrigin(XYZ.BasisZ, XYZ.Zero)
                    };
                    SketchPlane sp = SketchPlane.Create(doc, plane);

                    var xyzPts = pts.OfType<JObject>().Select(pt =>
                    {
                        double x = (pt["x"]?.Value<double>() ?? 0) / 304.8;
                        double y = (pt["y"]?.Value<double>() ?? 0) / 304.8;
                        return planeStr switch
                        {
                            "XZ" => new XYZ(x, 0, y),
                            "YZ" => new XYZ(0, x, y),
                            _ => new XYZ(x, y, 0)
                        };
                    }).ToList();

                    CurveArray ca = new CurveArray();
                    for (int i = 0; i < xyzPts.Count; i++)
                    {
                        XYZ a = xyzPts[i];
                        XYZ b = xyzPts[(i + 1) % xyzPts.Count];
                        if (a.DistanceTo(b) > 0.001) ca.Append(Line.CreateBound(a, b));
                    }
                    CurveArrArray caa = new CurveArrArray();
                    caa.Append(ca);
                    bool isSolid = extObj["is_solid"]?.Value<bool>() ?? true;
                    Extrusion ext = doc.FamilyCreate.NewExtrusion(isSolid, caa, sp, depthFt);

                    if (extObj["coarse"] != null || extObj["medium"] != null || extObj["fine"] != null ||
                        extObj["top_bottom"] != null || extObj["front_back"] != null || extObj["left_right"] != null)
                    {
                        var vis = new FamilyElementVisibility(FamilyElementVisibilityType.Model)
                        {
                            IsShownInCoarse = extObj["coarse"]?.Value<bool>() ?? true,
                            IsShownInMedium = extObj["medium"]?.Value<bool>() ?? true,
                            IsShownInFine = extObj["fine"]?.Value<bool>() ?? true,
                            IsShownInTopBottom = extObj["top_bottom"]?.Value<bool>() ?? true,
                            IsShownInFrontBack = extObj["front_back"]?.Value<bool>() ?? true,
                            IsShownInLeftRight = extObj["left_right"]?.Value<bool>() ?? true
                        };
                        ext.SetVisibility(vis);
                    }
                    extrusionsCreated++;
                }
            }

            tx.Commit();
            return Ok(new JObject { ["parameters_processed"] = paramsCreated, ["extrusions_created"] = extrusionsCreated });
        }

        // ------------------------------------------------------------------
        // 7. Métricas del Modelo (Centro de Control)
        // ------------------------------------------------------------------

        private static JObject GetModelMetrics(UIDocument uidoc, Document doc, JObject args)
        {
            var walls = new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_Walls).WhereElementIsNotElementType().ToList();
            var floors = new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_Floors).WhereElementIsNotElementType().ToList();
            int structural = new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_StructuralFraming).WhereElementIsNotElementType().GetElementCount()
                           + new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_StructuralColumns).WhereElementIsNotElementType().GetElementCount();
            int plumbing = new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_PipeCurves).WhereElementIsNotElementType().GetElementCount()
                         + new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_PlumbingFixtures).WhereElementIsNotElementType().GetElementCount();
            int rooms = new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_Rooms).WhereElementIsNotElementType().GetElementCount();
            int schedules = new FilteredElementCollector(doc).OfClass(typeof(ViewSchedule)).GetElementCount();
            int sheets = new FilteredElementCollector(doc).OfClass(typeof(ViewSheet)).GetElementCount();
            int levels = new FilteredElementCollector(doc).OfClass(typeof(Level)).GetElementCount();

            double wallAreaM2 = walls.Sum(w => (w.get_Parameter(BuiltInParameter.HOST_AREA_COMPUTED)?.AsDouble() ?? 0.0) * 0.09290304);
            double floorAreaM2 = floors.Sum(f => (f.get_Parameter(BuiltInParameter.HOST_AREA_COMPUTED)?.AsDouble() ?? 0.0) * 0.09290304);

            return Ok(new JObject
            {
                ["document_title"] = doc.Title,
                ["project_name"] = doc.ProjectInformation?.Name ?? "",
                ["project_number"] = doc.ProjectInformation?.Number ?? "",
                ["walls_count"] = walls.Count,
                ["floors_count"] = floors.Count,
                ["structural_count"] = structural,
                ["plumbing_count"] = plumbing,
                ["rooms_count"] = rooms,
                ["schedules_count"] = schedules,
                ["sheets_count"] = sheets,
                ["levels_count"] = levels,
                ["total_wall_area_m2"] = Math.Round(wallAreaM2, 2),
                ["total_floor_area_m2"] = Math.Round(floorAreaM2, 2)
            });
        }

        private static JObject Ok(JObject payload) { payload["status"] = "success"; return payload; }
        private static JObject Err(string msg) => new JObject { ["status"] = "error", ["error"] = msg };
    }
}
