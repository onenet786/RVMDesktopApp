using System;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace RVMDesktopApp;

public partial class MainWindow : Window
{
    private const string DefaultComPort = "COM25";
    private const string DefaultMaterial = "PLASTIC";
    private static readonly TimeSpan ScanTimeout = TimeSpan.FromSeconds(6);

    private readonly SerialManager serial = new();
    private readonly DispatcherTimer scanTimer = new();

    private bool databaseAvailable;
    private bool machineStarted;
    private int totalItems;
    private int totalPoints;
    private int smallCount;
    private int mediumCount;
    private int largeCount;
    private int rejectedCount;

    private readonly ObservableCollection<string> telemetryLog = new();
    private readonly List<string> adPlaylist = new();
    private int adPlaylistIndex;

    public MainWindow()
    {
        InitializeComponent();

        Loaded += MainWindow_Loaded;
        Closed += MainWindow_Closed;
        serial.DataReceived += Serial_DataReceived;
        AdvertisementPlayer.MediaFailed += AdvertisementPlayer_MediaFailed;

        scanTimer.Interval = ScanTimeout;
        scanTimer.Tick += ScanTimer_Tick;

        TelemetryList.ItemsSource = telemetryLog;
    }

    private void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        StartAdvertisement();
        CheckDatabase();
        ConnectArduino();
    }

    private void MainWindow_Closed(object? sender, EventArgs e)
    {
        AdvertisementPlayer.Close();
        AdvertisementPlayer.Source = null;
        serial.Disconnect();
    }

    private void ScanTimer_Tick(object? sender, EventArgs e)
    {
        scanTimer.Stop();

        if (!machineStarted)
        {
            return;
        }

        StatusText.Text = "Scan Timeout";
        StatusText.Foreground = Brushes.OrangeRed;
        BottleInfoText.Text = "Remove bottle and try again";

        if (serial.IsConnected)
        {
            serial.SendCommand("RESET");
        }
    }

    private void Window_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.D8 || e.Key == Key.NumPad8)
        {
            ToggleTelemetry();
            e.Handled = true;
            return;
        }

        if (e.Key == Key.Escape)
        {
            if (TelemetryPanel.Visibility == Visibility.Visible)
            {
                ToggleTelemetry();
                e.Handled = true;
                return;
            }

            Close();
            return;
        }

        switch (e.Key)
        {
            case Key.D0:
            case Key.NumPad0:
                StartMachine();
                break;

            case Key.S:
                StopMachine();
                break;

            case Key.A:
                OpenAdmin();
                break;

            case Key.D9:
            case Key.NumPad9:
                BrowseVideo();
                break;
        }
    }

    private void ToggleTelemetry()
    {
        if (TelemetryPanel.Visibility == Visibility.Visible)
        {
            TelemetryPanel.Visibility = Visibility.Collapsed;
            AdPanel.SetValue(Grid.ColumnProperty, 0);
            BottomGrid.ColumnDefinitions[1].Width = new GridLength(0);
            BottomGrid.ColumnDefinitions[2].Width = new GridLength(0);
        }
        else
        {
            AdPanel.SetValue(Grid.ColumnProperty, 2);
            BottomGrid.ColumnDefinitions[0].Width = new GridLength(1, GridUnitType.Star);
            BottomGrid.ColumnDefinitions[1].Width = new GridLength(18);
            BottomGrid.ColumnDefinitions[2].Width = new GridLength(340);
            TelemetryPanel.Visibility = Visibility.Visible;
            TelemetryScroll.ScrollToEnd();
        }
    }

    private void StartButton_Click(object sender, RoutedEventArgs e) => StartMachine();

    private void StopButton_Click(object sender, RoutedEventArgs e) => StopMachine();

    private void AdminButton_Click(object sender, RoutedEventArgs e) => OpenAdmin();

    private void BrowseVideo()
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Select Advertisement Video",
            Filter = "Video Files|*.mp4;*.avi;*.wmv;*.mkv;*.mov;*.m4v|All Files|*.*",
            Multiselect = true
        };

        if (dialog.ShowDialog() != true)
        {
            return;
        }

        adPlaylist.Clear();
        foreach (string file in dialog.FileNames)
        {
            adPlaylist.Add(file);
        }

        adPlaylistIndex = 0;
        PlayAdVideo(adPlaylist[0]);
        LogTelemetry($"[AD] Loaded {adPlaylist.Count} video(s) from browse");
    }

    private void OpenAdmin()
    {
        new AdminWindow { Owner = this }.ShowDialog();
    }

    private void AdvertisementPlayer_MediaEnded(object sender, RoutedEventArgs e)
    {
        if (adPlaylist.Count > 1)
        {
            PlayNextAd();
        }
        else
        {
            AdvertisementPlayer.Position = TimeSpan.Zero;
            AdvertisementPlayer.Play();
        }
    }

    private void AdvertisementPlayer_MediaFailed(object? sender, ExceptionRoutedEventArgs e)
    {
        Debug.WriteLine($"Media playback failed: {e.ErrorException}");
        BottleInfoText.Text = "Advertisement playback failed";
        AdvertisementPlayer.Visibility = Visibility.Collapsed;
    }

    private void StartAdvertisement()
    {
        string? adPath = FindAdFile(Path.Combine(AppContext.BaseDirectory, "Ads"))
            ?? FindAdFile(Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "Ads")));

        if (adPath == null)
        {
            AdvertisementPlayer.Visibility = Visibility.Collapsed;
            return;
        }

        adPlaylist.Clear();
        adPlaylist.Add(adPath);
        adPlaylistIndex = 0;
        PlayAdVideo(adPath);
        LogTelemetry($"[AD] Auto-loaded: {Path.GetFileName(adPath)}");
    }

    private void PlayAdVideo(string path)
    {
        AdvertisementPlayer.Visibility = Visibility.Visible;
        AdvertisementPlayer.Source = new Uri(path);
        AdvertisementPlayer.LoadedBehavior = System.Windows.Controls.MediaState.Manual;
        AdvertisementPlayer.UnloadedBehavior = System.Windows.Controls.MediaState.Stop;
        AdvertisementPlayer.Stretch = Stretch.Fill;
        AdvertisementPlayer.Play();
    }

    private void PlayNextAd()
    {
        if (adPlaylist.Count == 0)
        {
            return;
        }

        adPlaylistIndex = (adPlaylistIndex + 1) % adPlaylist.Count;
        PlayAdVideo(adPlaylist[adPlaylistIndex]);
        LogTelemetry($"[AD] Now playing: {Path.GetFileName(adPlaylist[adPlaylistIndex])}");
    }

    private static string? FindAdFile(string directory)
    {
        if (!Directory.Exists(directory))
        {
            return null;
        }

        foreach (string name in new[] { "advertisement.mp4", "adver.mp4" })
        {
            string path = Path.Combine(directory, name);
            if (File.Exists(path))
            {
                return path;
            }
        }

        return null;
    }

    private void CheckDatabase()
    {
        databaseAvailable = DatabaseManager.TryOpen(out string message);

        if (databaseAvailable)
        {
            DbStatusText.Text = "DB: ONLINE";
            DbDot.Fill = Brushes.LightGreen;
            LogTelemetry($"[DB] Connected successfully");
        }
        else
        {
            DbStatusText.Text = "DB: OFFLINE";
            DbDot.Fill = Brushes.OrangeRed;
            BottleInfoText.Text = message;
            LogTelemetry($"[DB] Connection failed: {message}");
        }
    }

    private void ConnectArduino()
    {
        try
        {
            serial.Connect(DefaultComPort);
            ConnectionText.Text = $"HARDWARE: {DefaultComPort}";
            ConnectionText.Foreground = Brushes.LightGreen;
            StatusDot.Fill = Brushes.LightGreen;
            StatusText.Text = "Calibrating...";
            StatusText.Foreground = Brushes.Gold;
            BottleInfoText.Text = "Keep pipe empty";
            MachineStateText.Text = "MACHINE: CALIBRATING";
            LogTelemetry($"[HARDWARE] Connected on {DefaultComPort}");
            LogTelemetry($"[CMD] CALIBRATE");
            serial.SendCommand("CALIBRATE");
        }
        catch (Exception ex)
        {
            ConnectionText.Text = "HARDWARE: OFFLINE";
            ConnectionText.Foreground = Brushes.OrangeRed;
            StatusDot.Fill = Brushes.OrangeRed;
            BottleInfoText.Text = ex.Message;
            MachineStateText.Text = "MACHINE: ERROR";
            LogTelemetry($"[HARDWARE] Connection failed: {ex.Message}");
        }
    }

    private void StartMachine()
    {
        if (!serial.IsConnected)
        {
            ConnectArduino();
        }

        if (!serial.IsConnected)
        {
            StatusText.Text = "Hardware not connected";
            StatusText.Foreground = Brushes.OrangeRed;
            MachineStateText.Text = "MACHINE: ERROR";
            return;
        }

        serial.SendCommand("START");
        machineStarted = true;
        scanTimer.Stop();
        StatusText.Text = "Machine Started";
        StatusText.Foreground = Brushes.LimeGreen;
        BottleInfoText.Text = "Insert your plastic bottle";
        MachineStateText.Text = "MACHINE: RUNNING";
        LogTelemetry("[CMD] START");
    }

    private void StopMachine()
    {
        if (serial.IsConnected)
        {
            serial.SendCommand("STOP");
        }

        machineStarted = false;
        scanTimer.Stop();
        StatusText.Text = "Machine Stopped";
        StatusText.Foreground = Brushes.OrangeRed;
        BottleInfoText.Text = "Press 0 to Start";
        MachineStateText.Text = "MACHINE: IDLE";
        LogTelemetry("[CMD] STOP");
    }

    private void Serial_DataReceived(string message)
    {
        Dispatcher.InvokeAsync(() =>
        {
            if (IsLoaded)
            {
                ProcessArduinoMessage(message);
            }
        });
    }

    private void ProcessArduinoMessage(string message)
    {
        LogTelemetry($"[RX] {message}");

        if (message == "READY" || message == "STATUS:ONLINE")
        {
            ConnectionText.Text = $"HARDWARE: {DefaultComPort}";
            ConnectionText.Foreground = Brushes.LightGreen;
            StatusDot.Fill = Brushes.LightGreen;
            return;
        }

        if (message == "CALIBRATION:START")
        {
            StatusText.Text = "Calibrating...";
            StatusText.Foreground = Brushes.Gold;
            BottleInfoText.Text = "Keep pipe empty";
            MachineStateText.Text = "MACHINE: CALIBRATING";
            return;
        }

        if (message.StartsWith("CALIBRATED:EMPTY_DISTANCE_CM:", StringComparison.OrdinalIgnoreCase))
        {
            string value = message["CALIBRATED:EMPTY_DISTANCE_CM:".Length..].Trim();
            StatusText.Text = "Ready";
            StatusText.Foreground = Brushes.LimeGreen;
            BottleInfoText.Text = $"Empty pipe distance: {value} cm";
            MachineStateText.Text = "MACHINE: READY";
            return;
        }

        if (message == "MACHINE:STARTED")
        {
            machineStarted = true;
            StatusText.Text = "Machine Started";
            StatusText.Foreground = Brushes.LimeGreen;
            MachineStateText.Text = "MACHINE: RUNNING";
            return;
        }

        if (message == "MACHINE:STOPPED")
        {
            machineStarted = false;
            StatusText.Text = "Machine Stopped";
            StatusText.Foreground = Brushes.OrangeRed;
            MachineStateText.Text = "MACHINE: IDLE";
            return;
        }

        if (message == "IR:DETECTED")
        {
            StatusText.Text = "Scanning...";
            StatusText.Foreground = Brushes.Gold;
            BottleInfoText.Text = "Bottle detected";
            scanTimer.Stop();
            scanTimer.Start();
            return;
        }

        if (message.StartsWith("BOTTLE_LENGTH_CM:", StringComparison.OrdinalIgnoreCase))
        {
            string value = message["BOTTLE_LENGTH_CM:".Length..].Trim();
            BottleInfoText.Text = $"Bottle length: {value} cm";
            return;
        }

        if (message.StartsWith("BOTTLE_LENGTH_MS:", StringComparison.OrdinalIgnoreCase))
        {
            string value = message["BOTTLE_LENGTH_MS:".Length..].Trim();
            BottleInfoText.Text = $"Bottle scan time: {value} ms";
            return;
        }

        if (message.StartsWith("SIZE:", StringComparison.OrdinalIgnoreCase))
        {
            scanTimer.Stop();
            ProcessBottleResult(message);
            return;
        }

        if (message.StartsWith("ERROR:", StringComparison.OrdinalIgnoreCase))
        {
            scanTimer.Stop();
            ProcessArduinoError(message);
        }
    }

    private void ProcessArduinoError(string message)
    {
        if (message == "ERROR:NO_BOTTLE_CHANGE")
        {
            StatusText.Text = "Ready";
            StatusText.Foreground = Brushes.LimeGreen;
            BottleInfoText.Text = "Insert bottle fully into pipe";
            return;
        }

        rejectedCount++;
        RejectedCountText.Text = rejectedCount.ToString();

        StatusText.Text = "Rejected";
        StatusText.Foreground = Brushes.OrangeRed;

        BottleInfoText.Text = message switch
        {
            "ERROR:NO_DISTANCE" => "Could not measure bottle length",
            "ERROR:SCAN_TIMEOUT" => "Scan timed out. Remove bottle and try again",
            "ERROR:CALIBRATION_FAILED" => "Calibration failed. Keep pipe empty and restart",
            "ERROR:NOT_CALIBRATED" => "Arduino not calibrated",
            _ => "Arduino scan error"
        };
    }

    private void ProcessBottleResult(string message)
    {
        BottleResult result = ParseBottleResult(message);

        if (!machineStarted)
        {
            return;
        }

        if (result.Size == "UNKNOWN" || result.Material == "METAL")
        {
            rejectedCount++;
            RejectedCountText.Text = rejectedCount.ToString();

            StatusText.Text = "Rejected";
            StatusText.Foreground = Brushes.OrangeRed;
            BottleInfoText.Text = result.Material == "METAL"
                ? "Metal item detected"
                : "Invalid bottle size";

            LogTelemetry($"[REJECT] Size={result.Size} Material={result.Material}");
            SaveTransaction(result, 0, false);
            return;
        }

        int points = GetPoints(result);
        totalItems++;
        totalPoints += points;

        switch (result.Size)
        {
            case "SMALL":
                smallCount++;
                SmallCountText.Text = smallCount.ToString();
                break;
            case "MEDIUM":
                mediumCount++;
                MediumCountText.Text = mediumCount.ToString();
                break;
            case "LARGE":
                largeCount++;
                LargeCountText.Text = largeCount.ToString();
                break;
        }

        StatusText.Text = "Accepted";
        StatusText.Foreground = Brushes.LimeGreen;
        BottleInfoText.Text = result.DurationMs > 0
            ? $"{result.Size} plastic bottle - {points} points | Length: {result.DurationMs} ms"
            : $"{result.Size} plastic bottle - {points} points";
        TotalItemsText.Text = totalItems.ToString();
        TotalPointsText.Text = totalPoints.ToString();

        LogTelemetry($"[ACCEPT] Size={result.Size} Points={points} Total={totalPoints}");
        SaveTransaction(result, points, true);
    }

    private int GetPoints(BottleResult result)
    {
        if (databaseAvailable)
        {
            try
            {
                return DatabaseManager.GetPoints(result.Size, result.Material);
            }
            catch
            {
                databaseAvailable = false;
            }
        }

        // Fallback values must match the defaults in Database.sql.
        if (result.Material == "METAL")
        {
            return 0;
        }

        return result.Size switch
        {
            "SMALL" => 5,
            "MEDIUM" => 10,
            "LARGE" => 15,
            _ => 0
        };
    }

    private void SaveTransaction(BottleResult result, int points, bool accepted)
    {
        if (!databaseAvailable)
        {
            return;
        }

        try
        {
            DatabaseManager.SaveTransaction(result.Size, result.Material, points, accepted);
        }
        catch
        {
            databaseAvailable = false;
            DbStatusText.Text = "DB: OFFLINE";
            DbDot.Fill = Brushes.OrangeRed;
            LogTelemetry("[DB] Went offline during save");
        }
    }

    private void LogTelemetry(string line)
    {
        string entry = $"{DateTime.Now:HH:mm:ss} {line}";
        telemetryLog.Add(entry);

        if (telemetryLog.Count > 200)
        {
            telemetryLog.RemoveAt(0);
        }

        TelemetryScroll.ScrollToEnd();
    }

    private static BottleResult ParseBottleResult(string message)
    {
        var result = new BottleResult();
        string[] parts = message.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        foreach (string part in parts)
        {
            string[] pair = part.Split(':', 2, StringSplitOptions.TrimEntries);

            if (pair.Length != 2)
            {
                continue;
            }

            switch (pair[0].ToUpperInvariant())
            {
                case "SIZE":
                    result.Size = pair[1].ToUpperInvariant();
                    break;

                case "METAL":
                    result.Material = pair[1] == "1" ? "METAL" : DefaultMaterial;
                    break;

                case "DISTANCE":
                    if (int.TryParse(pair[1], out int distance))
                    {
                        result.Distance = distance;
                    }
                    break;

                case "DURATION":
                    if (int.TryParse(pair[1], out int duration))
                    {
                        result.DurationMs = duration;
                    }
                    break;

                case "CHANGE":
                    if (int.TryParse(pair[1], out int change))
                    {
                        result.ChangeCm = change;
                    }
                    break;

                case "EMPTY":
                    if (int.TryParse(pair[1], out int emptyDistance))
                    {
                        result.EmptyDistanceCm = emptyDistance;
                    }
                    break;
            }
        }

        return result;
    }
}
