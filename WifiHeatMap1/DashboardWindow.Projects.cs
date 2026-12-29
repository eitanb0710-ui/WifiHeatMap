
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
    public partial class DashboardWindow
    {
        // ==========================================
        // SAVE PROJECT / SAVE AS
        // ==========================================

        private void BtnSaveProject_Click(
            object sender,
            RoutedEventArgs e)
        {
            SaveProject(false);
        }

        private void BtnSaveAs_Click(
            object sender,
            RoutedEventArgs e)
        {
            SaveProject(true);
        }

        private bool SaveProject(bool saveAs)
        {
            if (_floorPlanBytes == null)
            {
                MessageBox.Show(
                    "Load a floor plan before saving.",
                    "Nothing to Save",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);

                return false;
            }

            string? path = _projectPath;

            if (saveAs || string.IsNullOrWhiteSpace(path))
            {
                SaveFileDialog dialog = new()
                {
                    Title = "Save WiFi Heat Map project",

                    Filter =
                        "WiFi Heat Map Project (*.wifimap)|" +
                        "*.wifimap",

                    DefaultExt = ".wifimap",
                    AddExtension = true,

                    FileName = _projectPath == null
                        ? "My WiFi Map.wifimap"
                        : Path.GetFileName(_projectPath)
                };

                if (dialog.ShowDialog() != true)
                    return false;

                path = dialog.FileName;
            }

            try
            {
                WifiMapProject data = CaptureProject();

                ProjectStorage.Save(
                    path!,
                    data,
                    _floorPlanBytes);

                _projectPath = path;
                _serverProjectId = null;
                _serverProjectName = null;
                _isDirty = false;

                UpdateProjectLabel();

                TxtStatus.Text =
                    "Project saved: " +
                    Path.GetFileName(path);

                return true;
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    "Could not save project:\n" +
                    ex.Message,
                    "Save Error",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);

                return false;
            }
        }


        // ==========================================
        // OPEN PROJECT
        // ==========================================

        private void BtnOpenProject_Click(
            object sender,
            RoutedEventArgs e)
        {
            if (!ConfirmDiscard())
                return;

            OpenFileDialog dialog = new()
            {
                Title = "Open WiFi Heat Map project",

                Filter =
                    "WiFi Heat Map Project (*.wifimap)|" +
                    "*.wifimap"
            };

            if (dialog.ShowDialog() != true)
                return;

            try
            {
                // Validate before changing current work.
                LoadedWifiMapProject loaded =
                    ProjectStorage.Load(dialog.FileName);

                ApplyLoadedProject(loaded, dialog.FileName, null, null);
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    "Could not open project:\n" +
                    ex.Message,
                    "Open Project Error",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
        }


        private WifiMapProject CaptureProject()
        {
            return new WifiMapProject()
            {
                FloorPlanFileName = _floorPlanFileName,

                MapUnitsPerMeter = _mapUnitsPerMeter,
                ScaleCalibrated = _scaleCalibrated,

                SurveyBssid = _surveyBssid,
                SurveySsid = _surveySsid,

                RouterPosition = _routerPosition.HasValue
                    ? MapPointData.FromPoint(
                        _routerPosition.Value)
                    : null,

                ShowPredictiveWorkspace =
                    !IsSurveyActive,

                Samples = _samples.Select(
                    s => new SurveySampleData
                    {
                        X = s.Position.X,
                        Y = s.Position.Y,
                        Rssi = s.Rssi
                    }).ToList(),

                Walls = _walls.Select(
                    w => new WallData
                    {
                        X1 = w.Start.X,
                        Y1 = w.Start.Y,
                        X2 = w.End.X,
                        Y2 = w.End.Y,

                        Material = w.Material.ToString(),

                        CustomAttenuationDb =
                            w.CustomAttenuationDb
                    }).ToList()
            };
        }

        private void ApplyLoadedProject(LoadedWifiMapProject loaded, string? localPath, long? serverId, string? serverName)
        {
            BitmapImage image = DecodeImage(
                loaded.FloorPlanBytes);

            ValidatePositions(
                loaded.Project,
                image.Width,
                image.Height);

            // Everything was decoded successfully.
            ResetBothWorkflows();

            _floorPlan = image;
            _floorPlanBytes = loaded.FloorPlanBytes;

            _floorPlanFileName = Path.GetFileName(
                loaded.Project.FloorPlanFileName);

            _mapUnitsPerMeter =
                loaded.Project.MapUnitsPerMeter;

            _scaleCalibrated =
                loaded.Project.ScaleCalibrated;

            ConfigureFloorPlan(image);

            // Restore the network identity.
            _surveyBssid =
                loaded.Project.SurveyBssid;

            _surveySsid =
                loaded.Project.SurveySsid;

            RestoreSavedNetwork();

            // Restore actual RSSI samples.
            foreach (SurveySampleData s
                     in loaded.Project.Samples)
            {
                Point position = new Point(s.X, s.Y);

                _samples.Add(new SamplePoint
                {
                    Position = position,
                    Rssi = s.Rssi
                });

                AddSurveyMarker(
                    _samples.Count,
                    position,
                    s.Rssi,
                    _surveySsid ?? "Saved network",
                    _surveyBssid ?? "");
            }

            // Restore walls and materials.
            foreach (WallData w
                     in loaded.Project.Walls)
            {
                WallMaterial material =
                    Enum.Parse<WallMaterial>(
                        w.Material);

                WallSegment segment = new()
                {
                    Start = new Point(w.X1, w.Y1),
                    End = new Point(w.X2, w.Y2),

                    Material = material,

                    CustomAttenuationDb =
                        w.CustomAttenuationDb
                };

                _walls.Add(segment);
                AddWallVisual(segment);
            }

            // Restore the virtual router.
            if (loaded.Project.RouterPosition != null)
            {
                PlaceRouter(
                    loaded.Project.RouterPosition.ToPoint(),
                    false);
            }

            // Restore the last selected workspace.
            ModeTabs.SelectedItem =
                loaded.Project.ShowPredictiveWorkspace
                    ? TabPlanning
                    : TabSurvey;

            UpdateScaleLabel();
            UpdateCounters();
            RefreshCurrentOverlay(false);

            _projectPath = localPath;
            _serverProjectId = serverId;
            _serverProjectName = serverName;
            _isDirty = false;

            UpdateProjectLabel();

            TxtStatus.Text =
                "Opened " +
                (serverName ?? Path.GetFileName(localPath));
        }

        private void BtnServerProjects_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var manager = new ServerProjectsWindow(
                    _floorPlanBytes == null ? null : CaptureProject(),
                    _floorPlanBytes, _serverProjectId) { Owner = this };
                manager.ShowDialog();

                if (manager.SavedCurrentId is long saved)
                {
                    _serverProjectId = saved;
                    _serverProjectName = manager.SavedCurrentName;
                    _projectPath = null;
                    _isDirty = false;
                    UpdateProjectLabel();
                    TxtStatus.Text = "Project saved on server.";
                }
                if (manager.DeletedCurrent && manager.SavedCurrentId is null)
                {
                    _serverProjectId = null;
                    _serverProjectName = null;
                    MarkDirty();
                }
                if (manager.RenamedCurrentName is string renamed && _serverProjectId != null)
                {
                    _serverProjectName = renamed;
                    UpdateProjectLabel();
                }

                if (manager.OpenedProject is not null && ConfirmDiscard())
                    ApplyLoadedProject(manager.OpenedProject, null, manager.OpenedId, manager.OpenedName);
            }
            catch (Exception ex)
            {
                MessageBox.Show("Server project error: " + ex.Message, "Server Projects",
                    MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        // ==========================================
        // VALIDATE LOADED MAP OBJECT POSITIONS
        // ==========================================

        private static void ValidatePositions(
            WifiMapProject project,
            double width,
            double height)
        {
            static bool Inside(
                double x,
                double y,
                double w,
                double h)
            {
                return x >= 0 &&
                       y >= 0 &&
                       x <= w &&
                       y <= h;
            }

            foreach (SurveySampleData s in project.Samples)
            {
                if (!Inside(
                    s.X, s.Y, width, height))
                {
                    throw new InvalidDataException(
                        "A measurement is outside the floor plan.");
                }
            }

            foreach (WallData wall in project.Walls)
            {
                if (!Inside(
                        wall.X1,
                        wall.Y1,
                        width,
                        height) ||
                    !Inside(
                        wall.X2,
                        wall.Y2,
                        width,
                        height))
                {
                    throw new InvalidDataException(
                        "A wall is outside the floor plan.");
                }
            }

            if (project.RouterPosition != null &&
                !Inside(
                    project.RouterPosition.X,
                    project.RouterPosition.Y,
                    width,
                    height))
            {
                throw new InvalidDataException(
                    "The router is outside the floor plan.");
            }
        }


        // ==========================================
        // RESTORE SAVED NETWORK SELECTION
        // ==========================================

        private void RestoreSavedNetwork()
        {
            CmbSelectedNetwork.Items.Clear();

            if (string.IsNullOrWhiteSpace(_surveyBssid))
                return;

            ComboBoxItem saved = new()
            {
                Content =
                    $"{_surveySsid ?? "Saved AP"} | " +
                    $"{_surveyBssid} (saved)",

                Tag = _surveyBssid
            };

            CmbSelectedNetwork.Items.Add(saved);

            CmbSelectedNetwork.SelectedItem = saved;
        }


    }
}
