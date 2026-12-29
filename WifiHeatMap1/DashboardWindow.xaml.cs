
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using Microsoft.Win32;

// FIX: Resolve the conflict between System.IO.Path
// and System.Windows.Shapes.Path.
using Path = System.IO.Path;

namespace WifiHeatMap1
{
    public partial class DashboardWindow : Window
    {
        // ==========================================
        // SHARED PROJECT STATE
        // ==========================================

        private readonly WifiScannerService _wifiScanner;

        private BitmapImage? _floorPlan;
        private byte[]? _floorPlanBytes;
        private string _floorPlanFileName = "floorplan.png";

        private double _mapUnitsPerMeter = 35.0;
        private bool _scaleCalibrated;

        // LIVE SURVEY

        private readonly List<SamplePoint> _samples = new();

        private string? _surveyBssid;
        private string? _surveySsid;

        // PREDICTIVE PLAN

        private readonly List<WallSegment> _walls = new();

        private Point? _routerPosition;
        private UIElement? _routerMarker;

        // DRAWING AND CALIBRATION

        private bool _isCalibrating;
        private bool _isDrawing;
        private Point _dragStart;
        private Canvas? _drawingCanvas;
        private Line? _previewLine;
        private Canvas? _calibrationCanvas;
        private Line? _calibrationLine;
        private double _calibrationLineLength;

        // SAVE / LOAD STATE

        private string? _projectPath;
        private long? _serverProjectId;
        private string? _serverProjectName;
        private bool _isDirty;
        private bool _allowClose;

        // OPTIMIZER STATE

        private int _planningRevision;
        private bool _isOptimizing;
        private RouterOptimizationResult? _suggestion;
        private UIElement? _suggestionMarker;

        // USER MANUAL

        private UserManualWindow? _userManualWindow;

        private bool IsSurveyActive =>
            ModeTabs.SelectedItem == TabSurvey;

        private bool HasFloorPlan =>
            _floorPlan != null;


        // ==========================================
        // CONSTRUCTOR
        // ==========================================

        public DashboardWindow()
        {
            InitializeComponent();

            _wifiScanner = new WifiScannerService();

            UpdateCounters();
            UpdateProjectLabel();
        }


        // ==========================================
        // USER MANUAL
        // ==========================================

        private void BtnUserManual_Click(
            object sender,
            RoutedEventArgs e)
        {
            if (_userManualWindow != null &&
                _userManualWindow.IsVisible)
            {
                if (_userManualWindow.WindowState ==
                    WindowState.Minimized)
                {
                    _userManualWindow.WindowState =
                        WindowState.Normal;
                }

                _userManualWindow.Activate();
                return;
            }

            _userManualWindow = new UserManualWindow
            {
                Owner = this
            };

            _userManualWindow.Closed +=
                (s, args) => _userManualWindow = null;

            _userManualWindow.Show();
        }


        // ==========================================
        // UNSAVED CHANGES
        // ==========================================

        private bool ConfirmDiscard()
        {
            if (!_isDirty)
                return true;

            return MessageBox.Show(
                "You have unsaved changes. " +
                "Continue without saving them?\n" +
                "Choose No to return and save your project.",
                "Unsaved Changes",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning)
                == MessageBoxResult.Yes;
        }

        private void DashboardWindow_Closing(
            object sender,
            CancelEventArgs e)
        {
            if (!_allowClose && !ConfirmDiscard())
            {
                e.Cancel = true;
            }
        }

        private void UpdateProjectLabel()
        {
            if (TxtProjectName == null)
                return;

            TxtProjectName.Text =
                (_serverProjectName != null ? "Server: " + _serverProjectName :
                    _projectPath == null ? "Untitled project" : Path.GetFileName(_projectPath))
                +
                (_isDirty ? "  * unsaved" : "");
        }

        private void MarkDirty(bool planningChanged = false)
        {
            _isDirty = true;

            if (planningChanged)
            {
                _planningRevision++;

                ClearSuggestion();
            }

            UpdateProjectLabel();
        }


        // ==========================================
        // LOAD FLOOR PLAN IMAGE
        // ==========================================

        private void BtnLoadMap_Click(
            object sender,
            RoutedEventArgs e)
        {
            OpenFileDialog dialog = new()
            {
                Title = "Choose a floor plan",

                Filter =
                    "Image Files|" +
                    "*.png;*.jpg;*.jpeg;*.bmp"
            };

            if (dialog.ShowDialog() != true ||
                !ConfirmDiscard())
            {
                return;
            }

            try
            {
                byte[] bytes = File.ReadAllBytes(
                    dialog.FileName);

                if (bytes.Length > 25 * 1024 * 1024)
                {
                    throw new InvalidDataException(
                        "Floor plan image exceeds 25 MB.");
                }

                BitmapImage image = DecodeImage(bytes);

                ResetBothWorkflows();

                _floorPlan = image;
                _floorPlanBytes = bytes;

                _floorPlanFileName = Path.GetFileName(
                    dialog.FileName);

                _mapUnitsPerMeter = 35.0;
                _scaleCalibrated = false;
                _projectPath = null;
                _serverProjectId = null;
                _serverProjectName = null;

                ConfigureFloorPlan(image);
                UpdateScaleLabel();

                MarkDirty(true);

                TxtStatus.Text =
                    "Floor plan loaded. Save it as a " +
                    "new .wifimap project.";
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    "Unable to load image:\n" +
                    ex.Message,
                    "Floor Plan Error",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
        }


        // ==========================================
        // DECODE EMBEDDED FLOOR PLAN
        // ==========================================

        private static BitmapImage DecodeImage(
            byte[] bytes)
        {
            using MemoryStream stream = new(
                bytes,
                writable: false);

            BitmapImage image = new();

            image.BeginInit();

            image.CacheOption =
                BitmapCacheOption.OnLoad;

            image.StreamSource = stream;

            image.EndInit();

            if ((long)image.PixelWidth *
                image.PixelHeight > 20_000_000L)
            {
                throw new InvalidDataException(
                    "Floor plan exceeds 20 million pixels.");
            }

            image.Freeze();

            return image;
        }


        // ==========================================
        // CONFIGURE SHARED MAP DIMENSIONS
        // ==========================================

        private void ConfigureFloorPlan(BitmapImage image)
        {
            double width = image.Width;
            double height = image.Height;

            CanvasContainer.Width = width;
            CanvasContainer.Height = height;

            ImgFloorPlan.Width = width;
            ImgFloorPlan.Height = height;

            ImgHeatMapOverlay.Width = width;
            ImgHeatMapOverlay.Height = height;

            SurveyCanvas.Width = width;
            SurveyCanvas.Height = height;

            PlanningCanvas.Width = width;
            PlanningCanvas.Height = height;

            ImgFloorPlan.Source = image;

            TxtPlaceholder.Visibility =
                Visibility.Collapsed;
        }

        private void UpdateScaleLabel()
        {
            TxtScaleDisplay.Text =
                $"Scale: {_mapUnitsPerMeter:F1} map units/m"
                +
                (_scaleCalibrated
                    ? " (calibrated)"
                    : " (default — calibrate)");
        }


        // ==========================================
        // SWITCH WORKSPACES
        // ==========================================

        private void ModeTabs_SelectionChanged(
            object sender,
            SelectionChangedEventArgs e)
        {
            if (!ReferenceEquals(
                    e.OriginalSource,
                    ModeTabs) ||
                SurveyCanvas == null ||
                PlanningCanvas == null ||
                TxtWorkspaceTitle == null ||
                TxtStatus == null)
            {
                return;
            }

            CancelCalibration();
            AbortDrawing();

            bool survey = IsSurveyActive;

            SurveyCanvas.Visibility = survey
                ? Visibility.Visible
                : Visibility.Collapsed;

            PlanningCanvas.Visibility = survey
                ? Visibility.Collapsed
                : Visibility.Visible;

            TxtWorkspaceTitle.Text = survey
                ? "Live Wi-Fi Survey"
                : "Predictive Wi-Fi Planning";

            TxtWorkspaceSubtitle.Text = survey
                ? "Actual measurements and IDW interpolation"
                : "Simulated router placement and wall-aware coverage";

            TxtModeBadge.Text = survey
                ? "MEASURED"
                : "SIMULATED";

            TxtMapHint.Text = survey
                ? "Stand at a real location, then click " +
                  "the matching spot on the plan."
                : "Click to place a router, or select " +
                  "Draw Walls and drag a segment.";

            RefreshCurrentOverlay(false);
        }


        // ==========================================
        // PREDICTIVE DRAWING TOOL CHANGED
        // ==========================================

        private void PlanTool_Changed(
            object sender,
            RoutedEventArgs e)
        {
            if (PanelWallMaterial == null ||
                RadioDrawWalls == null)
            {
                return;
            }

            PanelWallMaterial.Visibility =
                RadioDrawWalls.IsChecked == true
                    ? Visibility.Visible
                    : Visibility.Collapsed;
        }

        private void CmbWallMaterial_SelectionChanged(
            object sender,
            SelectionChangedEventArgs e)
        {
            if (PanelCustomWallLoss == null)
                return;

            bool custom =
                CmbWallMaterial.SelectedItem
                    is ComboBoxItem item &&
                item.Tag?.ToString() == "Custom";

            PanelCustomWallLoss.Visibility = custom
                ? Visibility.Visible
                : Visibility.Collapsed;
        }


        // ==========================================
        // RENDER CURRENT WORKSPACE
        // ==========================================

        private void RefreshCurrentOverlay(bool notify)
        {
            if (ImgHeatMapOverlay == null)
                return;

            ImgHeatMapOverlay.Source = null;

            if (!HasFloorPlan)
            {
                if (notify)
                {
                    MessageBox.Show(
                        "Load a floor plan first.",
                        "No Floor Plan");
                }

                return;
            }

            Canvas canvas = IsSurveyActive
                ? SurveyCanvas
                : PlanningCanvas;

            int width = Math.Max(
                1,
                (int)Math.Ceiling(canvas.Width));

            int height = Math.Max(
                1,
                (int)Math.Ceiling(canvas.Height));

            try
            {
                if (IsSurveyActive)
                {
                    if (_samples.Count < 3)
                    {
                        if (notify)
                        {
                            MessageBox.Show(
                                "Collect at least three measurements " +
                                "in different locations.",
                                "More Measurements Needed",
                                MessageBoxButton.OK,
                                MessageBoxImage.Information);
                        }

                        return;
                    }

                    ImgHeatMapOverlay.Source =
                        HeatMapRenderer.RenderIdwHeatMap(
                            width,
                            height,
                            _samples,
                            _mapUnitsPerMeter);
                }
                else
                {
                    if (!_routerPosition.HasValue)
                    {
                        if (notify)
                        {
                            MessageBox.Show(
                                "Place a virtual router first.",
                                "Router Needed",
                                MessageBoxButton.OK,
                                MessageBoxImage.Information);
                        }

                        return;
                    }

                    ImgHeatMapOverlay.Source =
                        HeatMapRenderer.RenderPredictiveHeatMap(
                            width,
                            height,
                            _routerPosition.Value,
                            _walls,
                            _mapUnitsPerMeter);
                }
            }
            catch (Exception ex)
            {
                TxtStatus.Text =
                    "Heat map rendering failed: " +
                    ex.Message;

                if (notify)
                {
                    MessageBox.Show(
                        ex.Message,
                        "Rendering Error",
                        MessageBoxButton.OK,
                        MessageBoxImage.Warning);
                }
            }
        }


        // ==========================================
        // UPDATE WORKSPACE COUNTERS
        // ==========================================

        private void UpdateCounters()
        {
            TxtSurveyCount.Text =
                $"{_samples.Count} measurements"
                +
                (_samples.Count < 3
                    ? " (3 needed for IDW)"
                    : " (IDW ready)");

            TxtPlanningCount.Text =
                $"{_walls.Count} walls | "
                +
                (_routerPosition.HasValue
                    ? "Router placed"
                    : "No virtual router");
        }


        // ==========================================
        // RESET BOTH WORKSPACES
        // ==========================================

        private void ResetBothWorkflows()
        {
            _surveyRevision++;
            CancelCalibration();
            AbortDrawing();

            _samples.Clear();
            _surveyBssid = null;
            _surveySsid = null;

            _walls.Clear();
            _routerPosition = null;
            _routerMarker = null;

            SurveyCanvas.Children.Clear();
            PlanningCanvas.Children.Clear();

            CmbSelectedNetwork.Items.Clear();

            ImgHeatMapOverlay.Source = null;

            _planningRevision++;

            ClearSuggestion();

            UpdateCounters();
        }


        // ==========================================
        // LOGOUT
        // ==========================================

        private void BtnAccountSettings_Click(object sender, RoutedEventArgs e)
        {
            if (SessionService.CurrentToken is not string token) return;
            var settings = new AccountSettingsWindow(token) { Owner = this };
            settings.ShowDialog();
            if (!settings.RequiresSignIn) return;
            SessionService.ClearSession();
            _allowClose = true;
            new MainWindow().Show();
            Close();
        }

        private async void BtnLogout_Click(
            object sender,
            RoutedEventArgs e)
        {
            if (!ConfirmDiscard())
                return;

            IsEnabled = false;
            bool revoked = await SessionService.LogoutAsync();
            if (!revoked)
                MessageBox.Show("Logged out locally, but the server could not confirm session revocation. Sign in again to replace the old session.", "Session", MessageBoxButton.OK, MessageBoxImage.Warning);

            _allowClose = true;
            MainWindow login = new();

            login.Show();

            Close();
        }
    }
}
