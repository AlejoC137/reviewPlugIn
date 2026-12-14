using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Data;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using MessageBox = System.Windows.MessageBox;

namespace RevitToSupabasePlugin.Views
{
    public partial class Nsr10AuditWindow : Window
    {
        private readonly UIApplication _uiApp;
        private readonly UIDocument _uidoc;
        private readonly Document _doc;

        private List<Nsr10RoomRow> _rooms = new();
        private List<Nsr10DoorRow> _doors = new();
        private List<Nsr10StairRow> _stairs = new();
        private ICollectionView? _doorsView;
        private Nsr10AuditSummary? _lastSummary;

        public Nsr10AuditWindow(UIApplication uiApp)
        {
            InitializeComponent();
            _uiApp = uiApp;
            _uidoc = uiApp.ActiveUIDocument;
            _doc = _uidoc.Document;

            CmbTipologia.ItemsSource = Nsr10Service.OccupancyGroups;
            ColRoomGrupo.ItemsSource = Nsr10Service.OccupancyGroups;
            ColDoorSentido.ItemsSource = Nsr10Service.SentidoOptions;

            var (tip, roc) = Nsr10Service.GetProjectConfig(_doc);
            CmbTipologia.SelectedItem = Nsr10Service.OccupancyGroups.Contains(tip) ? tip : "C-2-CALLE";
            ChkRociadores.IsChecked = roc;

            ReloadModelData(inferMissingRooms: false);
        }

        private void ReloadModelData(bool inferMissingRooms)
        {
            string tip = CmbTipologia.SelectedItem?.ToString() ?? "C-2-CALLE";
            _rooms = Nsr10Service.LoadRooms(_doc, tip, inferMissingRooms);
            _doors = Nsr10Service.LoadDoors(_doc);
            _stairs = Nsr10Service.LoadStairs(_doc);

            GridRooms.ItemsSource = _rooms;
            _doorsView = CollectionViewSource.GetDefaultView(_doors);
            _doorsView.Filter = DoorFilter;
            GridDoors.ItemsSource = _doorsView;
            GridStairs.ItemsSource = _stairs;

            UpdateStats();
        }

        private bool DoorFilter(object item)
        {
            if (ChkOnlyExitDoors.IsChecked != true) return true;
            return item is Nsr10DoorRow d && d.EsSalida;
        }

        private void UpdateStats()
        {
            int occ = _rooms.Where(r => !r.EsAccesorioOmitible).Sum(r => r.CargaCalculada);
            int exits = _doors.Count(d => d.EsSalida);
            double maxRoute = Nsr10Service.MeasureEvacuationLinesMaxMeters(_doc);
            TxtQuickStats.Text = $"Ocupantes: {occ} | Puertas Salida: {exits} | Escaleras: {_stairs.Count} | Ruta Máx: {maxRoute:F2} m";
            TxtRoutesInfo.Text = $"Longitud máxima detectada en líneas 'NSR10 - Ruta*': {maxRoute:F2} m. (Dibuja líneas de detalle con ese estilo para auditar distancias K.3.6-1).";
        }

        private void CmbTipologia_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
        {
            UpdateStats();
        }

        private void ChkOnlyExitDoors_Changed(object sender, RoutedEventArgs e)
        {
            _doorsView?.Refresh();
        }

        private void BtnSetupParams_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                int bound = Nsr10Service.SetupNsr10Parameters(_doc);
                var styles = Nsr10Service.EnsureEvacuationLineStyles(_doc);
                TxtStatus.Text = $"Parámetros NSR-10 vinculados ({bound} nuevos). Estilos de línea creados: {styles.Count}.";
                MessageBox.Show(
                    $"Listo.\n• Parámetros compartidos NSR-10 vinculados ({bound} nuevos).\n• Estilos de línea creados: {styles.Count}.\n\nYa puedes filtrar puertas por 'NSR10_EsSalida' en Revit y dibujar rutas con los estilos 'NSR10 - ...'.",
                    "ARCA NSR-10", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Error configurando parámetros/estilos:\n{ex.Message}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void BtnInferRooms_Click(object sender, RoutedEventArgs e)
        {
            ReloadModelData(inferMissingRooms: true);
            TxtStatus.Text = $"Ocupación inferida para {_rooms.Count} habitaciones según nombres y tipología.";
        }

        private void CommitAllGridEdits()
        {
            foreach (var grid in new[] { GridRooms, GridDoors, GridStairs })
            {
                grid.CommitEdit(System.Windows.Controls.DataGridEditingUnit.Cell, true);
                grid.CommitEdit(System.Windows.Controls.DataGridEditingUnit.Row, true);
            }
        }

        private void BtnSaveRevit_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                CommitAllGridEdits();

                string tip = CmbTipologia.SelectedItem?.ToString() ?? "C-2-CALLE";
                bool roc = ChkRociadores.IsChecked == true;

                Nsr10Service.SaveProjectConfig(_doc, tip, roc);
                Nsr10Service.SaveRooms(_doc, _rooms);
                Nsr10Service.SaveDoors(_doc, _doors);
                Nsr10Service.SaveStairs(_doc, _stairs);

                GridRooms.Items.Refresh();
                UpdateStats();
                TxtStatus.Text = "Todos los parámetros NSR-10 (Proyecto, Rooms, Puertas y Escaleras) fueron guardados en Revit.";
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Error guardando en Revit (asegúrate de haber ejecutado el Paso 1 primero):\n{ex.Message}",
                    "Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void BtnSelectDoor_Click(object sender, RoutedEventArgs e)
        {
            if (GridDoors.SelectedItem is not Nsr10DoorRow row) return;
            var id = new ElementId(row.ElementId);
            _uidoc.Selection.SetElementIds(new[] { id });
            _uidoc.ShowElements(id);
            TxtStatus.Text = $"Puerta {row.ElementId} enfocada en Revit.";
        }

        private void BtnFlipDoor_Click(object sender, RoutedEventArgs e)
        {
            if (GridDoors.SelectedItem is not Nsr10DoorRow row)
            {
                MessageBox.Show("Selecciona una puerta en la tabla primero.", "ARCA NSR-10", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            if (Nsr10Service.FlipDoorFacing(_doc, row.ElementId))
            {
                row.FacingFlipped = !row.FacingFlipped;
                TxtStatus.Text = $"Giro (Facing) de puerta {row.ElementId} volteado directamente en Revit.";
            }
            else
            {
                MessageBox.Show("Esta familia de puerta no permite voltear su dirección (CanFlipFacing = false).", "ARCA NSR-10", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private void BtnAudit_Click(object sender, RoutedEventArgs e)
        {
            CommitAllGridEdits();
            string tip = CmbTipologia.SelectedItem?.ToString() ?? "C-2-CALLE";
            bool roc = ChkRociadores.IsChecked == true;

            _lastSummary = Nsr10Service.RunAudit(_doc, tip, roc, _rooms, _doors, _stairs);
            GridFindings.ItemsSource = _lastSummary.Findings;
            TxtAuditSummary.Text =
                $"Tipología: {_lastSummary.Tipologia} | Ocupantes: {_lastSummary.TotalOccupants} | " +
                $"Fallas: {_lastSummary.FailCount} | Advertencias: {_lastSummary.WarnCount}";
            MainTabs.SelectedItem = TabResults;
            TxtStatus.Text = $"Auditoría NSR-10 completada: {_lastSummary.FailCount} fallas, {_lastSummary.WarnCount} advertencias.";
        }

        private void BtnSelectFailing_Click(object sender, RoutedEventArgs e)
        {
            if (_lastSummary == null || _lastSummary.FailingElementIds.Count == 0)
            {
                MessageBox.Show("No hay elementos con fallas para seleccionar.", "ARCA NSR-10", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            var ids = _lastSummary.FailingElementIds.Select(x => new ElementId(x)).ToList();
            _uidoc.Selection.SetElementIds(ids);
            _uidoc.ShowElements(ids);
            TxtStatus.Text = $"{ids.Count} elementos con incumplimiento seleccionados y enfocados en Revit.";
        }
    }
}
