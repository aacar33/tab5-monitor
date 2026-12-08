using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Security;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace Tab5Monitor;

public partial class MainWindow : Window, IDisposable
{
    private static readonly JsonSerializerOptions ResponseJsonOptions = new()
    {
        WriteIndented = true
    };

    private static readonly string[] Commands =
    [
        "PING",
        "GET_INFO",
        "TAKE_PICTURE",
        "GET_SENSOR",
        "GET_SENSOR_STATUS"
    ];

    private readonly SerialDeviceClient _client = new();
    private readonly CommunicationLogger _communicationLogger = new();
    private readonly Queue<string> _recentCaptureNames = new();
    private bool _isBusy;
    private bool _disposed;

    public MainWindow()
    {
        InitializeComponent();
        _client.Communication += OnCommunication;
        LogStatusText.Text = $"Log file: {_communicationLogger.LogFilePath}";
        OpenLogButton.IsEnabled = File.Exists(_communicationLogger.LogFilePath);
        RefreshPorts();
        UpdateConnectionControls();
    }

    private void RefreshPortsButton_Click(object sender, RoutedEventArgs e)
    {
        RefreshPorts();
    }

    private void RefreshPorts()
    {
        var selectedPort = PortComboBox.SelectedItem as string;
        var ports = SerialDeviceClient.GetPortNames();
        PortComboBox.ItemsSource = ports;

        if (selectedPort is not null && ports.Contains(selectedPort, StringComparer.OrdinalIgnoreCase))
        {
            PortComboBox.SelectedItem = ports.First(port =>
                string.Equals(port, selectedPort, StringComparison.OrdinalIgnoreCase));
        }
        else if (ports.Length > 0)
        {
            PortComboBox.SelectedIndex = 0;
        }
    }

    private void ConnectButton_Click(object sender, RoutedEventArgs e)
    {
        var portName = PortComboBox.SelectedItem as string ?? string.Empty;
        try
        {
            _client.Connect(portName);
            ConnectionStatusText.Text = $"Connected to {portName}";
            ResponseTextBox.Clear();
            LogCommunication("CONNECTED", portName);
        }
        catch (Exception exception)
        {
            ConnectionStatusText.Text = $"Connection failed: {exception.Message}";
            LogCommunication("ERROR", $"Connect {portName}: {exception.Message}");
        }

        UpdateConnectionControls();
    }

    private void DisconnectButton_Click(object sender, RoutedEventArgs e)
    {
        var portName = PortComboBox.SelectedItem as string ?? string.Empty;
        try
        {
            _client.Disconnect();
            ConnectionStatusText.Text = "Disconnected";
            LogCommunication("DISCONNECTED", portName);
        }
        catch (Exception exception)
        {
            ConnectionStatusText.Text = $"Disconnect failed: {exception.Message}";
            LogCommunication("ERROR", $"Disconnect {portName}: {exception.Message}");
        }

        UpdateConnectionControls();
    }

    private async void CommandButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string command } || !Commands.Contains(command, StringComparer.Ordinal))
        {
            ConnectionStatusText.Text = "Unknown API command.";
            return;
        }

        await RunCommandAsync(command);
    }

    private async Task RunCommandAsync(string command)
    {
        if (!_client.IsConnected)
        {
            ConnectionStatusText.Text = "Connect to the device before sending a command.";
            return;
        }

        SetBusy(true);
        ConnectionStatusText.Text = $"Waiting for {command} response...";
        string? json = null;

        try
        {
            var timeout = command == "TAKE_PICTURE" ? 25000 : 3000;
            json = await _client.SendCommandAsync(command, timeout);
            ResponseTextBox.Text = json;
            var response = DeviceResponseParser.Parse(command, json);
            using var document = JsonDocument.Parse(json);

            ResponseTextBox.Text = JsonSerializer.Serialize(
                document.RootElement,
                ResponseJsonOptions);

            UpdateDisplay(command, response);
            ConnectionStatusText.Text = $"Received {command} response.";
        }
        catch (Exception exception)
        {
            ConnectionStatusText.Text = $"{command} failed: {exception.Message}";
            LogCommunication("ERROR", $"{command}: {exception.Message}");
            if (json is null)
            {
                ResponseTextBox.Text = exception.Message;
            }
        }
        finally
        {
            SetBusy(false);
        }
    }

    private async void ListPicturesButton_Click(object sender, RoutedEventArgs e)
    {
        SetBusy(true);
        CameraStatusText.Text = "Reading picture list...";
        try
        {
            var names = await _client.ListPicturesAsync();
            PictureListBox.ItemsSource = names;
            PictureListBox.SelectedIndex = names.Count > 0 ? 0 : -1;
            CameraStatusText.Text = $"Found {names.Count} picture(s) on the Tab5 SD card.";
            ResponseTextBox.Text = string.Join(Environment.NewLine, names);
        }
        catch (Exception exception)
        {
            CameraStatusText.Text = $"Picture listing failed: {exception.Message}";
            LogCommunication("ERROR", $"LIST_PICTURES: {exception.Message}");
        }
        finally
        {
            SetBusy(false);
        }
    }

    private async void DownloadPictureButton_Click(object sender, RoutedEventArgs e)
    {
        if (PictureListBox.SelectedItem is not string name)
        {
            CameraStatusText.Text = "Select a picture to download.";
            return;
        }

        SetBusy(true);
        CameraStatusText.Text = $"Downloading {name}...";
        try
        {
            var image = await _client.DownloadPictureAsync(name);
            var directory = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Tab5Monitor",
                "Pictures");
            Directory.CreateDirectory(directory);
            var filePath = Path.Combine(directory, name);
            await File.WriteAllBytesAsync(filePath, image);
            CameraStatusText.Text = $"Downloaded and verified {name} ({image.Length:N0} bytes): {filePath}";
            ResponseTextBox.Text = $"Saved verified JPEG to:{Environment.NewLine}{filePath}";
        }
        catch (Exception exception)
        {
            CameraStatusText.Text = $"Picture download failed: {exception.Message}";
            LogCommunication("ERROR", $"GET_PICTURE {name}: {exception.Message}");
        }
        finally
        {
            SetBusy(false);
        }
    }

    private void PictureListBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        UpdateConnectionControls();
    }

    private async void ComparePicturesButton_Click(object sender, RoutedEventArgs e)
    {
        if (_recentCaptureNames.Count < 2)
        {
            CameraStatusText.Text = "Take at least two pictures with this app before comparing.";
            return;
        }

        var names = _recentCaptureNames.ToArray();
        SetBusy(true);
        CameraStatusText.Text = $"Downloading {names[0]} and {names[1]} for comparison...";

        try
        {
            var firstImage = await _client.DownloadPictureAsync(names[0]);
            var secondImage = await _client.DownloadPictureAsync(names[1]);
            var comparison = await Task.Run(() =>
                ImageSimilarity.CompareJpegs(firstImage, secondImage));

            var outputDirectory = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Tab5Monitor",
                "CameraComparisons",
                DateTimeOffset.UtcNow.ToString("yyyyMMdd'T'HHmmssfff'Z'", CultureInfo.InvariantCulture));
            Directory.CreateDirectory(outputDirectory);
            var firstPath = Path.Combine(outputDirectory, names[0]);
            var secondPath = Path.Combine(outputDirectory, names[1]);
            var reportPath = Path.Combine(outputDirectory, "comparison.txt");
            await File.WriteAllBytesAsync(firstPath, firstImage);
            await File.WriteAllBytesAsync(secondPath, secondImage);

            var score = comparison.Ssim.ToString("F6", CultureInfo.InvariantCulture);
            var report =
                $"First image: {names[0]}{Environment.NewLine}" +
                $"Second image: {names[1]}{Environment.NewLine}" +
                $"Dimensions: {comparison.Width}x{comparison.Height}{Environment.NewLine}" +
                $"SSIM: {score}{Environment.NewLine}" +
                $"First file: {firstPath}{Environment.NewLine}" +
                $"Second file: {secondPath}{Environment.NewLine}";
            await File.WriteAllTextAsync(reportPath, report);

            CameraStatusText.Text =
                $"Compared the last two app captures. SSIM: {score}. Report: {reportPath}";
            ResponseTextBox.Text = report;
            LogCommunication("COMPARE", $"{names[0]} vs {names[1]} SSIM={score}; report={reportPath}");
        }
        catch (Exception exception)
        {
            CameraStatusText.Text = $"Picture comparison failed: {exception.Message}";
            LogCommunication("ERROR", $"Compare pictures: {exception.Message}");
        }
        finally
        {
            SetBusy(false);
        }
    }

    private void OnCommunication(string direction, string message)
    {
        if (Dispatcher.CheckAccess())
        {
            LogCommunication(direction, message);
        }
        else
        {
            Dispatcher.Invoke(() => LogCommunication(direction, message));
        }
    }

    private void LogCommunication(string direction, string message)
    {
        string entry;
        try
        {
            entry = _communicationLogger.Append(direction, message);
            LogStatusText.Text = $"Log file: {_communicationLogger.LogFilePath}";
            OpenLogButton.IsEnabled = true;
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException or SecurityException)
        {
            entry = $"{DateTimeOffset.UtcNow:O} [{direction}] {message} [log write failed: {exception.Message}]";
            LogStatusText.Text = $"Could not write log file: {exception.Message}";
        }

        CommunicationLogTextBox.AppendText(entry + Environment.NewLine);
        CommunicationLogTextBox.ScrollToEnd();
    }

    private void OpenLogButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = _communicationLogger.LogFilePath,
                UseShellExecute = true
            });
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException or Win32Exception or InvalidOperationException)
        {
            LogStatusText.Text = $"Could not open log file: {exception.Message}";
        }
    }

    private void MainWindow_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (!IsScreenshotShortcut(e.Key, Keyboard.Modifiers))
        {
            return;
        }

        e.Handled = true;
        SaveScreenshot();
    }

    internal static bool IsScreenshotShortcut(Key key, ModifierKeys modifiers) =>
        key == Key.S && modifiers == (ModifierKeys.Control | ModifierKeys.Shift);

    private void SaveScreenshot()
    {
        var bitmap = CaptureScreenshot();
        var dialog = new SaveFileDialog
        {
            AddExtension = true,
            DefaultExt = ".png",
            FileName = $"tab5-monitor-{DateTime.Now:yyyyMMdd-HHmmss}.png",
            Filter = "PNG image (*.png)|*.png",
            Title = "Save Tab5 Monitor screenshot"
        };

        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        try
        {
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using var stream = File.Create(dialog.FileName);
            encoder.Save(stream);
            ConnectionStatusText.Text = $"Screenshot saved: {Path.GetFileName(dialog.FileName)}";
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException or SecurityException)
        {
            ConnectionStatusText.Text = $"Screenshot save failed: {exception.Message}";
        }
    }

    private RenderTargetBitmap CaptureScreenshot()
    {
        UpdateLayout();
        var dpi = VisualTreeHelper.GetDpi(this);
        var bitmap = new RenderTargetBitmap(
            (int)Math.Ceiling(ActualWidth * dpi.DpiScaleX),
            (int)Math.Ceiling(ActualHeight * dpi.DpiScaleY),
            dpi.PixelsPerInchX,
            dpi.PixelsPerInchY,
            PixelFormats.Pbgra32);
        bitmap.Render(this);
        return bitmap;
    }

    private void UpdateDisplay(string command, DeviceResponse response)
    {
        if (command == "GET_SENSOR")
        {
            var co2 = response.Co2 ?? throw new InvalidDataException("Sensor response is missing co2.");
            var temperature = response.Temperature ?? throw new InvalidDataException("Sensor response is missing temperature.");
            var humidity = response.Humidity ?? throw new InvalidDataException("Sensor response is missing humidity.");

            Co2ValueText.Text = $"{co2} ppm";
            TemperatureValueText.Text = $"{temperature.ToString("F2", CultureInfo.InvariantCulture)} °C";
            HumidityValueText.Text = $"{humidity.ToString("F2", CultureInfo.InvariantCulture)} %";
            SensorStatusText.Text = response.AgeMs is uint age
                ? $"Latest reading age: {age} ms"
                : "Sensor reading received.";
        }
        else if (command == "GET_SENSOR_STATUS")
        {
            var initialized = response.SensorInitialized
                ?? throw new InvalidDataException("Sensor status response is missing sensor_initialized.");
            var readingAvailable = response.ReadingAvailable
                ?? throw new InvalidDataException("Sensor status response is missing reading_available.");
            var ageText = response.AgeMs is uint age ? $", reading age: {age} ms" : string.Empty;
            SensorStatusText.Text =
                $"Sensor initialized: {initialized}; reading available: {readingAvailable}{ageText}";
        }
        else if (command == "TAKE_PICTURE")
        {
            var name = PictureProtocol.GetFileName(
                response.Path ?? throw new InvalidDataException("Picture response is missing path."));
            var names = PictureListBox.Items.Cast<string>().ToList();
            if (!names.Contains(name, StringComparer.Ordinal))
            {
                names.Add(name);
            }

            PictureListBox.ItemsSource = names;
            PictureListBox.SelectedItem = name;
            if (!_recentCaptureNames.Contains(name, StringComparer.Ordinal))
            {
                _recentCaptureNames.Enqueue(name);
                while (_recentCaptureNames.Count > 2)
                {
                    _recentCaptureNames.Dequeue();
                }
            }

            CameraStatusText.Text =
                $"Saved {name} on the Tab5 ({response.Bytes:N0} bytes, {response.Width}x{response.Height}, " +
                $"exposure {response.ExposureLines} lines, gain {response.GainX}x).";
        }
    }

    private void SetBusy(bool isBusy)
    {
        _isBusy = isBusy;
        UpdateConnectionControls();
    }

    private void UpdateConnectionControls()
    {
        var connected = _client.IsConnected;
        PortComboBox.IsEnabled = !connected && !_isBusy;
        RefreshPortsButton.IsEnabled = !connected && !_isBusy;
        ConnectButton.IsEnabled = !connected && !_isBusy;
        DisconnectButton.IsEnabled = connected && !_isBusy;
        ListPicturesButton.IsEnabled = connected && !_isBusy;
        DownloadPictureButton.IsEnabled =
            connected && !_isBusy && PictureListBox.SelectedItem is string;
        ComparePicturesButton.IsEnabled = connected && !_isBusy && _recentCaptureNames.Count >= 2;

        foreach (var command in Commands)
        {
            if (FindName(GetButtonName(command)) is Button button)
            {
                button.IsEnabled = connected && !_isBusy;
            }
        }
    }

    private static string GetButtonName(string command) => command switch
    {
        "PING" => "PingButton",
        "GET_INFO" => "InfoButton",
        "TAKE_PICTURE" => "TakePictureButton",
        "GET_SENSOR" => "SensorButton",
        "GET_SENSOR_STATUS" => "SensorStatusButton",
        _ => throw new ArgumentOutOfRangeException(nameof(command), command, "Unsupported API command.")
    };

    protected override void OnClosed(EventArgs e)
    {
        Dispose();
        base.OnClosed(e);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _client.Communication -= OnCommunication;
        _client.Dispose();
        _disposed = true;
        GC.SuppressFinalize(this);
    }
}
