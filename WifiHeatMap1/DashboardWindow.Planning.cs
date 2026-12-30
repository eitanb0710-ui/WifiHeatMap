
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
        // PREDICTIVE PLANNING CANVAS
        // ==========================================

        private void PlanningCanvas_MouseLeftButtonDown(
            object sender,
            MouseButtonEventArgs e)
        {
            if (!HasFloorPlan ||
                ModalScalePrompt.Visibility ==
                    Visibility.Visible)
            {
                return;
            }

            Point point =
                e.GetPosition(PlanningCanvas);

            if (_isCalibrating)
            {
                BeginLine(PlanningCanvas, point, true);
            }
            else if (RadioDrawWalls.IsChecked == true)
            {
                BeginLine(PlanningCanvas, point, false);
            }
            else
            {
                PlaceRouter(point, true);
            }
        }


        // ==========================================
        // PLACE OR REPOSITION ROUTER
        // ==========================================

        private void PlaceRouter(
            Point position,
            bool changed)
        {
            _routerPosition = position;

            if (_routerMarker != null)
            {
                PlanningCanvas.Children.Remove(
                    _routerMarker);
            }

            Grid marker = new()
            {
                Width = 36,
                Height = 36
            };

            marker.Children.Add(new Ellipse
            {
                Fill = Brushes.DarkRed,
                Stroke = Brushes.White,
                StrokeThickness = 2.5
            });

            marker.Children.Add(new TextBlock
            {
                Text = "AP",
                Foreground = Brushes.White,
                FontWeight = FontWeights.Bold,
                FontSize = 12,

                HorizontalAlignment =
                    HorizontalAlignment.Center,

                VerticalAlignment =
                    VerticalAlignment.Center
            });

            marker.ToolTip =
                "Virtual Wi-Fi router";

            marker.PreviewMouseLeftButtonDown +=
                (s, e) => e.Handled = true;

            _routerMarker = marker;

            Canvas.SetLeft(
                marker,
                position.X - 18);

            Canvas.SetTop(
                marker,
                position.Y - 18);

            PlanningCanvas.Children.Add(marker);

            if (changed)
            {
                MarkDirty(true);
            }

            UpdateCounters();
            RefreshCurrentOverlay(false);

            TxtStatus.Text =
                "Virtual router placed. Prediction updated.";
        }


        // ==========================================
        // GENERATE PREDICTIVE HEAT MAP
        // ==========================================

        private void BtnGeneratePrediction_Click(
            object sender,
            RoutedEventArgs e)
        {
            RefreshCurrentOverlay(true);
        }


        // ==========================================
        // CLEAR PREDICTIVE PLAN
        // ==========================================

        private void BtnClearPlanning_Click(
            object sender,
            RoutedEventArgs e)
        {
            if (_walls.Count == 0 &&
                !_routerPosition.HasValue)
            {
                return;
            }

            if (MessageBox.Show(
                "Delete the virtual router and all walls?",
                "Clear Prediction",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question)
                != MessageBoxResult.Yes)
            {
                return;
            }

            CancelCalibration();
            AbortDrawing();

            PlanningCanvas.Children.Clear();

            _walls.Clear();
            _routerPosition = null;
            _routerMarker = null;

            MarkDirty(true);

            UpdateCounters();
            RefreshCurrentOverlay(false);

            TxtStatus.Text =
                "Predictive plan cleared. " +
                "Live Survey remains unchanged.";
        }


        // ==========================================
        // RUN AUTOMATIC ROUTER OPTIMIZATION
        // ==========================================

        private async void BtnOptimize_Click(
            object sender,
            RoutedEventArgs e)
        {
            if (!HasFloorPlan)
            {
                MessageBox.Show(
                    "Load a floor plan first.",
                    "No Floor Plan",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);

                return;
            }

            string raw =
                TxtCoverageThreshold.Text.Trim()
                    .Replace(',', '.');

            if (!double.TryParse(
                    raw,
                    NumberStyles.Float,
                    CultureInfo.InvariantCulture,
                    out double threshold) ||
                !double.IsFinite(threshold) ||
                threshold < -100 ||
                threshold > -30)
            {
                MessageBox.Show(
                    "Enter an RSSI target between " +
                    "-100 and -30 dBm.",
                    "Invalid Coverage Target",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);

                return;
            }

            if (!_scaleCalibrated &&
                MessageBox.Show(
                    "The floor plan is not calibrated. " +
                    "Optimization may be misleading. " +
                    "Continue anyway?",
                    "Calibration Recommended",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Warning)
                != MessageBoxResult.Yes)
            {
                return;
            }

            if (_isOptimizing)
                return;

            ClearSuggestion();

            _isOptimizing = true;
            BtnOptimize.IsEnabled = false;

            TxtOptimizerResult.Text =
                "Evaluating candidate locations...";

            TxtStatus.Text =
                "Finding best virtual router location...";

            // Copy wall geometry before background work.
            List<WallSegment> snapshot =
                _walls.Select(
                    w => new WallSegment
                    {
                        Start = w.Start,
                        End = w.End,
                        Material = w.Material,

                        CustomAttenuationDb =
                            w.CustomAttenuationDb
                    }).ToList();

            double width = PlanningCanvas.Width;
            double height = PlanningCanvas.Height;
            double scale = _mapUnitsPerMeter;

            Point? current = _routerPosition;
            BitmapImage floorPlanSnapshot = _floorPlan!;
            int revision = _planningRevision;
            var approvedMask = _reviewedMaskRevision == revision ? _reviewedMask : null;

            try
            {
                RouterOptimizationResult result =
                    await Task.Run(
                        () => RouterOptimizer.FindBest(
                            width,
                            height,
                            snapshot,
                            scale,
                            threshold,
                            current,
                            floorPlanSnapshot, approvedMask));

                // Do not apply an outdated result.
                if (revision != _planningRevision ||
                    !HasFloorPlan)
                {
                    TxtOptimizerResult.Text =
                        "Plan changed. Run optimization again.";

                    return;
                }

                _suggestion = result;

                AddSuggestionMarker(
                    result.BestPosition);

                BtnAcceptBest.IsEnabled = true;

                string before =
                    result.PreviousCoveragePercent.HasValue
                        ? $"Current: " +
                          $"{result.PreviousCoveragePercent.Value:F1}% | "
                        : "No current router | ";

                TxtOptimizerResult.Text =
                    before +
                    $"Suggested: {result.BestCoveragePercent:F1}% " +
                    $"covered at {threshold:F0} dBm. " +
                    $"Checked {result.CandidateCount} locations. " + result.DetectionMode;

                TxtStatus.Text =
                    "Green marker shows suggested router " +
                    "position. Click Apply to use it.";
            }
            catch (Exception ex)
            {
                TxtOptimizerResult.Text =
                    "Optimization failed: " +
                    ex.Message;
            }
            finally
            {
                _isOptimizing = false;
                BtnOptimize.IsEnabled = true;
            }
        }


        // ==========================================
        // APPLY OPTIMIZER RECOMMENDATION
        // ==========================================

        private void BtnAcceptBest_Click(
            object sender,
            RoutedEventArgs e)
        {
            if (_suggestion == null)
                return;

            Point best = _suggestion.BestPosition;
            double score =
                _suggestion.BestCoveragePercent;

            // Moves the actual simulated router.
            PlaceRouter(best, true);

            RadioPlaceAp.IsChecked = true;

            TxtOptimizerResult.Text =
                $"Applied suggested router position " +
                $"({score:F1}% modeled coverage).";
        }


        // ==========================================
        // DRAW SUGGESTED ROUTER MARKER
        // ==========================================

        private void AddSuggestionMarker(Point position)
        {
            Grid marker = new()
            {
                Width = 40,
                Height = 40
            };

            marker.Children.Add(new Ellipse
            {
                Fill = Brushes.ForestGreen,
                Stroke = Brushes.White,
                StrokeThickness = 3
            });

            marker.Children.Add(new TextBlock
            {
                Text = "BEST",
                Foreground = Brushes.White,
                FontSize = 9,
                FontWeight = FontWeights.Bold,

                HorizontalAlignment =
                    HorizontalAlignment.Center,

                VerticalAlignment =
                    VerticalAlignment.Center
            });

            marker.IsHitTestVisible = false;

            marker.ToolTip =
                "Suggested router position " +
                "(not applied yet)";

            Canvas.SetLeft(
                marker,
                position.X - 20);

            Canvas.SetTop(
                marker,
                position.Y - 20);

            PlanningCanvas.Children.Add(marker);

            _suggestionMarker = marker;
        }


        // ==========================================
        // INVALIDATE OLD OPTIMIZATION RESULT
        // ==========================================

        private void ClearSuggestion()
        {
            if (PlanningCanvas != null &&
                _suggestionMarker != null)
            {
                PlanningCanvas.Children.Remove(
                    _suggestionMarker);
            }

            _suggestionMarker = null;
            _suggestion = null;

            if (BtnAcceptBest != null)
            {
                BtnAcceptBest.IsEnabled = false;
            }

            if (TxtOptimizerResult != null)
            {
                TxtOptimizerResult.Text =
                    "Run optimization to compare coverage.";
            }
        }


        // ==========================================
        // BEGIN WALL OR CALIBRATION LINE
        // ==========================================

        private void BeginLine(
            Canvas canvas,
            Point start,
            bool calibration)
        {
            AbortDrawing();

            _isDrawing = true;
            _drawingCanvas = canvas;
            _dragStart = start;

            _previewLine = new Line
            {
                X1 = start.X,
                Y1 = start.Y,
                X2 = start.X,
                Y2 = start.Y,

                Stroke = calibration
                    ? Brushes.Magenta
                    : GetWallColor(),

                StrokeThickness =
                    calibration ? 3 : 4,

                IsHitTestVisible = false
            };

            if (calibration)
            {
                _previewLine.StrokeDashArray =
                    new DoubleCollection { 5, 3 };
            }

            canvas.Children.Add(_previewLine);
            canvas.CaptureMouse();
        }


        // ==========================================
        // UPDATE LINE WHILE DRAGGING
        // ==========================================

        private void MapCanvas_MouseMove(
            object sender,
            MouseEventArgs e)
        {
            if (!_isDrawing ||
                _drawingCanvas == null ||
                _previewLine == null ||
                !ReferenceEquals(sender, _drawingCanvas))
            {
                return;
            }

            Point p = ClampToCanvas(
                e.GetPosition(_drawingCanvas),
                _drawingCanvas);

            _previewLine.X2 = p.X;
            _previewLine.Y2 = p.Y;
        }


        // ==========================================
        // FINISH WALL OR CALIBRATION LINE
        // ==========================================

        private void MapCanvas_MouseLeftButtonUp(
            object sender,
            MouseButtonEventArgs e)
        {
            if (!_isDrawing ||
                _drawingCanvas == null ||
                _previewLine == null ||
                !ReferenceEquals(sender, _drawingCanvas))
            {
                return;
            }

            Canvas canvas = _drawingCanvas;
            Line line = _previewLine;

            Point end = ClampToCanvas(
                e.GetPosition(canvas),
                canvas);

            line.X2 = end.X;
            line.Y2 = end.Y;

            _isDrawing = false;
            _drawingCanvas = null;
            _previewLine = null;

            if (canvas.IsMouseCaptured)
            {
                canvas.ReleaseMouseCapture();
            }

            double length =
                (end - _dragStart).Length;

            if (length <= 5)
            {
                canvas.Children.Remove(line);

                TxtStatus.Text =
                    "Line too short. Drag farther.";

                return;
            }

            // CALIBRATION

            if (_isCalibrating)
            {
                _calibrationCanvas = canvas;
                _calibrationLine = line;
                _calibrationLineLength = length;

                ModalScalePrompt.Visibility =
                    Visibility.Visible;

                TxtMetersInput.Focus();
                TxtMetersInput.SelectAll();

                return;
            }

            // WALL DRAWING IS PREDICTIVE ONLY

            if (!ReferenceEquals(
                    canvas,
                    PlanningCanvas) ||
                RadioDrawWalls.IsChecked != true)
            {
                canvas.Children.Remove(line);
                return;
            }

            WallMaterial material =
                GetWallMaterial();

            double customLoss = 3.0;

            if (material == WallMaterial.Custom)
            {
                string raw =
                    TxtCustomDb.Text.Trim()
                        .Replace(',', '.');

                if (!double.TryParse(
                        raw,
                        NumberStyles.Float,
                        CultureInfo.InvariantCulture,
                        out customLoss) ||
                    !double.IsFinite(customLoss) ||
                    customLoss < 0 ||
                    customLoss > 100)
                {
                    canvas.Children.Remove(line);

                    MessageBox.Show(
                        "Custom wall loss must be " +
                        "between 0 and 100 dB.",
                        "Invalid Wall Loss",
                        MessageBoxButton.OK,
                        MessageBoxImage.Warning);

                    return;
                }
            }

            WallSegment wall = new()
            {
                Start = _dragStart,
                End = end,
                Material = material,

                CustomAttenuationDb =
                    customLoss
            };

            _walls.Add(wall);

            MarkDirty(true);
            UpdateCounters();
            RefreshCurrentOverlay(false);

            TxtStatus.Text =
                $"Added {material} wall " +
                $"({_walls.Count} walls total).";
        }


        // ==========================================
        // RESTORE SAVED WALL VISUAL
        // ==========================================

        private void AddWallVisual(WallSegment wall)
        {
            Line line = new()
            {
                X1 = wall.Start.X,
                Y1 = wall.Start.Y,

                X2 = wall.End.X,
                Y2 = wall.End.Y,

                Stroke = WallColor(wall.Material),
                StrokeThickness = 4,

                IsHitTestVisible = false
            };

            PlanningCanvas.Children.Add(line);
        }


        // ==========================================
        // CLAMP MOUSE POSITION
        // ==========================================

        private static Point ClampToCanvas(
            Point p,
            Canvas canvas)
        {
            return new Point(
                Math.Clamp(p.X, 0, canvas.Width),
                Math.Clamp(p.Y, 0, canvas.Height));
        }


        // ==========================================
        // CANCEL INCOMPLETE LINE
        // ==========================================

        private void AbortDrawing()
        {
            if (_drawingCanvas != null)
            {
                if (_previewLine != null)
                {
                    _drawingCanvas.Children.Remove(
                        _previewLine);
                }

                if (_drawingCanvas.IsMouseCaptured)
                {
                    _drawingCanvas.ReleaseMouseCapture();
                }
            }

            _isDrawing = false;
            _previewLine = null;
            _drawingCanvas = null;
        }


        // ==========================================
        // WALL MATERIAL AND COLOR
        // ==========================================

        private WallMaterial GetWallMaterial()
        {
            if (CmbWallMaterial.SelectedItem
                    is ComboBoxItem item &&
                Enum.TryParse(
                    item.Tag?.ToString(),
                    out WallMaterial result))
            {
                return result;
            }

            return WallMaterial.Drywall;
        }

        private Brush GetWallColor()
        {
            return WallColor(GetWallMaterial());
        }

        private static Brush WallColor(
            WallMaterial material)
        {
            return material switch
            {
                WallMaterial.Glass =>
                    Brushes.LightBlue,

                WallMaterial.Brick =>
                    Brushes.Orange,

                WallMaterial.Concrete =>
                    Brushes.Red,

                WallMaterial.Custom =>
                    Brushes.MediumPurple,

                _ => Brushes.Gold
            };
        }


        // ==========================================
        // START SHARED DISTANCE CALIBRATION
        // ==========================================

        private void BtnCalibrate_Click(
            object sender,
            RoutedEventArgs e)
        {
            if (!HasFloorPlan)
            {
                MessageBox.Show(
                    "Load a floor plan first.",
                    "No Floor Plan",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);

                return;
            }

            if (_isCalibrating)
            {
                CancelCalibration();

                TxtStatus.Text =
                    "Calibration canceled; " +
                    "existing scale kept.";

                return;
            }

            AbortDrawing();

            _isCalibrating = true;

            BtnCalibrate.Content =
                "Cancel Calibration";

            TxtStatus.Text =
                "Drag along a known distance " +
                "on the floor plan.";

            TxtMapHint.Text =
                "CALIBRATION: Drag across a known length.";
        }


        // ==========================================
        // APPLY CALIBRATED SCALE
        // ==========================================

        private void BtnApplyScale_Click(
            object sender,
            RoutedEventArgs e)
        {
            string raw =
                TxtMetersInput.Text.Trim()
                    .Replace(',', '.');

            if (!double.TryParse(
                    raw,
                    NumberStyles.Float,
                    CultureInfo.InvariantCulture,
                    out double meters) ||
                !double.IsFinite(meters) ||
                meters <= 0)
            {
                MessageBox.Show(
                    "Enter a positive distance in meters.",
                    "Invalid Distance",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);

                return;
            }

            double scale =
                _calibrationLineLength / meters;

            if (!double.IsFinite(scale) ||
                scale <= 0 ||
                scale > 100000)
            {
                MessageBox.Show(
                    "The resulting scale is invalid.",
                    "Invalid Scale",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);

                return;
            }

            _mapUnitsPerMeter = scale;
            _scaleCalibrated = true;

            CancelCalibration();

            UpdateScaleLabel();
            MarkDirty(true);
            RefreshCurrentOverlay(false);

            TxtStatus.Text =
                $"Calibrated: {_mapUnitsPerMeter:F1} " +
                "map units per meter.";
        }


        // ==========================================
        // CANCEL CALIBRATION
        // ==========================================

        private void BtnCancelScale_Click(
            object sender,
            RoutedEventArgs e)
        {
            CancelCalibration();

            TxtStatus.Text =
                "Calibration canceled. Existing scale kept.";
        }

        private void CancelCalibration()
        {
            if (_isDrawing)
                AbortDrawing();

            if (_calibrationCanvas != null &&
                _calibrationLine != null)
            {
                _calibrationCanvas.Children.Remove(
                    _calibrationLine);
            }

            _calibrationCanvas = null;
            _calibrationLine = null;

            _calibrationLineLength = 0;
            _isCalibrating = false;

            if (ModalScalePrompt != null)
            {
                ModalScalePrompt.Visibility =
                    Visibility.Collapsed;
            }

            if (BtnCalibrate != null)
            {
                BtnCalibrate.Content =
                    "Calibrate Distance";
            }
        }


    }
}
