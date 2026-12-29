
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
        // SCAN WIFI NETWORKS
        // ==========================================

        private bool _scanBusy;
        private int _surveyRevision;

        /// <summary>Scans native Wi-Fi on a background thread, then updates the access-point list.</summary>
        private async void BtnRefreshNetworks_Click(
            object sender,
            RoutedEventArgs e)
        {
            if (_scanBusy) return;
            _scanBusy = true;
            int revision = _surveyRevision;
            string? previous =
                (CmbSelectedNetwork.SelectedItem
                    as ComboBoxItem)?.Tag?.ToString();

            TxtStatus.Text = "Scanning Wi-Fi networks...";
            try
            {
                var networks = await Task.Run(() => _wifiScanner.ScanNetworks());
                if (revision != _surveyRevision || !IsLoaded) return;
                CmbSelectedNetwork.Items.Clear();
                HashSet<string> seen = new(
                    StringComparer.OrdinalIgnoreCase);

                ComboBoxItem? preferred = null;

                foreach (AccessPointInfo ap
                         in networks)
                {
                    if (string.IsNullOrWhiteSpace(ap.Bssid) ||
                        !seen.Add(ap.Bssid))
                    {
                        continue;
                    }

                    string ssid =
                        string.IsNullOrWhiteSpace(ap.Ssid)
                            ? "[Hidden network]"
                            : ap.Ssid;

                    ComboBoxItem item = new()
                    {
                        Content =
                            $"{ssid} | {ap.Rssi} dBm | " +
                            $"{ap.Bssid}",

                        Tag = ap.Bssid,

                        ToolTip =
                            $"SSID: {ssid}\n" +
                            $"BSSID: {ap.Bssid}\n" +
                            $"RSSI: {ap.Rssi} dBm"
                    };

                    CmbSelectedNetwork.Items.Add(item);

                    if (string.Equals(
                        ap.Bssid,
                        previous ?? _surveyBssid,
                        StringComparison.OrdinalIgnoreCase))
                    {
                        preferred = item;
                    }
                }

                if (preferred != null)
                {
                    CmbSelectedNetwork.SelectedItem =
                        preferred;
                }

                TxtStatus.Text =
                    CmbSelectedNetwork.Items.Count > 0
                        ? $"Found {CmbSelectedNetwork.Items.Count} " +
                          "access points. Select one."
                        : "No access points detected. " +
                          "Check Wi-Fi and Windows location permissions.";
            }
            catch (Exception ex)
            {
                TxtStatus.Text =
                    "Wi-Fi scan failed: " + ex.Message;
            }
            finally { _scanBusy = false; }
        }


        // ==========================================
        // LIVE SURVEY CANVAS
        // ==========================================

        private void SurveyCanvas_MouseLeftButtonDown(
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
                e.GetPosition(SurveyCanvas);

            if (_isCalibrating)
            {
                BeginLine(SurveyCanvas, point, true);
            }
            else
            {
                RecordSurveyPoint(point);
            }
        }


        // ==========================================
        // RECORD REAL RSSI SAMPLE
        // ==========================================

        /// <summary>Records a sample for the selected BSSID without blocking the UI thread.</summary>
        private async void RecordSurveyPoint(Point position)
        {
            if (_scanBusy) return;
            if (CmbSelectedNetwork.SelectedItem
                    is not ComboBoxItem selected ||
                selected.Tag is not string bssid ||
                string.IsNullOrWhiteSpace(bssid))
            {
                MessageBox.Show(
                    "Select an access point first.",
                    "No Network",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);

                return;
            }

            if (_samples.Count > 0 &&
                !string.Equals(
                    _surveyBssid,
                    bssid,
                    StringComparison.OrdinalIgnoreCase))
            {
                MessageBox.Show(
                    "This survey contains readings " +
                    "from another BSSID. Clear Measurements " +
                    "before switching.",
                    "Different Access Point",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);

                return;
            }

            _scanBusy = true;
            int revision = _surveyRevision;
            TxtStatus.Text = "Measuring signal strength...";
            try
            {
                var networks = await Task.Run(() => _wifiScanner.ScanNetworks());
                if (revision != _surveyRevision || !IsLoaded ||
                    ((CmbSelectedNetwork.SelectedItem as ComboBoxItem)?.Tag as string) != bssid) return;
                AccessPointInfo? ap =
                    networks
                        .FirstOrDefault(
                            n => string.Equals(
                                n.Bssid,
                                bssid,
                                StringComparison.OrdinalIgnoreCase));

                if (ap == null)
                {
                    TxtStatus.Text =
                        "Selected access point not found. " +
                        "Refresh the list.";

                    return;
                }

                if (ap.Rssi >= 0 || ap.Rssi < -120)
                {
                    TxtStatus.Text =
                        "Invalid RSSI; no sample recorded.";

                    return;
                }

                _samples.Add(new SamplePoint
                {
                    Position = position,
                    Rssi = ap.Rssi
                });

                _surveyBssid = bssid;
                _surveySsid = ap.Ssid;

                AddSurveyMarker(
                    _samples.Count,
                    position,
                    ap.Rssi,
                    ap.Ssid,
                    bssid);

                MarkDirty();
                UpdateCounters();
                RefreshCurrentOverlay(false);

                TxtStatus.Text =
                    _samples.Count < 3
                        ? $"Recorded {ap.Rssi} dBm. " +
                          $"{3 - _samples.Count} more for IDW."
                        : $"Recorded {ap.Rssi} dBm. " +
                          $"IDW updated ({_samples.Count} points).";
            }
            catch (Exception ex)
            {
                TxtStatus.Text =
                    "Measurement failed: " +
                    ex.Message;
            }
            finally { _scanBusy = false; }
        }


        // ==========================================
        // DRAW A SURVEY MARKER
        // ==========================================

        private void AddSurveyMarker(
            int number,
            Point position,
            double rssi,
            string ssid,
            string bssid)
        {
            Grid marker = new()
            {
                Width = 24,
                Height = 24
            };

            marker.Children.Add(new Ellipse
            {
                Fill = Brushes.DeepSkyBlue,
                Stroke = Brushes.White,
                StrokeThickness = 2
            });

            marker.Children.Add(new TextBlock
            {
                Text = number.ToString(),
                Foreground = Brushes.Black,
                FontWeight = FontWeights.Bold,
                FontSize = 11,

                HorizontalAlignment =
                    HorizontalAlignment.Center,

                VerticalAlignment =
                    VerticalAlignment.Center
            });

            marker.ToolTip =
                $"Sample {number}\n" +
                $"SSID: {ssid}\n" +
                $"BSSID: {bssid}\n" +
                $"RSSI: {rssi} dBm";

            marker.PreviewMouseLeftButtonDown +=
                (s, args) => args.Handled = true;

            Canvas.SetLeft(
                marker,
                position.X - 12);

            Canvas.SetTop(
                marker,
                position.Y - 12);

            SurveyCanvas.Children.Add(marker);
        }


        // ==========================================
        // GENERATE LIVE SURVEY HEAT MAP
        // ==========================================

        private void BtnGenerateSurvey_Click(
            object sender,
            RoutedEventArgs e)
        {
            RefreshCurrentOverlay(true);
        }


        // ==========================================
        // CLEAR LIVE SURVEY
        // ==========================================

        private void BtnClearSurvey_Click(
            object sender,
            RoutedEventArgs e)
        {
            if (_samples.Count == 0)
                return;

            if (MessageBox.Show(
                "Delete all survey measurements?",
                "Clear Survey",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question)
                != MessageBoxResult.Yes)
            {
                return;
            }

            CancelCalibration();

            SurveyCanvas.Children.Clear();

            _surveyRevision++;
            _samples.Clear();
            _surveyBssid = null;
            _surveySsid = null;

            MarkDirty();

            UpdateCounters();
            RefreshCurrentOverlay(false);

            TxtStatus.Text =
                "Survey cleared. Predictive plan " +
                "remains unchanged.";
        }


    }
}
