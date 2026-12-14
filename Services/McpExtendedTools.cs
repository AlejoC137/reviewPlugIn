using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using RevitToSupabasePlugin.Models;
using RevitToSupabasePlugin.Services;
using View = Autodesk.Revit.DB.View;

namespace RevitToSupabasePlugin
{
    /// <summary>
    /// Herramientas MCP extendidas para reviewPlugIn (Import/Export, CAD-to-BIM,
    /// Smart Filter, Line Styles / Modo Impresión y Exportación PDF/DWG).
    /// Sigue el mismo patrón modular de McpReadTools sin alterar las herramientas existentes.
    /// </summary>
    public static class McpExtendedTools
    {
        private static readonly Dictionary<string, Func<UIDocument, Document, JObject, JObject>> Handlers = new()
        {
            ["revit_list_cad_imports"] = ListCadImports,
            ["revit_cad_to_bim"] = CadToBim,
            ["revit_export_ifc_json"] = ExportIfcJson,
            ["revit_export_metadata_json"] = ExportMetadataJson,
            ["revit_export_pdf"] = ExportPdf,
            ["revit_export_dwg"] = ExportDwg,
            ["revit_manage_line_styles"] = ManageLineStyles,
            ["revit_smart_filter"] = SmartFilter,
            ["revit_nsr10_audit"] = Nsr10Audit
        };

        public static bool Handles(string toolName) => Handlers.ContainsKey(toolName);

        public static JObject Execute(UIDocument uidoc, Document doc, string toolName, JObject args)
        {
            return Handlers[toolName](uidoc, doc, args);
        }

        public static JArray Manifest()
        {
            return JArray.Parse(@"[
              {
                ""name"": ""revit_list_cad_imports"",
                ""description"": ""Lista todos los planos CAD/DWG importados o vinculados (ImportInstance) en el proyecto activo con su ID, nombre, nivel y si son vinculados."",
                ""inputSchema"": {
                  ""type"": ""object"",
                  ""properties"": {}
                }
              },
              {
                ""name"": ""revit_cad_to_bim"",
                ""description"": ""Convierte un plano CAD/DWG importado o vinculado (ImportInstance) en muros nativos 3D de Revit sobre un nivel indicado usando CadToBimImporter."",
                ""inputSchema"": {
                  ""type"": ""object"",
                  ""properties"": {
                    ""import_instance_id"": { ""type"": ""integer"", ""description"": ""ElementId del ImportInstance DWG a convertir."" },
                    ""level_id"": { ""type"": ""integer"", ""description"": ""ElementId opcional del nivel destino."" },
                    ""level_name"": { ""type"": ""string"", ""description"": ""Nombre opcional del nivel destino (si no se indica, usa el nivel de la vista activa o el primer nivel)."" }
                  },
                  ""required"": [""import_instance_id""]
                }
              },
              {
                ""name"": ""revit_export_ifc_json"",
                ""description"": ""Exporta el documento activo de Revit a formato estándar IFC-JSON (ifcJSON 4.0.0) en disco local."",
                ""inputSchema"": {
                  ""type"": ""object"",
                  ""properties"": {
                    ""output_path"": { ""type"": ""string"", ""description"": ""Ruta completa del archivo .json de salida (opcional; por defecto se guarda en Documentos)."" }
                  }
                }
              },
              {
                ""name"": ""revit_export_metadata_json"",
                ""description"": ""Extrae y guarda en un archivo JSON local la metadata completa del proyecto (niveles, habitaciones, tablas, láminas, materiales, parámetros y escena 3D opcional) sin requerir Supabase."",
                ""inputSchema"": {
                  ""type"": ""object"",
                  ""properties"": {
                    ""output_path"": { ""type"": ""string"", ""description"": ""Ruta completa del archivo .json de salida (opcional)."" },
                    ""include_element_details"": { ""type"": ""boolean"", ""description"": ""Incluir parámetros detallados por elemento (por defecto true)."" },
                    ""include_web3d_model"": { ""type"": ""boolean"", ""description"": ""Incluir geometría de escena 3D Web (por defecto false)."" }
                  }
                }
              },
              {
                ""name"": ""revit_export_pdf"",
                ""description"": ""Exporta una o varias vistas o láminas (Sheets) de Revit a PDF, ocultando opcionalmente las líneas auxiliares no imprimibles."",
                ""inputSchema"": {
                  ""type"": ""object"",
                  ""properties"": {
                    ""view_or_sheet_ids"": { ""type"": ""array"", ""items"": { ""type"": ""integer"" }, ""description"": ""IDs de vistas o láminas a exportar. Si se omite, exporta la vista activa."" },
                    ""output_folder"": { ""type"": ""string"", ""description"": ""Carpeta destino (opcional; por defecto Documentos/RevitExports)."" },
                    ""file_name"": { ""type"": ""string"", ""description"": ""Nombre base del PDF sin extensión."" },
                    ""combine"": { ""type"": ""boolean"", ""description"": ""Combinar múltiples láminas en un solo PDF (por defecto true)."" },
                    ""hide_non_printable_lines"": { ""type"": ""boolean"", ""description"": ""Activar modo impresión para ocultar estilos de línea auxiliares ARCA durante la exportación (por defecto true)."" }
                  }
                }
              },
              {
                ""name"": ""revit_export_dwg"",
                ""description"": ""Exporta una o varias vistas o láminas (Sheets) de Revit a formato AutoCAD .dwg en una carpeta destino."",
                ""inputSchema"": {
                  ""type"": ""object"",
                  ""properties"": {
                    ""view_or_sheet_ids"": { ""type"": ""array"", ""items"": { ""type"": ""integer"" }, ""description"": ""IDs de vistas o láminas a exportar. Si se omite, exporta la vista activa."" },
                    ""output_folder"": { ""type"": ""string"", ""description"": ""Carpeta destino (opcional; por defecto Documentos/RevitExports)."" },
                    ""file_prefix"": { ""type"": ""string"", ""description"": ""Prefijo opcional para los archivos DWG generados."" }
                  }
                }
              },
              {
                ""name"": ""revit_manage_line_styles"",
                ""description"": ""Consulta y gestiona estilos de línea y el Modo Impresión (líneas auxiliares no imprimibles) mediante LineStylesService."",
                ""inputSchema"": {
                  ""type"": ""object"",
                  ""properties"": {
                    ""action"": {
                      ""type"": ""string"",
                      ""enum"": [""list"", ""print_mode_status"", ""activate_print_mode"", ""activate_work_mode"", ""create_scale_kit""],
                      ""description"": ""Operación a ejecutar sobre los estilos de línea.""
                    },
                    ""scales"": {
                      ""type"": ""array"",
                      ""items"": { ""type"": ""integer"" },
                      ""description"": ""Escalas para create_scale_kit (ej. [10, 20, 25, 50, 100, 200]).""
                    }
                  },
                  ""required"": [""action""]
                }
              },
              {
                ""name"": ""revit_smart_filter"",
                ""description"": ""Filtra elementos en Revit usando reglas estructuradas tipo AutoCAD FILTER (por categoría, familia, tipo, nivel o parámetros de instancia/tipo) y opcionalmente los selecciona en pantalla."",
                ""inputSchema"": {
                  ""type"": ""object"",
                  ""properties"": {
                    ""scope"": { ""type"": ""string"", ""enum"": [""ACTIVE_VIEW"", ""CURRENT_SELECTION"", ""ENTIRE_PROJECT""], ""description"": ""Alcance de búsqueda (por defecto ENTIRE_PROJECT)."" },
                    ""root_operator"": { ""type"": ""string"", ""enum"": [""AND"", ""OR""], ""description"": ""Operador lógico entre condiciones (por defecto AND)."" },
                    ""select_in_revit"": { ""type"": ""boolean"", ""description"": ""Si es true, selecciona en la interfaz de Revit los elementos encontrados."" },
                    ""limit"": { ""type"": ""integer"", ""description"": ""Máximo de elementos detallados a devolver (por defecto 200)."" },
                    ""conditions"": {
                      ""type"": ""array"",
                      ""items"": {
                        ""type"": ""object"",
                        ""properties"": {
                          ""property_source"": { ""type"": ""string"", ""enum"": [""BUILTIN"", ""INSTANCE_PARAM"", ""TYPE_PARAM""] },
                          ""property_name"": { ""type"": ""string"" },
                          ""storage_type"": { ""type"": ""string"", ""enum"": [""String"", ""Double"", ""Integer"", ""ElementId""] },
                          ""operator"": { ""type"": ""string"", ""enum"": [""EQUALS"", ""NOT_EQUALS"", ""CONTAINS"", ""STARTS_WITH"", ""ENDS_WITH"", ""IS_EMPTY"", ""IS_NOT_EMPTY"", ""REGEX"", ""GREATER_THAN"", ""LESS_THAN"", ""GREATER_OR_EQUAL"", ""LESS_OR_EQUAL"", ""BETWEEN""] },
                          ""value"": { ""type"": ""string"" },
                          ""value_max"": { ""type"": ""string"" },
                          ""negate"": { ""type"": ""boolean"" }
                        },
                        ""required"": [""property_name"", ""operator""]
                      }
                    }
                  },
                  ""required"": [""conditions""]
                }
              },
              {
                ""name"": ""revit_nsr10_audit"",
                ""description"": ""Configura parámetros NSR-10 (NSR10_EsSalida, Sentido, Carga Ocupación), crea estilos de línea de evacuación, infiere ocupación de Rooms, abre el diálogo interactivo o audita el modelo contra NSR-10 Título K."",
                ""inputSchema"": {
                  ""type"": ""object"",
                  ""properties"": {
                    ""action"": {
                      ""type"": ""string"",
                      ""enum"": [""setup_parameters"", ""create_linestyles"", ""infer_rooms"", ""export_context"", ""audit"", ""open_dialog""],
                      ""description"": ""Operación NSR-10 Título K a ejecutar.""
                    },
                    ""tipologia"": { ""type"": ""string"", ""description"": ""Tipología principal opcional (ej. C-2-CALLE, R-2, I-2)."" },
                    ""rociadores"": { ""type"": ""boolean"", ""description"": ""Si el proyecto cuenta con sistema completo de rociadores."" },
                    ""select_failing"": { ""type"": ""boolean"", ""description"": ""En audit, selecciona automáticamente en Revit los elementos con fallas."" }
                  },
                  ""required"": [""action""]
                }
              }
            ]");
        }

        // ------------------------------------------------------------------
        // 1. CAD / DWG Listing & CAD-to-BIM
        // ------------------------------------------------------------------

        private static JObject ListCadImports(UIDocument uidoc, Document doc, JObject args)
        {
            var instances = new FilteredElementCollector(doc)
                .OfClass(typeof(ImportInstance))
                .WhereElementIsNotElementType()
                .Cast<ImportInstance>()
                .ToList();

            var items = new JArray();
            foreach (var inst in instances)
            {
                string levelName = "";
                if (inst.LevelId != ElementId.InvalidElementId && doc.GetElement(inst.LevelId) is Level lvl)
                {
                    levelName = lvl.Name;
                }

                items.Add(new JObject
                {
                    ["id"] = inst.Id.Value,
                    ["name"] = inst.Name,
                    ["is_linked"] = inst.IsLinked,
                    ["pinned"] = inst.Pinned,
                    ["level"] = levelName,
                    ["owner_view_id"] = inst.OwnerViewId?.Value ?? -1
                });
            }

            return new JObject
            {
                ["status"] = "success",
                ["count"] = items.Count,
                ["cad_imports"] = items
            };
        }

        private static JObject CadToBim(UIDocument uidoc, Document doc, JObject args)
        {
            long? importId = args["import_instance_id"]?.Value<long>();
            if (importId == null)
            {
                return Error("'import_instance_id' es requerido. Usa revit_list_cad_imports para ver los IDs disponibles.");
            }

            if (doc.GetElement(new ElementId(importId.Value)) is not ImportInstance dwgInstance)
            {
                return Error($"No se encontró ningún ImportInstance con ID {importId.Value}.");
            }

            Level? targetLevel = null;
            if (args["level_id"] != null && args["level_id"]!.Type != JTokenType.Null)
            {
                long lvlId = args["level_id"]!.Value<long>();
                targetLevel = doc.GetElement(new ElementId(lvlId)) as Level;
            }
            else if (!string.IsNullOrWhiteSpace(args["level_name"]?.ToString()))
            {
                string lvlName = args["level_name"]!.ToString();
                targetLevel = new FilteredElementCollector(doc)
                    .OfClass(typeof(Level))
                    .Cast<Level>()
                    .FirstOrDefault(l => string.Equals(l.Name, lvlName, StringComparison.OrdinalIgnoreCase));
            }
            else if (doc.ActiveView is ViewPlan vp && vp.GenLevel != null)
            {
                targetLevel = vp.GenLevel;
            }

            targetLevel ??= new FilteredElementCollector(doc)
                .OfClass(typeof(Level))
                .Cast<Level>()
                .OrderBy(l => l.Elevation)
                .FirstOrDefault();

            if (targetLevel == null)
            {
                return Error("No se encontró ningún nivel válido en el proyecto para generar los muros.");
            }

            var (wallsCreated, linesSkipped) = CadToBimImporter.ConvertDwgToNative3D(doc, dwgInstance, targetLevel);

            return new JObject
            {
                ["status"] = "success",
                ["import_instance_id"] = dwgInstance.Id.Value,
                ["level_name"] = targetLevel.Name,
                ["walls_created"] = wallsCreated,
                ["lines_skipped"] = linesSkipped
            };
        }

        // ------------------------------------------------------------------
        // 2. IFC-JSON & Metadata Local Export
        // ------------------------------------------------------------------

        private static JObject ExportIfcJson(UIDocument uidoc, Document doc, JObject args)
        {
            string outputPath = ResolveOutputFilePath(
                args["output_path"]?.ToString(),
                SanitizeFileName(doc.Title) + "_ifc.json");

            string email = AuthenticationService.IsLoggedIn ? AuthenticationService.UserEmail : "";
            IfcJsonHeader ifcDoc = IfcJsonExporterService.ExportDocumentToIfcJson(doc, email);
            IfcJsonExporterService.SaveToFile(ifcDoc, outputPath);

            var fileInfo = new FileInfo(outputPath);
            return new JObject
            {
                ["status"] = "success",
                ["output_path"] = outputPath,
                ["objects_exported"] = ifcDoc.Data.Count,
                ["file_size_bytes"] = fileInfo.Exists ? fileInfo.Length : 0
            };
        }

        private static JObject ExportMetadataJson(UIDocument uidoc, Document doc, JObject args)
        {
            string outputPath = ResolveOutputFilePath(
                args["output_path"]?.ToString(),
                SanitizeFileName(doc.Title) + "_metadata.json");

            bool includeDetails = args["include_element_details"]?.Value<bool>() ?? true;
            bool includeWeb3d = args["include_web3d_model"]?.Value<bool>() ?? false;

            ProjectMetadataPackage pkg = MetadataExporterService.CollectMetadata(
                doc,
                includeElementDetails: includeDetails,
                includeProjectInfo: true,
                includeSiteLocation: true,
                includeLevels: true,
                includeCategorySummary: true,
                includeRooms: true,
                includeSchedules: true,
                includeSheetsAndViews: true,
                includeMaterials: true,
                includeWeb3dModel: includeWeb3d,
                progressCallback: null,
                isInterruptedCheck: null);

            string json = JsonConvert.SerializeObject(pkg, Formatting.Indented);
            File.WriteAllText(outputPath, json);

            var fileInfo = new FileInfo(outputPath);
            return new JObject
            {
                ["status"] = "success",
                ["output_path"] = outputPath,
                ["project_name"] = pkg.ProjectName,
                ["levels_count"] = pkg.Levels?.Count ?? 0,
                ["rooms_count"] = pkg.Rooms?.Count ?? 0,
                ["elements_count"] = pkg.ElementsById?.Count ?? 0,
                ["file_size_bytes"] = fileInfo.Exists ? fileInfo.Length : 0
            };
        }

        // ------------------------------------------------------------------
        // 3. PDF & DWG Export
        // ------------------------------------------------------------------

        private static JObject ExportPdf(UIDocument uidoc, Document doc, JObject args)
        {
            List<ElementId> viewIds = ResolveViewOrSheetIds(doc, args);
            if (viewIds.Count == 0)
            {
                return Error("No se encontraron vistas o láminas válidas para exportar.");
            }

            string folder = ResolveOutputFolder(args["output_folder"]?.ToString());
            string fileName = string.IsNullOrWhiteSpace(args["file_name"]?.ToString())
                ? SanitizeFileName(doc.Title) + "_export"
                : SanitizeFileName(args["file_name"]!.ToString());
            bool combine = args["combine"]?.Value<bool>() ?? true;
            bool hideNonPrint = args["hide_non_printable_lines"]?.Value<bool>() ?? true;

            bool wasPrintMode = LineStylesService.GetPrintModeStatus(doc).IsPrintModeActive;
            if (hideNonPrint && !wasPrintMode)
            {
                LineStylesService.ActivatePrintMode(doc);
            }

            try
            {
                var pdfOpts = new PDFExportOptions
                {
                    FileName = fileName,
                    Combine = combine,
                    ColorDepth = ColorDepthType.Color
                };

                bool ok = doc.Export(folder, viewIds, pdfOpts);
                return new JObject
                {
                    ["status"] = ok ? "success" : "error",
                    ["exported_count"] = viewIds.Count,
                    ["output_folder"] = folder,
                    ["file_name"] = fileName + ".pdf",
                    ["combine"] = combine,
                    ["non_printable_lines_hidden"] = hideNonPrint
                };
            }
            finally
            {
                if (hideNonPrint && !wasPrintMode)
                {
                    LineStylesService.ActivateWorkMode(doc);
                }
            }
        }

        private static JObject ExportDwg(UIDocument uidoc, Document doc, JObject args)
        {
            List<ElementId> viewIds = ResolveViewOrSheetIds(doc, args);
            if (viewIds.Count == 0)
            {
                return Error("No se encontraron vistas o láminas válidas para exportar a DWG.");
            }

            string folder = ResolveOutputFolder(args["output_folder"]?.ToString());
            string prefix = string.IsNullOrWhiteSpace(args["file_prefix"]?.ToString())
                ? SanitizeFileName(doc.Title)
                : SanitizeFileName(args["file_prefix"]!.ToString());

            var dwgOpts = new DWGExportOptions
            {
                MergedViews = true
            };

            bool ok = doc.Export(folder, prefix, viewIds, dwgOpts);
            return new JObject
            {
                ["status"] = ok ? "success" : "error",
                ["exported_count"] = viewIds.Count,
                ["output_folder"] = folder,
                ["file_prefix"] = prefix
            };
        }

        // ------------------------------------------------------------------
        // 4. Line Styles & Print Mode
        // ------------------------------------------------------------------

        private static JObject ManageLineStyles(UIDocument uidoc, Document doc, JObject args)
        {
            string action = (args["action"]?.ToString() ?? "list").Trim().ToLowerInvariant();
            switch (action)
            {
                case "list":
                {
                    var styles = LineStylesService.GetAllLineStyles(doc);
                    var arr = new JArray();
                    foreach (var s in styles)
                    {
                        arr.Add(new JObject
                        {
                            ["category_id"] = s.CategoryId.Value,
                            ["graphics_style_id"] = s.GraphicsStyleId.Value,
                            ["name"] = s.Name,
                            ["line_weight"] = s.LineWeight,
                            ["pattern_name"] = s.LinePatternName,
                            ["is_built_in"] = s.IsBuiltIn,
                            ["is_non_printable"] = s.IsNonPrintable,
                            ["color"] = new JObject { ["r"] = s.ColorR, ["g"] = s.ColorG, ["b"] = s.ColorB }
                        });
                    }
                    return new JObject
                    {
                        ["status"] = "success",
                        ["count"] = arr.Count,
                        ["line_styles"] = arr
                    };
                }

                case "print_mode_status":
                {
                    var st = LineStylesService.GetPrintModeStatus(doc);
                    return new JObject
                    {
                        ["status"] = "success",
                        ["is_print_mode_active"] = st.IsPrintModeActive,
                        ["non_print_styles_count"] = st.NonPrintStylesCount,
                        ["visible_non_print_lines"] = st.VisibleNonPrintLines,
                        ["hidden_styles_count"] = st.HiddenStylesCount
                    };
                }

                case "activate_print_mode":
                {
                    var (stylesHidden, linesAffected) = LineStylesService.ActivatePrintMode(doc);
                    return new JObject
                    {
                        ["status"] = "success",
                        ["styles_hidden"] = stylesHidden,
                        ["lines_affected"] = linesAffected
                    };
                }

                case "activate_work_mode":
                {
                    var (stylesRestored, skipped) = LineStylesService.ActivateWorkMode(doc);
                    return new JObject
                    {
                        ["status"] = "success",
                        ["styles_restored"] = stylesRestored,
                        ["skipped"] = skipped
                    };
                }

                case "create_scale_kit":
                {
                    IEnumerable<int> scales = args["scales"] is JArray scArr && scArr.Count > 0
                        ? scArr.Select(t => t.Value<int>()).Where(v => v > 0)
                        : LineStylesService.StandardScales;

                    var (created, existing) = LineStylesService.CreateStandardScaleKit(doc, scales);
                    return new JObject
                    {
                        ["status"] = "success",
                        ["created"] = created,
                        ["existing"] = existing
                    };
                }

                default:
                    return Error($"Acción '{action}' no soportada en revit_manage_line_styles.");
            }
        }

        // ------------------------------------------------------------------
        // 5. Smart Selection Filter (AutoCAD FILTER equivalent)
        // ------------------------------------------------------------------

        private static JObject SmartFilter(UIDocument uidoc, Document doc, JObject args)
        {
            var ruleSet = new SmartFilterRuleSet
            {
                Scope = args["scope"]?.ToString() ?? SmartFilterConstants.ScopeEntireProject,
                RootOperator = args["root_operator"]?.ToString() ?? SmartFilterConstants.LogicAnd,
                Conditions = new List<SmartFilterCondition>()
            };

            if (args["conditions"] is JArray condArr)
            {
                foreach (JToken token in condArr)
                {
                    if (token is not JObject cObj) continue;
                    ruleSet.Conditions.Add(new SmartFilterCondition
                    {
                        PropertySource = cObj["property_source"]?.ToString() ?? SmartFilterConstants.SourceBuiltIn,
                        PropertyName = cObj["property_name"]?.ToString() ?? SmartFilterConstants.BuiltInCategory,
                        StorageType = cObj["storage_type"]?.ToString() ?? SmartFilterConstants.StorageString,
                        Operator = cObj["operator"]?.ToString() ?? SmartFilterConstants.OpEquals,
                        Value = cObj["value"]?.ToString() ?? string.Empty,
                        ValueMax = cObj["value_max"]?.ToString() ?? string.Empty,
                        Negate = cObj["negate"]?.Value<bool>() ?? false,
                        Enabled = true
                    });
                }
            }

            if (ruleSet.Conditions.Count == 0)
            {
                return Error("Se requiere al menos una condición en 'conditions'.");
            }

            ICollection<ElementId> seedIds = uidoc.Selection.GetElementIds();
            FilterEvaluationResult eval = SmartSelectionFilterService.Evaluate(doc, ruleSet, seedIds);

            bool selectInRevit = args["select_in_revit"]?.Value<bool>() ?? false;
            if (selectInRevit)
            {
                var idsToSelect = eval.MatchingElementIds.Select(id => new ElementId(id)).ToList();
                uidoc.Selection.SetElementIds(idsToSelect);
            }

            int limit = Math.Max(1, Math.Min(1000, args["limit"]?.Value<int>() ?? 200));
            var elementsArr = new JArray();
            foreach (long idVal in eval.MatchingElementIds.Take(limit))
            {
                Element? e = doc.GetElement(new ElementId(idVal));
                if (e == null) continue;
                elementsArr.Add(new JObject
                {
                    ["id"] = e.Id.Value,
                    ["name"] = e.Name,
                    ["category"] = e.Category?.Name ?? "",
                    ["class"] = e.GetType().Name
                });
            }

            return new JObject
            {
                ["status"] = "success",
                ["match_count"] = eval.MatchingElementIds.Count,
                ["total_candidates_in_scope"] = eval.TotalCandidatesInScope,
                ["used_fast_category_filter"] = eval.UsedFastCategoryFilter,
                ["elapsed_ms"] = eval.ElapsedMilliseconds,
                ["selected_in_revit"] = selectInRevit,
                ["matching_ids"] = new JArray(eval.MatchingElementIds.Take(limit)),
                ["elements"] = elementsArr
            };
        }

        // ------------------------------------------------------------------
        // Helpers
        // ------------------------------------------------------------------

        private static List<ElementId> ResolveViewOrSheetIds(Document doc, JObject args)
        {
            var ids = new List<ElementId>();
            if (args["view_or_sheet_ids"] is JArray arr && arr.Count > 0)
            {
                foreach (JToken t in arr)
                {
                    ElementId eid = new ElementId(t.Value<long>());
                    if (doc.GetElement(eid) is View v && v.CanBePrinted)
                    {
                        ids.Add(eid);
                    }
                }
            }
            else if (doc.ActiveView != null && doc.ActiveView.CanBePrinted)
            {
                ids.Add(doc.ActiveView.Id);
            }
            return ids;
        }

        private static string ResolveOutputFolder(string? requestedFolder)
        {
            string folder = string.IsNullOrWhiteSpace(requestedFolder)
                ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "RevitExports")
                : requestedFolder;
            Directory.CreateDirectory(folder);
            return folder;
        }

        private static string ResolveOutputFilePath(string? requestedPath, string defaultFileName)
        {
            if (!string.IsNullOrWhiteSpace(requestedPath))
            {
                string? dir = Path.GetDirectoryName(requestedPath);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                return requestedPath;
            }
            string folder = ResolveOutputFolder(null);
            return Path.Combine(folder, defaultFileName);
        }

        private static string SanitizeFileName(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return "RevitProject";
            foreach (char c in Path.GetInvalidFileNameChars())
            {
                name = name.Replace(c, '_');
            }
            return name;
        }

        private static JObject Nsr10Audit(UIDocument uidoc, Document doc, JObject args)
        {
            string action = args["action"]?.ToString() ?? "audit";
            var (savedTip, savedRoc) = Nsr10Service.GetProjectConfig(doc);
            string tip = args["tipologia"]?.ToString() ?? savedTip;
            bool roc = args["rociadores"]?.Value<bool?>() ?? savedRoc;

            switch (action)
            {
                case "setup_parameters":
                {
                    int bound = Nsr10Service.SetupNsr10Parameters(doc);
                    return new JObject { ["status"] = "success", ["bound_new_parameters"] = bound };
                }
                case "create_linestyles":
                {
                    var created = Nsr10Service.EnsureEvacuationLineStyles(doc);
                    return new JObject { ["status"] = "success", ["created_styles"] = JArray.FromObject(created) };
                }
                case "infer_rooms":
                {
                    var rooms = Nsr10Service.LoadRooms(doc, tip, inferMissing: true);
                    Nsr10Service.SaveRooms(doc, rooms);
                    return new JObject
                    {
                        ["status"] = "success",
                        ["rooms_count"] = rooms.Count,
                        ["total_occupants"] = rooms.Where(r => !r.EsAccesorioOmitible).Sum(r => r.CargaCalculada),
                        ["rooms"] = JArray.FromObject(rooms)
                    };
                }
                case "open_dialog":
                {
                    var win = new Views.Nsr10AuditWindow(uidoc.Application);
                    win.ShowDialog();
                    return new JObject { ["status"] = "success", ["message"] = "Diálogo NSR-10 cerrado." };
                }
                case "export_context":
                {
                    var rooms = Nsr10Service.LoadRooms(doc, tip, inferMissing: true);
                    var doors = Nsr10Service.LoadDoors(doc);
                    var stairs = Nsr10Service.LoadStairs(doc);
                    double maxRouteM = Nsr10Service.MeasureEvacuationLinesMaxMeters(doc);
                    return new JObject
                    {
                        ["status"] = "success",
                        ["tipologia"] = tip,
                        ["rociadores"] = roc,
                        ["levels_count"] = new FilteredElementCollector(doc).OfClass(typeof(Level)).GetElementCount(),
                        ["max_evacuation_route_m"] = maxRouteM,
                        ["rooms"] = JArray.FromObject(rooms),
                        ["doors"] = JArray.FromObject(doors),
                        ["stairs"] = JArray.FromObject(stairs)
                    };
                }
                case "audit":
                {
                    var rooms = Nsr10Service.LoadRooms(doc, tip, inferMissing: true);
                    var doors = Nsr10Service.LoadDoors(doc);
                    var stairs = Nsr10Service.LoadStairs(doc);
                    var summary = Nsr10Service.RunAudit(doc, tip, roc, rooms, doors, stairs);

                    if (args["select_failing"]?.Value<bool>() == true && summary.FailingElementIds.Count > 0)
                    {
                        var ids = summary.FailingElementIds.Select(id => new ElementId(id)).ToList();
                        uidoc.Selection.SetElementIds(ids);
                        uidoc.ShowElements(ids);
                    }

                    return JObject.FromObject(summary);
                }
                default:
                    return Error($"Acción '{action}' no soportada en revit_nsr10_audit.");
            }
        }

        private static JObject Error(string message) => new JObject
        {
            ["status"] = "error",
            ["error"] = message
        };
    }
}
