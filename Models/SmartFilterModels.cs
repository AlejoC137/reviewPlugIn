using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using Newtonsoft.Json;

namespace RevitToSupabasePlugin.Models
{
    public static class SmartFilterConstants
    {
        // Scope values
        public const string ScopeActiveView = "ACTIVE_VIEW";
        public const string ScopeCurrentSelection = "CURRENT_SELECTION";
        public const string ScopeEntireProject = "ENTIRE_PROJECT";

        // Root logical operators
        public const string LogicAnd = "AND";
        public const string LogicOr = "OR";

        // Property sources
        public const string SourceBuiltIn = "BUILTIN";
        public const string SourceInstanceParam = "INSTANCE_PARAM";
        public const string SourceTypeParam = "TYPE_PARAM";

        // Storage types
        public const string StorageString = "String";
        public const string StorageDouble = "Double";
        public const string StorageInteger = "Integer";
        public const string StorageElementId = "ElementId";

        // Built-in virtual property names
        public const string BuiltInCategory = "Category";
        public const string BuiltInFamilyName = "FamilyName";
        public const string BuiltInTypeName = "TypeName";
        public const string BuiltInElementName = "ElementName";
        public const string BuiltInLevel = "Level";
        public const string BuiltInPhaseCreated = "PhaseCreated";
        public const string BuiltInPhaseDemolished = "PhaseDemolished";
        public const string BuiltInWorkset = "Workset";
        public const string BuiltInDesignOption = "DesignOption";
        public const string BuiltInPinned = "Pinned";
        public const string BuiltInElementId = "ElementId";

        // Operators
        public const string OpEquals = "EQUALS";
        public const string OpNotEquals = "NOT_EQUALS";
        public const string OpContains = "CONTAINS";
        public const string OpStartsWith = "STARTS_WITH";
        public const string OpEndsWith = "ENDS_WITH";
        public const string OpIsEmpty = "IS_EMPTY";
        public const string OpIsNotEmpty = "IS_NOT_EMPTY";
        public const string OpRegex = "REGEX";
        public const string OpGreaterThan = "GREATER_THAN";
        public const string OpLessThan = "LESS_THAN";
        public const string OpGreaterOrEqual = "GREATER_OR_EQUAL";
        public const string OpLessOrEqual = "LESS_OR_EQUAL";
        public const string OpBetween = "BETWEEN";

        public static readonly IReadOnlyList<OptionPair> PropertySourceOptions = new List<OptionPair>
        {
            new OptionPair(SourceBuiltIn, "Built-In"),
            new OptionPair(SourceInstanceParam, "Instancia"),
            new OptionPair(SourceTypeParam, "Tipo")
        };

        public static readonly IReadOnlyList<OptionPair> TextOperators = new List<OptionPair>
        {
            new OptionPair(OpEquals, "= Igual a"),
            new OptionPair(OpNotEquals, "≠ Distinto de"),
            new OptionPair(OpContains, "∋ Contiene"),
            new OptionPair(OpStartsWith, "↦ Empieza con"),
            new OptionPair(OpEndsWith, "↤ Termina con"),
            new OptionPair(OpIsEmpty, "∅ Está vacío"),
            new OptionPair(OpIsNotEmpty, "∃ No está vacío"),
            new OptionPair(OpRegex, ".* Regex")
        };

        public static readonly IReadOnlyList<OptionPair> NumericOperators = new List<OptionPair>
        {
            new OptionPair(OpEquals, "= Igual a"),
            new OptionPair(OpNotEquals, "≠ Distinto de"),
            new OptionPair(OpGreaterThan, "> Mayor que"),
            new OptionPair(OpLessThan, "< Menor que"),
            new OptionPair(OpGreaterOrEqual, "≥ Mayor o igual"),
            new OptionPair(OpLessOrEqual, "≤ Menor o igual"),
            new OptionPair(OpBetween, "↔ Entre (Min - Max)"),
            new OptionPair(OpIsEmpty, "∅ Sin valor"),
            new OptionPair(OpIsNotEmpty, "∃ Con valor")
        };

        public static readonly IReadOnlyList<OptionPair> BuiltInProperties = new List<OptionPair>
        {
            new OptionPair(BuiltInCategory, "Category (Categoría)"),
            new OptionPair(BuiltInFamilyName, "FamilyName (Familia)"),
            new OptionPair(BuiltInTypeName, "TypeName (Tipo)"),
            new OptionPair(BuiltInLevel, "Level (Nivel)"),
            new OptionPair(BuiltInPhaseCreated, "PhaseCreated (Fase Creación)"),
            new OptionPair(BuiltInPhaseDemolished, "PhaseDemolished (Fase Derribo)"),
            new OptionPair(BuiltInWorkset, "Workset (Subproyecto)"),
            new OptionPair(BuiltInDesignOption, "DesignOption (Opción de Diseño)"),
            new OptionPair(BuiltInPinned, "Pinned (Bloqueado)"),
            new OptionPair(BuiltInElementName, "ElementName (Nombre)"),
            new OptionPair(BuiltInElementId, "ElementId (ID)")
        };

        public static IReadOnlyList<OptionPair> GetOperatorsForStorageType(string? storageType, bool isBoolean = false)
        {
            if (isBoolean)
            {
                return new List<OptionPair>
                {
                    new OptionPair(OpEquals, "= Igual a"),
                    new OptionPair(OpNotEquals, "≠ Distinto de"),
                    new OptionPair(OpIsEmpty, "∅ Sin valor"),
                    new OptionPair(OpIsNotEmpty, "∃ Con valor")
                };
            }

            if (string.Equals(storageType, StorageDouble, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(storageType, StorageInteger, StringComparison.OrdinalIgnoreCase))
            {
                return NumericOperators;
            }

            return TextOperators;
        }

        public static bool IsUnaryOperator(string? op)
        {
            return string.Equals(op, OpIsEmpty, StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(op, OpIsNotEmpty, StringComparison.OrdinalIgnoreCase);
        }

        public static bool IsRangeOperator(string? op)
        {
            return string.Equals(op, OpBetween, StringComparison.OrdinalIgnoreCase);
        }
    }

    public class OptionPair
    {
        public string Key { get; set; }
        public string Label { get; set; }

        public OptionPair(string key, string label)
        {
            Key = key;
            Label = label;
        }

        public override string ToString() => Label;
    }

    /// <summary>
    /// Esquema JSON serializable de una consulta completa del Smart Selection Filter.
    /// Compatible con presets locales (.json) e intercambio con herramientas externas.
    /// </summary>
    public class SmartFilterRuleSet
    {
        [JsonProperty("name")]
        public string Name { get; set; } = string.Empty;

        [JsonProperty("description")]
        public string Description { get; set; } = string.Empty;

        [JsonProperty("scope")]
        public string Scope { get; set; } = SmartFilterConstants.ScopeActiveView;

        [JsonProperty("root_operator")]
        public string RootOperator { get; set; } = SmartFilterConstants.LogicAnd;

        [JsonProperty("conditions")]
        public List<SmartFilterCondition> Conditions { get; set; } = new List<SmartFilterCondition>();

        [JsonProperty("updated_at")]
        public DateTime UpdatedAt { get; set; } = DateTime.Now;
    }

    /// <summary>
    /// Condición atómica del Rule Engine.
    /// </summary>
    public class SmartFilterCondition
    {
        [JsonProperty("property_source")]
        public string PropertySource { get; set; } = SmartFilterConstants.SourceBuiltIn;

        [JsonProperty("property_name")]
        public string PropertyName { get; set; } = SmartFilterConstants.BuiltInCategory;

        [JsonProperty("storage_type")]
        public string StorageType { get; set; } = SmartFilterConstants.StorageString;

        [JsonProperty("operator")]
        public string Operator { get; set; } = SmartFilterConstants.OpEquals;

        [JsonProperty("value")]
        public string Value { get; set; } = string.Empty;

        [JsonProperty("value_max")]
        public string ValueMax { get; set; } = string.Empty;

        [JsonProperty("negate")]
        public bool Negate { get; set; } = false;

        [JsonProperty("enabled")]
        public bool Enabled { get; set; } = true;

        [JsonProperty("is_boolean")]
        public bool IsBoolean { get; set; } = false;

        [JsonProperty("unit_label")]
        public string UnitLabel { get; set; } = string.Empty;
    }

    /// <summary>
    /// Propiedad extraída de un elemento muestra (Pick Object) para el Inspector.
    /// </summary>
    public class SamplePropertyItem
    {
        public string PropertySource { get; set; } = SmartFilterConstants.SourceBuiltIn;
        public string PropertyName { get; set; } = string.Empty;
        public string StorageType { get; set; } = SmartFilterConstants.StorageString;
        public bool IsBoolean { get; set; } = false;

        /// <summary>Valor formateado para mostrar en tabla (ej. "0.20 m" o "Nivel 1").</summary>
        public string DisplayValue { get; set; } = string.Empty;

        /// <summary>Valor limpio para inyectar en el campo de regla (ej. "0.2" en unidades de proyecto para Double).</summary>
        public string FilterValue { get; set; } = string.Empty;

        /// <summary>Etiqueta de unidad del proyecto (ej. "m", "mm", "m²", "°") si aplica.</summary>
        public string UnitLabel { get; set; } = string.Empty;

        public string ParameterGroup { get; set; } = string.Empty;

        public string SourceBadge => PropertySource switch
        {
            SmartFilterConstants.SourceBuiltIn => "BUILTIN",
            SmartFilterConstants.SourceInstanceParam => "INSTANCIA",
            SmartFilterConstants.SourceTypeParam => "TIPO",
            _ => PropertySource
        };

        public string StorageBadge => IsBoolean
            ? "Yes/No"
            : (string.IsNullOrEmpty(UnitLabel) ? StorageType : $"{StorageType} ({UnitLabel})");
    }

    /// <summary>
    /// Metadato de una propiedad descubierta en el alcance actual (para autocompletado sin Pick Object).
    /// </summary>
    public class PropertyDescriptorItem
    {
        public string PropertySource { get; set; } = SmartFilterConstants.SourceBuiltIn;
        public string PropertyName { get; set; } = string.Empty;
        public string StorageType { get; set; } = SmartFilterConstants.StorageString;
        public bool IsBoolean { get; set; } = false;
        public string UnitLabel { get; set; } = string.Empty;

        public override string ToString() => PropertyName;
    }

    /// <summary>
    /// Resumen de coincidencias agrupado por Categoría para vista previa en el footer/panel.
    /// </summary>
    public class CategoryMatchSummary
    {
        public string CategoryName { get; set; } = string.Empty;
        public int Count { get; set; }
        public string DisplayText => $"{CategoryName}: {Count}";
    }

    /// <summary>
    /// Resultado de ejecutar el Rule Engine sobre el alcance activo.
    /// </summary>
    public class FilterEvaluationResult
    {
        public List<long> MatchingElementIds { get; set; } = new List<long>();
        public int TotalCandidatesInScope { get; set; }
        public int ActiveConditionCount { get; set; }
        public bool UsedFastCategoryFilter { get; set; }
        public string FastFilterCategoryName { get; set; } = string.Empty;
        public long ElapsedMilliseconds { get; set; }
        public List<CategoryMatchSummary> CategoryBreakdown { get; set; } = new List<CategoryMatchSummary>();
        public string DiagnosticNote { get; set; } = string.Empty;
    }

    /// <summary>
    /// Item de preset guardado en disco.
    /// </summary>
    public class SavedFilterPresetItem
    {
        public string Name { get; set; } = string.Empty;
        public string FilePath { get; set; } = string.Empty;
        public SmartFilterRuleSet RuleSet { get; set; } = new SmartFilterRuleSet();
        public int ConditionCount => RuleSet?.Conditions?.Count ?? 0;
        public string DisplayLabel => $"{Name} ({ConditionCount} reglas · {RuleSet?.RootOperator ?? "AND"})";

        public override string ToString() => DisplayLabel;
    }

    /// <summary>
    /// Modelo reactivo de fila en el Constructor de Reglas WPF.
    /// </summary>
    public class FilterConditionRowViewModel : INotifyPropertyChanged
    {
        private bool _enabled = true;
        private bool _negate = false;
        private string _propertySource = SmartFilterConstants.SourceBuiltIn;
        private string _propertyName = SmartFilterConstants.BuiltInCategory;
        private string _storageType = SmartFilterConstants.StorageString;
        private bool _isBoolean = false;
        private string _operator = SmartFilterConstants.OpEquals;
        private string _value = string.Empty;
        private string _valueMax = string.Empty;
        private string _unitLabel = string.Empty;
        private string _rowPrefix = "DONDE";

        public ObservableCollection<string> AvailableProperties { get; } = new ObservableCollection<string>();
        public ObservableCollection<OptionPair> AvailableOperators { get; } = new ObservableCollection<OptionPair>();
        public ObservableCollection<string> DistinctValues { get; } = new ObservableCollection<string>();

        public Action<FilterConditionRowViewModel, string>? OnChangedCallback { get; set; }

        public FilterConditionRowViewModel()
        {
            RefreshOperatorList();
        }

        public string RowPrefix
        {
            get => _rowPrefix;
            set
            {
                if (_rowPrefix != value)
                {
                    _rowPrefix = value;
                    OnPropertyChanged(nameof(RowPrefix));
                }
            }
        }

        public bool Enabled
        {
            get => _enabled;
            set
            {
                if (_enabled != value)
                {
                    _enabled = value;
                    OnPropertyChanged(nameof(Enabled));
                    NotifyParent(nameof(Enabled));
                }
            }
        }

        public bool Negate
        {
            get => _negate;
            set
            {
                if (_negate != value)
                {
                    _negate = value;
                    OnPropertyChanged(nameof(Negate));
                    OnPropertyChanged(nameof(NegateButtonText));
                    NotifyParent(nameof(Negate));
                }
            }
        }

        public string NegateButtonText => _negate ? "NOT" : "   ";

        public string PropertySource
        {
            get => _propertySource;
            set
            {
                string norm = string.IsNullOrWhiteSpace(value) ? SmartFilterConstants.SourceBuiltIn : value;
                if (_propertySource != norm)
                {
                    _propertySource = norm;
                    OnPropertyChanged(nameof(PropertySource));
                    NotifyParent(nameof(PropertySource));
                }
            }
        }

        public string PropertyName
        {
            get => _propertyName;
            set
            {
                string norm = value ?? string.Empty;
                if (_propertyName != norm)
                {
                    _propertyName = norm;
                    OnPropertyChanged(nameof(PropertyName));
                    NotifyParent(nameof(PropertyName));
                }
            }
        }

        public string StorageType
        {
            get => _storageType;
            set
            {
                string norm = string.IsNullOrWhiteSpace(value) ? SmartFilterConstants.StorageString : value;
                if (_storageType != norm)
                {
                    _storageType = norm;
                    OnPropertyChanged(nameof(StorageType));
                    OnPropertyChanged(nameof(StorageBadgeText));
                    RefreshOperatorList();
                    NotifyParent(nameof(StorageType));
                }
            }
        }

        public bool IsBoolean
        {
            get => _isBoolean;
            set
            {
                if (_isBoolean != value)
                {
                    _isBoolean = value;
                    OnPropertyChanged(nameof(IsBoolean));
                    OnPropertyChanged(nameof(StorageBadgeText));
                    RefreshOperatorList();
                }
            }
        }

        public string Operator
        {
            get => _operator;
            set
            {
                string norm = string.IsNullOrWhiteSpace(value) ? SmartFilterConstants.OpEquals : value;
                if (_operator != norm)
                {
                    _operator = norm;
                    OnPropertyChanged(nameof(Operator));
                    OnPropertyChanged(nameof(IsValueVisible));
                    OnPropertyChanged(nameof(IsValueMaxVisible));
                    NotifyParent(nameof(Operator));
                }
            }
        }

        public string Value
        {
            get => _value;
            set
            {
                string norm = value ?? string.Empty;
                if (_value != norm)
                {
                    _value = norm;
                    OnPropertyChanged(nameof(Value));
                    NotifyParent(nameof(Value));
                }
            }
        }

        public string ValueMax
        {
            get => _valueMax;
            set
            {
                string norm = value ?? string.Empty;
                if (_valueMax != norm)
                {
                    _valueMax = norm;
                    OnPropertyChanged(nameof(ValueMax));
                    NotifyParent(nameof(ValueMax));
                }
            }
        }

        public string UnitLabel
        {
            get => _unitLabel;
            set
            {
                string norm = value ?? string.Empty;
                if (_unitLabel != norm)
                {
                    _unitLabel = norm;
                    OnPropertyChanged(nameof(UnitLabel));
                    OnPropertyChanged(nameof(HasUnitLabel));
                    OnPropertyChanged(nameof(StorageBadgeText));
                }
            }
        }

        public bool HasUnitLabel => !string.IsNullOrWhiteSpace(_unitLabel);
        public bool IsValueVisible => !SmartFilterConstants.IsUnaryOperator(_operator);
        public bool IsValueMaxVisible => SmartFilterConstants.IsRangeOperator(_operator);

        public string StorageBadgeText => _isBoolean
            ? "Yes/No"
            : (string.IsNullOrWhiteSpace(_unitLabel) ? _storageType : $"{_storageType} [{_unitLabel}]");

        public void RefreshOperatorList()
        {
            var ops = SmartFilterConstants.GetOperatorsForStorageType(_storageType, _isBoolean);
            string prev = _operator;

            AvailableOperators.Clear();
            foreach (var op in ops)
            {
                AvailableOperators.Add(op);
            }

            if (!ops.Any(o => string.Equals(o.Key, prev, StringComparison.OrdinalIgnoreCase)))
            {
                _operator = ops[0].Key;
                OnPropertyChanged(nameof(Operator));
                OnPropertyChanged(nameof(IsValueVisible));
                OnPropertyChanged(nameof(IsValueMaxVisible));
            }
        }

        public SmartFilterCondition ToCondition()
        {
            return new SmartFilterCondition
            {
                PropertySource = PropertySource,
                PropertyName = PropertyName?.Trim() ?? string.Empty,
                StorageType = StorageType,
                Operator = Operator,
                Value = Value ?? string.Empty,
                ValueMax = ValueMax ?? string.Empty,
                Negate = Negate,
                Enabled = Enabled,
                IsBoolean = IsBoolean,
                UnitLabel = UnitLabel ?? string.Empty
            };
        }

        public static FilterConditionRowViewModel FromCondition(SmartFilterCondition cond)
        {
            var vm = new FilterConditionRowViewModel
            {
                _enabled = cond.Enabled,
                _negate = cond.Negate,
                _propertySource = string.IsNullOrWhiteSpace(cond.PropertySource) ? SmartFilterConstants.SourceBuiltIn : cond.PropertySource,
                _propertyName = cond.PropertyName ?? string.Empty,
                _storageType = string.IsNullOrWhiteSpace(cond.StorageType) ? SmartFilterConstants.StorageString : cond.StorageType,
                _isBoolean = cond.IsBoolean,
                _unitLabel = cond.UnitLabel ?? string.Empty,
                _value = cond.Value ?? string.Empty,
                _valueMax = cond.ValueMax ?? string.Empty
            };
            vm.RefreshOperatorList();
            if (!string.IsNullOrWhiteSpace(cond.Operator) &&
                vm.AvailableOperators.Any(o => string.Equals(o.Key, cond.Operator, StringComparison.OrdinalIgnoreCase)))
            {
                vm._operator = cond.Operator;
            }
            return vm;
        }

        private void NotifyParent(string changedProp)
        {
            OnChangedCallback?.Invoke(this, changedProp);
        }

        public event PropertyChangedEventHandler? PropertyChanged;
        protected void OnPropertyChanged(string propName) =>
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propName));
    }
}
