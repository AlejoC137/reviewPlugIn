using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Newtonsoft.Json;
using RevitToSupabasePlugin.Models;

namespace RevitToSupabasePlugin.Services
{
    /// <summary>
    /// Servicio de persistencia local de filtros guardados (Named Filters en formato JSON),
    /// equivalente a la memoria de filtros nombrados del comando FILTER de AutoCAD.
    /// </summary>
    public static class SmartFilterPresetService
    {
        public static string PresetsDirectory
        {
            get
            {
                string dir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    "ARCA_REVIEW",
                    "SmartSelectionFilters");
                Directory.CreateDirectory(dir);
                return dir;
            }
        }

        private static readonly JsonSerializerSettings JsonSettings = new JsonSerializerSettings
        {
            Formatting = Formatting.Indented,
            NullValueHandling = NullValueHandling.Include
        };

        public static List<SavedFilterPresetItem> LoadAllPresets()
        {
            var results = new List<SavedFilterPresetItem>();
            try
            {
                string dir = PresetsDirectory;
                if (!Directory.Exists(dir)) return results;

                foreach (string file in Directory.GetFiles(dir, "*.json").OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
                {
                    try
                    {
                        string json = File.ReadAllText(file, Encoding.UTF8);
                        var ruleSet = JsonConvert.DeserializeObject<SmartFilterRuleSet>(json, JsonSettings);
                        if (ruleSet == null) continue;

                        string name = !string.IsNullOrWhiteSpace(ruleSet.Name)
                            ? ruleSet.Name.Trim()
                            : Path.GetFileNameWithoutExtension(file);

                        ruleSet.Name = name;
                        results.Add(new SavedFilterPresetItem
                        {
                            Name = name,
                            FilePath = file,
                            RuleSet = ruleSet
                        });
                    }
                    catch
                    {
                        // Ignorar archivos JSON corruptos sin bloquear la carga del resto
                    }
                }
            }
            catch
            {
                // Retornar lista parcial
            }

            return results.OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase).ToList();
        }

        public static SavedFilterPresetItem SavePreset(string presetName, SmartFilterRuleSet ruleSet)
        {
            if (string.IsNullOrWhiteSpace(presetName))
                throw new ArgumentException("El nombre del filtro no puede estar vacío.", nameof(presetName));

            string cleanName = presetName.Trim();
            ruleSet.Name = cleanName;
            ruleSet.UpdatedAt = DateTime.Now;

            string safeFileName = SanitizeFileName(cleanName) + ".json";
            string fullPath = Path.Combine(PresetsDirectory, safeFileName);

            string json = JsonConvert.SerializeObject(ruleSet, JsonSettings);
            File.WriteAllText(fullPath, json, new UTF8Encoding(false));

            return new SavedFilterPresetItem
            {
                Name = cleanName,
                FilePath = fullPath,
                RuleSet = ruleSet
            };
        }

        public static bool DeletePreset(SavedFilterPresetItem preset)
        {
            if (preset == null || string.IsNullOrWhiteSpace(preset.FilePath))
                return false;

            if (File.Exists(preset.FilePath))
            {
                File.Delete(preset.FilePath);
                return true;
            }
            return false;
        }

        public static void ExportRuleSetToFile(string filePath, SmartFilterRuleSet ruleSet)
        {
            ruleSet.UpdatedAt = DateTime.Now;
            string json = JsonConvert.SerializeObject(ruleSet, JsonSettings);
            File.WriteAllText(filePath, json, new UTF8Encoding(false));
        }

        public static SmartFilterRuleSet ImportRuleSetFromFile(string filePath)
        {
            string json = File.ReadAllText(filePath, Encoding.UTF8);
            var ruleSet = JsonConvert.DeserializeObject<SmartFilterRuleSet>(json, JsonSettings);
            if (ruleSet == null)
                throw new InvalidDataException("El archivo JSON no contiene una definición válida de Smart Selection Filter.");

            ruleSet.Conditions ??= new List<SmartFilterCondition>();
            if (string.IsNullOrWhiteSpace(ruleSet.Name))
                ruleSet.Name = Path.GetFileNameWithoutExtension(filePath);
            if (string.IsNullOrWhiteSpace(ruleSet.Scope))
                ruleSet.Scope = SmartFilterConstants.ScopeActiveView;
            if (string.IsNullOrWhiteSpace(ruleSet.RootOperator))
                ruleSet.RootOperator = SmartFilterConstants.LogicAnd;

            return ruleSet;
        }

        public static string SerializeRuleSet(SmartFilterRuleSet ruleSet)
        {
            return JsonConvert.SerializeObject(ruleSet, JsonSettings);
        }

        private static string SanitizeFileName(string name)
        {
            var invalid = Path.GetInvalidFileNameChars();
            var sb = new StringBuilder(name.Length);
            foreach (char c in name)
            {
                sb.Append(invalid.Contains(c) ? '_' : c);
            }
            string result = sb.ToString().Trim().TrimEnd('.');
            return string.IsNullOrWhiteSpace(result) ? "Filtro_Guardado" : result;
        }
    }
}
