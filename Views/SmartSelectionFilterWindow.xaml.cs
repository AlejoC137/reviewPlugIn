using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;
using RevitToSupabasePlugin.Models;
using RevitToSupabasePlugin.Services;

namespace RevitToSupabasePlugin.Views
{
    public partial class SmartSelectionFilterWindow : Window
    {
        private readonly SmartFilterExternalEventHandler _eventHandler;
        private readonly ObservableCollection<FilterConditionRowViewModel> _conditions = new ObservableCollection<FilterConditionRowViewModel>();
        private readonly ObservableCollection<CategoryMatchSummary> _categoryBreakdown = new ObservableCollection<CategoryMatchSummary>();
        private readonly ObservableCollection<SavedFilterPresetItem> _savedPresets = new ObservableCollection<SavedFilterPresetItem>();

        private readonly List<SamplePropertyItem> _allSampleProperties = new List<SamplePropertyItem>();
        private Dictionary<string, List<PropertyDescriptorItem>> _scopePropertyCatalog = new Dictionary<string, List<PropertyDescriptorItem>>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, List<string>> _distinctValuesCache = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);

        private List<ElementId> _selectionSeedIds = new List<ElementId>();
        private List<long> _lastMatchingIds = new List<long>();

        private readonly DispatcherTimer _debounceTimer;
        private bool _isInitializing = true;

        public SmartSelectionFilterWindow(
            UIDocument initialUiDoc,
            SmartFilterExternalEventHandler eventHandler)
        {
            InitializeComponent();
            _eventHandler = eventHandler;

            icConditions.ItemsSource = _conditions;
            icCategoryBreakdown.ItemsSource = _categoryBreakdown;
            cmbSavedPresets.ItemsSource = _savedPresets;

            _debounceTimer = new DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(180)
            };
            _debounceTimer.Tick += DebounceTimer_Tick;

            LoadPresetsList();
            InitializeFromDocument(initialUiDoc);

            // Añadir una regla inicial lista para usar (Category = ...)
            if (_conditions.Count == 0)
            {
                AddConditionRow(new SmartFilterCondition
                {
                    PropertySource = SmartFilterConstants.SourceBuiltIn,
                    PropertyName = SmartFilterConstants.BuiltInCategory,
                    StorageType = SmartFilterConstants.StorageString,
                    Operator = SmartFilterConstants.OpEquals,
                    Value = string.Empty,
                    Negate = false,
                    Enabled = true
                }, triggerEval: false);
            }

            _isInitializing = false;
            if (_conditions.Count > 0)
            {
                PreloadDistinctValuesAsync(_conditions[0]);
            }
            ScheduleLiveEvaluation();
        }

        // =========================================================================
        // INICIALIZACIÓN Y REFRESCO DE CONTEXTO REVIT
        // =========================================================================

        private void InitializeFromDocument(UIDocument uidoc)
        {
            if (uidoc?.Document == null) return;
            Document doc = uidoc.Document;

            var currentSel = uidoc.Selection.GetElementIds();
            _selectionSeedIds = currentSel != null ? currentSel.ToList() : new List<ElementId>();

            string viewName = doc.ActiveView != null ? $"{doc.ActiveView.Name} ({doc.ActiveView.ViewType})" : "(Sin vista activa)";
            txtActiveViewBanner.Text = $"Documento: {doc.Title}  ·  Vista activa: {viewName}";

            int viewCount = SmartSelectionFilterService.CountElementsInScope(doc, SmartFilterConstants.ScopeActiveView);
            rbScopeActiveView.Content = $"Vista Activa ({viewCount:N0})";
            rbScopeSelection.Content = $"Selección Actual ({_selectionSeedIds.Count:N0})";
            rbScopeSelection.IsEnabled = _selectionSeedIds.Count > 0;

            // Si el usuario abrió el comando con una selección múltiple (> 1), pre-seleccionar "Refinar Selección".
            // Si solo hay 1 elemento seleccionado, mantener "Vista Activa" para poder buscar elementos similares
            // y cargar ese único elemento automáticamente como muestra en el Inspector.
            if (_selectionSeedIds.Count > 1)
            {
                rbScopeSelection.IsChecked = true;
            }
            else
            {
                rbScopeActiveView.IsChecked = true;
            }

            _distinctValuesCache.Clear();
            _scopePropertyCatalog = SmartSelectionFilterService.DiscoverPropertiesInScope(doc, GetSelectedScope(), _selectionSeedIds);
            RefreshAllRowsPropertyDropdowns();

            // Si hay exactamente 1 elemento seleccionado al abrir, cargarlo automáticamente en el Inspector
            if (_selectionSeedIds.Count == 1)
            {
                Element? singleElem = doc.GetElement(_selectionSeedIds[0]);
                if (singleElem != null)
                {
                    PopulateSampleInspector(doc, singleElem);
                }
            }
        }

        private void BtnRefreshScope_Click(object sender, RoutedEventArgs e)
        {
            lblEvalMetrics.Text = "Actualizando contexto de Revit...";
            _eventHandler.Enqueue(app =>
            {
                UIDocument? uidoc = app.ActiveUIDocument;
                if (uidoc?.Document == null) return;

                Document doc = uidoc.Document;
                var selIds = uidoc.Selection.GetElementIds()?.ToList() ?? new List<ElementId>();
                string viewName = doc.ActiveView != null ? $"{doc.ActiveView.Name} ({doc.ActiveView.ViewType})" : "(Sin vista activa)";
                int viewCount = SmartSelectionFilterService.CountElementsInScope(doc, SmartFilterConstants.ScopeActiveView);

                string desiredScope = Dispatcher.Invoke(GetSelectedScope);
                if (desiredScope == SmartFilterConstants.ScopeCurrentSelection && selIds.Count == 0)
                    desiredScope = SmartFilterConstants.ScopeActiveView;

                var catalog = SmartSelectionFilterService.DiscoverPropertiesInScope(doc, desiredScope, selIds);

                Dispatcher.Invoke(() =>
                {
                    _isInitializing = true;
                    _selectionSeedIds = selIds;
                    txtActiveViewBanner.Text = $"Documento: {doc.Title}  ·  Vista activa: {viewName}";
                    rbScopeActiveView.Content = $"Vista Activa ({viewCount:N0})";
                    rbScopeSelection.Content = $"Selección Actual ({_selectionSeedIds.Count:N0})";
                    rbScopeSelection.IsEnabled = _selectionSeedIds.Count > 0;
                    if (_selectionSeedIds.Count == 0 && rbScopeSelection.IsChecked == true)
                    {
                        rbScopeActiveView.IsChecked = true;
                    }

                    _distinctValuesCache.Clear();
                    _scopePropertyCatalog = catalog;
                    RefreshAllRowsPropertyDropdowns();
                    _isInitializing = false;
                    ScheduleLiveEvaluation();
                });
            });
        }

        // =========================================================================
        // BLOQUE 1: INSPECTOR DE ELEMENTO MUESTRA ("PICK OBJECT")
        // =========================================================================

        private void BtnPickSample_Click(object sender, RoutedEventArgs e)
        {
            // Ocultar temporalmente la ventana para dejar despejado el lienzo de Revit durante PickObject
            this.Hide();

            _eventHandler.Enqueue(app =>
            {
                Element? pickedElem = null;
                Document? doc = null;
                List<SamplePropertyItem>? extracted = null;
                string? sampleHeader = null;
                string? sampleSubheader = null;

                try
                {
                    UIDocument? uidoc = app.ActiveUIDocument;
                    if (uidoc?.Document != null)
                    {
                        doc = uidoc.Document;
                        Reference? pickedRef = uidoc.Selection.PickObject(
                            ObjectType.Element,
                            "Smart Selection Filter: Selecciona un elemento de muestra para inspeccionar sus propiedades (ESC para cancelar)");

                        if (pickedRef != null)
                        {
                            pickedElem = doc.GetElement(pickedRef.ElementId);
                            if (pickedElem != null)
                            {
                                extracted = SmartSelectionFilterService.ExtractSampleProperties(doc, pickedElem);
                                BuildSampleHeaders(doc, pickedElem, out sampleHeader, out sampleSubheader);
                            }
                        }
                    }
                }
                catch (Autodesk.Revit.Exceptions.OperationCanceledException)
                {
                    // El usuario canceló con ESC
                }
                catch (Exception ex)
                {
                    Dispatcher.Invoke(() =>
                    {
                        System.Windows.MessageBox.Show(
                            $"No se pudo leer el elemento seleccionado:\n{ex.Message}",
                            "Smart Selection Filter",
                            MessageBoxButton.OK,
                            MessageBoxImage.Warning);
                    });
                }
                finally
                {
                    Dispatcher.Invoke(() =>
                    {
                        this.Show();
                        this.Activate();

                        if (extracted != null && sampleHeader != null)
                        {
                            ApplyExtractedSample(extracted, sampleHeader, sampleSubheader ?? string.Empty);
                        }
                    });
                }
            });
        }

        private void BtnInspectCurrentSelection_Click(object sender, RoutedEventArgs e)
        {
            _eventHandler.Enqueue(app =>
            {
                UIDocument? uidoc = app.ActiveUIDocument;
                if (uidoc?.Document == null) return;
                Document doc = uidoc.Document;

                var sel = uidoc.Selection.GetElementIds();
                if (sel == null || sel.Count == 0)
                {
                    Dispatcher.Invoke(() =>
                    {
                        System.Windows.MessageBox.Show(
                            "No hay ningún elemento seleccionado actualmente en Revit.\nUsa el botón 'Seleccionar Objeto Muestra (Pick)' para elegir uno en el lienzo.",
                            "Smart Selection Filter",
                            MessageBoxButton.OK,
                            MessageBoxImage.Information);
                    });
                    return;
                }

                Element? elem = doc.GetElement(sel.First());
                if (elem == null) return;

                var extracted = SmartSelectionFilterService.ExtractSampleProperties(doc, elem);
                BuildSampleHeaders(doc, elem, out string header, out string subheader);

                Dispatcher.Invoke(() => ApplyExtractedSample(extracted, header, subheader));
            });
        }

        private void PopulateSampleInspector(Document doc, Element elem)
        {
            var extracted = SmartSelectionFilterService.ExtractSampleProperties(doc, elem);
            BuildSampleHeaders(doc, elem, out string header, out string subheader);
            ApplyExtractedSample(extracted, header, subheader);
        }

        private static void BuildSampleHeaders(Document doc, Element elem, out string header, out string subheader)
        {
            string cat = elem.Category?.Name ?? "(Sin Categoría)";
            Element? typeElem = elem.GetTypeId() != ElementId.InvalidElementId ? doc.GetElement(elem.GetTypeId()) : null;
            string fam = (elem is FamilyInstance fi && fi.Symbol != null)
                ? fi.Symbol.FamilyName
                : (typeElem is ElementType et ? et.FamilyName : string.Empty);
            string typeName = typeElem?.Name ?? elem.Name ?? string.Empty;

            header = $"{cat}  ·  ID {elem.Id.Value}";
            subheader = string.IsNullOrWhiteSpace(fam) ? typeName : $"{fam} : {typeName}";
        }

        private void ApplyExtractedSample(List<SamplePropertyItem> items, string header, string subheader)
        {
            _allSampleProperties.Clear();
            _allSampleProperties.AddRange(items);

            txtSampleHeader.Text = header;
            txtSampleSubheader.Text = $"{subheader}  ({items.Count} propiedades detectadas)";

            // Enriquecer el catálogo de propiedades con las del elemento muestra
            MergeSampleIntoCatalog(items);
            RefreshAllRowsPropertyDropdowns();
            ApplySampleInspectorFilter();
        }

        private void MergeSampleIntoCatalog(List<SamplePropertyItem> sampleItems)
        {
            foreach (var item in sampleItems)
            {
                if (!_scopePropertyCatalog.TryGetValue(item.PropertySource, out var list))
                {
                    list = new List<PropertyDescriptorItem>();
                    _scopePropertyCatalog[item.PropertySource] = list;
                }

                if (!list.Any(d => string.Equals(d.PropertyName, item.PropertyName, StringComparison.OrdinalIgnoreCase)))
                {
                    list.Add(new PropertyDescriptorItem
                    {
                        PropertySource = item.PropertySource,
                        PropertyName = item.PropertyName,
                        StorageType = item.StorageType,
                        IsBoolean = item.IsBoolean,
                        UnitLabel = item.UnitLabel
                    });
                }
            }
        }

        private void ApplySampleInspectorFilter()
        {
            if (dgSampleProperties == null) return;

            string query = txtSampleSearch?.Text?.Trim() ?? string.Empty;
            IEnumerable<SamplePropertyItem> filtered = _allSampleProperties;

            if (rbSampleBuiltIn?.IsChecked == true)
                filtered = filtered.Where(p => p.PropertySource == SmartFilterConstants.SourceBuiltIn);
            else if (rbSampleInstance?.IsChecked == true)
                filtered = filtered.Where(p => p.PropertySource == SmartFilterConstants.SourceInstanceParam);
            else if (rbSampleType?.IsChecked == true)
                filtered = filtered.Where(p => p.PropertySource == SmartFilterConstants.SourceTypeParam);

            if (!string.IsNullOrEmpty(query))
            {
                filtered = filtered.Where(p =>
                    (p.PropertyName?.IndexOf(query, StringComparison.OrdinalIgnoreCase) ?? -1) >= 0 ||
                    (p.DisplayValue?.IndexOf(query, StringComparison.OrdinalIgnoreCase) ?? -1) >= 0 ||
                    (p.ParameterGroup?.IndexOf(query, StringComparison.OrdinalIgnoreCase) ?? -1) >= 0);
            }

            dgSampleProperties.ItemsSource = filtered.ToList();
        }

        private void TxtSampleSearch_TextChanged(object sender, TextChangedEventArgs e) => ApplySampleInspectorFilter();
        private void SampleFilter_Changed(object sender, RoutedEventArgs e) => ApplySampleInspectorFilter();

        private void DgSampleProperties_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            if (dgSampleProperties.SelectedItem is SamplePropertyItem sample)
            {
                AddSamplePropertyAsRule(sample);
            }
        }

        private void BtnAddSamplePropertyRow_Click(object sender, RoutedEventArgs e)
        {
            if (sender is FrameworkElement fe && fe.DataContext is SamplePropertyItem sample)
            {
                AddSamplePropertyAsRule(sample);
            }
        }

        private void AddSamplePropertyAsRule(SamplePropertyItem sample)
        {
            // Si solo existe la regla inicial vacía, reemplazarla en lugar de duplicarla
            if (_conditions.Count == 1
                && _conditions[0].PropertySource == SmartFilterConstants.SourceBuiltIn
                && _conditions[0].PropertyName == SmartFilterConstants.BuiltInCategory
                && string.IsNullOrWhiteSpace(_conditions[0].Value))
            {
                _conditions.Clear();
            }

            string defaultOp = string.IsNullOrWhiteSpace(sample.FilterValue)
                ? SmartFilterConstants.OpIsEmpty
                : SmartFilterConstants.OpEquals;

            AddConditionRow(new SmartFilterCondition
            {
                PropertySource = sample.PropertySource,
                PropertyName = sample.PropertyName,
                StorageType = sample.StorageType,
                IsBoolean = sample.IsBoolean,
                UnitLabel = sample.UnitLabel,
                Operator = defaultOp,
                Value = sample.FilterValue ?? string.Empty,
                Negate = false,
                Enabled = true
            }, triggerEval: true);
        }

        // =========================================================================
        // BLOQUE 2: CONSTRUCTOR DE REGLAS (RULE BUILDER)
        // =========================================================================

        private void AddConditionRow(SmartFilterCondition cond, bool triggerEval)
        {
            var row = FilterConditionRowViewModel.FromCondition(cond);
            PopulateRowPropertyOptions(row);
            row.OnChangedCallback = OnRuleRowPropertyChanged;

            _conditions.Add(row);
            UpdateRowPrefixesAndEmptyHint();

            if (!_isInitializing)
            {
                PreloadDistinctValuesAsync(row);
            }

            if (triggerEval)
            {
                ScheduleLiveEvaluation();
            }
        }

        private void OnRuleRowPropertyChanged(FilterConditionRowViewModel row, string changedProperty)
        {
            if (_isInitializing) return;

            if (changedProperty == nameof(FilterConditionRowViewModel.PropertySource))
            {
                PopulateRowPropertyOptions(row);
                row.DistinctValues.Clear();
                if (row.AvailableProperties.Count > 0 && !row.AvailableProperties.Contains(row.PropertyName))
                {
                    row.PropertyName = row.AvailableProperties[0];
                }
                SyncRowMetadataFromCatalog(row);
                PreloadDistinctValuesAsync(row);
            }
            else if (changedProperty == nameof(FilterConditionRowViewModel.PropertyName))
            {
                row.DistinctValues.Clear();
                SyncRowMetadataFromCatalog(row);
                PreloadDistinctValuesAsync(row);
            }

            ScheduleLiveEvaluation();
        }

        private void SyncRowMetadataFromCatalog(FilterConditionRowViewModel row)
        {
            if (!_scopePropertyCatalog.TryGetValue(row.PropertySource, out var descriptors))
                return;

            var match = descriptors.FirstOrDefault(d =>
                string.Equals(d.PropertyName, row.PropertyName?.Trim(), StringComparison.OrdinalIgnoreCase));

            if (match != null)
            {
                row.IsBoolean = match.IsBoolean;
                row.UnitLabel = match.UnitLabel;
                row.StorageType = match.StorageType;
            }
        }

        private void PopulateRowPropertyOptions(FilterConditionRowViewModel row)
        {
            row.AvailableProperties.Clear();

            if (_scopePropertyCatalog.TryGetValue(row.PropertySource, out var descriptors))
            {
                foreach (var d in descriptors)
                {
                    row.AvailableProperties.Add(d.PropertyName);
                }
            }
            else if (row.PropertySource == SmartFilterConstants.SourceBuiltIn)
            {
                foreach (var bp in SmartFilterConstants.BuiltInProperties)
                {
                    row.AvailableProperties.Add(bp.Key);
                }
            }
        }

        private void RefreshAllRowsPropertyDropdowns()
        {
            foreach (var row in _conditions)
            {
                PopulateRowPropertyOptions(row);
                SyncRowMetadataFromCatalog(row);
            }
        }

        private void UpdateRowPrefixesAndEmptyHint()
        {
            string connector = rbLogicOr?.IsChecked == true ? "O" : "Y";
            for (int i = 0; i < _conditions.Count; i++)
            {
                _conditions[i].RowPrefix = i == 0 ? "DONDE" : connector;
            }

            if (pnlEmptyRulesHint != null)
            {
                pnlEmptyRulesHint.Visibility = _conditions.Count == 0 ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;
            }
        }

        private void BtnAddRule_Click(object sender, RoutedEventArgs e)
        {
            string defaultSource = _conditions.Count == 0
                ? SmartFilterConstants.SourceBuiltIn
                : SmartFilterConstants.SourceInstanceParam;

            string defaultProp = defaultSource == SmartFilterConstants.SourceBuiltIn
                ? SmartFilterConstants.BuiltInCategory
                : (_scopePropertyCatalog.TryGetValue(defaultSource, out var list) && list.Count > 0 ? list[0].PropertyName : string.Empty);

            AddConditionRow(new SmartFilterCondition
            {
                PropertySource = defaultSource,
                PropertyName = defaultProp,
                StorageType = SmartFilterConstants.StorageString,
                Operator = SmartFilterConstants.OpEquals,
                Value = string.Empty,
                Enabled = true
            }, triggerEval: true);

            if (_conditions.Count > 0)
            {
                SyncRowMetadataFromCatalog(_conditions[_conditions.Count - 1]);
            }
        }

        private void BtnClearRules_Click(object sender, RoutedEventArgs e)
        {
            _conditions.Clear();
            UpdateRowPrefixesAndEmptyHint();
            ScheduleLiveEvaluation();
        }

        private void BtnDeleteRuleRow_Click(object sender, RoutedEventArgs e)
        {
            if (sender is FrameworkElement fe && fe.DataContext is FilterConditionRowViewModel row)
            {
                _conditions.Remove(row);
                UpdateRowPrefixesAndEmptyHint();
                ScheduleLiveEvaluation();
            }
        }

        private void RulePropertyCombo_DropDownClosed(object sender, EventArgs e)
        {
            if (sender is System.Windows.Controls.ComboBox cmb && cmb.DataContext is FilterConditionRowViewModel row)
            {
                string selectedProp = cmb.SelectedItem?.ToString() ?? cmb.Text ?? string.Empty;
                if (!string.Equals(row.PropertyName, selectedProp, StringComparison.Ordinal))
                {
                    row.PropertyName = selectedProp;
                }
                else
                {
                    SyncRowMetadataFromCatalog(row);
                    PreloadDistinctValuesAsync(row);
                    ScheduleLiveEvaluation();
                }
            }
        }

        private void RuleCombo_KeyUp(object sender, System.Windows.Input.KeyEventArgs e)
        {
            if (e.Key == Key.Enter && sender is System.Windows.Controls.ComboBox cmb && cmb.DataContext is FilterConditionRowViewModel row)
            {
                row.PropertyName = cmb.Text ?? string.Empty;
                SyncRowMetadataFromCatalog(row);
                PreloadDistinctValuesAsync(row);
                ScheduleLiveEvaluation();
            }
        }

        private void PreloadDistinctValuesAsync(FilterConditionRowViewModel row)
        {
            if (row == null || string.IsNullOrWhiteSpace(row.PropertyName)) return;

            string scope = GetSelectedScope();
            string cacheKey = $"{scope}|{row.PropertySource}|{row.PropertyName}";

            if (_distinctValuesCache.TryGetValue(cacheKey, out var cached))
            {
                BindDistinctValues(row, cached);
                return;
            }

            string propSource = row.PropertySource;
            string propName = row.PropertyName;
            var seedCopy = _selectionSeedIds.ToList();

            _eventHandler.Enqueue(app =>
            {
                Document? doc = app.ActiveUIDocument?.Document;
                if (doc == null) return;

                var values = SmartSelectionFilterService.GetDistinctValuesForProperty(
                    doc, scope, seedCopy, propSource, propName, maxDistinct: 150);

                Dispatcher.Invoke(() =>
                {
                    _distinctValuesCache[cacheKey] = values;
                    BindDistinctValues(row, values);
                });
            });
        }

        private void RuleValueCombo_DropDownOpened(object sender, EventArgs e)
        {
            if (sender is not System.Windows.Controls.ComboBox cmb || cmb.DataContext is not FilterConditionRowViewModel row)
                return;

            if (string.IsNullOrWhiteSpace(row.PropertyName)) return;

            string scope = GetSelectedScope();
            string cacheKey = $"{scope}|{row.PropertySource}|{row.PropertyName}";

            if (_distinctValuesCache.TryGetValue(cacheKey, out var cached))
            {
                BindDistinctValues(row, cached);
                return;
            }

            // Consultar valores únicos reales en el alcance vía ExternalEvent
            string propSource = row.PropertySource;
            string propName = row.PropertyName;
            var seedCopy = _selectionSeedIds.ToList();

            _eventHandler.Enqueue(app =>
            {
                Document? doc = app.ActiveUIDocument?.Document;
                if (doc == null) return;

                var values = SmartSelectionFilterService.GetDistinctValuesForProperty(
                    doc, scope, seedCopy, propSource, propName, maxDistinct: 150);

                Dispatcher.Invoke(() =>
                {
                    _distinctValuesCache[cacheKey] = values;
                    BindDistinctValues(row, values);
                });
            });
        }

        private static void BindDistinctValues(FilterConditionRowViewModel row, List<string> values)
        {
            string currentText = row.Value;
            row.DistinctValues.Clear();
            foreach (var v in values)
            {
                row.DistinctValues.Add(v);
            }
            // Preservar el texto escrito por el usuario
            if (row.Value != currentText)
            {
                row.Value = currentText;
            }
        }

        private void ScopeRadio_Changed(object sender, RoutedEventArgs e)
        {
            if (_isInitializing) return;

            string scope = GetSelectedScope();
            var seedCopy = _selectionSeedIds.ToList();
            _distinctValuesCache.Clear();

            _eventHandler.Enqueue(app =>
            {
                Document? doc = app.ActiveUIDocument?.Document;
                if (doc == null) return;

                var catalog = SmartSelectionFilterService.DiscoverPropertiesInScope(doc, scope, seedCopy);
                Dispatcher.Invoke(() =>
                {
                    _scopePropertyCatalog = catalog;
                    MergeSampleIntoCatalog(_allSampleProperties);
                    RefreshAllRowsPropertyDropdowns();
                    foreach (var row in _conditions)
                    {
                        PreloadDistinctValuesAsync(row);
                    }
                    ScheduleLiveEvaluation();
                });
            });
        }

        private void RootLogic_Changed(object sender, RoutedEventArgs e)
        {
            if (_isInitializing) return;
            UpdateRowPrefixesAndEmptyHint();
            ScheduleLiveEvaluation();
        }

        // =========================================================================
        // EVALUACIÓN EN VIVO (DEBOUNCE + EXTERNAL EVENT)
        // =========================================================================

        private void ScheduleLiveEvaluation()
        {
            if (_isInitializing) return;
            _debounceTimer.Stop();
            _debounceTimer.Start();
        }

        private void DebounceTimer_Tick(object? sender, EventArgs e)
        {
            _debounceTimer.Stop();
            RunLiveEvaluation();
        }

        private void RunLiveEvaluation()
        {
            SmartFilterRuleSet ruleSet = BuildCurrentRuleSet();
            var seedCopy = _selectionSeedIds.ToList();

            _eventHandler.EnqueueLatest(app =>
            {
                Document? doc = app.ActiveUIDocument?.Document;
                if (doc == null) return;

                FilterEvaluationResult eval = SmartSelectionFilterService.Evaluate(doc, ruleSet, seedCopy);

                Dispatcher.Invoke(() => ApplyEvaluationResultToUi(eval));
            });
        }

        private void ApplyEvaluationResultToUi(FilterEvaluationResult eval)
        {
            _lastMatchingIds = eval.MatchingElementIds ?? new List<long>();
            lblMatchCount.Text = _lastMatchingIds.Count.ToString("N0");

            string scopeLabel = GetSelectedScope() switch
            {
                SmartFilterConstants.ScopeCurrentSelection => "Selección Actual",
                SmartFilterConstants.ScopeEntireProject => "Todo el Proyecto",
                _ => "Vista Activa"
            };

            lblEvalMetrics.Text = $"{_lastMatchingIds.Count:N0} de {eval.TotalCandidatesInScope:N0} elementos en {scopeLabel}  ·  {eval.ElapsedMilliseconds} ms";
            lblDiagnosticNote.Text = !string.IsNullOrWhiteSpace(eval.DiagnosticNote)
                ? eval.DiagnosticNote
                : (eval.ActiveConditionCount == 1
                    ? "1 regla activa evaluada."
                    : $"{eval.ActiveConditionCount} reglas activas evaluadas.");

            if (eval.UsedFastCategoryFilter)
            {
                brdFastFilterBadge.Visibility = System.Windows.Visibility.Visible;
                txtFastFilterBadge.Text = $"⚡ Fast Filter C++: {eval.FastFilterCategoryName}";
            }
            else
            {
                brdFastFilterBadge.Visibility = System.Windows.Visibility.Collapsed;
            }

            _categoryBreakdown.Clear();
            foreach (var item in eval.CategoryBreakdown)
            {
                _categoryBreakdown.Add(item);
            }

            bool hasMatches = _lastMatchingIds.Count > 0;
            btnApplyAndSelect.IsEnabled = hasMatches;
            btnSelectKeepOpen.IsEnabled = hasMatches;
        }

        private SmartFilterRuleSet BuildCurrentRuleSet()
        {
            return new SmartFilterRuleSet
            {
                Name = txtPresetName?.Text?.Trim() ?? string.Empty,
                Scope = GetSelectedScope(),
                RootOperator = rbLogicOr?.IsChecked == true ? SmartFilterConstants.LogicOr : SmartFilterConstants.LogicAnd,
                Conditions = _conditions.Select(r => r.ToCondition()).ToList(),
                UpdatedAt = DateTime.Now
            };
        }

        private string GetSelectedScope()
        {
            if (rbScopeSelection?.IsChecked == true) return SmartFilterConstants.ScopeCurrentSelection;
            if (rbScopeProject?.IsChecked == true) return SmartFilterConstants.ScopeEntireProject;
            return SmartFilterConstants.ScopeActiveView;
        }

        // =========================================================================
        // BLOQUE 3: GESTIÓN DE PRESETS / NAMED FILTERS (.JSON)
        // =========================================================================

        private void LoadPresetsList(string? selectName = null)
        {
            var presets = SmartFilterPresetService.LoadAllPresets();
            _savedPresets.Clear();
            foreach (var p in presets)
            {
                _savedPresets.Add(p);
            }

            if (!string.IsNullOrWhiteSpace(selectName))
            {
                var found = _savedPresets.FirstOrDefault(p => string.Equals(p.Name, selectName, StringComparison.OrdinalIgnoreCase));
                if (found != null) cmbSavedPresets.SelectedItem = found;
            }
            else if (_savedPresets.Count > 0 && cmbSavedPresets.SelectedItem == null)
            {
                cmbSavedPresets.SelectedIndex = 0;
            }
        }

        private void BtnSavePreset_Click(object sender, RoutedEventArgs e)
        {
            string name = txtPresetName.Text?.Trim() ?? string.Empty;
            if (string.IsNullOrWhiteSpace(name))
            {
                System.Windows.MessageBox.Show(
                    "Escribe un nombre en el campo 'Nombre Preset' antes de guardar.",
                    "Guardar Filtro",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
                txtPresetName.Focus();
                return;
            }

            if (_conditions.Count == 0)
            {
                System.Windows.MessageBox.Show(
                    "Agrega al menos una regla antes de guardar el filtro.",
                    "Guardar Filtro",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
                return;
            }

            try
            {
                var ruleSet = BuildCurrentRuleSet();
                var saved = SmartFilterPresetService.SavePreset(name, ruleSet);
                LoadPresetsList(saved.Name);
                lblDiagnosticNote.Text = $"Filtro '{saved.Name}' guardado en {saved.FilePath}";
            }
            catch (Exception ex)
            {
                System.Windows.MessageBox.Show($"Error al guardar filtro:\n{ex.Message}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void BtnLoadPreset_Click(object sender, RoutedEventArgs e)
        {
            if (cmbSavedPresets.SelectedItem is not SavedFilterPresetItem preset)
            {
                System.Windows.MessageBox.Show("Selecciona un filtro guardado en la lista desplegable.", "Cargar Filtro", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            ApplyRuleSetToUi(preset.RuleSet);
        }

        private void BtnDeletePreset_Click(object sender, RoutedEventArgs e)
        {
            if (cmbSavedPresets.SelectedItem is not SavedFilterPresetItem preset) return;

            var confirm = System.Windows.MessageBox.Show(
                $"¿Deseas eliminar el filtro guardado '{preset.Name}'?",
                "Eliminar Filtro",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);

            if (confirm != MessageBoxResult.Yes) return;

            try
            {
                SmartFilterPresetService.DeletePreset(preset);
                LoadPresetsList();
            }
            catch (Exception ex)
            {
                System.Windows.MessageBox.Show($"No se pudo eliminar el preset:\n{ex.Message}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void BtnExportJson_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new Microsoft.Win32.SaveFileDialog
            {
                Title = "Exportar Smart Selection Filter (.json)",
                Filter = "Filtro JSON (*.json)|*.json",
                FileName = string.IsNullOrWhiteSpace(txtPresetName.Text) ? "SmartSelectionFilter.json" : $"{txtPresetName.Text.Trim()}.json"
            };

            if (dlg.ShowDialog() == true)
            {
                try
                {
                    SmartFilterPresetService.ExportRuleSetToFile(dlg.FileName, BuildCurrentRuleSet());
                    lblDiagnosticNote.Text = $"Filtro exportado a {dlg.FileName}";
                }
                catch (Exception ex)
                {
                    System.Windows.MessageBox.Show($"Error al exportar JSON:\n{ex.Message}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
        }

        private void BtnImportJson_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new Microsoft.Win32.OpenFileDialog
            {
                Title = "Importar Smart Selection Filter (.json)",
                Filter = "Filtro JSON (*.json)|*.json"
            };

            if (dlg.ShowDialog() == true)
            {
                try
                {
                    var imported = SmartFilterPresetService.ImportRuleSetFromFile(dlg.FileName);
                    ApplyRuleSetToUi(imported);
                    lblDiagnosticNote.Text = $"Filtro importado desde {dlg.FileName}";
                }
                catch (Exception ex)
                {
                    System.Windows.MessageBox.Show($"Error al importar JSON:\n{ex.Message}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
        }

        private void ApplyRuleSetToUi(SmartFilterRuleSet ruleSet)
        {
            _isInitializing = true;

            txtPresetName.Text = ruleSet.Name ?? string.Empty;

            if (string.Equals(ruleSet.RootOperator, SmartFilterConstants.LogicOr, StringComparison.OrdinalIgnoreCase))
                rbLogicOr.IsChecked = true;
            else
                rbLogicAnd.IsChecked = true;

            if (string.Equals(ruleSet.Scope, SmartFilterConstants.ScopeCurrentSelection, StringComparison.OrdinalIgnoreCase) && _selectionSeedIds.Count > 0)
                rbScopeSelection.IsChecked = true;
            else if (string.Equals(ruleSet.Scope, SmartFilterConstants.ScopeEntireProject, StringComparison.OrdinalIgnoreCase))
                rbScopeProject.IsChecked = true;
            else
                rbScopeActiveView.IsChecked = true;

            _conditions.Clear();
            foreach (var cond in ruleSet.Conditions ?? new List<SmartFilterCondition>())
            {
                AddConditionRow(cond, triggerEval: false);
            }

            UpdateRowPrefixesAndEmptyHint();
            _isInitializing = false;
            if (_conditions.Count > 0)
            {
                PreloadDistinctValuesAsync(_conditions[0]);
            }
            ScheduleLiveEvaluation();
        }

        // =========================================================================
        // BLOQUE 4: APPLY & SELECT (uidoc.Selection.SetElementIds)
        // =========================================================================

        private void BtnSelectKeepOpen_Click(object sender, RoutedEventArgs e)
        {
            ExecuteApplySelection(closeAfterApply: false);
        }

        private void BtnApplyAndSelect_Click(object sender, RoutedEventArgs e)
        {
            ExecuteApplySelection(closeAfterApply: true);
        }

        private void ExecuteApplySelection(bool closeAfterApply)
        {
            SmartFilterRuleSet ruleSet = BuildCurrentRuleSet();
            var seedCopy = _selectionSeedIds.ToList();

            _eventHandler.Enqueue(app =>
            {
                UIDocument? uidoc = app.ActiveUIDocument;
                if (uidoc?.Document == null) return;

                // Re-evaluar de forma exacta justo antes de seleccionar para garantizar consistencia 100%
                FilterEvaluationResult eval = SmartSelectionFilterService.Evaluate(uidoc.Document, ruleSet, seedCopy);
                var elementIds = eval.MatchingElementIds
                    .Select(idVal => new ElementId(idVal))
                    .Where(id => uidoc.Document.GetElement(id) != null)
                    .ToList();

                uidoc.Selection.SetElementIds(elementIds);

                Dispatcher.Invoke(() =>
                {
                    ApplyEvaluationResultToUi(eval);
                    if (closeAfterApply)
                    {
                        this.Close();
                    }
                    else
                    {
                        lblDiagnosticNote.Text = $"✅ {elementIds.Count:N0} elementos establecidos como selección activa en Revit.";
                    }
                });
            });
        }

        private void BtnClose_Click(object sender, RoutedEventArgs e)
        {
            this.Close();
        }
    }
}
