using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using Autodesk.Revit.DB;
using RevitToSupabasePlugin.Models;

namespace RevitToSupabasePlugin.Services
{
    /// <summary>
    /// Motor de Evaluación de Reglas (Rule Engine) y extractor de propiedades de la API de Revit
    /// para el Smart Selection Filter (equivalente al comando FILTER de AutoCAD).
    /// </summary>
    public static class SmartSelectionFilterService
    {
        private const double DoubleEpsilon = 1e-6;

        /// <summary>
        /// Evalúa un conjunto de reglas sobre el alcance especificado (Vista Activa, Selección Actual o Proyecto Completo).
        /// Aplica Fast Filter (FilteredElementCollector.OfCategory / OfCategoryId) a nivel C++ cuando existe una condición
        /// de Categoría bajo lógica AND.
        /// </summary>
        public static FilterEvaluationResult Evaluate(
            Document doc,
            SmartFilterRuleSet ruleSet,
            ICollection<ElementId>? selectionSeedIds = null)
        {
            var sw = Stopwatch.StartNew();
            var result = new FilterEvaluationResult();

            if (doc == null || ruleSet == null)
            {
                sw.Stop();
                result.ElapsedMilliseconds = sw.ElapsedMilliseconds;
                return result;
            }

            var activeConditions = (ruleSet.Conditions ?? new List<SmartFilterCondition>())
                .Where(c => c != null && c.Enabled && !string.IsNullOrWhiteSpace(c.PropertyName))
                .ToList();

            result.ActiveConditionCount = activeConditions.Count;

            bool isAnd = !string.Equals(ruleSet.RootOperator, SmartFilterConstants.LogicOr, StringComparison.OrdinalIgnoreCase);

            // 1. Construir collector base según el alcance (Scope)
            FilteredElementCollector? collector = CreateBaseCollector(doc, ruleSet.Scope, selectionSeedIds, out string scopeNote);
            if (collector == null)
            {
                result.DiagnosticNote = scopeNote;
                sw.Stop();
                result.ElapsedMilliseconds = sw.ElapsedMilliseconds;
                return result;
            }

            // 2. Optimización Fast Filter (C++ API): si root_operator == AND y hay Category == X (sin NOT)
            SmartFilterCondition? fastCategoryCondition = null;
            if (isAnd && activeConditions.Count > 0)
            {
                var catEqualsConditions = activeConditions
                    .Where(c => !c.Negate
                        && string.Equals(c.PropertySource, SmartFilterConstants.SourceBuiltIn, StringComparison.OrdinalIgnoreCase)
                        && string.Equals(c.PropertyName, SmartFilterConstants.BuiltInCategory, StringComparison.OrdinalIgnoreCase)
                        && string.Equals(c.Operator, SmartFilterConstants.OpEquals, StringComparison.OrdinalIgnoreCase)
                        && !string.IsNullOrWhiteSpace(c.Value))
                    .ToList();

                if (catEqualsConditions.Count > 0)
                {
                    var firstCond = catEqualsConditions[0];
                    if (TryResolveCategory(doc, firstCond.Value, out BuiltInCategory bic, out ElementId catId, out string resolvedCatName))
                    {
                        if (bic != BuiltInCategory.INVALID)
                        {
                            collector.OfCategory(bic);
                        }
                        else if (catId != ElementId.InvalidElementId)
                        {
                            collector.OfCategoryId(catId);
                        }

                        fastCategoryCondition = firstCond;
                        result.UsedFastCategoryFilter = true;
                        result.FastFilterCategoryName = resolvedCatName;
                    }
                }
            }

            // 3. Materializar candidatos válidos (excluyendo objetos internos sin categoría seleccionable)
            var candidates = new List<Element>();
            foreach (Element elem in collector)
            {
                if (elem == null || elem.Category == null) continue;
                if (string.IsNullOrEmpty(elem.Category.Name)) continue;
                candidates.Add(elem);
            }

            result.TotalCandidatesInScope = candidates.Count;

            if (activeConditions.Count == 0)
            {
                result.DiagnosticNote = "Agrega al menos una condición activa para filtrar elementos.";
                sw.Stop();
                result.ElapsedMilliseconds = sw.ElapsedMilliseconds;
                return result;
            }

            // Condiciones restantes a evaluar en memoria
            var remainingConditions = fastCategoryCondition != null
                ? activeConditions.Where(c => !ReferenceEquals(c, fastCategoryCondition)).ToList()
                : activeConditions;

            // Cachés de lectura por pasada para máximo rendimiento
            var ctx = new EvaluationContext(doc);
            var categoryCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

            foreach (Element elem in candidates)
            {
                bool matches;
                if (remainingConditions.Count == 0)
                {
                    // La única condición ya fue evaluada por el Fast Filter C++
                    matches = true;
                }
                else if (isAnd)
                {
                    matches = true;
                    for (int i = 0; i < remainingConditions.Count; i++)
                    {
                        if (!EvaluateCondition(ctx, elem, remainingConditions[i]))
                        {
                            matches = false;
                            break;
                        }
                    }
                }
                else
                {
                    matches = false;
                    for (int i = 0; i < remainingConditions.Count; i++)
                    {
                        if (EvaluateCondition(ctx, elem, remainingConditions[i]))
                        {
                            matches = true;
                            break;
                        }
                    }
                }

                if (matches)
                {
                    result.MatchingElementIds.Add(elem.Id.Value);
                    string catName = elem.Category?.Name ?? "(Sin Categoría)";
                    categoryCounts.TryGetValue(catName, out int c);
                    categoryCounts[catName] = c + 1;
                }
            }

            result.CategoryBreakdown = categoryCounts
                .OrderByDescending(kv => kv.Value)
                .ThenBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase)
                .Select(kv => new CategoryMatchSummary { CategoryName = kv.Key, Count = kv.Value })
                .ToList();

            sw.Stop();
            result.ElapsedMilliseconds = sw.ElapsedMilliseconds;
            return result;
        }

        /// <summary>
        /// Extrae todas las propiedades Built-In, de Instancia y de Tipo de un elemento de muestra (Pick Object)
        /// para poblar el Inspector y permitir añadir reglas con doble clic.
        /// </summary>
        public static List<SamplePropertyItem> ExtractSampleProperties(Document doc, Element elem)
        {
            var items = new List<SamplePropertyItem>();
            if (doc == null || elem == null) return items;

            var ctx = new EvaluationContext(doc);

            // 1. Propiedades Built-In
            AddBuiltInSample(items, SmartFilterConstants.BuiltInCategory, GetBuiltInValue(ctx, elem, SmartFilterConstants.BuiltInCategory), SmartFilterConstants.StorageString);
            AddBuiltInSample(items, SmartFilterConstants.BuiltInFamilyName, GetBuiltInValue(ctx, elem, SmartFilterConstants.BuiltInFamilyName), SmartFilterConstants.StorageString);
            AddBuiltInSample(items, SmartFilterConstants.BuiltInTypeName, GetBuiltInValue(ctx, elem, SmartFilterConstants.BuiltInTypeName), SmartFilterConstants.StorageString);
            AddBuiltInSample(items, SmartFilterConstants.BuiltInLevel, GetBuiltInValue(ctx, elem, SmartFilterConstants.BuiltInLevel), SmartFilterConstants.StorageString);
            AddBuiltInSample(items, SmartFilterConstants.BuiltInPhaseCreated, GetBuiltInValue(ctx, elem, SmartFilterConstants.BuiltInPhaseCreated), SmartFilterConstants.StorageString);
            AddBuiltInSample(items, SmartFilterConstants.BuiltInPhaseDemolished, GetBuiltInValue(ctx, elem, SmartFilterConstants.BuiltInPhaseDemolished), SmartFilterConstants.StorageString);
            if (doc.IsWorkshared)
            {
                AddBuiltInSample(items, SmartFilterConstants.BuiltInWorkset, GetBuiltInValue(ctx, elem, SmartFilterConstants.BuiltInWorkset), SmartFilterConstants.StorageString);
            }
            AddBuiltInSample(items, SmartFilterConstants.BuiltInDesignOption, GetBuiltInValue(ctx, elem, SmartFilterConstants.BuiltInDesignOption), SmartFilterConstants.StorageString);
            AddBuiltInSample(items, SmartFilterConstants.BuiltInPinned, GetBuiltInValue(ctx, elem, SmartFilterConstants.BuiltInPinned), SmartFilterConstants.StorageString, isBoolean: true);
            AddBuiltInSample(items, SmartFilterConstants.BuiltInElementId, elem.Id.Value.ToString(CultureInfo.InvariantCulture), SmartFilterConstants.StorageInteger);

            // 2. Parámetros de Instancia
            var instanceParams = ExtractElementParameters(doc, elem, SmartFilterConstants.SourceInstanceParam);
            items.AddRange(instanceParams);

            // 3. Parámetros de Tipo
            Element? typeElem = ctx.GetElementType(elem);
            if (typeElem != null)
            {
                var typeParams = ExtractElementParameters(doc, typeElem, SmartFilterConstants.SourceTypeParam);
                items.AddRange(typeParams);
            }

            return items;
        }

        /// <summary>
        /// Descubre el catálogo de propiedades disponibles en el alcance actual (para autocompletado
        /// incluso antes de usar Pick Object).
        /// </summary>
        public static Dictionary<string, List<PropertyDescriptorItem>> DiscoverPropertiesInScope(
            Document doc,
            string scope,
            ICollection<ElementId>? selectionSeedIds = null,
            int maxElementsToSample = 350)
        {
            var catalog = new Dictionary<string, List<PropertyDescriptorItem>>(StringComparer.OrdinalIgnoreCase)
            {
                [SmartFilterConstants.SourceBuiltIn] = SmartFilterConstants.BuiltInProperties
                    .Select(bp => new PropertyDescriptorItem
                    {
                        PropertySource = SmartFilterConstants.SourceBuiltIn,
                        PropertyName = bp.Key,
                        StorageType = bp.Key == SmartFilterConstants.BuiltInElementId
                            ? SmartFilterConstants.StorageInteger
                            : SmartFilterConstants.StorageString,
                        IsBoolean = bp.Key == SmartFilterConstants.BuiltInPinned
                    })
                    .ToList(),
                [SmartFilterConstants.SourceInstanceParam] = new List<PropertyDescriptorItem>(),
                [SmartFilterConstants.SourceTypeParam] = new List<PropertyDescriptorItem>()
            };

            var collector = CreateBaseCollector(doc, scope, selectionSeedIds, out _);
            if (collector == null) return catalog;

            var instMap = new Dictionary<string, PropertyDescriptorItem>(StringComparer.OrdinalIgnoreCase);
            var typeMap = new Dictionary<string, PropertyDescriptorItem>(StringComparer.OrdinalIgnoreCase);
            var visitedTypes = new HashSet<long>();
            var perCategoryCount = new Dictionary<long, int>();

            int totalScanned = 0;
            foreach (Element elem in collector)
            {
                if (elem?.Category == null) continue;

                // Muestreo balanceado por categoría para capturar parámetros de todas las categorías visibles rápidamente
                long catId = elem.Category.Id.Value;
                perCategoryCount.TryGetValue(catId, out int countForCat);
                if (countForCat >= 15) continue;
                perCategoryCount[catId] = countForCat + 1;

                CollectParameterDescriptors(elem, SmartFilterConstants.SourceInstanceParam, instMap);

                ElementId typeId = elem.GetTypeId();
                if (typeId != ElementId.InvalidElementId && visitedTypes.Add(typeId.Value))
                {
                    Element? typeElem = doc.GetElement(typeId);
                    if (typeElem != null)
                    {
                        CollectParameterDescriptors(typeElem, SmartFilterConstants.SourceTypeParam, typeMap);
                    }
                }

                totalScanned++;
                if (totalScanned >= maxElementsToSample) break;
            }

            catalog[SmartFilterConstants.SourceInstanceParam] = instMap.Values
                .OrderBy(p => p.PropertyName, StringComparer.OrdinalIgnoreCase)
                .ToList();
            catalog[SmartFilterConstants.SourceTypeParam] = typeMap.Values
                .OrderBy(p => p.PropertyName, StringComparer.OrdinalIgnoreCase)
                .ToList();

            return catalog;
        }

        /// <summary>
        /// Obtiene valores únicos existentes en el alcance actual para autocompletar el dropdown de Valor de una regla.
        /// </summary>
        public static List<string> GetDistinctValuesForProperty(
            Document doc,
            string scope,
            ICollection<ElementId>? selectionSeedIds,
            string propertySource,
            string propertyName,
            int maxDistinct = 150)
        {
            var distinct = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (doc == null || string.IsNullOrWhiteSpace(propertyName)) return new List<string>();

            var collector = CreateBaseCollector(doc, scope, selectionSeedIds, out _);
            if (collector == null) return new List<string>();

            var ctx = new EvaluationContext(doc);

            foreach (Element elem in collector)
            {
                if (elem?.Category == null) continue;

                string? val = null;
                if (string.Equals(propertySource, SmartFilterConstants.SourceBuiltIn, StringComparison.OrdinalIgnoreCase))
                {
                    val = GetBuiltInValue(ctx, elem, propertyName);
                }
                else
                {
                    Element? target = string.Equals(propertySource, SmartFilterConstants.SourceTypeParam, StringComparison.OrdinalIgnoreCase)
                        ? ctx.GetElementType(elem)
                        : elem;

                    if (target != null)
                    {
                        Parameter? param = FindParameter(target, propertyName);
                        if (param != null && param.HasValue)
                        {
                            val = FormatParameterForFilterInput(doc, param);
                        }
                    }
                }

                if (!string.IsNullOrWhiteSpace(val))
                {
                    distinct.Add(val);
                    if (distinct.Count >= maxDistinct) break;
                }
            }

            return distinct.OrderBy(v => v, StringComparer.OrdinalIgnoreCase).ToList();
        }

        /// <summary>
        /// Cuenta elementos válidos en el alcance seleccionado (para mostrar información en los RadioButtons).
        /// </summary>
        public static int CountElementsInScope(Document doc, string scope, ICollection<ElementId>? selectionSeedIds = null)
        {
            var collector = CreateBaseCollector(doc, scope, selectionSeedIds, out _);
            if (collector == null) return 0;

            int count = 0;
            foreach (Element elem in collector)
            {
                if (elem?.Category != null && !string.IsNullOrEmpty(elem.Category.Name))
                    count++;
            }
            return count;
        }

        // =========================================================================
        // EVALUACIÓN INTERNA DE CONDICIONES
        // =========================================================================

        private static bool EvaluateCondition(EvaluationContext ctx, Element elem, SmartFilterCondition cond)
        {
            bool rawResult;

            if (string.Equals(cond.PropertySource, SmartFilterConstants.SourceBuiltIn, StringComparison.OrdinalIgnoreCase))
            {
                rawResult = EvaluateBuiltInCondition(ctx, elem, cond);
            }
            else
            {
                Element? target = string.Equals(cond.PropertySource, SmartFilterConstants.SourceTypeParam, StringComparison.OrdinalIgnoreCase)
                    ? ctx.GetElementType(elem)
                    : elem;

                Parameter? param = target != null ? FindParameter(target, cond.PropertyName) : null;
                rawResult = EvaluateParameterCondition(ctx.Doc, param, cond);
            }

            return cond.Negate ? !rawResult : rawResult;
        }

        private static bool EvaluateBuiltInCondition(EvaluationContext ctx, Element elem, SmartFilterCondition cond)
        {
            if (string.Equals(cond.PropertyName, SmartFilterConstants.BuiltInElementId, StringComparison.OrdinalIgnoreCase))
            {
                return EvaluateNumericDouble((double)elem.Id.Value, cond, null);
            }

            string actual = GetBuiltInValue(ctx, elem, cond.PropertyName);

            // Soporte bilingüe extra para Category (ej. preset en inglés "Walls" usado en Revit en español "Muros")
            if (string.Equals(cond.PropertyName, SmartFilterConstants.BuiltInCategory, StringComparison.OrdinalIgnoreCase)
                && (string.Equals(cond.Operator, SmartFilterConstants.OpEquals, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(cond.Operator, SmartFilterConstants.OpNotEquals, StringComparison.OrdinalIgnoreCase)))
            {
                bool directMatch = string.Equals(actual, cond.Value?.Trim() ?? string.Empty, StringComparison.OrdinalIgnoreCase);
                if (!directMatch && elem.Category != null && TryResolveCategory(ctx.Doc, cond.Value, out _, out ElementId targetCatId, out _))
                {
                    directMatch = elem.Category.Id == targetCatId;
                }
                return string.Equals(cond.Operator, SmartFilterConstants.OpNotEquals, StringComparison.OrdinalIgnoreCase)
                    ? !directMatch
                    : directMatch;
            }

            if (string.Equals(cond.PropertyName, SmartFilterConstants.BuiltInPinned, StringComparison.OrdinalIgnoreCase))
            {
                int actualBool = elem.Pinned ? 1 : 0;
                return EvaluateBoolean(actualBool, actual, cond);
            }

            return EvaluateText(actual, cond);
        }

        private static bool EvaluateParameterCondition(Document doc, Parameter? param, SmartFilterCondition cond)
        {
            string op = cond.Operator ?? SmartFilterConstants.OpEquals;

            if (param == null)
            {
                return string.Equals(op, SmartFilterConstants.OpIsEmpty, StringComparison.OrdinalIgnoreCase);
            }

            // Manejo unario IS_EMPTY / IS_NOT_EMPTY
            if (string.Equals(op, SmartFilterConstants.OpIsEmpty, StringComparison.OrdinalIgnoreCase))
            {
                return IsParameterEmpty(doc, param);
            }
            if (string.Equals(op, SmartFilterConstants.OpIsNotEmpty, StringComparison.OrdinalIgnoreCase))
            {
                return !IsParameterEmpty(doc, param);
            }

            if (!param.HasValue && param.StorageType != StorageType.String)
            {
                return false;
            }

            switch (param.StorageType)
            {
                case StorageType.String:
                    {
                        string actual = param.AsString() ?? string.Empty;
                        return EvaluateText(actual, cond);
                    }

                case StorageType.ElementId:
                    {
                        string actual = GetElementIdParameterDisplayText(doc, param);
                        return EvaluateText(actual, cond);
                    }

                case StorageType.Integer:
                    {
                        int actualInt = param.AsInteger();
                        if (IsYesNoParameter(param))
                        {
                            string displayStr = param.AsValueString() ?? (actualInt != 0 ? "Yes" : "No");
                            return EvaluateBoolean(actualInt, displayStr, cond);
                        }

                        if (IsNumericOperator(op))
                        {
                            return EvaluateNumericDouble(actualInt, cond, null);
                        }

                        string textVal = param.AsValueString();
                        if (string.IsNullOrEmpty(textVal))
                            textVal = actualInt.ToString(CultureInfo.InvariantCulture);
                        return EvaluateText(textVal, cond);
                    }

                case StorageType.Double:
                    {
                        double actualInternal = param.AsDouble();
                        ForgeTypeId? unitTypeId = TryGetUnitTypeId(param);

                        if (IsNumericOperator(op))
                        {
                            return EvaluateNumericDouble(actualInternal, cond, unitTypeId);
                        }

                        string display = param.AsValueString() ?? FormatDoubleForInput(actualInternal, unitTypeId);
                        return EvaluateText(display, cond);
                    }

                default:
                    return false;
            }
        }

        private static bool EvaluateText(string actual, SmartFilterCondition cond)
        {
            string a = actual ?? string.Empty;
            string expected = cond.Value ?? string.Empty;
            string op = cond.Operator ?? SmartFilterConstants.OpEquals;

            switch (op.ToUpperInvariant())
            {
                case SmartFilterConstants.OpEquals:
                    return string.Equals(a, expected, StringComparison.OrdinalIgnoreCase);

                case SmartFilterConstants.OpNotEquals:
                    return !string.Equals(a, expected, StringComparison.OrdinalIgnoreCase);

                case SmartFilterConstants.OpContains:
                    return a.IndexOf(expected, StringComparison.OrdinalIgnoreCase) >= 0;

                case SmartFilterConstants.OpStartsWith:
                    return a.StartsWith(expected, StringComparison.OrdinalIgnoreCase);

                case SmartFilterConstants.OpEndsWith:
                    return a.EndsWith(expected, StringComparison.OrdinalIgnoreCase);

                case SmartFilterConstants.OpIsEmpty:
                    return string.IsNullOrWhiteSpace(a);

                case SmartFilterConstants.OpIsNotEmpty:
                    return !string.IsNullOrWhiteSpace(a);

                case SmartFilterConstants.OpRegex:
                    if (string.IsNullOrEmpty(expected)) return false;
                    try
                    {
                        return Regex.IsMatch(a, expected, RegexOptions.IgnoreCase, TimeSpan.FromMilliseconds(150));
                    }
                    catch
                    {
                        return false;
                    }

                default:
                    return string.Equals(a, expected, StringComparison.OrdinalIgnoreCase);
            }
        }

        private static bool EvaluateBoolean(int actualInt, string actualDisplay, SmartFilterCondition cond)
        {
            string op = cond.Operator ?? SmartFilterConstants.OpEquals;
            bool actualBool = actualInt != 0;

            if (TryParseBooleanInput(cond.Value, out bool targetBool))
            {
                bool equal = actualBool == targetBool;
                return string.Equals(op, SmartFilterConstants.OpNotEquals, StringComparison.OrdinalIgnoreCase)
                    ? !equal
                    : equal;
            }

            return EvaluateText(actualDisplay, cond);
        }

        private static bool EvaluateNumericDouble(double actualInternal, SmartFilterCondition cond, ForgeTypeId? unitTypeId)
        {
            string op = (cond.Operator ?? SmartFilterConstants.OpEquals).ToUpperInvariant();

            if (op == SmartFilterConstants.OpBetween)
            {
                string rawMin = cond.Value ?? string.Empty;
                string rawMax = cond.ValueMax ?? string.Empty;

                // Permitir también formato compacto "min..max" o "min;max" si ValueMax está vacío
                if (string.IsNullOrWhiteSpace(rawMax))
                {
                    if (rawMin.Contains(".."))
                    {
                        var parts = rawMin.Split(new[] { ".." }, StringSplitOptions.RemoveEmptyEntries);
                        if (parts.Length >= 2) { rawMin = parts[0]; rawMax = parts[1]; }
                    }
                    else if (rawMin.Contains(";"))
                    {
                        var parts = rawMin.Split(';');
                        if (parts.Length >= 2) { rawMin = parts[0]; rawMax = parts[1]; }
                    }
                }

                if (!TryParseUserDouble(rawMin, out double userMin) || !TryParseUserDouble(rawMax, out double userMax))
                    return false;

                double minInternal = ConvertToInternalSafe(userMin, unitTypeId);
                double maxInternal = ConvertToInternalSafe(userMax, unitTypeId);
                if (minInternal > maxInternal)
                {
                    (minInternal, maxInternal) = (maxInternal, minInternal);
                }

                return actualInternal >= (minInternal - DoubleEpsilon) && actualInternal <= (maxInternal + DoubleEpsilon);
            }

            if (!TryParseUserDouble(cond.Value, out double userVal))
                return false;

            // Comparar en unidades de visualización cuando hay unidad para respetar el redondeo a 4 decimales de FormatDoubleForInput
            double actualVal = actualInternal;
            if (unitTypeId != null)
            {
                try
                {
                    actualVal = UnitUtils.ConvertFromInternalUnits(actualInternal, unitTypeId);
                }
                catch
                {
                    actualVal = actualInternal;
                }
            }

            double eps = unitTypeId != null ? 5e-5 : DoubleEpsilon;

            return op switch
            {
                SmartFilterConstants.OpEquals => Math.Abs(actualVal - userVal) <= eps,
                SmartFilterConstants.OpNotEquals => Math.Abs(actualVal - userVal) > eps,
                SmartFilterConstants.OpGreaterThan => actualVal > userVal + eps,
                SmartFilterConstants.OpLessThan => actualVal < userVal - eps,
                SmartFilterConstants.OpGreaterOrEqual => actualVal >= userVal - eps,
                SmartFilterConstants.OpLessOrEqual => actualVal <= userVal + eps,
                _ => Math.Abs(actualVal - userVal) <= eps
            };
        }

        // =========================================================================
        // UTILIDADES DE EXTRACCIÓN Y NORMALIZACIÓN REVIT API
        // =========================================================================

        private static FilteredElementCollector? CreateBaseCollector(
            Document doc,
            string scope,
            ICollection<ElementId>? selectionSeedIds,
            out string diagnosticNote)
        {
            diagnosticNote = string.Empty;

            if (string.Equals(scope, SmartFilterConstants.ScopeCurrentSelection, StringComparison.OrdinalIgnoreCase))
            {
                if (selectionSeedIds == null || selectionSeedIds.Count == 0)
                {
                    diagnosticNote = "La selección actual está vacía. Selecciona elementos en Revit o cambia el alcance a 'Vista Activa'.";
                    return null;
                }

                var validIds = selectionSeedIds
                    .Where(id => id != null && id != ElementId.InvalidElementId && doc.GetElement(id) != null)
                    .ToList();

                if (validIds.Count == 0)
                {
                    diagnosticNote = "Los elementos de la selección previa ya no existen en el documento.";
                    return null;
                }

                return new FilteredElementCollector(doc, validIds).WhereElementIsNotElementType();
            }

            if (string.Equals(scope, SmartFilterConstants.ScopeEntireProject, StringComparison.OrdinalIgnoreCase))
            {
                return new FilteredElementCollector(doc).WhereElementIsNotElementType();
            }

            // Por defecto: ACTIVE_VIEW
            if (doc.ActiveView == null)
            {
                diagnosticNote = "No hay una vista activa válida en el documento.";
                return null;
            }

            return new FilteredElementCollector(doc, doc.ActiveView.Id).WhereElementIsNotElementType();
        }

        private static string GetBuiltInValue(EvaluationContext ctx, Element elem, string builtInPropertyName)
        {
            switch (builtInPropertyName)
            {
                case SmartFilterConstants.BuiltInCategory:
                    return elem.Category?.Name ?? string.Empty;

                case SmartFilterConstants.BuiltInFamilyName:
                    if (elem is FamilyInstance fi && fi.Symbol != null)
                        return fi.Symbol.FamilyName ?? string.Empty;

                    Element? typeForFam = ctx.GetElementType(elem);
                    if (typeForFam is ElementType et && !string.IsNullOrEmpty(et.FamilyName))
                        return et.FamilyName;

                    Parameter? famParam = elem.get_Parameter(BuiltInParameter.ELEM_FAMILY_PARAM);
                    if (famParam != null && famParam.HasValue)
                        return famParam.AsValueString() ?? string.Empty;

                    return string.Empty;

                case SmartFilterConstants.BuiltInTypeName:
                    Element? typeElem = ctx.GetElementType(elem);
                    return typeElem?.Name ?? elem.Name ?? string.Empty;

                case SmartFilterConstants.BuiltInElementName:
                    return elem.Name ?? string.Empty;

                case SmartFilterConstants.BuiltInLevel:
                    return ctx.GetLevelName(elem);

                case SmartFilterConstants.BuiltInPhaseCreated:
                    return ctx.GetElementNameById(elem.CreatedPhaseId);

                case SmartFilterConstants.BuiltInPhaseDemolished:
                    return ctx.GetElementNameById(elem.DemolishedPhaseId);

                case SmartFilterConstants.BuiltInWorkset:
                    return ctx.GetWorksetName(elem);

                case SmartFilterConstants.BuiltInDesignOption:
                    return elem.DesignOption?.Name ?? "Main Model";

                case SmartFilterConstants.BuiltInPinned:
                    return elem.Pinned ? "Yes" : "No";

                case SmartFilterConstants.BuiltInElementId:
                    return elem.Id.Value.ToString(CultureInfo.InvariantCulture);

                default:
                    return string.Empty;
            }
        }

        private static Parameter? FindParameter(Element elem, string paramName)
        {
            if (elem == null || string.IsNullOrWhiteSpace(paramName)) return null;

            Parameter? exactMatch = null;
            Parameter? ciMatch = null;

            foreach (Parameter p in elem.Parameters)
            {
                if (p == null) continue;
                string? defName = p.Definition?.Name;
                if (string.IsNullOrEmpty(defName)) continue;

                if (string.Equals(defName, paramName, StringComparison.Ordinal))
                {
                    if (exactMatch == null || (!exactMatch.HasValue && p.HasValue))
                        exactMatch = p;
                }
                else if (exactMatch == null && string.Equals(defName, paramName, StringComparison.OrdinalIgnoreCase))
                {
                    if (ciMatch == null || (!ciMatch.HasValue && p.HasValue))
                        ciMatch = p;
                }
            }

            return exactMatch ?? ciMatch ?? elem.LookupParameter(paramName);
        }

        private static List<SamplePropertyItem> ExtractElementParameters(Document doc, Element target, string sourceKey)
        {
            var map = new Dictionary<string, SamplePropertyItem>(StringComparer.OrdinalIgnoreCase);

            foreach (Parameter p in target.Parameters)
            {
                if (p == null) continue;
                string? name = p.Definition?.Name;
                if (string.IsNullOrWhiteSpace(name)) continue;

                // Si hay duplicados con el mismo nombre, preferir el que tenga valor
                if (map.ContainsKey(name) && !p.HasValue) continue;

                bool isBool = p.StorageType == StorageType.Integer && IsYesNoParameter(p);
                ForgeTypeId? unitTypeId = p.StorageType == StorageType.Double ? TryGetUnitTypeId(p) : null;
                string unitLabel = GetUnitLabelSafe(unitTypeId);

                string displayVal = FormatParameterDisplayValue(doc, p, unitTypeId);
                string filterVal = FormatParameterForFilterInput(doc, p);

                string groupLabel = string.Empty;
                try
                {
                    ForgeTypeId? groupTypeId = p.Definition?.GetGroupTypeId();
                    if (groupTypeId != null && !groupTypeId.Empty())
                        groupLabel = LabelUtils.GetLabelForGroup(groupTypeId);
                }
                catch { }

                map[name] = new SamplePropertyItem
                {
                    PropertySource = sourceKey,
                    PropertyName = name,
                    StorageType = p.StorageType.ToString(),
                    IsBoolean = isBool,
                    DisplayValue = displayVal,
                    FilterValue = filterVal,
                    UnitLabel = unitLabel,
                    ParameterGroup = groupLabel
                };
            }

            return map.Values.OrderBy(i => i.PropertyName, StringComparer.OrdinalIgnoreCase).ToList();
        }

        private static void CollectParameterDescriptors(
            Element target,
            string sourceKey,
            Dictionary<string, PropertyDescriptorItem> map)
        {
            foreach (Parameter p in target.Parameters)
            {
                if (p == null) continue;
                string? name = p.Definition?.Name;
                if (string.IsNullOrWhiteSpace(name)) continue;
                if (map.ContainsKey(name)) continue;

                bool isBool = p.StorageType == StorageType.Integer && IsYesNoParameter(p);
                ForgeTypeId? unitTypeId = p.StorageType == StorageType.Double ? TryGetUnitTypeId(p) : null;

                map[name] = new PropertyDescriptorItem
                {
                    PropertySource = sourceKey,
                    PropertyName = name,
                    StorageType = p.StorageType.ToString(),
                    IsBoolean = isBool,
                    UnitLabel = GetUnitLabelSafe(unitTypeId)
                };
            }
        }

        private static void AddBuiltInSample(
            List<SamplePropertyItem> list,
            string name,
            string value,
            string storageType,
            bool isBoolean = false)
        {
            list.Add(new SamplePropertyItem
            {
                PropertySource = SmartFilterConstants.SourceBuiltIn,
                PropertyName = name,
                StorageType = storageType,
                IsBoolean = isBoolean,
                DisplayValue = value,
                FilterValue = value,
                ParameterGroup = "Built-In"
            });
        }

        private static bool IsParameterEmpty(Document doc, Parameter param)
        {
            if (!param.HasValue) return true;

            switch (param.StorageType)
            {
                case StorageType.String:
                    return string.IsNullOrWhiteSpace(param.AsString());

                case StorageType.ElementId:
                    ElementId id = param.AsElementId();
                    if (id == null || id == ElementId.InvalidElementId) return true;
                    return string.IsNullOrWhiteSpace(GetElementIdParameterDisplayText(doc, param));

                default:
                    return false;
            }
        }

        private static string GetElementIdParameterDisplayText(Document doc, Parameter param)
        {
            string? valStr = param.AsValueString();
            if (!string.IsNullOrWhiteSpace(valStr)) return valStr;

            ElementId id = param.AsElementId();
            if (id == null || id == ElementId.InvalidElementId) return string.Empty;

            Element? refElem = doc.GetElement(id);
            return refElem?.Name ?? id.Value.ToString(CultureInfo.InvariantCulture);
        }

        private static string FormatParameterDisplayValue(Document doc, Parameter param, ForgeTypeId? unitTypeId)
        {
            if (!param.HasValue && param.StorageType != StorageType.String)
                return string.Empty;

            switch (param.StorageType)
            {
                case StorageType.String:
                    return param.AsString() ?? string.Empty;

                case StorageType.ElementId:
                    return GetElementIdParameterDisplayText(doc, param);

                case StorageType.Integer:
                    if (IsYesNoParameter(param))
                        return param.AsValueString() ?? (param.AsInteger() != 0 ? "Yes" : "No");
                    return param.AsValueString() ?? param.AsInteger().ToString(CultureInfo.InvariantCulture);

                case StorageType.Double:
                    string? vs = param.AsValueString();
                    if (!string.IsNullOrWhiteSpace(vs)) return vs;
                    return FormatDoubleForInput(param.AsDouble(), unitTypeId);

                default:
                    return string.Empty;
            }
        }

        private static string FormatParameterForFilterInput(Document doc, Parameter param)
        {
            if (!param.HasValue && param.StorageType != StorageType.String)
                return string.Empty;

            switch (param.StorageType)
            {
                case StorageType.String:
                    return param.AsString() ?? string.Empty;

                case StorageType.ElementId:
                    return GetElementIdParameterDisplayText(doc, param);

                case StorageType.Integer:
                    if (IsYesNoParameter(param))
                        return param.AsInteger() != 0 ? "Yes" : "No";
                    return param.AsInteger().ToString(CultureInfo.InvariantCulture);

                case StorageType.Double:
                    ForgeTypeId? unitTypeId = TryGetUnitTypeId(param);
                    return FormatDoubleForInput(param.AsDouble(), unitTypeId);

                default:
                    return string.Empty;
            }
        }

        private static string FormatDoubleForInput(double internalVal, ForgeTypeId? unitTypeId)
        {
            double displayNum = internalVal;
            if (unitTypeId != null)
            {
                try
                {
                    displayNum = UnitUtils.ConvertFromInternalUnits(internalVal, unitTypeId);
                }
                catch { }
            }

            // Redondear a 4 decimales evitando ruido de coma flotante (ej. 0.15000000000000002 -> "0.15")
            double rounded = Math.Round(displayNum, 4, MidpointRounding.AwayFromZero);
            return rounded.ToString("0.####", CultureInfo.InvariantCulture);
        }

        private static bool IsYesNoParameter(Parameter param)
        {
            try
            {
                ForgeTypeId dataType = param.Definition.GetDataType();
                return dataType != null && dataType == SpecTypeId.Boolean.YesNo;
            }
            catch
            {
                return false;
            }
        }

        private static ForgeTypeId? TryGetUnitTypeId(Parameter param)
        {
            if (param == null || param.StorageType != StorageType.Double) return null;
            try
            {
                ForgeTypeId ut = param.GetUnitTypeId();
                if (ut != null && !ut.Empty() && UnitUtils.IsUnit(ut))
                    return ut;
            }
            catch
            {
                // Parámetros sin unidad (ej. Number, Currency) lanzan InvalidOperationException
            }
            return null;
        }

        private static string GetUnitLabelSafe(ForgeTypeId? unitTypeId)
        {
            if (unitTypeId == null) return string.Empty;
            try
            {
                return LabelUtils.GetLabelForUnit(unitTypeId) ?? string.Empty;
            }
            catch
            {
                return string.Empty;
            }
        }

        private static double ConvertToInternalSafe(double userValue, ForgeTypeId? unitTypeId)
        {
            if (unitTypeId == null) return userValue;
            try
            {
                return UnitUtils.ConvertToInternalUnits(userValue, unitTypeId);
            }
            catch
            {
                return userValue;
            }
        }

        private static bool TryParseUserDouble(string? raw, out double value)
        {
            value = 0;
            if (string.IsNullOrWhiteSpace(raw)) return false;

            string cleaned = raw.Trim();

            // Extraer el primer número con signo y separador decimal (permite pegar "0.20 m", "200 mm", "45°")
            var match = Regex.Match(cleaned, @"^[+-]?\d+(?:[.,]\d+)?");
            if (!match.Success) return false;

            string numStr = match.Value;
            if (numStr.Contains(',') && !numStr.Contains('.'))
            {
                numStr = numStr.Replace(',', '.');
            }

            return double.TryParse(numStr, NumberStyles.Float, CultureInfo.InvariantCulture, out value)
                || double.TryParse(match.Value, NumberStyles.Float, CultureInfo.CurrentCulture, out value);
        }

        private static bool TryParseBooleanInput(string? raw, out bool value)
        {
            value = false;
            if (string.IsNullOrWhiteSpace(raw)) return false;

            switch (raw.Trim().ToLowerInvariant())
            {
                case "1":
                case "true":
                case "yes":
                case "sí":
                case "si":
                case "verdadero":
                case "checked":
                    value = true;
                    return true;

                case "0":
                case "false":
                case "no":
                case "falso":
                case "unchecked":
                    value = false;
                    return true;

                default:
                    return false;
            }
        }

        private static bool IsNumericOperator(string op)
        {
            switch (op.ToUpperInvariant())
            {
                case SmartFilterConstants.OpEquals:
                case SmartFilterConstants.OpNotEquals:
                case SmartFilterConstants.OpGreaterThan:
                case SmartFilterConstants.OpLessThan:
                case SmartFilterConstants.OpGreaterOrEqual:
                case SmartFilterConstants.OpLessOrEqual:
                case SmartFilterConstants.OpBetween:
                    return true;
                default:
                    return false;
            }
        }

        private static bool TryResolveCategory(
            Document doc,
            string? categoryName,
            out BuiltInCategory builtInCategory,
            out ElementId categoryId,
            out string resolvedName)
        {
            builtInCategory = BuiltInCategory.INVALID;
            categoryId = ElementId.InvalidElementId;
            resolvedName = string.Empty;

            if (doc == null || string.IsNullOrWhiteSpace(categoryName)) return false;
            string target = categoryName.Trim();

            // 1. Buscar por nombre localizado exacto en doc.Settings.Categories
            foreach (Category cat in doc.Settings.Categories)
            {
                if (cat == null) continue;
                if (string.Equals(cat.Name, target, StringComparison.OrdinalIgnoreCase))
                {
                    categoryId = cat.Id;
                    resolvedName = cat.Name;
                    if (Enum.IsDefined(typeof(BuiltInCategory), (int)cat.Id.Value))
                    {
                        builtInCategory = (BuiltInCategory)(int)cat.Id.Value;
                    }
                    return true;
                }
            }

            // 2. Fallback: intentar resolver alias BuiltInCategory en inglés ("Walls" -> "OST_Walls")
            string enumCandidate = target.StartsWith("OST_", StringComparison.OrdinalIgnoreCase)
                ? target
                : "OST_" + target.Replace(" ", string.Empty);

            if (Enum.TryParse<BuiltInCategory>(enumCandidate, ignoreCase: true, out BuiltInCategory parsedBic)
                && parsedBic != BuiltInCategory.INVALID)
            {
                Category? cat = Category.GetCategory(doc, parsedBic);
                if (cat != null)
                {
                    builtInCategory = parsedBic;
                    categoryId = cat.Id;
                    resolvedName = cat.Name;
                    return true;
                }
            }

            return false;
        }

        // =========================================================================
        // CONTEXTO CON CACHÉ POR PASADA DE EVALUACIÓN
        // =========================================================================

        private sealed class EvaluationContext
        {
            public Document Doc { get; }
            private readonly Dictionary<long, Element?> _typeCache = new Dictionary<long, Element?>();
            private readonly Dictionary<long, string> _elementNameCache = new Dictionary<long, string>();
            private readonly Dictionary<int, string> _worksetCache = new Dictionary<int, string>();
            private readonly WorksetTable? _worksetTable;

            public EvaluationContext(Document doc)
            {
                Doc = doc;
                if (doc.IsWorkshared)
                {
                    try { _worksetTable = doc.GetWorksetTable(); }
                    catch { _worksetTable = null; }
                }
            }

            public Element? GetElementType(Element elem)
            {
                ElementId typeId = elem.GetTypeId();
                if (typeId == null || typeId == ElementId.InvalidElementId) return null;

                long key = typeId.Value;
                if (_typeCache.TryGetValue(key, out Element? cached))
                    return cached;

                Element? resolved = Doc.GetElement(typeId);
                _typeCache[key] = resolved;
                return resolved;
            }

            public string GetElementNameById(ElementId? id)
            {
                if (id == null || id == ElementId.InvalidElementId) return string.Empty;

                long key = id.Value;
                if (_elementNameCache.TryGetValue(key, out string? cached))
                    return cached;

                string name = Doc.GetElement(id)?.Name ?? string.Empty;
                _elementNameCache[key] = name;
                return name;
            }

            public string GetLevelName(Element elem)
            {
                if (elem.LevelId != null && elem.LevelId != ElementId.InvalidElementId)
                {
                    string byLevelId = GetElementNameById(elem.LevelId);
                    if (!string.IsNullOrEmpty(byLevelId)) return byLevelId;
                }

                // Fallback a parámetros de nivel estándar (Muros, Familias, MEP, Suelos, etc.)
                BuiltInParameter[] levelBips =
                {
                    BuiltInParameter.FAMILY_LEVEL_PARAM,
                    BuiltInParameter.WALL_BASE_CONSTRAINT,
                    BuiltInParameter.SCHEDULE_LEVEL_PARAM,
                    BuiltInParameter.INSTANCE_REFERENCE_LEVEL_PARAM,
                    BuiltInParameter.LEVEL_PARAM,
                    BuiltInParameter.RBS_START_LEVEL_PARAM,
                    BuiltInParameter.ROOF_BASE_LEVEL_PARAM
                };

                foreach (var bip in levelBips)
                {
                    Parameter? p = elem.get_Parameter(bip);
                    if (p != null && p.HasValue)
                    {
                        if (p.StorageType == StorageType.ElementId)
                        {
                            string lvl = GetElementNameById(p.AsElementId());
                            if (!string.IsNullOrEmpty(lvl)) return lvl;
                        }
                        else
                        {
                            string? vs = p.AsValueString();
                            if (!string.IsNullOrEmpty(vs)) return vs;
                        }
                    }
                }

                return string.Empty;
            }

            public string GetWorksetName(Element elem)
            {
                if (_worksetTable == null) return string.Empty;

                WorksetId wsId = elem.WorksetId;
                if (wsId == null || wsId == WorksetId.InvalidWorksetId) return string.Empty;

                int key = wsId.IntegerValue;
                if (_worksetCache.TryGetValue(key, out string? cached))
                    return cached;

                string name = string.Empty;
                try
                {
                    name = _worksetTable.GetWorkset(wsId)?.Name ?? string.Empty;
                }
                catch { }

                _worksetCache[key] = name;
                return name;
            }
        }
    }
}
