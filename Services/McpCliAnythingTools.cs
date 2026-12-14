using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using View = Autodesk.Revit.DB.View;

namespace RevitToSupabasePlugin
{
    /// <summary>
    /// Capacidades inspiradas en CLI-Anything (HKUDS/CLI-Anything) integradas directamente en reviewPlugIn:
    /// - Self-Describing Catalog (revit_cli_describe_tools)
    /// - Transaction-Rollback Dry-Run (revit_dry_run)
    /// - Composable Batch Pipeline (revit_batch_execute)
    /// - Preview Bundle v1 + Trajectory (revit_preview_capture, revit_preview_diff)
    /// - Session Mutation Audit History (revit_session_history)
    /// </summary>
    public static class McpCliAnythingTools
    {
        public sealed class HistoryEntry
        {
            public int Index { get; set; }
            public string TimestampUtc { get; set; } = string.Empty;
            public string ToolName { get; set; } = string.Empty;
            public string Status { get; set; } = string.Empty;
            public bool DryRun { get; set; }
            public long DurationMs { get; set; }
            public string ArgsPreview { get; set; } = string.Empty;
            public string Error { get; set; } = string.Empty;
        }

        private static readonly object _historyLock = new();
        private static readonly List<HistoryEntry> _history = new();
        private static int _historySeq = 0;

        private static readonly HashSet<string> ToolNames = new(StringComparer.Ordinal)
        {
            "revit_cli_describe_tools",
            "revit_dry_run",
            "revit_batch_execute",
            "revit_preview_capture",
            "revit_preview_diff",
            "revit_session_history"
        };

        private static readonly HashSet<string> ReadOnlyTools = new(StringComparer.Ordinal)
        {
            "revit_get_active_session",
            "revit_get_selection",
            "revit_query_elements",
            "revit_get_element_parameters",
            "revit_list_cad_imports",
            "revit_cli_describe_tools",
            "revit_preview_diff",
            "revit_session_history",
            "revit_dry_run"
        };

        public static bool Handles(string toolName) => ToolNames.Contains(toolName);

        public static bool IsReadOnly(string toolName) =>
            toolName.StartsWith("get_", StringComparison.Ordinal) || ReadOnlyTools.Contains(toolName);

        public static void RecordHistory(string toolName, JObject args, JObject result, long durationMs, bool dryRun = false)
        {
            if (toolName == "revit_session_history" || toolName == "revit_cli_describe_tools")
                return;

            string status = result["status"]?.ToString() ?? (result["error"] != null ? "error" : "ok");
            string err = result["error"]?.ToString() ?? string.Empty;
            string argsJson = args?.ToString(Formatting.None) ?? "{}";
            if (argsJson.Length > 300) argsJson = argsJson.Substring(0, 297) + "...";

            lock (_historyLock)
            {
                _historySeq++;
                _history.Add(new HistoryEntry
                {
                    Index = _historySeq,
                    TimestampUtc = DateTime.UtcNow.ToString("o"),
                    ToolName = toolName,
                    Status = status,
                    DryRun = dryRun,
                    DurationMs = durationMs,
                    ArgsPreview = argsJson,
                    Error = err
                });
                if (_history.Count > 500)
                    _history.RemoveRange(0, _history.Count - 500);
            }
        }

        public static JObject Execute(
            UIDocument uidoc,
            Document doc,
            string toolName,
            JObject args,
            Func<string, JObject, JObject> dispatchTool,
            Func<JObject> getManifest)
        {
            return toolName switch
            {
                "revit_cli_describe_tools" => DescribeTools(uidoc, doc, args, getManifest),
                "revit_dry_run" => DryRun(uidoc, doc, args, dispatchTool),
                "revit_batch_execute" => BatchExecute(uidoc, doc, args, dispatchTool),
                "revit_preview_capture" => PreviewCapture(uidoc, doc, args),
                "revit_preview_diff" => PreviewDiff(doc, args),
                "revit_session_history" => SessionHistory(args),
                _ => Error($"Herramienta CLI-Anything desconocida: {toolName}")
            };
        }

        public static JArray Manifest()
        {
            return JArray.Parse(@"[
              {
                ""name"": ""revit_cli_describe_tools"",
                ""description"": ""[CLI-Anything] Catálogo auto-descriptivo de todas las herramientas MCP de reviewPlugIn agrupadas por dominio, con soporte de dry-run, mutabilidad y estado vivo del proyecto."",
                ""inputSchema"": {
                  ""type"": ""object"",
                  ""properties"": {
                    ""domain"": {
                      ""type"": ""string"",
                      ""enum"": [""all"", ""read"", ""cad"", ""export"", ""modeling"", ""sheets"", ""parameters"", ""filter"", ""cli_harness""],
                      ""description"": ""Filtrar herramientas por dominio (por defecto 'all').""
                    },
                    ""search"": { ""type"": ""string"", ""description"": ""Texto opcional para filtrar por nombre o descripción."" },
                    ""include_schemas"": { ""type"": ""boolean"", ""description"": ""Incluir inputSchema completo de cada herramienta (por defecto false)."" }
                  }
                }
              },
              {
                ""name"": ""revit_dry_run"",
                ""description"": ""[CLI-Anything] Ejecuta cualquier herramienta MCP dentro de un TransactionGroup temporal de Revit y hace RollBack automático al finalizar, devolviendo el resultado simulado y el delta exacto del modelo sin modificar nada."",
                ""inputSchema"": {
                  ""type"": ""object"",
                  ""properties"": {
                    ""tool_name"": { ""type"": ""string"", ""description"": ""Nombre de la herramienta MCP a simular (ej. 'revit_cad_to_bim', 'revit_modify_parameters')."" },
                    ""arguments"": { ""type"": ""object"", ""description"": ""Argumentos JSON para la herramienta."" }
                  },
                  ""required"": [""tool_name""]
                }
              },
              {
                ""name"": ""revit_batch_execute"",
                ""description"": ""[CLI-Anything] Ejecuta un pipeline ordenado de múltiples herramientas MCP dentro de un único TransactionGroup de Revit, con soporte de dry_run (roll-back completo) y rollback_on_error."",
                ""inputSchema"": {
                  ""type"": ""object"",
                  ""properties"": {
                    ""steps"": {
                      ""type"": ""array"",
                      ""description"": ""Lista ordenada de pasos { tool_name, arguments }."",
                      ""items"": {
                        ""type"": ""object"",
                        ""properties"": {
                          ""tool_name"": { ""type"": ""string"" },
                          ""arguments"": { ""type"": ""object"" }
                        },
                        ""required"": [""tool_name""]
                      }
                    },
                    ""dry_run"": { ""type"": ""boolean"", ""description"": ""Si es true, ejecuta todo el pipeline y hace RollBack al final (por defecto false)."" },
                    ""stop_on_error"": { ""type"": ""boolean"", ""description"": ""Detener ejecución al primer error (por defecto true)."" },
                    ""rollback_on_error"": { ""type"": ""boolean"", ""description"": ""Revertir todo el TransactionGroup si ocurre algún error (por defecto true)."" }
                  },
                  ""required"": [""steps""]
                }
              },
              {
                ""name"": ""revit_preview_capture"",
                ""description"": ""[CLI-Anything preview-bundle/v1] Captura una vista real de Revit en PNG, calcula el fingerprint estructural del modelo y publica un Preview Bundle (manifest.json, summary.json, session.json y trajectory.json)."",
                ""inputSchema"": {
                  ""type"": ""object"",
                  ""properties"": {
                    ""output_root"": { ""type"": ""string"", ""description"": ""Carpeta raíz para sesiones/bundles (opcional; por defecto Documentos/RevitPreviews/<Proyecto>)."" },
                    ""view_ids"": { ""type"": ""array"", ""items"": { ""type"": ""integer"" }, ""description"": ""IDs opcionales de vistas a capturar (por defecto usa la vista activa)."" },
                    ""pixel_size"": { ""type"": ""integer"", ""description"": ""Ancho/alto máximo de la imagen PNG en píxeles (por defecto 1280)."" },
                    ""stage_label"": { ""type"": ""string"", ""description"": ""Etiqueta opcional del paso en la trayectoria (ej. 'after-cad-to-bim')."" },
                    ""note"": { ""type"": ""string"", ""description"": ""Nota descriptiva opcional para trajectory.json."" },
                    ""command"": { ""type"": ""string"", ""description"": ""Comando o acción asociada que originó esta captura."" }
                  }
                }
              },
              {
                ""name"": ""revit_preview_diff"",
                ""description"": ""[CLI-Anything] Compara dos Preview Bundles (o los 2 últimos de trajectory.json) y reporta el delta estructural de elementos por categoría, vista activa y artefactos."",
                ""inputSchema"": {
                  ""type"": ""object"",
                  ""properties"": {
                    ""bundle_a"": { ""type"": ""string"", ""description"": ""Ruta al primer bundle_dir (opcional; si se omite usa el penúltimo de trajectory.json)."" },
                    ""bundle_b"": { ""type"": ""string"", ""description"": ""Ruta al segundo bundle_dir (opcional; si se omite usa el último de trajectory.json)."" },
                    ""output_root"": { ""type"": ""string"", ""description"": ""Carpeta raíz de previews si se omiten bundle_a/bundle_b."" }
                  }
                }
              },
              {
                ""name"": ""revit_session_history"",
                ""description"": ""[CLI-Anything] Consulta o limpia el historial de auditoría de ejecuciones MCP en la sesión activa de Revit (herramienta, estado, dry_run, duración)."",
                ""inputSchema"": {
                  ""type"": ""object"",
                  ""properties"": {
                    ""action"": { ""type"": ""string"", ""enum"": [""list"", ""clear""], ""description"": ""Acción a realizar (por defecto 'list')."" },
                    ""limit"": { ""type"": ""integer"", ""description"": ""Máximo de entradas recientes a devolver (por defecto 50)."" }
                  }
                }
              }
            ]");
        }

        // ─────────────────────────────────────────────────────────────────────
        // 1. revit_cli_describe_tools
        // ─────────────────────────────────────────────────────────────────────
        private static JObject DescribeTools(UIDocument uidoc, Document doc, JObject args, Func<JObject> getManifest)
        {
            string domain = (args["domain"]?.ToString() ?? "all").Trim().ToLowerInvariant();
            string search = (args["search"]?.ToString() ?? "").Trim().ToLowerInvariant();
            bool includeSchemas = args["include_schemas"]?.Value<bool>() ?? false;

            JObject manifest = getManifest();
            JArray rawTools = (JArray)(manifest["tools"] ?? new JArray());

            var grouped = new Dictionary<string, JArray>(StringComparer.OrdinalIgnoreCase);
            int totalMatched = 0;

            foreach (JToken token in rawTools)
            {
                if (token is not JObject tObj) continue;
                string name = tObj["name"]?.ToString() ?? "";
                string desc = tObj["description"]?.ToString() ?? "";
                string toolDomain = ClassifyDomain(name);

                if (domain != "all" && !string.Equals(domain, toolDomain, StringComparison.OrdinalIgnoreCase))
                    continue;

                if (!string.IsNullOrEmpty(search) &&
                    !name.ToLowerInvariant().Contains(search) &&
                    !desc.ToLowerInvariant().Contains(search))
                    continue;

                if (!grouped.TryGetValue(toolDomain, out JArray? bucket))
                {
                    bucket = new JArray();
                    grouped[toolDomain] = bucket;
                }

                var entry = new JObject
                {
                    ["name"] = name,
                    ["domain"] = toolDomain,
                    ["mutating"] = !IsReadOnly(name),
                    ["dry_run_supported"] = !IsReadOnly(name) && name != "revit_batch_execute",
                    ["description"] = desc
                };

                if (includeSchemas && tObj["inputSchema"] != null)
                    entry["inputSchema"] = tObj["inputSchema"]!.DeepClone();

                bucket.Add(entry);
                totalMatched++;
            }

            var domainsObj = new JObject();
            foreach (var kv in grouped.OrderBy(k => k.Key))
            {
                domainsObj[kv.Key] = new JObject
                {
                    ["count"] = kv.Value.Count,
                    ["tools"] = kv.Value
                };
            }

            return new JObject
            {
                ["status"] = "success",
                ["cli_anything_compatible"] = true,
                ["total_registered_tools"] = rawTools.Count,
                ["matched_tools"] = totalMatched,
                ["active_project"] = doc.ProjectInformation?.Name ?? doc.Title ?? "Sin Nombre",
                ["active_view"] = uidoc.ActiveView?.Name ?? doc.ActiveView?.Name ?? "",
                ["domains"] = domainsObj
            };
        }

        private static string ClassifyDomain(string name)
        {
            if (Handles(name)) return "cli_harness";
            if (name.StartsWith("get_", StringComparison.Ordinal) ||
                name is "revit_get_active_session" or "revit_get_selection" or "revit_query_elements" or "revit_get_element_parameters")
                return "read";
            if (name.Contains("cad", StringComparison.OrdinalIgnoreCase)) return "cad";
            if (name.Contains("export", StringComparison.OrdinalIgnoreCase) || name.Contains("supabase", StringComparison.OrdinalIgnoreCase)) return "export";
            if (name.Contains("sheet", StringComparison.OrdinalIgnoreCase) || name.Contains("view", StringComparison.OrdinalIgnoreCase)) return "sheets";
            if (name.Contains("param", StringComparison.OrdinalIgnoreCase) || name.Contains("rename", StringComparison.OrdinalIgnoreCase)) return "parameters";
            if (name.Contains("filter", StringComparison.OrdinalIgnoreCase) || name.Contains("select", StringComparison.OrdinalIgnoreCase) || name.Contains("line_styles", StringComparison.OrdinalIgnoreCase))
                return "filter";
            return "modeling";
        }

        // ─────────────────────────────────────────────────────────────────────
        // 2. revit_dry_run
        // ─────────────────────────────────────────────────────────────────────
        private static JObject DryRun(
            UIDocument uidoc,
            Document doc,
            JObject args,
            Func<string, JObject, JObject> dispatchTool)
        {
            string targetTool = args["tool_name"]?.ToString() ?? "";
            if (string.IsNullOrWhiteSpace(targetTool))
                return Error("El parámetro 'tool_name' es obligatorio.");

            if (targetTool is "revit_dry_run" or "revit_batch_execute")
                return Error($"'{targetTool}' no puede ejecutarse de forma recursiva dentro de revit_dry_run.");

            JObject targetArgs = args["arguments"] as JObject ?? new JObject();
            JObject beforeFp = CaptureModelFingerprint(uidoc, doc);

            var sw = Stopwatch.StartNew();
            JObject simResult;
            JObject afterFp;
            bool rolledBack = false;

            using (var tg = new TransactionGroup(doc, $"CLI-Anything Dry-Run: {targetTool}"))
            {
                tg.Start();
                try
                {
                    simResult = dispatchTool(targetTool, targetArgs);
                    afterFp = CaptureModelFingerprint(uidoc, doc);
                }
                catch (Exception ex)
                {
                    simResult = Error(ex.Message);
                    afterFp = beforeFp;
                }
                finally
                {
                    try
                    {
                        if (tg.HasStarted())
                        {
                            tg.RollBack();
                            rolledBack = true;
                        }
                    }
                    catch
                    {
                        // Si el TransactionGroup ya fue revertido o no tenía transacciones activas
                    }
                }
            }

            sw.Stop();
            RecordHistory(targetTool, targetArgs, simResult, sw.ElapsedMilliseconds, dryRun: true);

            return new JObject
            {
                ["status"] = "success",
                ["dry_run"] = true,
                ["rolled_back"] = rolledBack,
                ["tool_name"] = targetTool,
                ["duration_ms"] = sw.ElapsedMilliseconds,
                ["simulated_result"] = simResult,
                ["model_delta"] = ComputeFingerprintDelta(beforeFp, afterFp)
            };
        }

        // ─────────────────────────────────────────────────────────────────────
        // 3. revit_batch_execute
        // ─────────────────────────────────────────────────────────────────────
        private static JObject BatchExecute(
            UIDocument uidoc,
            Document doc,
            JObject args,
            Func<string, JObject, JObject> dispatchTool)
        {
            if (args["steps"] is not JArray stepsArray || stepsArray.Count == 0)
                return Error("El parámetro 'steps' debe ser un arreglo no vacío de pasos { tool_name, arguments }.");

            bool dryRun = args["dry_run"]?.Value<bool>() ?? false;
            bool stopOnError = args["stop_on_error"]?.Value<bool>() ?? true;
            bool rollbackOnError = args["rollback_on_error"]?.Value<bool>() ?? true;

            JObject beforeFp = CaptureModelFingerprint(uidoc, doc);
            var stepResults = new JArray();
            var swTotal = Stopwatch.StartNew();
            bool anyError = false;
            bool rolledBack = false;
            bool committed = false;

            using (var tg = new TransactionGroup(doc, dryRun ? "CLI-Anything Batch (Dry-Run)" : "CLI-Anything Batch"))
            {
                tg.Start();
                try
                {
                    for (int i = 0; i < stepsArray.Count; i++)
                    {
                        if (stepsArray[i] is not JObject stepObj)
                        {
                            anyError = true;
                            stepResults.Add(new JObject { ["step_index"] = i, ["status"] = "error", ["error"] = "Paso inválido (no es objeto JSON)." });
                            if (stopOnError) break;
                            continue;
                        }

                        string stepTool = stepObj["tool_name"]?.ToString() ?? "";
                        JObject stepArgs = stepObj["arguments"] as JObject ?? new JObject();

                        if (string.IsNullOrWhiteSpace(stepTool) || stepTool is "revit_batch_execute" or "revit_dry_run")
                        {
                            anyError = true;
                            stepResults.Add(new JObject { ["step_index"] = i, ["tool_name"] = stepTool, ["status"] = "error", ["error"] = "Nombre de herramienta inválido o recursivo." });
                            if (stopOnError) break;
                            continue;
                        }

                        var swStep = Stopwatch.StartNew();
                        JObject res;
                        try
                        {
                            res = dispatchTool(stepTool, stepArgs);
                        }
                        catch (Exception ex)
                        {
                            res = Error(ex.Message);
                        }
                        swStep.Stop();

                        string stepStatus = res["status"]?.ToString() ?? (res["error"] != null ? "error" : "success");
                        bool stepFailed = stepStatus == "error" || res["error"] != null;
                        if (stepFailed) anyError = true;

                        RecordHistory(stepTool, stepArgs, res, swStep.ElapsedMilliseconds, dryRun: dryRun);

                        stepResults.Add(new JObject
                        {
                            ["step_index"] = i,
                            ["tool_name"] = stepTool,
                            ["status"] = stepFailed ? "error" : "success",
                            ["duration_ms"] = swStep.ElapsedMilliseconds,
                            ["result"] = res
                        });

                        if (stepFailed && stopOnError)
                            break;
                    }

                    JObject afterFp = CaptureModelFingerprint(uidoc, doc);

                    if (dryRun || (anyError && rollbackOnError))
                    {
                        if (tg.HasStarted())
                        {
                            tg.RollBack();
                            rolledBack = true;
                        }
                    }
                    else
                    {
                        if (tg.HasStarted())
                        {
                            tg.Assimilate();
                            committed = true;
                        }
                    }

                    swTotal.Stop();
                    return new JObject
                    {
                        ["status"] = anyError && !dryRun ? "partial_or_failed" : "success",
                        ["dry_run"] = dryRun,
                        ["committed"] = committed,
                        ["rolled_back"] = rolledBack,
                        ["steps_requested"] = stepsArray.Count,
                        ["steps_executed"] = stepResults.Count,
                        ["had_errors"] = anyError,
                        ["duration_ms"] = swTotal.ElapsedMilliseconds,
                        ["model_delta"] = ComputeFingerprintDelta(beforeFp, afterFp),
                        ["steps"] = stepResults
                    };
                }
                catch (Exception ex)
                {
                    try { if (tg.HasStarted()) tg.RollBack(); } catch { }
                    return Error($"Error crítico en batch: {ex.Message}");
                }
            }
        }

        // ─────────────────────────────────────────────────────────────────────
        // 4. revit_preview_capture (CLI-Anything preview-bundle/v1)
        // ─────────────────────────────────────────────────────────────────────
        private static JObject PreviewCapture(UIDocument uidoc, Document doc, JObject args)
        {
            string projectName = SanitizeFileName(doc.ProjectInformation?.Name ?? doc.Title ?? "RevitProject");
            string defaultRoot = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                "RevitPreviews",
                projectName);

            string outputRoot = args["output_root"]?.ToString() ?? "";
            if (string.IsNullOrWhiteSpace(outputRoot)) outputRoot = defaultRoot;

            int pixelSize = Math.Clamp(args["pixel_size"]?.Value<int>() ?? 1280, 256, 4096);
            string stageLabel = args["stage_label"]?.ToString() ?? "snapshot";
            string note = args["note"]?.ToString() ?? "";
            string command = args["command"]?.ToString() ?? "revit_preview_capture";

            var viewIds = new List<ElementId>();
            if (args["view_ids"] is JArray reqIds && reqIds.Count > 0)
            {
                foreach (var t in reqIds)
                {
                    long idVal = t.Value<long>();
                    if (doc.GetElement(new ElementId(idVal)) is View v && !v.IsTemplate && v.CanBePrinted)
                        viewIds.Add(v.Id);
                }
            }
            if (viewIds.Count == 0)
            {
                View? activeView = uidoc.ActiveView ?? doc.ActiveView;
                if (activeView != null && !activeView.IsTemplate)
                    viewIds.Add(activeView.Id);
            }

            if (viewIds.Count == 0)
                return Error("No hay ninguna vista válida imprimible para capturar el preview.");

            string timestamp = DateTime.UtcNow.ToString("yyyyMMdd_HHmmss_fff");
            string bundleId = $"revit_{timestamp}";
            string bundlesRoot = Path.Combine(outputRoot, "bundles");
            string bundleDir = Path.Combine(bundlesRoot, bundleId);
            string artifactsDir = Path.Combine(bundleDir, "artifacts");
            Directory.CreateDirectory(artifactsDir);

            string tempExportBase = Path.Combine(artifactsDir, "capture");
            var exportedFiles = new List<string>();

            var imgOpts = new ImageExportOptions
            {
                FilePath = tempExportBase,
                FitDirection = FitDirectionType.Horizontal,
                HLRandWFViewsFileType = ImageFileType.PNG,
                ImageResolution = ImageResolution.DPI_150,
                PixelSize = pixelSize,
                ZoomType = ZoomFitType.FitToPage,
                ExportRange = ExportRange.SetOfViews
            };
            imgOpts.SetViewsAndSheets(viewIds);
            doc.ExportImage(imgOpts);

            var rawPngs = Directory.GetFiles(artifactsDir, "*.png").OrderBy(f => f).ToList();
            string heroPath = Path.Combine(artifactsDir, "hero.png");
            if (rawPngs.Count > 0)
            {
                if (!string.Equals(rawPngs[0], heroPath, StringComparison.OrdinalIgnoreCase))
                {
                    if (File.Exists(heroPath)) File.Delete(heroPath);
                    File.Move(rawPngs[0], heroPath);
                }
                exportedFiles.Add(heroPath);
                for (int i = 1; i < rawPngs.Count; i++)
                    exportedFiles.Add(rawPngs[i]);
            }

            JObject fingerprint = CaptureModelFingerprint(uidoc, doc);
            string fpHash = ComputeSha256Short(fingerprint.ToString(Formatting.None));
            string nowIso = DateTime.UtcNow.ToString("o");

            var artifactsJson = new JArray();
            for (int i = 0; i < exportedFiles.Count; i++)
            {
                string fPath = exportedFiles[i];
                var fi = new FileInfo(fPath);
                artifactsJson.Add(new JObject
                {
                    ["role"] = i == 0 ? "hero" : "gallery",
                    ["kind"] = "image/png",
                    ["path"] = fPath,
                    ["filename"] = Path.GetFileName(fPath),
                    ["bytes"] = fi.Exists ? fi.Length : 0
                });
            }

            string manifestPath = Path.Combine(bundleDir, "manifest.json");
            var manifestObj = new JObject
            {
                ["protocol"] = "preview-bundle/v1",
                ["producer"] = "reviewPlugIn",
                ["software"] = "autodesk-revit",
                ["bundle_id"] = bundleId,
                ["created_at"] = nowIso,
                ["source_fingerprint"] = fpHash,
                ["artifacts"] = artifactsJson
            };
            File.WriteAllText(manifestPath, manifestObj.ToString(Formatting.Indented), Encoding.UTF8);

            string summaryPath = Path.Combine(bundleDir, "summary.json");
            var summaryObj = new JObject
            {
                ["bundle_id"] = bundleId,
                ["created_at"] = nowIso,
                ["stage_label"] = stageLabel,
                ["note"] = note,
                ["command"] = command,
                ["source_fingerprint"] = fpHash,
                ["project_name"] = doc.ProjectInformation?.Name ?? doc.Title ?? "",
                ["view_count_captured"] = viewIds.Count,
                ["fingerprint"] = fingerprint
            };
            File.WriteAllText(summaryPath, summaryObj.ToString(Formatting.Indented), Encoding.UTF8);

            // Append to trajectory.json
            string trajectoryPath = Path.Combine(outputRoot, "trajectory.json");
            JArray trajectorySteps = new JArray();
            if (File.Exists(trajectoryPath))
            {
                try
                {
                    var existing = JObject.Parse(File.ReadAllText(trajectoryPath, Encoding.UTF8));
                    if (existing["steps"] is JArray arr) trajectorySteps = arr;
                }
                catch { }
            }

            int stepIdx = trajectorySteps.Count + 1;
            string stepId = $"step-{stepIdx:D4}";
            var stepEntry = new JObject
            {
                ["step_id"] = stepId,
                ["step_index"] = stepIdx,
                ["command"] = command,
                ["command_started_at"] = nowIso,
                ["command_finished_at"] = nowIso,
                ["publish_reason"] = "revit_preview_capture",
                ["source_fingerprint"] = fpHash,
                ["bundle_id"] = bundleId,
                ["bundle_dir"] = bundleDir,
                ["manifest_path"] = manifestPath,
                ["summary_path"] = summaryPath,
                ["stage_label"] = stageLabel,
                ["note"] = note
            };
            trajectorySteps.Add(stepEntry);

            var trajectoryObj = new JObject
            {
                ["protocol"] = "preview-trajectory/v1",
                ["project_name"] = projectName,
                ["updated_at"] = nowIso,
                ["step_count"] = trajectorySteps.Count,
                ["steps"] = trajectorySteps
            };
            File.WriteAllText(trajectoryPath, trajectoryObj.ToString(Formatting.Indented), Encoding.UTF8);

            // Update mutable session.json
            string sessionPath = Path.Combine(outputRoot, "session.json");
            var sessionObj = new JObject
            {
                ["status"] = "active",
                ["active"] = true,
                ["updated_at"] = nowIso,
                ["session_root"] = outputRoot,
                ["current_bundle_id"] = bundleId,
                ["current_bundle_dir"] = bundleDir,
                ["current_manifest_path"] = manifestPath,
                ["current_summary_path"] = summaryPath,
                ["trajectory_path"] = trajectoryPath,
                ["current_step_id"] = stepId,
                ["latest_command"] = command,
                ["latest_publish_reason"] = "revit_preview_capture"
            };
            File.WriteAllText(sessionPath, sessionObj.ToString(Formatting.Indented), Encoding.UTF8);

            return new JObject
            {
                ["status"] = "success",
                ["protocol"] = "preview-bundle/v1",
                ["bundle_id"] = bundleId,
                ["bundle_dir"] = bundleDir,
                ["manifest_path"] = manifestPath,
                ["summary_path"] = summaryPath,
                ["session_path"] = sessionPath,
                ["trajectory_path"] = trajectoryPath,
                ["step_id"] = stepId,
                ["source_fingerprint"] = fpHash,
                ["artifacts"] = artifactsJson,
                ["fingerprint"] = fingerprint
            };
        }

        // ─────────────────────────────────────────────────────────────────────
        // 5. revit_preview_diff
        // ─────────────────────────────────────────────────────────────────────
        private static JObject PreviewDiff(Document doc, JObject args)
        {
            string bundleA = args["bundle_a"]?.ToString() ?? "";
            string bundleB = args["bundle_b"]?.ToString() ?? "";

            if (string.IsNullOrWhiteSpace(bundleA) || string.IsNullOrWhiteSpace(bundleB))
            {
                string projectName = SanitizeFileName(doc.ProjectInformation?.Name ?? doc.Title ?? "RevitProject");
                string outputRoot = args["output_root"]?.ToString() ?? "";
                if (string.IsNullOrWhiteSpace(outputRoot))
                {
                    outputRoot = Path.Combine(
                        Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                        "RevitPreviews",
                        projectName);
                }

                string trajectoryPath = Path.Combine(outputRoot, "trajectory.json");
                if (!File.Exists(trajectoryPath))
                    return Error($"No se encontró trajectory.json en '{outputRoot}'. Ejecuta revit_preview_capture al menos 2 veces primero.");

                var traj = JObject.Parse(File.ReadAllText(trajectoryPath, Encoding.UTF8));
                var steps = traj["steps"] as JArray;
                if (steps == null || steps.Count < 2)
                    return Error("Se necesitan al menos 2 capturas en trajectory.json para calcular un diff.");

                bundleA = steps[steps.Count - 2]["bundle_dir"]?.ToString() ?? "";
                bundleB = steps[steps.Count - 1]["bundle_dir"]?.ToString() ?? "";
            }

            string sumAPath = Path.Combine(bundleA, "summary.json");
            string sumBPath = Path.Combine(bundleB, "summary.json");
            if (!File.Exists(sumAPath) || !File.Exists(sumBPath))
                return Error("No se encontró summary.json en uno o ambos bundles especificados.");

            JObject sumA = JObject.Parse(File.ReadAllText(sumAPath, Encoding.UTF8));
            JObject sumB = JObject.Parse(File.ReadAllText(sumBPath, Encoding.UTF8));

            JObject fpA = sumA["fingerprint"] as JObject ?? new JObject();
            JObject fpB = sumB["fingerprint"] as JObject ?? new JObject();

            return new JObject
            {
                ["status"] = "success",
                ["bundle_a"] = bundleA,
                ["bundle_b"] = bundleB,
                ["bundle_a_id"] = sumA["bundle_id"]?.ToString() ?? "",
                ["bundle_b_id"] = sumB["bundle_id"]?.ToString() ?? "",
                ["fingerprint_changed"] = sumA["source_fingerprint"]?.ToString() != sumB["source_fingerprint"]?.ToString(),
                ["delta"] = ComputeFingerprintDelta(fpA, fpB),
                ["hero_a"] = Path.Combine(bundleA, "artifacts", "hero.png"),
                ["hero_b"] = Path.Combine(bundleB, "artifacts", "hero.png")
            };
        }

        // ─────────────────────────────────────────────────────────────────────
        // 6. revit_session_history
        // ─────────────────────────────────────────────────────────────────────
        private static JObject SessionHistory(JObject args)
        {
            string action = (args["action"]?.ToString() ?? "list").Trim().ToLowerInvariant();
            int limit = Math.Clamp(args["limit"]?.Value<int>() ?? 50, 1, 500);

            lock (_historyLock)
            {
                if (action == "clear")
                {
                    int cleared = _history.Count;
                    _history.Clear();
                    return new JObject
                    {
                        ["status"] = "success",
                        ["action"] = "clear",
                        ["cleared_count"] = cleared
                    };
                }

                var recent = _history
                    .Skip(Math.Max(0, _history.Count - limit))
                    .Select(h => new JObject
                    {
                        ["index"] = h.Index,
                        ["timestamp_utc"] = h.TimestampUtc,
                        ["tool_name"] = h.ToolName,
                        ["status"] = h.Status,
                        ["dry_run"] = h.DryRun,
                        ["duration_ms"] = h.DurationMs,
                        ["args_preview"] = h.ArgsPreview,
                        ["error"] = h.Error
                    });

                return new JObject
                {
                    ["status"] = "success",
                    ["total_entries"] = _history.Count,
                    ["returned_entries"] = Math.Min(_history.Count, limit),
                    ["history"] = new JArray(recent)
                };
            }
        }

        // ─────────────────────────────────────────────────────────────────────
        // Helpers de Fingerprint & Delta
        // ─────────────────────────────────────────────────────────────────────
        private static JObject CaptureModelFingerprint(UIDocument uidoc, Document doc)
        {
            int CountCat(BuiltInCategory cat) =>
                new FilteredElementCollector(doc).OfCategory(cat).WhereElementIsNotElementType().GetElementCount();

            var counts = new JObject
            {
                ["walls"] = CountCat(BuiltInCategory.OST_Walls),
                ["doors"] = CountCat(BuiltInCategory.OST_Doors),
                ["windows"] = CountCat(BuiltInCategory.OST_Windows),
                ["floors"] = CountCat(BuiltInCategory.OST_Floors),
                ["roofs"] = CountCat(BuiltInCategory.OST_Roofs),
                ["rooms"] = CountCat(BuiltInCategory.OST_Rooms),
                ["columns"] = CountCat(BuiltInCategory.OST_StructuralColumns),
                ["framing"] = CountCat(BuiltInCategory.OST_StructuralFraming),
                ["generic_models"] = CountCat(BuiltInCategory.OST_GenericModel),
                ["assemblies"] = CountCat(BuiltInCategory.OST_Assemblies),
                ["sheets"] = CountCat(BuiltInCategory.OST_Sheets),
                ["views"] = CountCat(BuiltInCategory.OST_Views),
                ["total_instances"] = new FilteredElementCollector(doc).WhereElementIsNotElementType().GetElementCount()
            };

            return new JObject
            {
                ["active_view_id"] = uidoc.ActiveView?.Id.Value ?? doc.ActiveView?.Id.Value ?? -1,
                ["active_view_name"] = uidoc.ActiveView?.Name ?? doc.ActiveView?.Name ?? "",
                ["counts"] = counts
            };
        }

        private static JObject ComputeFingerprintDelta(JObject beforeFp, JObject afterFp)
        {
            var beforeCounts = beforeFp["counts"] as JObject ?? new JObject();
            var afterCounts = afterFp["counts"] as JObject ?? new JObject();
            var deltas = new JObject();

            foreach (var prop in afterCounts.Properties())
            {
                int bVal = beforeCounts[prop.Name]?.Value<int>() ?? 0;
                int aVal = prop.Value.Value<int>();
                int diff = aVal - bVal;
                if (diff != 0)
                    deltas[prop.Name] = diff;
            }

            return new JObject
            {
                ["has_changes"] = deltas.Count > 0,
                ["category_deltas"] = deltas,
                ["before_total_instances"] = beforeCounts["total_instances"]?.Value<int>() ?? 0,
                ["after_total_instances"] = afterCounts["total_instances"]?.Value<int>() ?? 0
            };
        }

        private static string ComputeSha256Short(string input)
        {
            using var sha = SHA256.Create();
            byte[] bytes = sha.ComputeHash(Encoding.UTF8.GetBytes(input));
            return BitConverter.ToString(bytes).Replace("-", "").ToLowerInvariant().Substring(0, 16);
        }

        private static string SanitizeFileName(string name)
        {
            foreach (char c in Path.GetInvalidFileNameChars())
                name = name.Replace(c, '_');
            return string.IsNullOrWhiteSpace(name) ? "RevitProject" : name.Trim();
        }

        private static JObject Error(string message) => new JObject
        {
            ["status"] = "error",
            ["error"] = message
        };
    }
}
