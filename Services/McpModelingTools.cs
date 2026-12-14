using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Plumbing;
using Autodesk.Revit.DB.Structure;
using Autodesk.Revit.UI;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace RevitToSupabasePlugin
{
    /// <summary>
    /// Herramientas MCP para modelado 3D especializado y gestión de catálogos/familias:
    /// Albañilería (Ladrillos/Pegas), Enchapes & Pisos, Estudio Modular .RFA,
    /// In-Situ a Cargable, Steel Decks y Sistema de Riego.
    /// </summary>
    public static class McpModelingTools
    {
        private static readonly Dictionary<string, Func<UIDocument, Document, JObject, JObject>> Handlers = new()
        {
            ["revit_manage_brick_families"] = ManageBrickFamilies,
            ["revit_convertir_muros_ladrillos"] = ConvertirMurosALadrillos,
            ["revit_manage_tile_families"] = ManageTileFamilies,
            ["revit_modular_family_studio"] = ModularFamilyStudio,
            ["revit_convert_inplace_to_family"] = ConvertInPlaceToFamily,
            ["revit_manage_steeldeck_families"] = ManageSteelDeckFamilies,
            ["revit_convertir_steel_deck"] = ConvertirSteelDeck,
            ["revit_generate_irrigation_system"] = GenerateIrrigationSystem
        };

        public static bool Handles(string toolName) => Handlers.ContainsKey(toolName);

        public static JObject Execute(UIDocument uidoc, Document doc, string toolName, JObject args)
            => Handlers[toolName](uidoc, doc, args);

        public static JArray Manifest()
        {
            return JArray.Parse(@"[
              {
                ""name"": ""revit_manage_brick_families"",
                ""description"": ""Gestiona familias y tipos de Ladrillos y Pegas de mortero (PegaH/PegaV) en Revit y en el catálogo BricksDB.json: listar, duplicar/crear tipo con dimensiones en cm, eliminar o exportar .rfa."",
                ""inputSchema"": {
                  ""type"": ""object"",
                  ""properties"": {
                    ""action"": { ""type"": ""string"", ""enum"": [""list"", ""duplicate_type"", ""delete_type"", ""export_rfa""] },
                    ""family_name"": { ""type"": ""string"", ""description"": ""Nombre de la familia en Revit (ej. Ladrillo, PegaH, PegaV)."" },
                    ""source_type_name"": { ""type"": ""string"", ""description"": ""Nombre del tipo origen a duplicar/exportar/eliminar."" },
                    ""new_type_name"": { ""type"": ""string"", ""description"": ""Nombre del nuevo tipo a crear."" },
                    ""length_cm"": { ""type"": ""number"", ""description"": ""Largo en cm."" },
                    ""height_cm"": { ""type"": ""number"", ""description"": ""Alto en cm."" },
                    ""width_cm"": { ""type"": ""number"", ""description"": ""Ancho/espesor en cm."" },
                    ""output_dir"": { ""type"": ""string"", ""description"": ""Carpeta destino para export_rfa."" }
                  },
                  ""required"": [""action""]
                }
              },
              {
                ""name"": ""revit_convertir_muros_ladrillos"",
                ""description"": ""Convierte muros de Revit (por IDs o selección actual) en hiladas de ladrillos 3D (usando la familia de ladrillo cargada o DirectShape) con patrón running/stack, junta en cm y cálculo de aberturas."",
                ""inputSchema"": {
                  ""type"": ""object"",
                  ""properties"": {
                    ""wall_ids"": { ""type"": ""array"", ""items"": { ""type"": ""integer"" }, ""description"": ""IDs de muros a convertir; si se omite usa la selección activa."" },
                    ""brick_symbol_id"": { ""type"": ""integer"", ""description"": ""ElementId opcional del FamilySymbol de ladrillo."" },
                    ""brick_type_name"": { ""type"": ""string"", ""description"": ""Nombre del tipo de ladrillo si no se pasa ID."" },
                    ""length_cm"": { ""type"": ""number"", ""description"": ""Largo del ladrillo en cm (default 24)."" },
                    ""height_cm"": { ""type"": ""number"", ""description"": ""Alto del ladrillo en cm (default 7)."" },
                    ""width_cm"": { ""type"": ""number"", ""description"": ""Ancho del ladrillo en cm (default 12)."" },
                    ""pega_cm"": { ""type"": ""number"", ""description"": ""Espesor de junta/pega en cm (default 1.5)."" },
                    ""pattern"": { ""type"": ""string"", ""enum"": [""running"", ""stack""], ""description"": ""Aparejo de hiladas (default running)."" }
                  }
                }
              },
              {
                ""name"": ""revit_manage_tile_families"",
                ""description"": ""Gestiona familias y tipos de Baldosas y Pegas de piso en Revit y TilesDB.json: listar, duplicar/crear tipo con dimensiones en cm, eliminar o exportar .rfa."",
                ""inputSchema"": {
                  ""type"": ""object"",
                  ""properties"": {
                    ""action"": { ""type"": ""string"", ""enum"": [""list"", ""duplicate_type"", ""delete_type"", ""export_rfa""] },
                    ""family_name"": { ""type"": ""string"" },
                    ""source_type_name"": { ""type"": ""string"" },
                    ""new_type_name"": { ""type"": ""string"" },
                    ""length_cm"": { ""type"": ""number"" },
                    ""width_cm"": { ""type"": ""number"" },
                    ""thickness_cm"": { ""type"": ""number"" },
                    ""output_dir"": { ""type"": ""string"" }
                  },
                  ""required"": [""action""]
                }
              },
              {
                ""name"": ""revit_modular_family_studio"",
                ""description"": ""Estudio de Familias Modulares (0,0,0): crea y carga familias .rfa paramétricas (TejaCubierta, ZocaloPerimetral, BaldosaEnchape, JuntaPega, CieloRasoListon, CaballeteCumbrera) e instancia tejas sobre cubiertas o zócalos sobre pisos."",
                ""inputSchema"": {
                  ""type"": ""object"",
                  ""properties"": {
                    ""action"": { ""type"": ""string"", ""enum"": [""create_modular_family"", ""place_roof_tiles"", ""place_skirting""] },
                    ""category"": { ""type"": ""string"", ""enum"": [""TejaCubierta"", ""ZocaloPerimetral"", ""BaldosaEnchape"", ""JuntaPega"", ""CieloRasoListon"", ""CaballeteCumbrera""] },
                    ""family_name"": { ""type"": ""string"" },
                    ""type_name"": { ""type"": ""string"" },
                    ""subtype"": { ""type"": ""string"" },
                    ""length_cm"": { ""type"": ""number"" },
                    ""width_cm"": { ""type"": ""number"" },
                    ""thickness_cm"": { ""type"": ""number"" },
                    ""wave_height_cm"": { ""type"": ""number"" },
                    ""overlap_u_cm"": { ""type"": ""number"" },
                    ""overlap_v_cm"": { ""type"": ""number"" },
                    ""bevel_mm"": { ""type"": ""number"" },
                    ""material_name"": { ""type"": ""string"" },
                    ""output_dir"": { ""type"": ""string"" },
                    ""host_id"": { ""type"": ""integer"", ""description"": ""ID de Cubierta o Piso para place_roof_tiles o place_skirting."" },
                    ""symbol_id"": { ""type"": ""integer"", ""description"": ""ID del FamilySymbol modular a instanciar."" }
                  },
                  ""required"": [""action""]
                }
              },
              {
                ""name"": ""revit_convert_inplace_to_family"",
                ""description"": ""Audita familias In-Situ (IsInPlace) en el modelo y las convierte en familias cargables (.rfa) con origen normalizado en (0,0,0), con reemplazo opcional en el modelo."",
                ""inputSchema"": {
                  ""type"": ""object"",
                  ""properties"": {
                    ""action"": { ""type"": ""string"", ""enum"": [""list"", ""convert""] },
                    ""instance_id"": { ""type"": ""integer"", ""description"": ""ElementId de la instancia In-Situ a convertir."" },
                    ""new_family_name"": { ""type"": ""string"" },
                    ""new_type_name"": { ""type"": ""string"" },
                    ""material_name"": { ""type"": ""string"" },
                    ""replace_in_model"": { ""type"": ""boolean"", ""description"": ""Si es true, reemplaza la instancia In-Situ en su ubicación original."" }
                  },
                  ""required"": [""action""]
                }
              },
              {
                ""name"": ""revit_manage_steeldeck_families"",
                ""description"": ""Gestiona el catálogo de perfiles Steel Deck (SteelDecksDB.json) y tipos asociados en el proyecto."",
                ""inputSchema"": {
                  ""type"": ""object"",
                  ""properties"": {
                    ""action"": { ""type"": ""string"", ""enum"": [""list"", ""create_or_update"", ""delete""] },
                    ""name"": { ""type"": ""string"" },
                    ""gauge"": { ""type"": ""string"" },
                    ""rib_height_cm"": { ""type"": ""number"" },
                    ""pitch_cm"": { ""type"": ""number"" },
                    ""crest_width_cm"": { ""type"": ""number"" },
                    ""valley_width_cm"": { ""type"": ""number"" },
                    ""sheet_thickness_mm"": { ""type"": ""number"" }
                  },
                  ""required"": [""action""]
                }
              },
              {
                ""name"": ""revit_convertir_steel_deck"",
                ""description"": ""Modela lámina grecada Steel Deck y losa de compresión de concreto en 3D sobre suelos seleccionados o indicados por ID, aplicando parámetros de medición."",
                ""inputSchema"": {
                  ""type"": ""object"",
                  ""properties"": {
                    ""floor_ids"": { ""type"": ""array"", ""items"": { ""type"": ""integer"" } },
                    ""deck_name"": { ""type"": ""string"", ""description"": ""Nombre del perfil en SteelDecksDB.json (usa el primero si se omite)."" },
                    ""rib_height_cm"": { ""type"": ""number"" },
                    ""pitch_cm"": { ""type"": ""number"" },
                    ""concrete_topping_cm"": { ""type"": ""number"", ""description"": ""Espesor de losa de compresión encima de la cresta (default 5 cm)."" },
                    ""angle_deg"": { ""type"": ""number"", ""description"": ""Orientación de grecas en grados (0, 45, 90)."" },
                    ""generate_deck"": { ""type"": ""boolean"" },
                    ""generate_concrete"": { ""type"": ""boolean"" },
                    ""steel_material"": { ""type"": ""string"" },
                    ""concrete_material"": { ""type"": ""string"" }
                  }
                }
              },
              {
                ""name"": ""revit_generate_irrigation_system"",
                ""description"": ""Lista familias de riego disponibles (FamiliasRiego / modelo) o genera tramos de tubería y aspersores de riego en Revit a partir de coordenadas JSON."",
                ""inputSchema"": {
                  ""type"": ""object"",
                  ""properties"": {
                    ""action"": { ""type"": ""string"", ""enum"": [""list_families"", ""generate_from_json""] },
                    ""level_name"": { ""type"": ""string"" },
                    ""pipes"": {
                      ""type"": ""array"",
                      ""items"": {
                        ""type"": ""object"",
                        ""properties"": {
                          ""x1_m"": { ""type"": ""number"" }, ""y1_m"": { ""type"": ""number"" }, ""z1_m"": { ""type"": ""number"" },
                          ""x2_m"": { ""type"": ""number"" }, ""y2_m"": { ""type"": ""number"" }, ""z2_m"": { ""type"": ""number"" },
                          ""diameter_mm"": { ""type"": ""number"" }
                        }
                      }
                    },
                    ""sprinklers"": {
                      ""type"": ""array"",
                      ""items"": {
                        ""type"": ""object"",
                        ""properties"": {
                          ""x_m"": { ""type"": ""number"" }, ""y_m"": { ""type"": ""number"" }, ""z_m"": { ""type"": ""number"" },
                          ""family_name"": { ""type"": ""string"" }
                        }
                      }
                    }
                  },
                  ""required"": [""action""]
                }
              }
            ]");
        }

        // ------------------------------------------------------------------
        // 1. Ladrillos y Pegas / 3. Baldosas (lógica compartida de familias)
        // ------------------------------------------------------------------

        private static JObject ManageBrickFamilies(UIDocument uidoc, Document doc, JObject args)
            => ManageCatalogFamily(doc, args, "BricksDB.json", new[] { "Ladrillo", "PegaH", "PegaV", "Brick" });

        private static JObject ManageTileFamilies(UIDocument uidoc, Document doc, JObject args)
            => ManageCatalogFamily(doc, args, "TilesDB.json", new[] { "Baldosa", "Tile", "Pega", "Enchape" });

        private static JObject ManageCatalogFamily(Document doc, JObject args, string dbFileName, string[] keywords)
        {
            string action = args["action"]?.ToString()?.ToLowerInvariant() ?? "list";
            string familyName = args["family_name"]?.ToString() ?? "";
            string sourceTypeName = args["source_type_name"]?.ToString() ?? "";
            string newTypeName = args["new_type_name"]?.ToString() ?? "";

            if (action == "list")
            {
                var symbols = new FilteredElementCollector(doc)
                    .OfClass(typeof(FamilySymbol))
                    .Cast<FamilySymbol>()
                    .Where(s => keywords.Any(k => s.FamilyName.Contains(k, StringComparison.OrdinalIgnoreCase) || s.Name.Contains(k, StringComparison.OrdinalIgnoreCase)))
                    .OrderBy(s => s.FamilyName).ThenBy(s => s.Name)
                    .Select(s => new JObject
                    {
                        ["symbol_id"] = s.Id.Value,
                        ["family_id"] = s.Family.Id.Value,
                        ["family_name"] = s.FamilyName,
                        ["type_name"] = s.Name,
                        ["category"] = s.Category?.Name ?? ""
                    }).ToList();

                JToken dbJson = new JArray();
                string dbPath = ResolvePluginAssetPath(dbFileName);
                if (!string.IsNullOrEmpty(dbPath) && File.Exists(dbPath))
                {
                    try { dbJson = JToken.Parse(File.ReadAllText(dbPath)); } catch { }
                }

                return Ok(new JObject
                {
                    ["loaded_symbols_count"] = symbols.Count,
                    ["loaded_symbols"] = new JArray(symbols),
                    ["catalog_file"] = dbPath,
                    ["catalog_entries"] = dbJson
                });
            }

            if (action == "duplicate_type")
            {
                if (string.IsNullOrWhiteSpace(newTypeName))
                    return Err("Debes indicar 'new_type_name'.");

                FamilySymbol? src = FindSymbol(doc, familyName, sourceTypeName, keywords);
                if (src == null) return Err($"No se encontró el tipo origen '{sourceTypeName}' en familia '{familyName}'.");

                using Transaction tx = new Transaction(doc, $"MCP: Crear tipo {newTypeName}");
                tx.Start();
                ElementType dup = src.Duplicate(newTypeName);
                if (dup is FamilySymbol newSym)
                {
                    TrySetCmParam(newSym, new[] { "Length", "Largo", "Depth", "Profundidad" }, args["length_cm"]);
                    TrySetCmParam(newSym, new[] { "Height", "Alto" }, args["height_cm"]);
                    TrySetCmParam(newSym, new[] { "Width", "Ancho" }, args["width_cm"]);
                    TrySetCmParam(newSym, new[] { "Thickness", "Espesor" }, args["thickness_cm"]);
                }
                tx.Commit();

                return Ok(new JObject
                {
                    ["created_symbol_id"] = dup.Id.Value,
                    ["family_name"] = (dup as FamilySymbol)?.FamilyName ?? familyName,
                    ["type_name"] = dup.Name
                });
            }

            if (action == "delete_type")
            {
                FamilySymbol? src = FindSymbol(doc, familyName, sourceTypeName, keywords);
                if (src == null) return Err($"No se encontró el tipo '{sourceTypeName}'.");

                using Transaction tx = new Transaction(doc, $"MCP: Eliminar tipo {src.Name}");
                tx.Start();
                ICollection<ElementId> deleted = doc.Delete(src.Id);
                tx.Commit();
                return Ok(new JObject { ["deleted_count"] = deleted.Count, ["deleted_type"] = sourceTypeName });
            }

            if (action == "export_rfa")
            {
                FamilySymbol? src = FindSymbol(doc, familyName, sourceTypeName, keywords);
                if (src == null) return Err("No se encontró la familia a exportar.");
                string outDir = args["output_dir"]?.ToString() ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Review_Export_RFA");
                Directory.CreateDirectory(outDir);
                string rfaPath = Path.Combine(outDir, SanitizeName(src.FamilyName) + ".rfa");
                Document famDoc = doc.EditFamily(src.Family);
                famDoc.SaveAs(rfaPath, new SaveAsOptions { OverwriteExistingFile = true });
                famDoc.Close(false);
                return Ok(new JObject { ["exported_path"] = rfaPath, ["family_name"] = src.FamilyName });
            }

            return Err($"Acción '{action}' no soportada.");
        }

        // ------------------------------------------------------------------
        // 2. Convertir Muros a Ladrillos
        // ------------------------------------------------------------------

        private static JObject ConvertirMurosALadrillos(UIDocument uidoc, Document doc, JObject args)
        {
            List<Wall> walls = ResolveWalls(uidoc, doc, args["wall_ids"] as JArray);
            if (walls.Count == 0)
                return Err("No hay muros seleccionados ni se enviaron 'wall_ids' válidos.");

            double lengthCm = args["length_cm"]?.Value<double>() ?? 24.0;
            double heightCm = args["height_cm"]?.Value<double>() ?? 7.0;
            double widthCm = args["width_cm"]?.Value<double>() ?? 12.0;
            double pegaCm = args["pega_cm"]?.Value<double>() ?? 1.5;
            string pattern = args["pattern"]?.ToString()?.ToLowerInvariant() ?? "running";

            FamilySymbol? brickSymbol = null;
            if (args["brick_symbol_id"] != null)
                brickSymbol = doc.GetElement(new ElementId(args["brick_symbol_id"]!.Value<long>())) as FamilySymbol;
            else if (args["brick_type_name"] != null)
                brickSymbol = FindSymbol(doc, "", args["brick_type_name"]!.ToString(), new[] { "Ladrillo", "Brick" });

            double lFt = CmToFt(lengthCm);
            double hFt = CmToFt(heightCm);
            double wFt = CmToFt(widthCm);
            double pegaFt = CmToFt(pegaCm);
            double stepX = lFt + pegaFt;
            double stepZ = hFt + pegaFt;

            int totalBricks = 0;
            var wallResults = new JArray();

            using Transaction tx = new Transaction(doc, "MCP: Convertir Muros a Ladrillos");
            tx.Start();
            MeasurementManager.EnsureMeasurementParameters(doc);
            if (brickSymbol != null && !brickSymbol.IsActive) brickSymbol.Activate();

            ElementId wallCatId = new ElementId(BuiltInCategory.OST_Walls);

            foreach (Wall wall in walls)
            {
                if (wall.Location is not LocationCurve lc || lc.Curve is not Line line) continue;

                XYZ start = line.GetEndPoint(0);
                XYZ dir = (line.GetEndPoint(1) - start).Normalize();
                double wallLen = line.Length;
                double wallHeight = wall.get_Parameter(BuiltInParameter.WALL_USER_HEIGHT_PARAM)?.AsDouble() ?? 9.84;
                if (wallHeight <= 0.1) wallHeight = 9.84;

                // Detectar aberturas (puertas/ventanas hospedadas) para evitar colocar ladrillos dentro
                var openings = new FilteredElementCollector(doc)
                    .OfClass(typeof(FamilyInstance))
                    .Cast<FamilyInstance>()
                    .Where(fi => fi.Host?.Id == wall.Id)
                    .Select(fi => fi.get_BoundingBox(null))
                    .Where(bb => bb != null)
                    .ToList();

                int rows = Math.Max(1, (int)Math.Floor(wallHeight / stepZ));
                int wallBricks = 0;
                double angle = Math.Atan2(dir.Y, dir.X);

                for (int r = 0; r < rows; r++)
                {
                    double z = start.Z + r * stepZ;
                    double offset = (pattern == "running" && (r % 2 == 1)) ? stepX * 0.5 : 0.0;
                    for (double xDist = offset; xDist + lFt * 0.3 <= wallLen; xDist += stepX)
                    {
                        double effLen = Math.Min(lFt, wallLen - xDist);
                        if (effLen < 0.05) continue;

                        XYZ pos = start + dir * (xDist + effLen * 0.5) + new XYZ(0, 0, z + hFt * 0.5);
                        if (openings.Any(bb => pos.X >= bb!.Min.X && pos.X <= bb.Max.X && pos.Y >= bb.Min.Y && pos.Y <= bb.Max.Y && pos.Z >= bb.Min.Z && pos.Z <= bb.Max.Z))
                            continue;

                        if (brickSymbol != null && Math.Abs(effLen - lFt) < 0.02)
                        {
                            FamilyInstance fi = doc.Create.NewFamilyInstance(start + dir * xDist + new XYZ(0, 0, z), brickSymbol, StructuralType.NonStructural);
                            if (Math.Abs(angle) > 1e-6)
                                ElementTransformUtils.RotateElement(doc, fi.Id, Line.CreateBound(fi.Location is LocationPoint lp ? lp.Point : pos, (fi.Location is LocationPoint lp2 ? lp2.Point : pos) + XYZ.BasisZ), angle);
                            wallBricks++;
                        }
                        else
                        {
                            Solid box = CreateAlignedBoxSolid(start + dir * xDist + new XYZ(0, 0, z), dir, effLen, wFt, hFt);
                            DirectShape ds = DirectShape.CreateElement(doc, wallCatId);
                            ds.SetShape(new GeometryObject[] { box });
                            ds.Name = $"Ladrillo_MCP_{lengthCm}x{widthCm}x{heightCm}";
                            MeasurementManager.MeasureAndApply(ds, box, customAreaSqFt: effLen * hFt, customThicknessFt: wFt, units: 1);
                            wallBricks++;
                        }
                    }
                }

                totalBricks += wallBricks;
                wallResults.Add(new JObject { ["wall_id"] = wall.Id.Value, ["bricks_created"] = wallBricks });
            }

            tx.Commit();
            return Ok(new JObject { ["total_bricks_created"] = totalBricks, ["walls"] = wallResults });
        }

        // ------------------------------------------------------------------
        // 4. Estudio Modular .RFA
        // ------------------------------------------------------------------

        private static JObject ModularFamilyStudio(UIDocument uidoc, Document doc, JObject args)
        {
            string action = args["action"]?.ToString()?.ToLowerInvariant() ?? "";

            if (action == "create_modular_family")
            {
                string catStr = args["category"]?.ToString() ?? "TejaCubierta";
                if (!Enum.TryParse<ModularElementCategory>(catStr, true, out var cat))
                    return Err($"Categoría modular inválida: '{catStr}'.");

                var spec = new ModularFamilySpec
                {
                    Category = cat,
                    FamilyName = args["family_name"]?.ToString() ?? $"{cat}_Modular",
                    TypeName = args["type_name"]?.ToString() ?? "Estándar",
                    Subtype = args["subtype"]?.ToString() ?? "Estándar",
                    LengthCm = args["length_cm"]?.Value<double>() ?? 45.0,
                    WidthCm = args["width_cm"]?.Value<double>() ?? 22.0,
                    ThicknessCm = args["thickness_cm"]?.Value<double>() ?? 1.8,
                    WaveHeightCm = args["wave_height_cm"]?.Value<double>() ?? 6.5,
                    OverlapUCm = args["overlap_u_cm"]?.Value<double>() ?? 3.0,
                    OverlapVCm = args["overlap_v_cm"]?.Value<double>() ?? 7.0,
                    BevelMm = args["bevel_mm"]?.Value<double>() ?? 2.0,
                    MaterialName = args["material_name"]?.ToString() ?? "",
                    OutputDirectory = args["output_dir"]?.ToString() ?? ""
                };

                if (!string.IsNullOrWhiteSpace(spec.MaterialName))
                {
                    Material? mat = FindMaterialByName(doc, spec.MaterialName);
                    if (mat != null) spec.MaterialId = mat.Id;
                }

                FamilySymbol? sym = ModularFamilyStudioService.CreateAndLoadModularFamily(doc, spec, out string savedPath);
                if (sym == null) return Err("No se pudo crear y cargar la familia modular.");

                return Ok(new JObject
                {
                    ["symbol_id"] = sym.Id.Value,
                    ["family_id"] = sym.Family.Id.Value,
                    ["family_name"] = sym.FamilyName,
                    ["type_name"] = sym.Name,
                    ["saved_rfa_path"] = savedPath
                });
            }

            if (action == "place_roof_tiles")
            {
                long hostId = args["host_id"]?.Value<long>() ?? 0;
                long symbolId = args["symbol_id"]?.Value<long>() ?? 0;
                Element? host = doc.GetElement(new ElementId(hostId));
                FamilySymbol? sym = doc.GetElement(new ElementId(symbolId)) as FamilySymbol;
                if (host == null || sym == null) return Err("Debes indicar 'host_id' (Cubierta/Piso) y 'symbol_id' válidos.");

                double overlapU = args["overlap_u_cm"]?.Value<double>() ?? 3.0;
                double overlapV = args["overlap_v_cm"]?.Value<double>() ?? 7.0;
                ElementId matId = FindMaterialByName(doc, args["material_name"]?.ToString() ?? "")?.Id ?? ElementId.InvalidElementId;

                int placed = ModularFamilyStudioService.InstantiateRoofTilesOnHost(doc, host, sym, overlapU, overlapV, matId);
                return Ok(new JObject { ["placed_tiles"] = placed, ["host_id"] = hostId });
            }

            if (action == "place_skirting")
            {
                long hostId = args["host_id"]?.Value<long>() ?? 0;
                long symbolId = args["symbol_id"]?.Value<long>() ?? 0;
                Floor? floor = doc.GetElement(new ElementId(hostId)) as Floor;
                FamilySymbol? sym = doc.GetElement(new ElementId(symbolId)) as FamilySymbol;
                if (floor == null || sym == null) return Err("Debes indicar 'host_id' (Floor) y 'symbol_id' válidos.");

                ElementId matId = FindMaterialByName(doc, args["material_name"]?.ToString() ?? "")?.Id ?? ElementId.InvalidElementId;
                int placed = ModularFamilyStudioService.InstantiateSkirtingOnFloor(doc, floor, sym, matId);
                return Ok(new JObject { ["placed_skirting_segments"] = placed, ["floor_id"] = hostId });
            }

            return Err($"Acción '{action}' no soportada.");
        }

        // ------------------------------------------------------------------
        // 5. In-Situ a Cargable
        // ------------------------------------------------------------------

        private static JObject ConvertInPlaceToFamily(UIDocument uidoc, Document doc, JObject args)
        {
            string action = args["action"]?.ToString()?.ToLowerInvariant() ?? "list";
            List<InPlaceFamilyItem> items = ModularFamilyStudioService.GetInPlaceFamilies(doc);

            if (action == "list")
            {
                var arr = new JArray(items.Select(i => new JObject
                {
                    ["instance_id"] = i.InstanceId.Value,
                    ["family_id"] = i.FamilyId.Value,
                    ["family_name"] = i.FamilyName,
                    ["type_name"] = i.TypeName,
                    ["category"] = i.CategoryName,
                    ["length_cm"] = Math.Round(i.LengthCm, 2),
                    ["width_cm"] = Math.Round(i.WidthCm, 2),
                    ["height_cm"] = Math.Round(i.HeightCm, 2),
                    ["volume_m3"] = Math.Round(i.VolumeM3, 4),
                    ["solid_count"] = i.SolidCount
                }));
                return Ok(new JObject { ["count"] = arr.Count, ["inplace_families"] = arr });
            }

            if (action == "convert")
            {
                long instId = args["instance_id"]?.Value<long>() ?? 0;
                InPlaceFamilyItem? target = items.FirstOrDefault(x => x.InstanceId.Value == instId);
                if (target == null) return Err($"No se encontró familia In-Situ con instance_id={instId}.");

                string newFam = args["new_family_name"]?.ToString() ?? (target.FamilyName + "_Cargable");
                string newType = args["new_type_name"]?.ToString() ?? "Estándar";
                bool replace = args["replace_in_model"]?.Value<bool>() ?? false;
                ElementId matId = FindMaterialByName(doc, args["material_name"]?.ToString() ?? "")?.Id ?? ElementId.InvalidElementId;

                FamilySymbol? sym = ModularFamilyStudioService.ConvertInPlaceToLoadableFamily(
                    doc, target, newFam, newType, matId, replace, out string rfaPath, out FamilyInstance? placed);

                if (sym == null) return Err("No se pudo convertir la familia In-Situ a cargable.");

                return Ok(new JObject
                {
                    ["converted_symbol_id"] = sym.Id.Value,
                    ["family_name"] = sym.FamilyName,
                    ["saved_rfa_path"] = rfaPath,
                    ["replaced_instance_id"] = placed?.Id.Value ?? 0
                });
            }

            return Err($"Acción '{action}' no soportada.");
        }

        // ------------------------------------------------------------------
        // 6. Perfiles Steel Deck (SteelDecksDB.json)
        // ------------------------------------------------------------------

        private static JObject ManageSteelDeckFamilies(UIDocument uidoc, Document doc, JObject args)
        {
            string action = args["action"]?.ToString()?.ToLowerInvariant() ?? "list";
            string dbPath = ResolvePluginAssetPath("SteelDecksDB.json");
            JArray decks = !string.IsNullOrEmpty(dbPath) && File.Exists(dbPath)
                ? JArray.Parse(File.ReadAllText(dbPath))
                : new JArray();

            if (action == "list")
            {
                return Ok(new JObject { ["count"] = decks.Count, ["catalog_path"] = dbPath, ["profiles"] = decks });
            }

            string name = args["name"]?.ToString() ?? "";
            if (string.IsNullOrWhiteSpace(name)) return Err("Debes indicar 'name' del perfil Steel Deck.");

            if (action == "create_or_update")
            {
                JObject? existing = decks.OfType<JObject>().FirstOrDefault(d => string.Equals(d["Name"]?.ToString(), name, StringComparison.OrdinalIgnoreCase));
                bool isNew = existing == null;
                existing ??= new JObject { ["Name"] = name };

                if (args["gauge"] != null) existing["Gauge"] = args["gauge"]!.ToString();
                if (args["rib_height_cm"] != null) existing["RibHeightCm"] = args["rib_height_cm"]!.Value<double>();
                if (args["pitch_cm"] != null) existing["PitchCm"] = args["pitch_cm"]!.Value<double>();
                if (args["crest_width_cm"] != null) existing["CrestWidthCm"] = args["crest_width_cm"]!.Value<double>();
                if (args["valley_width_cm"] != null) existing["ValleyWidthCm"] = args["valley_width_cm"]!.Value<double>();
                if (args["sheet_thickness_mm"] != null) existing["SheetThicknessMm"] = args["sheet_thickness_mm"]!.Value<double>();

                if (isNew) decks.Add(existing);
                if (!string.IsNullOrEmpty(dbPath))
                    File.WriteAllText(dbPath, decks.ToString(Formatting.Indented));

                return Ok(new JObject { ["created"] = isNew, ["profile"] = existing });
            }

            if (action == "delete")
            {
                JObject? existing = decks.OfType<JObject>().FirstOrDefault(d => string.Equals(d["Name"]?.ToString(), name, StringComparison.OrdinalIgnoreCase));
                if (existing == null) return Err($"No se encontró el perfil '{name}'.");
                decks.Remove(existing);
                if (!string.IsNullOrEmpty(dbPath))
                    File.WriteAllText(dbPath, decks.ToString(Formatting.Indented));
                return Ok(new JObject { ["deleted"] = name });
            }

            return Err($"Acción '{action}' no soportada.");
        }

        // ------------------------------------------------------------------
        // 7. Modelador Steel Deck 3D
        // ------------------------------------------------------------------

        private static JObject ConvertirSteelDeck(UIDocument uidoc, Document doc, JObject args)
        {
            List<Floor> floors = ResolveFloors(uidoc, doc, args["floor_ids"] as JArray);
            if (floors.Count == 0)
                return Err("No hay pisos seleccionados ni se enviaron 'floor_ids' válidos.");

            double ribCm = args["rib_height_cm"]?.Value<double>() ?? 5.0;
            double pitchCm = args["pitch_cm"]?.Value<double>() ?? 30.0;
            double toppingCm = args["concrete_topping_cm"]?.Value<double>() ?? 5.0;
            double angleDeg = args["angle_deg"]?.Value<double>() ?? 0.0;
            bool genDeck = args["generate_deck"]?.Value<bool>() ?? true;
            bool genConcrete = args["generate_concrete"]?.Value<bool>() ?? true;
            string deckName = args["deck_name"]?.ToString() ?? "SteelDeck_MCP";

            ElementId steelMatId = FindMaterialByName(doc, args["steel_material"]?.ToString() ?? "")?.Id ?? ElementId.InvalidElementId;
            ElementId concreteMatId = FindMaterialByName(doc, args["concrete_material"]?.ToString() ?? "")?.Id ?? ElementId.InvalidElementId;

            int createdDecks = 0, createdConcretes = 0;
            ElementId floorCatId = new ElementId(BuiltInCategory.OST_Floors);

            using Transaction tx = new Transaction(doc, "MCP: Modelar Steel Deck");
            tx.Start();
            MeasurementManager.EnsureMeasurementParameters(doc);

            double ribFt = CmToFt(ribCm);
            double toppingFt = CmToFt(toppingCm);

            foreach (Floor floor in floors)
            {
                Reference? topRef = HostObjectUtils.GetTopFaces(floor).FirstOrDefault();
                if (topRef == null) continue;
                if (floor.GetGeometryObjectFromReference(topRef) is not PlanarFace topFace) continue;

                IList<CurveLoop> loops = topFace.GetEdgesAsCurveLoops();
                if (loops.Count == 0) continue;

                double areaSqFt = topFace.Area;
                if (genDeck)
                {
                    Solid deckSolid = GeometryCreationUtilities.CreateExtrusionGeometry(loops, XYZ.BasisZ, ribFt);
                    DirectShape ds = DirectShape.CreateElement(doc, floorCatId);
                    ds.SetShape(new GeometryObject[] { deckSolid });
                    ds.Name = $"Lámina Steel Deck - {deckName} ({angleDeg}°)";
                    ds.get_Parameter(BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS)?.Set("STEELDECK-LAMINA");
                    ds.get_Parameter(BuiltInParameter.ALL_MODEL_DESCRIPTION)?.Set($"Paso {pitchCm}cm | Altura {ribCm}cm | Ángulo {angleDeg}°");
                    if (steelMatId != ElementId.InvalidElementId)
                        ds.get_Parameter(BuiltInParameter.MATERIAL_ID_PARAM)?.Set(steelMatId);
                    MeasurementManager.MeasureAndApply(ds, deckSolid, customAreaSqFt: areaSqFt, customThicknessFt: ribFt, units: 1);
                    createdDecks++;
                }

                if (genConcrete && toppingFt > 0.005)
                {
                    Transform up = Transform.CreateTranslation(new XYZ(0, 0, ribFt));
                    var shiftedLoops = loops.Select(l => CurveLoop.CreateViaTransform(l, up)).ToList();
                    Solid concSolid = GeometryCreationUtilities.CreateExtrusionGeometry(shiftedLoops, XYZ.BasisZ, toppingFt);
                    DirectShape dsC = DirectShape.CreateElement(doc, floorCatId);
                    dsC.SetShape(new GeometryObject[] { concSolid });
                    dsC.Name = $"Concreto (Capa de Compresión) - {deckName}";
                    dsC.get_Parameter(BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS)?.Set("STEELDECK-CONCRETO");
                    if (concreteMatId != ElementId.InvalidElementId)
                        dsC.get_Parameter(BuiltInParameter.MATERIAL_ID_PARAM)?.Set(concreteMatId);
                    MeasurementManager.MeasureAndApply(dsC, concSolid, customAreaSqFt: areaSqFt, customThicknessFt: toppingFt, units: 1);
                    createdConcretes++;
                }
            }

            tx.Commit();
            return Ok(new JObject
            {
                ["created_deck_elements"] = createdDecks,
                ["created_concrete_elements"] = createdConcretes,
                ["processed_floors"] = floors.Count
            });
        }

        // ------------------------------------------------------------------
        // 8. Sistema de Riego
        // ------------------------------------------------------------------

        private static JObject GenerateIrrigationSystem(UIDocument uidoc, Document doc, JObject args)
        {
            string action = args["action"]?.ToString()?.ToLowerInvariant() ?? "list_families";

            if (action == "list_families")
            {
                string riegoFolder = ResolvePluginAssetPath("FamiliasRiego");
                var files = !string.IsNullOrEmpty(riegoFolder) && Directory.Exists(riegoFolder)
                    ? Directory.GetFiles(riegoFolder, "*.rfa", SearchOption.AllDirectories).Select(Path.GetFileName).ToList()
                    : new List<string?>();

                var loaded = new FilteredElementCollector(doc)
                    .OfClass(typeof(FamilySymbol))
                    .Cast<FamilySymbol>()
                    .Where(s => s.Category?.BuiltInCategory is BuiltInCategory.OST_Sprinklers or BuiltInCategory.OST_PipeAccessory or BuiltInCategory.OST_PipeFitting or BuiltInCategory.OST_PlumbingFixtures)
                    .Select(s => new JObject { ["symbol_id"] = s.Id.Value, ["family_name"] = s.FamilyName, ["type_name"] = s.Name })
                    .Take(50).ToList();

                return Ok(new JObject
                {
                    ["rfa_folder"] = riegoFolder,
                    ["available_rfa_files"] = new JArray(files),
                    ["loaded_symbols"] = new JArray(loaded)
                });
            }

            if (action == "generate_from_json")
            {
                string levelName = args["level_name"]?.ToString() ?? "";
                Level? level = new FilteredElementCollector(doc).OfClass(typeof(Level)).Cast<Level>()
                    .FirstOrDefault(l => string.IsNullOrEmpty(levelName) || l.Name.Equals(levelName, StringComparison.OrdinalIgnoreCase));
                if (level == null) return Err("No se encontró un nivel válido.");

                PipeType? pipeType = new FilteredElementCollector(doc).OfClass(typeof(PipeType)).Cast<PipeType>().FirstOrDefault();
                PipingSystemType? sysType = new FilteredElementCollector(doc).OfClass(typeof(PipingSystemType)).Cast<PipingSystemType>().FirstOrDefault();
                if (pipeType == null || sysType == null) return Err("El modelo no tiene PipeType o PipingSystemType cargados.");

                int pipesCreated = 0, sprinklersPlaced = 0;
                using Transaction tx = new Transaction(doc, "MCP: Generar Sistema de Riego");
                tx.Start();

                if (args["pipes"] is JArray pipesArr)
                {
                    foreach (JObject p in pipesArr.OfType<JObject>())
                    {
                        XYZ p1 = new XYZ(MToFt(p["x1_m"]?.Value<double>() ?? 0), MToFt(p["y1_m"]?.Value<double>() ?? 0), level.Elevation + MToFt(p["z1_m"]?.Value<double>() ?? 0));
                        XYZ p2 = new XYZ(MToFt(p["x2_m"]?.Value<double>() ?? 1), MToFt(p["y2_m"]?.Value<double>() ?? 0), level.Elevation + MToFt(p["z2_m"]?.Value<double>() ?? 0));
                        if (p1.DistanceTo(p2) < 0.01) continue;
                        Pipe pipe = Pipe.Create(doc, sysType.Id, pipeType.Id, level.Id, p1, p2);
                        double diamMm = p["diameter_mm"]?.Value<double>() ?? 25.0;
                        pipe.get_Parameter(BuiltInParameter.RBS_PIPE_DIAMETER_PARAM)?.Set(diamMm / 304.8);
                        pipesCreated++;
                    }
                }

                if (args["sprinklers"] is JArray sprArr)
                {
                    foreach (JObject s in sprArr.OfType<JObject>())
                    {
                        string famName = s["family_name"]?.ToString() ?? "";
                        FamilySymbol? sym = new FilteredElementCollector(doc).OfClass(typeof(FamilySymbol)).Cast<FamilySymbol>()
                            .FirstOrDefault(fs => string.IsNullOrEmpty(famName)
                                ? fs.Category?.BuiltInCategory == BuiltInCategory.OST_Sprinklers
                                : fs.FamilyName.Contains(famName, StringComparison.OrdinalIgnoreCase));
                        if (sym == null) continue;
                        if (!sym.IsActive) sym.Activate();
                        XYZ pt = new XYZ(MToFt(s["x_m"]?.Value<double>() ?? 0), MToFt(s["y_m"]?.Value<double>() ?? 0), level.Elevation + MToFt(s["z_m"]?.Value<double>() ?? 0));
                        doc.Create.NewFamilyInstance(pt, sym, level, StructuralType.NonStructural);
                        sprinklersPlaced++;
                    }
                }

                tx.Commit();
                return Ok(new JObject { ["pipes_created"] = pipesCreated, ["sprinklers_placed"] = sprinklersPlaced });
            }

            return Err($"Acción '{action}' no soportada.");
        }

        // ------------------------------------------------------------------
        // Helpers
        // ------------------------------------------------------------------

        private static double CmToFt(double cm) => (cm / 100.0) * 3.280839895;
        private static double MToFt(double m) => m * 3.280839895;

        private static FamilySymbol? FindSymbol(Document doc, string familyName, string typeName, string[] keywords)
        {
            return new FilteredElementCollector(doc)
                .OfClass(typeof(FamilySymbol))
                .Cast<FamilySymbol>()
                .FirstOrDefault(s =>
                    (string.IsNullOrWhiteSpace(familyName) || s.FamilyName.Equals(familyName, StringComparison.OrdinalIgnoreCase)) &&
                    (string.IsNullOrWhiteSpace(typeName) || s.Name.Equals(typeName, StringComparison.OrdinalIgnoreCase)) &&
                    ( !string.IsNullOrWhiteSpace(familyName) || keywords.Any(k => s.FamilyName.Contains(k, StringComparison.OrdinalIgnoreCase) || s.Name.Contains(k, StringComparison.OrdinalIgnoreCase))));
        }

        private static void TrySetCmParam(Element elem, string[] names, JToken? valToken)
        {
            if (valToken == null || valToken.Type == JTokenType.Null) return;
            double ft = CmToFt(valToken.Value<double>());
            foreach (string n in names)
            {
                Parameter? p = elem.LookupParameter(n);
                if (p != null && !p.IsReadOnly && p.StorageType == StorageType.Double)
                {
                    p.Set(ft);
                    return;
                }
            }
        }

        private static List<Wall> ResolveWalls(UIDocument uidoc, Document doc, JArray? ids)
        {
            if (ids != null && ids.Count > 0)
                return ids.Select(t => doc.GetElement(new ElementId(t.Value<long>()))).OfType<Wall>().ToList();
            return uidoc.Selection.GetElementIds().Select(id => doc.GetElement(id)).OfType<Wall>().ToList();
        }

        private static List<Floor> ResolveFloors(UIDocument uidoc, Document doc, JArray? ids)
        {
            if (ids != null && ids.Count > 0)
                return ids.Select(t => doc.GetElement(new ElementId(t.Value<long>()))).OfType<Floor>().ToList();
            return uidoc.Selection.GetElementIds().Select(id => doc.GetElement(id)).OfType<Floor>().ToList();
        }

        private static Material? FindMaterialByName(Document doc, string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return null;
            return new FilteredElementCollector(doc).OfClass(typeof(Material)).Cast<Material>()
                .FirstOrDefault(m => m.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        }

        private static Solid CreateAlignedBoxSolid(XYZ origin, XYZ dir, double lengthFt, double widthFt, double heightFt)
        {
            XYZ perp = new XYZ(-dir.Y, dir.X, 0) * (widthFt * 0.5);
            XYZ p0 = origin - perp;
            XYZ p1 = p0 + dir * lengthFt;
            XYZ p2 = p1 + perp * 2.0;
            XYZ p3 = p0 + perp * 2.0;
            CurveLoop loop = new CurveLoop();
            loop.Append(Line.CreateBound(p0, p1));
            loop.Append(Line.CreateBound(p1, p2));
            loop.Append(Line.CreateBound(p2, p3));
            loop.Append(Line.CreateBound(p3, p0));
            return GeometryCreationUtilities.CreateExtrusionGeometry(new[] { loop }, XYZ.BasisZ, heightFt);
        }

        private static string ResolvePluginAssetPath(string relativeName)
        {
            string? asmDir = Path.GetDirectoryName(typeof(McpModelingTools).Assembly.Location);
            foreach (string dir in new[] {
                asmDir ?? "",
                @"G:\Mi unidad\git\reviewPlugIn\Assets\Data",
                @"G:\Mi unidad\git\reviewPlugIn\Assets\FamiliasBase",
                @"G:\Mi unidad\git\reviewPlugIn"
            })
            {
                if (string.IsNullOrEmpty(dir)) continue;
                string candidate = Path.Combine(dir, relativeName);
                if (File.Exists(candidate) || Directory.Exists(candidate)) return candidate;
            }
            return Path.Combine(@"G:\Mi unidad\git\reviewPlugIn\Assets\Data", relativeName);
        }

        private static string SanitizeName(string name)
        {
            foreach (char c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
            return name;
        }

        private static JObject Ok(JObject payload) { payload["status"] = "success"; return payload; }
        private static JObject Err(string msg) => new JObject { ["status"] = "error", ["error"] = msg };
    }
}
