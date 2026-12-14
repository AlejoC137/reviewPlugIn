using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using Autodesk.Revit.UI;
using Newtonsoft.Json.Linq;
using RevitToSupabasePlugin.Models;
using RevitToSupabasePlugin.Services;

namespace RevitToSupabasePlugin
{
    /// <summary>
    /// Herramientas MCP para Familias Anidadas, Parámetros Nativos (fórmulas/ámbito/grupos),
    /// Parámetros Compartidos (.TXT) y Transformación Masiva, Gestor de Categorías,
    /// Materiales (Auditoría/Normalización/Creación) y Exportación RFA/CSV (Revisor de Familias).
    /// </summary>
    public static class McpFamilyParamTools
    {
        private static readonly Dictionary<string, Func<UIDocument, Document, JObject, JObject>> Handlers = new()
        {
            ["revit_inspect_nested_families"] = InspectNestedFamilies,
            ["revit_rename_nested_families"] = RenameNestedFamilies,
            ["revit_manage_family_parameters"] = ManageFamilyParameters,
            ["revit_manage_shared_parameters_txt"] = ManageSharedParametersTxt,
            ["revit_reassign_categories"] = ReassignCategories,
            ["revit_manage_materials"] = ManageMaterials,
            ["revit_export_rfa_and_family_csv"] = ExportRfaAndFamilyCsv,
            ["revit_manage_family_visibility"] = ManageFamilyVisibility,
            ["revit_export_facade_map"] = ExportFacadeMap,
            ["revit_fill_missing_facade"] = FillMissingFacade
        };

        public static bool Handles(string toolName) => Handlers.ContainsKey(toolName);

        public static JObject Execute(UIDocument uidoc, Document doc, string toolName, JObject args)
            => Handlers[toolName](uidoc, doc, args);

        public static JArray Manifest()
        {
            return JArray.Parse(@"[
              {
                ""name"": ""revit_inspect_nested_families"",
                ""description"": ""Lista familias cargables del modelo e inspecciona el árbol jerárquico completo de familias anidadas (NestedFamilyService) con profundidades y conteos."",
                ""inputSchema"": {
                  ""type"": ""object"",
                  ""properties"": {
                    ""action"": { ""type"": ""string"", ""enum"": [""list_loadable"", ""inspect_tree""] },
                    ""family_id"": { ""type"": ""integer"", ""description"": ""ElementId de la familia raíz a inspeccionar (omitir si el documento activo ya es .rfa)."" },
                    ""family_name"": { ""type"": ""string"", ""description"": ""Nombre opcional de la familia si no se pasa family_id."" },
                    ""max_depth"": { ""type"": ""integer"", ""description"": ""Profundidad máxima de anidamiento (default 5)."" }
                  },
                  ""required"": [""action""]
                }
              },
              {
                ""name"": ""revit_rename_nested_families"",
                ""description"": ""Renombra en lote familias anidadas (incluso NO compartidas y a múltiples niveles de profundidad) sin abrir cada familia en la UI: recorre en memoria bottom-up, renombra con doble pase anti-colisión y recarga una sola vez por familia raíz."",
                ""inputSchema"": {
                  ""type"": ""object"",
                  ""properties"": {
                    ""renames"": {
                      ""type"": ""array"",
                      ""description"": ""Lista de reglas { old_name, new_name, parent_name?, path_contains? }."",
                      ""items"": {
                        ""type"": ""object"",
                        ""properties"": {
                          ""old_name"": { ""type"": ""string"", ""description"": ""Nombre actual exacto de la familia anidada (insensible a mayúsculas)."" },
                          ""new_name"": { ""type"": ""string"", ""description"": ""Nuevo nombre a asignar."" },
                          ""parent_name"": { ""type"": ""string"", ""description"": ""Opcional: limitar al padre directo con este nombre."" },
                          ""path_contains"": { ""type"": ""string"", ""description"": ""Opcional: limitar si la ruta jerárquica contiene este texto."" }
                        },
                        ""required"": [""old_name"", ""new_name""]
                      }
                    },
                    ""family_ids"": { ""type"": ""array"", ""items"": { ""type"": ""integer"" }, ""description"": ""ElementIds de las familias raíz en .rvt donde aplicar el renombrado (opcional)."" },
                    ""family_names"": { ""type"": ""array"", ""items"": { ""type"": ""string"" }, ""description"": ""Nombres de las familias raíz en .rvt donde aplicar el renombrado (opcional)."" },
                    ""scope"": { ""type"": ""string"", ""enum"": [""placed"", ""all""], ""description"": ""Si no se pasan family_ids ni family_names en .rvt: 'placed' (default, solo familias colocadas) o 'all' (todas las cargables)."" },
                    ""max_depth"": { ""type"": ""integer"", ""description"": ""Profundidad máxima de anidamiento a recorrer (default 5)."" },
                    ""dry_run"": { ""type"": ""boolean"", ""description"": ""Si es true, simula y reporta todos los cambios detectados sin modificar ni recargar nada (default false)."" },
                    ""include_root"": { ""type"": ""boolean"", ""description"": ""Si es true, también renombra familias raíz cargables en .rvt si coinciden con una regla (default false)."" },
                    ""overwrite_parameter_values"": { ""type"": ""boolean"", ""description"": ""Si es true, sobrescribe valores de parámetros de tipo al recargar al proyecto (default false para preservar parámetros del proyecto)."" }
                  },
                  ""required"": [""renames""]
                }
              },
              {
                ""name"": ""revit_manage_family_parameters"",
                ""description"": ""Inspecciona y modifica parámetros nativos dentro de un documento de familia (.rfa activo o familia cargada por family_id): listar con fórmulas/ámbito/grupo, crear parámetro, editar fórmula/valor, cambiar Instancia/Tipo o eliminar."",
                ""inputSchema"": {
                  ""type"": ""object"",
                  ""properties"": {
                    ""action"": { ""type"": ""string"", ""enum"": [""list"", ""create"", ""set_formula"", ""set_value"", ""toggle_instance"", ""delete""] },
                    ""family_id"": { ""type"": ""integer"", ""description"": ""ElementId de la familia del proyecto a editar (si no se está ya en un .rfa)."" },
                    ""parameter_name"": { ""type"": ""string"" },
                    ""formula"": { ""type"": ""string"" },
                    ""value"": { ""type"": ""string"" },
                    ""is_instance"": { ""type"": ""boolean"" },
                    ""spec_type"": { ""type"": ""string"", ""description"": ""Tipo de dato para create: Length, Number, Integer, Text, YesNo, Material, Area, Volume."" },
                    ""reload_into_project"": { ""type"": ""boolean"", ""description"": ""Si es true al editar desde proyecto, recarga la familia al terminar (default true)."" }
                  },
                  ""required"": [""action""]
                }
              },
              {
                ""name"": ""revit_manage_shared_parameters_txt"",
                ""description"": ""Gestiona parámetros compartidos (.TXT) y parámetros del proyecto: leer .txt activo, asegurar .txt ARCA por defecto, escanear parámetros del proyecto, vincular parámetro del .txt a categorías o rescatar parámetros huérfanos."",
                ""inputSchema"": {
                  ""type"": ""object"",
                  ""properties"": {
                    ""action"": { ""type"": ""string"", ""enum"": [""read_txt"", ""ensure_default_txt"", ""scan_project_params"", ""bind_from_txt"", ""rescue_orphans""] },
                    ""txt_path"": { ""type"": ""string"", ""description"": ""Ruta opcional al archivo .txt de parámetros compartidos."" },
                    ""parameter_name"": { ""type"": ""string"", ""description"": ""Nombre del parámetro del .txt a vincular en bind_from_txt."" },
                    ""categories"": { ""type"": ""array"", ""items"": { ""type"": ""string"" }, ""description"": ""Nombres de categorías a vincular (ej. ['Walls', 'Doors'])."" },
                    ""is_instance"": { ""type"": ""boolean"", ""description"": ""True = Instancia, False = Tipo (default true)."" }
                  },
                  ""required"": [""action""]
                }
              },
              {
                ""name"": ""revit_reassign_categories"",
                ""description"": ""Gestor de Categorías: lista categorías de sistema disponibles, escanea elementos por alcance/categoría y reasigna la categoría de elementos (DirectShape/Genéricos) o los convierte a Floors nativos."",
                ""inputSchema"": {
                  ""type"": ""object"",
                  ""properties"": {
                    ""action"": { ""type"": ""string"", ""enum"": [""list_categories"", ""scan_elements"", ""reassign"", ""convert_to_floors""] },
                    ""active_view_only"": { ""type"": ""boolean"" },
                    ""element_ids"": { ""type"": ""array"", ""items"": { ""type"": ""integer"" } },
                    ""target_category"": { ""type"": ""string"", ""description"": ""Nombre de BuiltInCategory destino (ej. OST_Walls, OST_Floors, OST_Furniture, OST_GenericModel)."" },
                    ""preserve_metadata"": { ""type"": ""boolean"" }
                  },
                  ""required"": [""action""]
                }
              },
              {
                ""name"": ""revit_manage_materials"",
                ""description"": ""Audita materiales del proyecto (clases, activos de apariencia), crea/duplica materiales, renombra/normaliza nombres o sincroniza materiales desde Supabase."",
                ""inputSchema"": {
                  ""type"": ""object"",
                  ""properties"": {
                    ""action"": { ""type"": ""string"", ""enum"": [""audit"", ""create"", ""rename"", ""sync_from_supabase""] },
                    ""material_name"": { ""type"": ""string"" },
                    ""new_name"": { ""type"": ""string"" },
                    ""material_class"": { ""type"": ""string"" },
                    ""color_rgb"": { ""type"": ""array"", ""items"": { ""type"": ""integer"" }, ""description"": ""[R, G, B] de 0 a 255."" }
                  },
                  ""required"": [""action""]
                }
              },
              {
                ""name"": ""revit_export_rfa_and_family_csv"",
                ""description"": ""Revisor de Familias: exporta familias cargables seleccionadas o todas a archivos .rfa en disco, o genera un inventario CSV completo de familias y tipos."",
                ""inputSchema"": {
                  ""type"": ""object"",
                  ""properties"": {
                    ""action"": { ""type"": ""string"", ""enum"": [""export_rfa"", ""export_csv""] },
                    ""family_ids"": { ""type"": ""array"", ""items"": { ""type"": ""integer"" }, ""description"": ""IDs de familias a exportar (si se omite exporta todas las editables/cargables)."" },
                    ""output_dir"": { ""type"": ""string"", ""description"": ""Carpeta destino para .rfa o ruta para .csv."" },
                    ""csv_path"": { ""type"": ""string"", ""description"": ""Ruta completa del archivo .csv destino."" }
                  },
                  ""required"": [""action""]
                }
              },
              {
                ""name"": ""revit_manage_family_visibility"",
                ""description"": ""Audita y configura los Niveles de Detalle (Coarse/Medium/Fine) y visibilidad en vistas de geometrías (GenericForm, FamilyInstance anidadas, CurveElement) dentro de un documento de familia (.rfa), o crea un prisma proxy liviano exclusivo para Coarse."",
                ""inputSchema"": {
                  ""type"": ""object"",
                  ""properties"": {
                    ""action"": { ""type"": ""string"", ""enum"": [""audit"", ""set_visibility"", ""create_coarse_proxy""] },
                    ""family_id"": { ""type"": ""integer"", ""description"": ""ElementId de la familia si se ejecuta desde un proyecto."" },
                    ""reload_into_project"": { ""type"": ""boolean"", ""description"": ""Si es true al editar desde proyecto, recarga la familia al terminar (default true)."" },
                    ""element_ids"": { ""type"": ""array"", ""items"": { ""type"": ""integer"" }, ""description"": ""IDs específicos dentro del .rfa."" },
                    ""target_filter"": { ""type"": ""string"", ""enum"": [""all_solids"", ""all_voids"", ""all_nested"", ""all_curves"", ""by_name""], ""description"": ""Filtro masivo si no se pasan element_ids."" },
                    ""name_contains"": { ""type"": ""string"", ""description"": ""Subcadena para target_filter='by_name' (busca en nombre, familia anidada o subcategoría)."" },
                    ""coarse"": { ""type"": ""boolean"", ""description"": ""Visible en Nivel de Detalle Bajo (Coarse)."" },
                    ""medium"": { ""type"": ""boolean"", ""description"": ""Visible en Nivel de Detalle Medio (Medium)."" },
                    ""fine"": { ""type"": ""boolean"", ""description"": ""Visible en Nivel de Detalle Alto (Fine)."" },
                    ""top_bottom"": { ""type"": ""boolean"", ""description"": ""Visible en Planta / Techo (opcional)."" },
                    ""front_back"": { ""type"": ""boolean"", ""description"": ""Visible en Alzado Frontal/Posterior (opcional)."" },
                    ""left_right"": { ""type"": ""boolean"", ""description"": ""Visible en Alzado Izquierdo/Derecho (opcional)."" },
                    ""width_mm"": { ""type"": ""number"", ""description"": ""Ancho X en mm para create_coarse_proxy (si se omite usa el BoundingBox actual)."" },
                    ""depth_mm"": { ""type"": ""number"", ""description"": ""Profundidad Y en mm para create_coarse_proxy (si se omite usa el BoundingBox actual)."" },
                    ""height_mm"": { ""type"": ""number"", ""description"": ""Altura Z en mm para create_coarse_proxy (si se omite usa el BoundingBox actual)."" }
                  },
                  ""required"": [""action""]
                }
              },
              {
                ""name"": ""revit_export_facade_map"",
                ""description"": ""Exporta a JSON el mapa espacial completo (coordenadas XYZ, BoundingBox, Facing/Hand, nivel y parámetros) de todos los paneles de fachada (Curtain Panels y Generic Models PANEL TIPO*) del proyecto activo."",
                ""inputSchema"": {
                  ""type"": ""object"",
                  ""properties"": {
                    ""output_path"": { ""type"": ""string"", ""description"": ""Ruta del archivo JSON destino."" }
                  }
                }
              },
              {
                ""name"": ""revit_fill_missing_facade"",
                ""description"": ""Compara el proyecto activo contra un facade_map.json del BACK UP, detecta posiciones vacías y opcionalmente coloca instancias directas (FamilyInstance) en las posiciones faltantes con alineación por BoundingBox."",
                ""inputSchema"": {
                  ""type"": ""object"",
                  ""properties"": {
                    ""map_path"": { ""type"": ""string"", ""description"": ""Ruta al JSON exportado con revit_export_facade_map."" },
                    ""dry_run"": { ""type"": ""boolean"", ""description"": ""Si es true (default), solo audita y reporta posiciones ocupadas vs vacías sin crear elementos."" },
                    ""tolerance_m"": { ""type"": ""number"", ""description"": ""Tolerancia en metros para considerar una posición ocupada (default 0.60 m)."" },
                    ""limit"": { ""type"": ""integer"", ""description"": ""Máximo de instancias a colocar en esta ejecución (útil para lotes)."" },
                    ""type_mapping"": { ""type"": ""object"", ""description"": ""Mapa opcional { 'TipoBackUp': 'NombreFamilia : NombreTipo' } o { 'Tipo 1': 'PANEL TIPO 1 : ...' }."" }
                  },
                  ""required"": [""map_path""]
                }
              }
            ]");
        }

        // ------------------------------------------------------------------
        // 1. Familias Anidadas
        // ------------------------------------------------------------------

        private static JObject InspectNestedFamilies(UIDocument uidoc, Document doc, JObject args)
        {
            string action = args["action"]?.ToString()?.ToLowerInvariant() ?? "list_loadable";

            if (action == "list_loadable")
            {
                var list = NestedFamilyService.GetLoadableFamiliesInProject(doc);
                var arr = new JArray(list.Select(f => new JObject
                {
                    ["family_id"] = f.FamilyIdValue,
                    ["family_name"] = f.Name,
                    ["category"] = f.CategoryName,
                    ["type_count"] = f.TypeCount,
                    ["instance_count"] = f.PlacedInstanceCount,
                    ["is_shared"] = f.IsShared
                }));
                return Ok(new JObject { ["count"] = arr.Count, ["families"] = arr });
            }

            if (action == "inspect_tree")
            {
                int maxDepth = args["max_depth"]?.Value<int>() ?? 5;
                Family? target = null;
                if (!doc.IsFamilyDocument)
                {
                    if (args["family_id"] != null)
                        target = doc.GetElement(new ElementId(args["family_id"]!.Value<long>())) as Family;
                    else if (args["family_name"] != null)
                    {
                        string fname = args["family_name"]!.ToString();
                        target = new FilteredElementCollector(doc).OfClass(typeof(Family)).Cast<Family>()
                            .FirstOrDefault(f => f.Name.Equals(fname, StringComparison.OrdinalIgnoreCase));
                    }
                    if (target == null) return Err("Debes indicar 'family_id' o 'family_name' válido en un proyecto.");
                }

                NestedFamilyNode? root = NestedFamilyService.InspectFamilyTree(doc.Application, doc, target, maxDepth);
                if (root == null) return Err("No se pudo inspeccionar el árbol de la familia (puede ser In-Situ o no editable).");

                return Ok(new JObject { ["tree"] = SerializeNode(root) });
            }

            return Err($"Acción '{action}' no soportada.");
        }

        private static JObject SerializeNode(NestedFamilyNode node)
        {
            return new JObject
            {
                ["family_name"] = node.Name,
                ["category"] = node.CategoryName,
                ["depth"] = node.Depth,
                ["instance_count_in_parent"] = node.InstanceCountInParent,
                ["is_shared"] = node.IsShared,
                ["children"] = new JArray(node.Children.Select(SerializeNode))
            };
        }

        private static JObject RenameNestedFamilies(UIDocument uidoc, Document doc, JObject args)
        {
            if (args["renames"] is not JArray renamesArr || renamesArr.Count == 0)
                return Err("Debes proporcionar 'renames' como un array no vacío de { old_name, new_name }.");

            var rules = new List<NestedFamilyService.NestedRenameRule>();
            foreach (JToken token in renamesArr)
            {
                if (token is not JObject obj) continue;
                rules.Add(new NestedFamilyService.NestedRenameRule
                {
                    OldName = obj["old_name"]?.ToString() ?? string.Empty,
                    NewName = obj["new_name"]?.ToString() ?? string.Empty,
                    ParentName = obj["parent_name"]?.ToString(),
                    PathContains = obj["path_contains"]?.ToString()
                });
            }

            if (rules.Count == 0)
                return Err("No se encontraron reglas válidas en 'renames'.");

            int maxDepth = Math.Clamp(args["max_depth"]?.Value<int>() ?? 5, 1, 10);
            bool dryRun = args["dry_run"]?.Value<bool>() ?? false;
            bool includeRoot = args["include_root"]?.Value<bool>() ?? false;
            bool overwriteParamValues = args["overwrite_parameter_values"]?.Value<bool>() ?? false;
            string scope = (args["scope"]?.ToString() ?? "placed").Trim().ToLowerInvariant();

            List<Family>? targetRoots = null;

            if (!doc.IsFamilyDocument)
            {
                targetRoots = new List<Family>();
                bool hasExplicitTargets = false;

                if (args["family_ids"] is JArray famIds && famIds.Count > 0)
                {
                    hasExplicitTargets = true;
                    foreach (JToken t in famIds)
                    {
                        if (doc.GetElement(new ElementId(t.Value<long>())) is Family f && !f.IsInPlace && f.IsEditable)
                            targetRoots.Add(f);
                    }
                }

                if (args["family_names"] is JArray famNames && famNames.Count > 0)
                {
                    hasExplicitTargets = true;
                    var wanted = new HashSet<string>(
                        famNames.Select(n => n.ToString().Trim()).Where(s => !string.IsNullOrEmpty(s)),
                        StringComparer.OrdinalIgnoreCase);

                    var matches = new FilteredElementCollector(doc)
                        .OfClass(typeof(Family))
                        .Cast<Family>()
                        .Where(f => f != null && !f.IsInPlace && f.IsEditable && wanted.Contains(f.Name));
                    targetRoots.AddRange(matches);
                }

                if (!hasExplicitTargets)
                {
                    var loadables = NestedFamilyService.GetLoadableFamiliesInProject(doc);
                    var selectedIds = scope == "all"
                        ? loadables.Select(l => l.FamilyIdValue).ToList()
                        : loadables.Where(l => l.PlacedInstanceCount > 0).Select(l => l.FamilyIdValue).ToList();

                    foreach (long fid in selectedIds)
                    {
                        if (doc.GetElement(new ElementId(fid)) is Family f && !f.IsInPlace && f.IsEditable)
                            targetRoots.Add(f);
                    }
                }

                if (targetRoots.Count == 0)
                    return Err("No se encontraron familias raíz editables para procesar.");
            }

            var report = NestedFamilyService.RenameNestedFamiliesBatch(
                doc,
                targetRoots,
                rules,
                maxDepth: maxDepth,
                dryRun: dryRun,
                includeRoot: includeRoot,
                overwriteParameterValues: overwriteParamValues);

            return Ok(new JObject
            {
                ["dry_run"] = report.DryRun,
                ["roots_scanned"] = report.RootsScanned,
                ["roots_reloaded"] = report.RootsReloaded,
                ["total_matched"] = report.TotalMatched,
                ["total_renamed"] = report.TotalRenamed,
                ["total_errors"] = report.TotalErrors,
                ["warnings"] = new JArray(report.Warnings),
                ["changes"] = new JArray(report.Changes.Select(c => new JObject
                {
                    ["path"] = c.Path,
                    ["parent_family"] = c.ParentFamily,
                    ["old_name"] = c.OldName,
                    ["new_name"] = c.NewName,
                    ["depth"] = c.Depth,
                    ["is_shared"] = c.IsShared,
                    ["status"] = c.Status,
                    ["message"] = c.Message
                }))
            });
        }

        // ------------------------------------------------------------------
        // 2. Parámetros Nativos de Familia
        // ------------------------------------------------------------------

        private static JObject ManageFamilyParameters(UIDocument uidoc, Document doc, JObject args)
        {
            string action = args["action"]?.ToString()?.ToLowerInvariant() ?? "list";
            bool reload = args["reload_into_project"]?.Value<bool>() ?? true;

            Document famDoc = doc;
            bool openedTemp = false;
            Family? targetFamily = null;

            if (!doc.IsFamilyDocument)
            {
                long famId = args["family_id"]?.Value<long>() ?? 0;
                targetFamily = famId > 0 ? doc.GetElement(new ElementId(famId)) as Family : null;
                if (targetFamily == null || !targetFamily.IsEditable)
                    return Err("El documento activo es un proyecto; indica un 'family_id' editable.");
                famDoc = doc.EditFamily(targetFamily);
                openedTemp = true;
            }

            try
            {
                FamilyManager fm = famDoc.FamilyManager;

                if (action == "list")
                {
                    var items = NativeParameterService.InspectDocumentParameters(famDoc.Application, famDoc);
                    var arr = new JArray(items.Select(p => new JObject
                    {
                        ["name"] = p.Name,
                        ["is_instance"] = p.IsInstance,
                        ["is_shared"] = p.IsShared,
                        ["is_reporting"] = p.IsReporting,
                        ["group"] = p.GroupLabel,
                        ["data_type"] = p.DataTypeLabel,
                        ["formula"] = p.Formula ?? "",
                        ["value"] = p.CurrentValueDisplay ?? ""
                    }));
                    return Ok(new JObject { ["family_name"] = famDoc.Title, ["count"] = arr.Count, ["parameters"] = arr });
                }

                string paramName = args["parameter_name"]?.ToString() ?? "";
                if (string.IsNullOrWhiteSpace(paramName))
                    return Err("Debes indicar 'parameter_name'.");

                using (Transaction tx = new Transaction(famDoc, $"MCP: {action} parámetro {paramName}"))
                {
                    tx.Start();

                    if (action == "create")
                    {
                        string specStr = args["spec_type"]?.ToString()?.ToLowerInvariant() ?? "length";
                        bool isInst = args["is_instance"]?.Value<bool>() ?? true;
                        ForgeTypeId spec = specStr switch
                        {
                            "number" => SpecTypeId.Number,
                            "integer" or "int" => SpecTypeId.Int.Integer,
                            "text" or "string" => SpecTypeId.String.Text,
                            "yesno" or "bool" => SpecTypeId.Boolean.YesNo,
                            "material" => SpecTypeId.Reference.Material,
                            "area" => SpecTypeId.Area,
                            "volume" => SpecTypeId.Volume,
                            _ => SpecTypeId.Length
                        };
                        FamilyParameter created = fm.AddParameter(paramName, GroupTypeId.Geometry, spec, isInst);
                        if (args["formula"] != null)
                            fm.SetFormula(created, args["formula"]!.ToString());
                    }
                    else
                    {
                        FamilyParameter? fp = fm.get_Parameter(paramName);
                        if (fp == null) return Err($"No existe el parámetro '{paramName}' en la familia.");

                        if (action == "set_formula")
                            fm.SetFormula(fp, args["formula"]?.ToString() ?? "");
                        else if (action == "toggle_instance")
                        {
                            bool targetInst = args["is_instance"]?.Value<bool>() ?? !fp.IsInstance;
                            if (targetInst) fm.MakeInstance(fp); else fm.MakeType(fp);
                        }
                        else if (action == "delete")
                            fm.RemoveParameter(fp);
                        else if (action == "set_value")
                        {
                            if (fm.CurrentType == null && fm.Types.Size > 0)
                            {
                                foreach (FamilyType ft in fm.Types) { fm.CurrentType = ft; break; }
                            }
                            string val = args["value"]?.ToString() ?? "";
                            if (fp.StorageType == StorageType.Double && double.TryParse(val, out double d))
                                fm.Set(fp, d);
                            else if (fp.StorageType == StorageType.Integer && int.TryParse(val, out int iv))
                                fm.Set(fp, iv);
                            else if (fp.StorageType == StorageType.String)
                                fm.Set(fp, val);
                        }
                        else
                            return Err($"Acción '{action}' no soportada.");
                    }

                    tx.Commit();
                }

                if (openedTemp && reload)
                {
                    famDoc.LoadFamily(doc, new ModularFamilyLoadOptions());
                }

                return Ok(new JObject { ["action"] = action, ["parameter_name"] = paramName, ["reloaded"] = openedTemp && reload });
            }
            finally
            {
                if (openedTemp) famDoc.Close(false);
            }
        }

        // ------------------------------------------------------------------
        // 3. Parámetros Compartidos (.TXT)
        // ------------------------------------------------------------------

        private static JObject ManageSharedParametersTxt(UIDocument uidoc, Document doc, JObject args)
        {
            string action = args["action"]?.ToString()?.ToLowerInvariant() ?? "read_txt";
            string? customTxt = args["txt_path"]?.ToString();

            if (action == "ensure_default_txt")
            {
                string path = SharedParameterCloudService.EnsureDefaultSharedParamFile(doc.Application);
                return Ok(new JObject { ["shared_param_file"] = path });
            }

            if (action == "read_txt")
            {
                string path = !string.IsNullOrWhiteSpace(customTxt) ? customTxt : doc.Application.SharedParametersFilename;
                if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
                    path = SharedParameterCloudService.EnsureDefaultSharedParamFile(doc.Application);

                var items = SharedParameterCloudService.ReadSharedParameterFileItems(doc.Application, doc);
                var arr = new JArray(items.Select(i => new JObject
                {
                    ["guid"] = i.Guid.ToString(),
                    ["name"] = i.Name,
                    ["group"] = i.GroupName,
                    ["data_type"] = i.DataTypeLabel
                }));
                return Ok(new JObject { ["file_path"] = path, ["count"] = arr.Count, ["items"] = arr });
            }

            if (action == "scan_project_params")
            {
                var projParams = ParameterTransformationService.ScanDocumentParameters(doc.Application, doc, false);
                var arr = new JArray(projParams.Take(300).Select(p => new JObject
                {
                    ["name"] = p.Name,
                    ["is_shared"] = p.IsShared,
                    ["is_instance"] = p.IsInstance,
                    ["group"] = p.GroupLabel,
                    ["categories"] = string.Join(", ", p.BoundCategoryNames)
                }));
                return Ok(new JObject { ["count"] = projParams.Count, ["parameters"] = arr });
            }

            if (action == "rescue_orphans")
            {
                int rescued = SharedParameterCloudService.RescueOrphanSharedParametersToTxt(doc.Application, doc);
                return Ok(new JObject { ["rescued_count"] = rescued, ["file_path"] = doc.Application.SharedParametersFilename });
            }

            if (action == "bind_from_txt")
            {
                string pName = args["parameter_name"]?.ToString() ?? "";
                if (string.IsNullOrWhiteSpace(pName)) return Err("Debes indicar 'parameter_name'.");

                if (!string.IsNullOrWhiteSpace(customTxt) && File.Exists(customTxt))
                    doc.Application.SharedParametersFilename = customTxt;
                else if (string.IsNullOrWhiteSpace(doc.Application.SharedParametersFilename) || !File.Exists(doc.Application.SharedParametersFilename))
                    SharedParameterCloudService.EnsureDefaultSharedParamFile(doc.Application);

                DefinitionFile defFile = doc.Application.OpenSharedParameterFile();
                if (defFile == null) return Err("No se pudo abrir el archivo de parámetros compartidos.");

                Definition? targetDef = defFile.Groups.SelectMany(g => g.Definitions).FirstOrDefault(d => d.Name.Equals(pName, StringComparison.OrdinalIgnoreCase));
                if (targetDef == null) return Err($"No se encontró '{pName}' en el archivo .txt.");

                CategorySet catSet = doc.Application.Create.NewCategorySet();
                var catNames = (args["categories"] as JArray)?.Select(t => t.ToString()).ToList() ?? new List<string>();
                foreach (Category cat in doc.Settings.Categories)
                {
                    if (!cat.AllowsBoundParameters) continue;
                    if (catNames.Count == 0 || catNames.Any(cn => cat.Name.Equals(cn, StringComparison.OrdinalIgnoreCase)))
                    {
                        if (catNames.Count > 0 || cat.CategoryType == CategoryType.Model)
                            catSet.Insert(cat);
                    }
                }
                if (catSet.IsEmpty) return Err("No se encontraron categorías válidas para vincular.");

                bool isInst = args["is_instance"]?.Value<bool>() ?? true;
                using Transaction tx = new Transaction(doc, $"MCP: Vincular parámetro compartido {pName}");
                tx.Start();
                Autodesk.Revit.DB.Binding binding = isInst
                    ? doc.Application.Create.NewInstanceBinding(catSet)
                    : doc.Application.Create.NewTypeBinding(catSet);
                bool inserted = doc.ParameterBindings.Insert(targetDef, binding, GroupTypeId.Data);
                if (!inserted) inserted = doc.ParameterBindings.ReInsert(targetDef, binding, GroupTypeId.Data);
                tx.Commit();

                return Ok(new JObject { ["bound"] = inserted, ["parameter_name"] = pName, ["categories_count"] = catSet.Size, ["is_instance"] = isInst });
            }

            return Err($"Acción '{action}' no soportada.");
        }

        // ------------------------------------------------------------------
        // 4. Gestor de Categorías
        // ------------------------------------------------------------------

        private static JObject ReassignCategories(UIDocument uidoc, Document doc, JObject args)
        {
            string action = args["action"]?.ToString()?.ToLowerInvariant() ?? "list_categories";

            if (action == "list_categories")
            {
                var cats = CategoryAssignmentService.GetAvailableSystemCategories();
                var arr = new JArray(cats.Select(c => new JObject
                {
                    ["name"] = c.DisplayName,
                    ["built_in_category"] = c.Category.ToString(),
                    ["description"] = c.Description
                }));
                return Ok(new JObject { ["count"] = arr.Count, ["categories"] = arr });
            }

            if (action == "scan_elements")
            {
                bool activeOnly = args["active_view_only"]?.Value<bool>() ?? false;
                var items = CategoryAssignmentService.ScanElements(doc, activeOnly, false);
                var arr = new JArray(items.Take(300).Select(i => new JObject
                {
                    ["id"] = i.Id.Value,
                    ["name"] = i.Name,
                    ["category"] = i.CurrentCategoryName,
                    ["element_kind"] = i.ElementTypeKind
                }));
                return Ok(new JObject { ["total_found"] = items.Count, ["elements"] = arr });
            }

            if (action is "reassign" or "convert_to_floors")
            {
                var ids = (args["element_ids"] as JArray)?.Select(t => new ElementId(t.Value<long>())).ToHashSet()
                          ?? uidoc.Selection.GetElementIds().ToHashSet();
                if (ids.Count == 0) return Err("No hay elementos seleccionados ni 'element_ids'.");

                var allScanned = CategoryAssignmentService.ScanElements(doc, false, false);
                var selectedItems = allScanned.Where(i => ids.Contains(i.Id)).ToList();
                if (selectedItems.Count == 0)
                {
                    selectedItems = ids.Select(id => doc.GetElement(id)).Where(e => e != null)
                        .Select(e => new ScannedElementItem { Id = e!.Id, Name = e.Name, CurrentCategoryName = e.Category?.Name ?? "" }).ToList();
                }

                if (action == "convert_to_floors")
                {
                    Level? fallbackLvl = new FilteredElementCollector(doc).OfClass(typeof(Level)).Cast<Level>().FirstOrDefault();
                    FloorType? floorType = new FilteredElementCollector(doc).OfClass(typeof(FloorType)).Cast<FloorType>().FirstOrDefault();
                    if (fallbackLvl == null || floorType == null) return Err("No se encontró un Level o FloorType en el proyecto.");
                    var res = CategoryAssignmentService.ConvertToNativeFloors(doc, selectedItems, floorType.Id, fallbackLvl.Id, true);
                    return Ok(new JObject { ["converted"] = res.SuccessCount, ["errors"] = res.ErrorCount, ["messages"] = new JArray(res.Messages) });
                }

                string targetCatStr = args["target_category"]?.ToString() ?? "OST_GenericModel";
                if (!Enum.TryParse<BuiltInCategory>(targetCatStr, true, out var targetBic))
                    return Err($"Categoría destino inválida: '{targetCatStr}'.");

                bool preserve = args["preserve_metadata"]?.Value<bool>() ?? true;
                var catRes = CategoryAssignmentService.ReassignCategoryToElements(doc, selectedItems, targetBic, preserve);
                return Ok(new JObject { ["reassigned"] = catRes.SuccessCount, ["errors"] = catRes.ErrorCount, ["messages"] = new JArray(catRes.Messages) });
            }

            return Err($"Acción '{action}' no soportada.");
        }

        // ------------------------------------------------------------------
        // 5. Materiales (Auditoría / Creación / Renombrado / Sync Supabase)
        // ------------------------------------------------------------------

        private static JObject ManageMaterials(UIDocument uidoc, Document doc, JObject args)
        {
            string action = args["action"]?.ToString()?.ToLowerInvariant() ?? "audit";

            if (action == "audit")
            {
                var mats = new FilteredElementCollector(doc).OfClass(typeof(Material)).Cast<Material>().ToList();
                var byClass = mats.GroupBy(m => string.IsNullOrWhiteSpace(m.MaterialClass) ? "(Sin Clase)" : m.MaterialClass)
                    .Select(g => new JObject { ["class"] = g.Key, ["count"] = g.Count() });
                int withAppearance = mats.Count(m => m.AppearanceAssetId != ElementId.InvalidElementId);

                return Ok(new JObject
                {
                    ["total_materials"] = mats.Count,
                    ["with_appearance_asset"] = withAppearance,
                    ["without_appearance_asset"] = mats.Count - withAppearance,
                    ["classes"] = new JArray(byClass)
                });
            }

            if (action == "create")
            {
                string name = args["material_name"]?.ToString() ?? "";
                if (string.IsNullOrWhiteSpace(name)) return Err("Debes indicar 'material_name'.");

                using Transaction tx = new Transaction(doc, $"MCP: Crear material {name}");
                tx.Start();
                ElementId matId = Material.Create(doc, name);
                Material? mat = doc.GetElement(matId) as Material;
                if (mat != null)
                {
                    if (args["material_class"] != null) mat.MaterialClass = args["material_class"]!.ToString();
                    if (args["color_rgb"] is JArray rgb && rgb.Count >= 3)
                        mat.Color = new Autodesk.Revit.DB.Color((byte)rgb[0].Value<int>(), (byte)rgb[1].Value<int>(), (byte)rgb[2].Value<int>());
                }
                tx.Commit();
                return Ok(new JObject { ["created_material_id"] = matId.Value, ["name"] = name });
            }

            if (action == "rename")
            {
                string oldName = args["material_name"]?.ToString() ?? "";
                string newName = args["new_name"]?.ToString() ?? "";
                Material? mat = new FilteredElementCollector(doc).OfClass(typeof(Material)).Cast<Material>()
                    .FirstOrDefault(m => m.Name.Equals(oldName, StringComparison.OrdinalIgnoreCase));
                if (mat == null) return Err($"Material '{oldName}' no encontrado.");

                using Transaction tx = new Transaction(doc, $"MCP: Renombrar material {oldName}");
                tx.Start();
                mat.Name = newName;
                if (args["material_class"] != null) mat.MaterialClass = args["material_class"]!.ToString();
                tx.Commit();
                return Ok(new JObject { ["material_id"] = mat.Id.Value, ["old_name"] = oldName, ["new_name"] = newName });
            }

            if (action == "sync_from_supabase")
            {
                string projName = doc.ProjectInformation?.Name ?? doc.Title;
                var supabase = new SupabaseService();
                string json = supabase.GetProjectDataAsync(projName).GetAwaiter().GetResult();
                var arr = JArray.Parse(json);
                return Ok(new JObject { ["project_name"] = projName, ["cloud_records_found"] = arr.Count });
            }

            return Err($"Acción '{action}' no soportada.");
        }

        // ------------------------------------------------------------------
        // 6. Exportación RFA y CSV (Revisor de Familias)
        // ------------------------------------------------------------------

        private static JObject ExportRfaAndFamilyCsv(UIDocument uidoc, Document doc, JObject args)
        {
            string action = args["action"]?.ToString()?.ToLowerInvariant() ?? "export_csv";

            if (action == "export_csv")
            {
                string csvPath = args["csv_path"]?.ToString()
                    ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), $"Familias_{DateTime.Now:yyyyMMdd_HHmmss}.csv");
                Directory.CreateDirectory(Path.GetDirectoryName(csvPath)!);

                var symbols = new FilteredElementCollector(doc).OfClass(typeof(FamilySymbol)).Cast<FamilySymbol>()
                    .OrderBy(s => s.Category?.Name).ThenBy(s => s.FamilyName).ThenBy(s => s.Name).ToList();

                var sb = new StringBuilder();
                sb.AppendLine("Category,FamilyId,FamilyName,TypeId,TypeName");
                foreach (var s in symbols)
                    sb.AppendLine($"\"{s.Category?.Name}\",{s.Family.Id.Value},\"{s.FamilyName.Replace("\"", "\"\"")}\",{s.Id.Value},\"{s.Name.Replace("\"", "\"\"")}\"");

                File.WriteAllText(csvPath, sb.ToString(), Encoding.UTF8);
                return Ok(new JObject { ["csv_path"] = csvPath, ["exported_types"] = symbols.Count });
            }

            if (action == "export_rfa")
            {
                string outDir = args["output_dir"]?.ToString()
                    ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Review_Export_RFA");
                Directory.CreateDirectory(outDir);

                var filterIds = (args["family_ids"] as JArray)?.Select(t => t.Value<long>()).ToHashSet();
                var families = new FilteredElementCollector(doc).OfClass(typeof(Family)).Cast<Family>()
                    .Where(f => !f.IsInPlace && f.IsEditable && (filterIds == null || filterIds.Count == 0 || filterIds.Contains(f.Id.Value)))
                    .ToList();

                int exported = 0;
                var files = new JArray();
                foreach (var f in families)
                {
                    try
                    {
                        Document famDoc = doc.EditFamily(f);
                        string safe = string.Join("_", f.Name.Split(Path.GetInvalidFileNameChars()));
                        string path = Path.Combine(outDir, safe + ".rfa");
                        famDoc.SaveAs(path, new SaveAsOptions { OverwriteExistingFile = true });
                        famDoc.Close(false);
                        files.Add(path);
                        exported++;
                    }
                    catch { }
                }
                return Ok(new JObject { ["output_dir"] = outDir, ["exported_count"] = exported, ["files"] = files });
            }

            return Err($"Acción '{action}' no soportada.");
        }

        // ------------------------------------------------------------------
        // 7. Visibilidad y Niveles de Detalle en Familias (.rfa)
        // ------------------------------------------------------------------

        private static JObject ManageFamilyVisibility(UIDocument uidoc, Document doc, JObject args)
        {
            string action = args["action"]?.ToString()?.ToLowerInvariant() ?? "audit";
            bool reload = args["reload_into_project"]?.Value<bool>() ?? true;

            Document famDoc = doc;
            bool openedTemp = false;

            if (!doc.IsFamilyDocument)
            {
                long famId = args["family_id"]?.Value<long>() ?? 0;
                Family? targetFamily = famId > 0 ? doc.GetElement(new ElementId(famId)) as Family : null;
                if (targetFamily == null || !targetFamily.IsEditable)
                    return Err("El documento activo es un proyecto; indica un 'family_id' editable o abre el .rfa en el Editor de Familias.");
                famDoc = doc.EditFamily(targetFamily);
                openedTemp = true;
            }

            try
            {
                if (action == "audit")
                {
                    var items = new JArray();
                    int total = 0, coarseCount = 0, mediumCount = 0, fineCount = 0, nestedCount = 0, solidCount = 0, voidCount = 0, curveCount = 0;

                    var collector = new FilteredElementCollector(famDoc).WhereElementIsNotElementType();
                    foreach (Element el in collector)
                    {
                        FamilyElementVisibility? vis = GetElementFamilyVisibility(el);
                        Parameter? geomVisParam = el.get_Parameter(BuiltInParameter.GEOM_VISIBILITY_PARAM);
                        if (vis == null && (el is not FamilyInstance || geomVisParam == null)) continue;

                        total++;
                        bool isCoarse = vis?.IsShownInCoarse ?? true;
                        bool isMedium = vis?.IsShownInMedium ?? true;
                        bool isFine = vis?.IsShownInFine ?? true;
                        if (vis == null && geomVisParam != null && geomVisParam.StorageType == StorageType.Integer)
                        {
                            int bits = geomVisParam.AsInteger();
                            isCoarse = (bits & 8192) != 0;
                            isMedium = (bits & 16384) != 0;
                            isFine = (bits & 32768) != 0;
                        }

                        if (isCoarse) coarseCount++;
                        if (isMedium) mediumCount++;
                        if (isFine) fineCount++;

                        string kind = el is FamilyInstance ? "nested_family"
                            : el is GenericForm gf ? (gf.IsSolid ? "solid" : "void")
                            : "curve";
                        if (kind == "nested_family") nestedCount++;
                        else if (kind == "solid") solidCount++;
                        else if (kind == "void") voidCount++;
                        else curveCount++;

                        string subcat = GetElementSubcategoryName(el);
                        string? assocParam = null;
                        Parameter? visParam = el.get_Parameter(BuiltInParameter.IS_VISIBLE_PARAM);
                        if (visParam != null)
                            assocParam = famDoc.FamilyManager.GetAssociatedFamilyParameter(visParam)?.Definition?.Name;

                        items.Add(new JObject
                        {
                            ["element_id"] = el.Id.Value,
                            ["kind"] = kind,
                            ["class_name"] = el.GetType().Name,
                            ["name"] = el is FamilyInstance fi ? $"{fi.Symbol?.FamilyName} : {fi.Symbol?.Name}" : el.Name,
                            ["subcategory"] = subcat,
                            ["visible_param"] = assocParam ?? "",
                            ["coarse"] = isCoarse,
                            ["medium"] = isMedium,
                            ["fine"] = isFine,
                            ["top_bottom"] = vis?.IsShownInTopBottom ?? true,
                            ["front_back"] = vis?.IsShownInFrontBack ?? true,
                            ["left_right"] = vis?.IsShownInLeftRight ?? true,
                            ["geom_vis_raw"] = geomVisParam?.AsInteger() ?? 0
                        });
                    }

                    return Ok(new JObject
                    {
                        ["family_name"] = famDoc.Title,
                        ["summary"] = new JObject
                        {
                            ["total_elements"] = total,
                            ["solids"] = solidCount,
                            ["voids"] = voidCount,
                            ["nested_families"] = nestedCount,
                            ["curves"] = curveCount,
                            ["visible_in_coarse"] = coarseCount,
                            ["visible_in_medium"] = mediumCount,
                            ["visible_in_fine"] = fineCount
                        },
                        ["elements"] = items
                    });
                }

                if (action == "set_visibility")
                {
                    var explicitIds = (args["element_ids"] as JArray)?.Select(t => t.Value<long>()).ToHashSet();
                    string filter = args["target_filter"]?.ToString()?.ToLowerInvariant() ?? "";
                    string nameContains = args["name_contains"]?.ToString()?.ToLowerInvariant() ?? "";

                    if ((explicitIds == null || explicitIds.Count == 0) && string.IsNullOrWhiteSpace(filter))
                        return Err("Debes indicar 'element_ids' o 'target_filter'.");

                    bool? setCoarse = args["coarse"]?.Value<bool>();
                    bool? setMedium = args["medium"]?.Value<bool>();
                    bool? setFine = args["fine"]?.Value<bool>();
                    bool? setTopBottom = args["top_bottom"]?.Value<bool>();
                    bool? setFrontBack = args["front_back"]?.Value<bool>();
                    bool? setLeftRight = args["left_right"]?.Value<bool>();

                    int updated = 0;
                    var updatedIds = new JArray();

                    using (Transaction tx = new Transaction(famDoc, "MCP: Configurar Niveles de Detalle en Familia"))
                    {
                        tx.Start();
                        foreach (Element el in new FilteredElementCollector(famDoc).WhereElementIsNotElementType())
                        {
                            FamilyElementVisibility? cur = GetElementFamilyVisibility(el);
                            Parameter? geomVisParam = el.get_Parameter(BuiltInParameter.GEOM_VISIBILITY_PARAM);
                            if (cur == null && (el is not FamilyInstance || geomVisParam == null || geomVisParam.IsReadOnly)) continue;

                            bool match = false;
                            if (explicitIds != null && explicitIds.Count > 0)
                            {
                                match = explicitIds.Contains(el.Id.Value);
                            }
                            else
                            {
                                match = filter switch
                                {
                                    "all_solids" => el is GenericForm gf && gf.IsSolid,
                                    "all_voids" => el is GenericForm gf && !gf.IsSolid,
                                    "all_nested" => el is FamilyInstance,
                                    "all_curves" => el is CurveElement,
                                    "by_name" => !string.IsNullOrWhiteSpace(nameContains) && (
                                        (el.Name?.ToLowerInvariant().Contains(nameContains) ?? false) ||
                                        (el is FamilyInstance fi && ($"{fi.Symbol?.FamilyName} {fi.Symbol?.Name}").ToLowerInvariant().Contains(nameContains)) ||
                                        GetElementSubcategoryName(el).ToLowerInvariant().Contains(nameContains)
                                    ),
                                    _ => false
                                };
                            }

                            if (!match) continue;

                            if (cur != null)
                            {
                                var nextVis = new FamilyElementVisibility(cur.VisibilityType)
                                {
                                    IsShownInCoarse = setCoarse ?? cur.IsShownInCoarse,
                                    IsShownInMedium = setMedium ?? cur.IsShownInMedium,
                                    IsShownInFine = setFine ?? cur.IsShownInFine,
                                    IsShownInTopBottom = setTopBottom ?? cur.IsShownInTopBottom,
                                    IsShownInFrontBack = setFrontBack ?? cur.IsShownInFrontBack,
                                    IsShownInLeftRight = setLeftRight ?? cur.IsShownInLeftRight
                                };

                                if (SetElementFamilyVisibility(el, nextVis))
                                {
                                    updated++;
                                    updatedIds.Add(el.Id.Value);
                                }
                            }
                            else if (geomVisParam != null && !geomVisParam.IsReadOnly)
                            {
                                int bits = geomVisParam.AsInteger();
                                if (setCoarse.HasValue) bits = setCoarse.Value ? (bits | 8192) : (bits & ~8192);
                                if (setMedium.HasValue) bits = setMedium.Value ? (bits | 16384) : (bits & ~16384);
                                if (setFine.HasValue) bits = setFine.Value ? (bits | 32768) : (bits & ~32768);
                                geomVisParam.Set(bits);
                                updated++;
                                updatedIds.Add(el.Id.Value);
                            }
                        }
                        tx.Commit();
                    }

                    if (openedTemp && reload)
                        famDoc.LoadFamily(doc, new ModularFamilyLoadOptions());

                    return Ok(new JObject
                    {
                        ["action"] = "set_visibility",
                        ["updated_count"] = updated,
                        ["updated_ids"] = updatedIds,
                        ["reloaded"] = openedTemp && reload
                    });
                }

                if (action == "create_coarse_proxy")
                {
                    double minX, maxX, minY, maxY, minZ, maxZ;

                    if (args["width_mm"] != null && args["depth_mm"] != null && args["height_mm"] != null)
                    {
                        double w = args["width_mm"]!.Value<double>() / 304.8;
                        double d = args["depth_mm"]!.Value<double>() / 304.8;
                        double h = args["height_mm"]!.Value<double>() / 304.8;
                        minX = -w / 2.0; maxX = w / 2.0;
                        minY = -d / 2.0; maxY = d / 2.0;
                        minZ = 0.0; maxZ = h;
                    }
                    else
                    {
                        BoundingBoxXYZ? union = null;
                        foreach (Element el in new FilteredElementCollector(famDoc).WhereElementIsNotElementType())
                        {
                            if (el is GenericForm gf && !gf.IsSolid) continue;
                            if (el is not GenericForm && el is not FamilyInstance) continue;
                            BoundingBoxXYZ? bb = el.get_BoundingBox(null);
                            if (bb == null) continue;
                            if (union == null)
                            {
                                union = new BoundingBoxXYZ { Min = bb.Min, Max = bb.Max };
                            }
                            else
                            {
                                union.Min = new XYZ(Math.Min(union.Min.X, bb.Min.X), Math.Min(union.Min.Y, bb.Min.Y), Math.Min(union.Min.Z, bb.Min.Z));
                                union.Max = new XYZ(Math.Max(union.Max.X, bb.Max.X), Math.Max(union.Max.Y, bb.Max.Y), Math.Max(union.Max.Z, bb.Max.Z));
                            }
                        }
                        if (union == null)
                            return Err("No se encontró geometría sólida para calcular el BoundingBox; indica width_mm, depth_mm y height_mm.");

                        minX = union.Min.X; maxX = union.Max.X;
                        minY = union.Min.Y; maxY = union.Max.Y;
                        minZ = union.Min.Z; maxZ = union.Max.Z;
                    }

                    double heightFt = Math.Max(0.01, maxZ - minZ);
                    ElementId createdId;

                    using (Transaction tx = new Transaction(famDoc, "MCP: Crear Proxy Coarse"))
                    {
                        tx.Start();
                        Plane plane = Plane.CreateByNormalAndOrigin(XYZ.BasisZ, new XYZ(0, 0, minZ));
                        SketchPlane sp = SketchPlane.Create(famDoc, plane);
                        CurveArray ca = new CurveArray();
                        XYZ p1 = new XYZ(minX, minY, minZ);
                        XYZ p2 = new XYZ(maxX, minY, minZ);
                        XYZ p3 = new XYZ(maxX, maxY, minZ);
                        XYZ p4 = new XYZ(minX, maxY, minZ);
                        ca.Append(Line.CreateBound(p1, p2));
                        ca.Append(Line.CreateBound(p2, p3));
                        ca.Append(Line.CreateBound(p3, p4));
                        ca.Append(Line.CreateBound(p4, p1));
                        CurveArrArray caa = new CurveArrArray();
                        caa.Append(ca);

                        Extrusion proxy = famDoc.FamilyCreate.NewExtrusion(true, caa, sp, heightFt);
                        var vis = new FamilyElementVisibility(FamilyElementVisibilityType.Model)
                        {
                            IsShownInCoarse = true,
                            IsShownInMedium = false,
                            IsShownInFine = false,
                            IsShownInTopBottom = true,
                            IsShownInFrontBack = true,
                            IsShownInLeftRight = true
                        };
                        proxy.SetVisibility(vis);
                        createdId = proxy.Id;
                        tx.Commit();
                    }

                    if (openedTemp && reload)
                        famDoc.LoadFamily(doc, new ModularFamilyLoadOptions());

                    return Ok(new JObject
                    {
                        ["action"] = "create_coarse_proxy",
                        ["proxy_element_id"] = createdId.Value,
                        ["dimensions_mm"] = new JObject
                        {
                            ["width"] = Math.Round((maxX - minX) * 304.8, 1),
                            ["depth"] = Math.Round((maxY - minY) * 304.8, 1),
                            ["height"] = Math.Round(heightFt * 304.8, 1)
                        },
                        ["reloaded"] = openedTemp && reload
                    });
                }

                return Err($"Acción '{action}' no soportada.");
            }
            finally
            {
                if (openedTemp) famDoc.Close(false);
            }
        }

        private static FamilyElementVisibility? GetElementFamilyVisibility(Element el) => el switch
        {
            GenericForm gf => gf.GetVisibility(),
            SymbolicCurve sc => sc.GetVisibility(),
            _ => null
        };

        private static bool SetElementFamilyVisibility(Element el, FamilyElementVisibility vis)
        {
            switch (el)
            {
                case GenericForm gf: gf.SetVisibility(vis); return true;
                case SymbolicCurve sc: sc.SetVisibility(vis); return true;
                default: return false;
            }
        }

        private static string GetElementSubcategoryName(Element el)
        {
            if (el is GenericForm gf) return gf.Subcategory?.Name ?? "";
            if (el is CurveElement ce) return ce.LineStyle?.Name ?? "";
            return el.Category?.Name ?? "";
        }

        private static JObject Ok(JObject payload) { payload["status"] = "success"; return payload; }
        private static JObject Err(string msg) => new JObject { ["status"] = "error", ["error"] = msg };

        // ------------------------------------------------------------------
        // 8. Mapa Espacial de Fachada y Relleno Directo de Posiciones Vacías
        // ------------------------------------------------------------------

        private static JObject ExportFacadeMap(UIDocument uidoc, Document doc, JObject args)
        {
            if (doc.IsFamilyDocument)
                return Err("Ejecuta revit_export_facade_map desde un proyecto (.rvt).");

            string outPath = args["output_path"]?.ToString()
                ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "facade_map.json");
            string? dir = Path.GetDirectoryName(outPath);
            if (!string.IsNullOrWhiteSpace(dir)) Directory.CreateDirectory(dir);

            var panels = CollectFacadeInstances(doc);
            var arr = new JArray();
            foreach (var fi in panels)
            {
                BoundingBoxXYZ? bb = fi.get_BoundingBox(null);
                if (bb == null) continue;
                XYZ center = (bb.Min + bb.Max) * 0.5;
                XYZ facing = fi.FacingOrientation ?? XYZ.BasisY;
                XYZ hand = fi.HandOrientation ?? XYZ.BasisX;

                string levelName = "";
                if (fi.LevelId != ElementId.InvalidElementId && doc.GetElement(fi.LevelId) is Level lv)
                    levelName = lv.Name;
                else if (fi is Autodesk.Revit.DB.Panel p && p.Host is Wall hw && hw.LevelId != ElementId.InvalidElementId && doc.GetElement(hw.LevelId) is Level hlv)
                    levelName = hlv.Name;

                var pObj = new JObject();
                foreach (string pName in new[] { "Alto", "Ancho", "Profundo", "Angle", "Ventana OffSet", "Ventana Width", "Ventana Left", "Ventana Right", "Tipo 1", "Tipo 2", "Tipo 3", "Tipo 4", "Tipo 5", "Tipo P", "Ventana", "Panel" })
                {
                    Parameter? prm = fi.LookupParameter(pName) ?? fi.Symbol?.LookupParameter(pName);
                    if (prm == null) continue;
                    pObj[pName] = prm.StorageType switch
                    {
                        StorageType.Double => prm.AsDouble(),
                        StorageType.Integer => prm.AsInteger(),
                        StorageType.String => prm.AsString() ?? "",
                        _ => prm.AsValueString() ?? ""
                    };
                }

                arr.Add(new JObject
                {
                    ["element_id"] = fi.Id.Value,
                    ["category"] = fi.Category?.Name ?? "",
                    ["family_name"] = fi.Symbol?.FamilyName ?? "",
                    ["type_name"] = fi.Symbol?.Name ?? "",
                    ["level"] = levelName,
                    ["center_ft"] = new JArray(Math.Round(center.X, 5), Math.Round(center.Y, 5), Math.Round(center.Z, 5)),
                    ["min_ft"] = new JArray(Math.Round(bb.Min.X, 5), Math.Round(bb.Min.Y, 5), Math.Round(bb.Min.Z, 5)),
                    ["max_ft"] = new JArray(Math.Round(bb.Max.X, 5), Math.Round(bb.Max.Y, 5), Math.Round(bb.Max.Z, 5)),
                    ["facing"] = new JArray(Math.Round(facing.X, 5), Math.Round(facing.Y, 5), Math.Round(facing.Z, 5)),
                    ["hand"] = new JArray(Math.Round(hand.X, 5), Math.Round(hand.Y, 5), Math.Round(hand.Z, 5)),
                    ["params"] = pObj
                });
            }

            var root = new JObject
            {
                ["document_title"] = doc.Title,
                ["document_path"] = doc.PathName,
                ["exported_at"] = DateTime.Now.ToString("o"),
                ["count"] = arr.Count,
                ["panels"] = arr
            };
            File.WriteAllText(outPath, root.ToString(Newtonsoft.Json.Formatting.Indented), Encoding.UTF8);

            return Ok(new JObject
            {
                ["output_path"] = outPath,
                ["exported_count"] = arr.Count
            });
        }

        private static JObject FillMissingFacade(UIDocument uidoc, Document doc, JObject args)
        {
            if (doc.IsFamilyDocument)
                return Err("Ejecuta revit_fill_missing_facade desde un proyecto (.rvt).");

            string mapPath = args["map_path"]?.ToString() ?? "";
            if (string.IsNullOrWhiteSpace(mapPath) || !File.Exists(mapPath))
                return Err($"No existe el archivo map_path: '{mapPath}'.");

            bool dryRun = args["dry_run"]?.Value<bool>() ?? true;
            double tolFt = (args["tolerance_m"]?.Value<double>() ?? 0.60) / 0.3048;
            int limit = args["limit"]?.Value<int>() ?? int.MaxValue;
            JObject? typeMapping = args["type_mapping"] as JObject;
            if (typeMapping == null && args["type_mapping"]?.Type == JTokenType.String)
            {
                try { typeMapping = JObject.Parse(args["type_mapping"]!.ToString()); } catch { }
            }

            var backupJson = JObject.Parse(File.ReadAllText(mapPath, Encoding.UTF8));
            var backupPanels = backupJson["panels"] as JArray ?? new JArray();

            // 4 líneas verticales reales (en metros) basadas en la organización del BACK UP:
            // Línea 1: 13.52..17.12 | Línea 2: 17.12..20.32 | Línea 3: 21.22..24.67 | Línea 4: 25.57..28.25
            var bands = new[]
            {
                new { Id = 1, Name = "Linea 1 (13.52m)", ProbeM = 15.0, MinLoM = 12.5, MinHiM = 16.0, BaseZM = 13.52 },
                new { Id = 2, Name = "Linea 2 (17.12m)", ProbeM = 19.0, MinLoM = 16.0, MinHiM = 20.5, BaseZM = 17.12 },
                new { Id = 3, Name = "Linea 3 (21.22m)", ProbeM = 23.0, MinLoM = 20.5, MinHiM = 24.0, BaseZM = 21.22 },
                new { Id = 4, Name = "Linea 4 (25.57m)", ProbeM = 26.8, MinLoM = 24.5, MinHiM = 27.5, BaseZM = 25.57 }
            };

            var existingByBand = bands.ToDictionary(b => b.Id, _ => new List<XYZ>());
            foreach (var fi in CollectFacadeInstances(doc))
            {
                BoundingBoxXYZ? bb = fi.get_BoundingBox(null);
                if (bb == null) continue;
                double minZM = bb.Min.Z * 0.3048;
                XYZ center = (bb.Min + bb.Max) * 0.5;
                foreach (var b in bands)
                {
                    if (minZM >= b.MinLoM && minZM < b.MinHiM)
                    {
                        existingByBand[b.Id].Add(center);
                        break;
                    }
                }
            }

            var missing = new List<(JObject Panel, int BandId, string BandName, double BaseZM)>();
            var occupiedByBand = bands.ToDictionary(b => b.Id, _ => 0);
            var backupByBand = bands.ToDictionary(b => b.Id, _ => 0);
            var missingByBand = bands.ToDictionary(b => b.Id, _ => 0);
            int totalSlots = 0, occupiedCount = 0;

            foreach (JObject bp in backupPanels.OfType<JObject>())
            {
                if (bp["center_ft"] is not JArray cArr || cArr.Count < 3) continue;
                if (bp["min_ft"] is not JArray minArr || minArr.Count < 3) continue;
                if (bp["max_ft"] is not JArray maxArr || maxArr.Count < 3) continue;

                double bx = cArr[0].Value<double>();
                double by = cArr[1].Value<double>();
                double bMinZM = minArr[2].Value<double>() * 0.3048;
                double bMaxZM = maxArr[2].Value<double>() * 0.3048;

                foreach (var b in bands)
                {
                    if (bMinZM <= b.ProbeM && bMaxZM >= b.ProbeM)
                    {
                        totalSlots++;
                        backupByBand[b.Id]++;
                        bool isOccupied = existingByBand[b.Id].Any(ec =>
                        {
                            double dx = ec.X - bx;
                            double dy = ec.Y - by;
                            return (dx * dx + dy * dy) <= (tolFt * tolFt);
                        });
                        if (isOccupied)
                        {
                            occupiedCount++;
                            occupiedByBand[b.Id]++;
                        }
                        else
                        {
                            missing.Add((bp, b.Id, b.Name, b.BaseZM));
                            missingByBand[b.Id]++;
                        }
                    }
                }
            }

            var missingByType = new JObject();
            foreach (var grp in missing.GroupBy(m => $"{m.BandName} | {m.Panel["family_name"]} : {m.Panel["type_name"]}"))
                missingByType[grp.Key] = grp.Count();

            var bandSummary = new JObject();
            foreach (var b in bands)
            {
                bandSummary[b.Name] = new JObject
                {
                    ["backup"] = backupByBand[b.Id],
                    ["occupied"] = occupiedByBand[b.Id],
                    ["missing"] = missingByBand[b.Id]
                };
            }

            if (dryRun)
            {
                return Ok(new JObject
                {
                    ["dry_run"] = true,
                    ["backup_total_slots"] = totalSlots,
                    ["already_occupied"] = occupiedCount,
                    ["missing_count"] = missing.Count,
                    ["by_band"] = bandSummary,
                    ["missing_by_type"] = missingByType,
                    ["existing_facade_instances"] = existingByBand.Values.Sum(l => l.Count)
                });
            }

            var allSymbols = new FilteredElementCollector(doc).OfClass(typeof(FamilySymbol)).Cast<FamilySymbol>().ToList();
            var symbolCache = new Dictionary<string, FamilySymbol>(StringComparer.OrdinalIgnoreCase);
            foreach (var s in allSymbols)
                symbolCache[$"{s.FamilyName} : {s.Name}"] = s;

            int placed = 0, skippedNoSymbol = 0;
            var skippedTypes = new HashSet<string>();

            using (Transaction tx = new Transaction(doc, "MCP: Completar Fachada por 4 Bandas Z"))
            {
                tx.Start();

                foreach (var item in missing)
                {
                    if (placed >= limit) break;
                    JObject bp = item.Panel;

                    string bFam = bp["family_name"]?.ToString() ?? "";
                    string bType = bp["type_name"]?.ToString() ?? "";
                    string fullKey = $"{bFam} : {bType}";

                    FamilySymbol? sym = ResolveTargetSymbol(fullKey, bType, bp["params"] as JObject, typeMapping, symbolCache, allSymbols);
                    if (sym == null)
                    {
                        skippedNoSymbol++;
                        skippedTypes.Add(fullKey);
                        continue;
                    }

                    if (!sym.IsActive) sym.Activate();

                    var cArr = (JArray)bp["center_ft"]!;
                    double baseZFt = item.BaseZM / 0.3048;
                    XYZ targetXY = new XYZ(cArr[0].Value<double>(), cArr[1].Value<double>(), baseZFt);
                    var fArr = bp["facing"] as JArray;
                    XYZ targetFacing = (fArr != null && fArr.Count >= 3)
                        ? new XYZ(fArr[0].Value<double>(), fArr[1].Value<double>(), fArr[2].Value<double>()).Normalize()
                        : XYZ.BasisY;

                    FamilyInstance inst = doc.Create.NewFamilyInstance(targetXY, sym, StructuralType.NonStructural);

                    double targetAngle = Math.Atan2(targetFacing.Y, targetFacing.X);
                    XYZ curFacing = inst.FacingOrientation ?? XYZ.BasisY;
                    double curAngle = Math.Atan2(curFacing.Y, curFacing.X);
                    double deltaAngle = targetAngle - curAngle;
                    if (Math.Abs(deltaAngle) > 1e-4)
                    {
                        Line axis = Line.CreateBound(targetXY, targetXY + XYZ.BasisZ);
                        ElementTransformUtils.RotateElement(doc, inst.Id, axis, deltaAngle);
                    }

                    // Alinear XY al centro del BACK UP y apoyar Min.Z exactamente en la cota BaseZ de la banda
                    doc.Regenerate();
                    BoundingBoxXYZ? placedBb = inst.get_BoundingBox(null);
                    if (placedBb != null)
                    {
                        double placedCenterX = (placedBb.Min.X + placedBb.Max.X) * 0.5;
                        double placedCenterY = (placedBb.Min.Y + placedBb.Max.Y) * 0.5;
                        XYZ shift = new XYZ(targetXY.X - placedCenterX, targetXY.Y - placedCenterY, baseZFt - placedBb.Min.Z);
                        if (shift.GetLength() > 1e-4)
                            ElementTransformUtils.MoveElement(doc, inst.Id, shift);
                    }

                    if (bp["params"] is JObject pObj)
                    {
                        foreach (string pName in new[] { "Angle", "Ventana OffSet", "Ventana Width", "Ventana Left", "Ventana Right" })
                        {
                            if (pObj[pName] == null) continue;
                            Parameter? prm = inst.LookupParameter(pName);
                            if (prm == null || prm.IsReadOnly) continue;
                            if (prm.StorageType == StorageType.Double) prm.Set(pObj[pName]!.Value<double>());
                            else if (prm.StorageType == StorageType.Integer) prm.Set(pObj[pName]!.Value<int>());
                        }
                    }

                    Parameter? comm = inst.get_Parameter(BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS);
                    if (comm != null && !comm.IsReadOnly)
                        comm.Set($"AUTO_FROM_BACKUP_L{item.BandId}:{bp["element_id"]}");

                    placed++;
                }

                tx.Commit();
            }

            return Ok(new JObject
            {
                ["dry_run"] = false,
                ["placed_count"] = placed,
                ["missing_total"] = missing.Count,
                ["skipped_no_symbol"] = skippedNoSymbol,
                ["skipped_types"] = new JArray(skippedTypes)
            });
        }

        private static List<FamilyInstance> CollectFacadeInstances(Document doc)
        {
            var result = new List<FamilyInstance>();
            var cwPanels = new FilteredElementCollector(doc)
                .OfCategory(BuiltInCategory.OST_CurtainWallPanels)
                .WhereElementIsNotElementType()
                .OfType<FamilyInstance>();
            result.AddRange(cwPanels);

            var genModels = new FilteredElementCollector(doc)
                .OfCategory(BuiltInCategory.OST_GenericModel)
                .WhereElementIsNotElementType()
                .OfType<FamilyInstance>()
                .Where(fi => (fi.Symbol?.FamilyName ?? "").StartsWith("PANEL TIPO", StringComparison.OrdinalIgnoreCase));
            result.AddRange(genModels);

            return result;
        }

        private static FamilySymbol? ResolveTargetSymbol(
            string fullKey,
            string typeName,
            JObject? bParams,
            JObject? typeMapping,
            Dictionary<string, FamilySymbol> symbolCache,
            List<FamilySymbol> allSymbols)
        {
            if (typeMapping != null)
            {
                string? mapped = typeMapping[fullKey]?.ToString() ?? typeMapping[typeName]?.ToString();
                if (!string.IsNullOrWhiteSpace(mapped) && symbolCache.TryGetValue(mapped, out var ms))
                    return ms;
            }

            // Priorizar familias directas PANEL TIPO 1..5 / P (Generic Models) para saltar Muro Cortina
            string? targetFamPrefix = null;
            if (bParams != null)
            {
                foreach (string tk in new[] { "Tipo 1", "Tipo 2", "Tipo 3", "Tipo 4", "Tipo 5", "Tipo P" })
                {
                    if (bParams[tk]?.Value<int>() == 1)
                    {
                        targetFamPrefix = "PANEL " + tk.ToUpperInvariant();
                        break;
                    }
                }
            }

            if (targetFamPrefix == null)
            {
                string upper = typeName.ToUpperInvariant();
                if (upper.Contains("TIPO 1")) targetFamPrefix = "PANEL TIPO 1";
                else if (upper.Contains("TIPO 2")) targetFamPrefix = "PANEL TIPO 2";
                else if (upper.Contains("TIPO 3")) targetFamPrefix = "PANEL TIPO 3";
                else if (upper.Contains("TIPO 4")) targetFamPrefix = "PANEL TIPO 4";
                else if (upper.Contains("TIPO 5")) targetFamPrefix = "PANEL TIPO 5";
                else if (upper.Contains("TIPO P")) targetFamPrefix = "PANEL TIPO P";
            }

            if (targetFamPrefix != null)
            {
                var match = allSymbols.FirstOrDefault(s =>
                    s.FamilyName.Equals(targetFamPrefix, StringComparison.OrdinalIgnoreCase) &&
                    s.Category?.BuiltInCategory == BuiltInCategory.OST_GenericModel);
                if (match != null) return match;
            }

            if (symbolCache.TryGetValue(fullKey, out var exact))
                return exact;

            return allSymbols.FirstOrDefault(s => s.Name.Equals(typeName, StringComparison.OrdinalIgnoreCase));
        }
    }
}
