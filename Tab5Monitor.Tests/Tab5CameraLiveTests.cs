using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using FlaUI.Core;
using FlaUI.Core.AutomationElements;
using FlaUI.UIA3;
using Xunit;
using Xunit.Abstractions;
using Xunit.Sdk;

namespace Tab5Monitor.Tests;

[Collection(Tab5HardwareCollection.Name)]
public sealed class Tab5CameraLiveTests
{
    private static readonly TimeSpan UiTimeout = TimeSpan.FromSeconds(30);
    private readonly ITestOutputHelper _output;

    public Tab5CameraLiveTests(ITestOutputHelper output)
    {
        _output = output;
    }

    [HardwareFact]
    [Trait("Category", "Hardware")]
    public async Task AppCapturesDownloadsAndComparesTheLastTwoPhotos()
    {
        var portName = Environment.GetEnvironmentVariable("TAB5_COM_PORT")!;
        using var application = Application.Launch(UiTestSupport.FindApplicationExecutable());
        using var automation = new UIA3Automation();

        var window = application.GetMainWindow(automation);
        Assert.NotNull(window);
        var mainWindow = window!;

        try
        {
            UiTestSupport.Find(mainWindow, "RefreshPortsButton")!.AsButton().Invoke();
            UiTestSupport.Find(mainWindow, "PortComboBox")!.AsComboBox().Select(portName);
            UiTestSupport.Find(mainWindow, "ConnectButton")!.AsButton().Invoke();
            await WaitForTextAsync(
                mainWindow,
                "ConnectionStatusText",
                text => text == $"Connected to {portName}" ||
                        text.StartsWith("Connection failed:", StringComparison.Ordinal));
            Assert.Equal($"Connected to {portName}", ReadLabel(mainWindow, "ConnectionStatusText"));

            await SendCommandAsync(mainWindow, "InfoButton", "GET_INFO");
            var info = DeviceResponseParser.Parse("GET_INFO", ReadResponse(mainWindow));
            Assert.True(
                Version.TryParse(info.Firmware, out var firmwareVersion) &&
                firmwareVersion >= new Version(1, 1, 5),
                $"Camera tests require firmware 1.1.5 or later; device reports {info.Firmware ?? "unknown"}.");

            await SendCommandAsync(mainWindow, "TakePictureButton", "TAKE_PICTURE");
            var firstCapture = DeviceResponseParser.Parse("TAKE_PICTURE", ReadResponse(mainWindow));
            var firstName = PictureProtocol.GetFileName(firstCapture.Path!);

            await SendCommandAsync(mainWindow, "TakePictureButton", "TAKE_PICTURE");
            var secondCapture = DeviceResponseParser.Parse("TAKE_PICTURE", ReadResponse(mainWindow));
            var secondName = PictureProtocol.GetFileName(secondCapture.Path!);
            Assert.NotEqual(firstName, secondName);
            Assert.True(UiTestSupport.Find(mainWindow, "ComparePicturesButton")!.IsEnabled);

            UiTestSupport.Find(mainWindow, "ListPicturesButton")!.AsButton().Invoke();
            await WaitForTextAsync(
                mainWindow,
                "CameraStatusText",
                text => text.StartsWith("Found ", StringComparison.Ordinal));
            UiTestSupport.Find(mainWindow, "DownloadPictureButton")!.AsButton().Invoke();
            await WaitForTextAsync(
                mainWindow,
                "CameraStatusText",
                text => text.StartsWith("Downloaded and verified ", StringComparison.Ordinal));
            var downloadedName = Regex.Match(
                ReadLabel(mainWindow, "CameraStatusText"),
                @"Downloaded and verified (?<name>[0-9a-f]{8}\.jpg)");
            Assert.True(downloadedName.Success);
            Assert.True(File.Exists(Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Tab5Monitor",
                "Pictures",
                downloadedName.Groups["name"].Value)));

            UiTestSupport.Find(mainWindow, "ComparePicturesButton")!.AsButton().Invoke();
            await WaitForTextAsync(
                mainWindow,
                "CameraStatusText",
                text => text.StartsWith("Compared the last two app captures.", StringComparison.Ordinal) ||
                        text.StartsWith("Picture comparison failed:", StringComparison.Ordinal));

            var comparisonStatus = ReadLabel(mainWindow, "CameraStatusText");
            Assert.StartsWith("Compared the last two app captures.", comparisonStatus);
            var scoreMatch = Regex.Match(comparisonStatus, @"SSIM: (?<score>[0-9]+\.[0-9]{6})");
            Assert.True(scoreMatch.Success, $"Comparison status did not include an SSIM score: {comparisonStatus}");
            var score = double.Parse(scoreMatch.Groups["score"].Value, CultureInfo.InvariantCulture);
            Assert.InRange(score, 0, 1);
            Assert.Contains("SSIM:", ReadResponse(mainWindow));
            _output.WriteLine(comparisonStatus);
        }
        finally
        {
            application.Close(killIfCloseFails: true);
        }
    }

    private static async Task SendCommandAsync(
        AutomationElement window,
        string buttonAutomationId,
        string command)
    {
        UiTestSupport.Find(window, buttonAutomationId)!.AsButton().Invoke();
        await WaitForTextAsync(
            window,
            "ConnectionStatusText",
            text => text == $"Received {command} response." ||
                    text.StartsWith($"{command} failed:", StringComparison.Ordinal));

        var status = ReadLabel(window, "ConnectionStatusText");
        Assert.Equal($"Received {command} response.", status);
    }

    private static async Task WaitForTextAsync(
        AutomationElement window,
        string automationId,
        Func<string, bool> condition)
    {
        var endTime = DateTime.UtcNow + UiTimeout;
        while (DateTime.UtcNow < endTime)
        {
            if (condition(ReadLabel(window, automationId)))
            {
                return;
            }

            await Task.Delay(100);
        }

        throw new XunitException(
            $"Timed out waiting for {automationId}. Current value: {ReadLabel(window, automationId)}");
    }

    private static string ReadLabel(AutomationElement window, string automationId) =>
        UiTestSupport.Find(window, automationId)?.AsLabel().Text
        ?? throw new XunitException($"Could not find UI label {automationId}.");

    private static string ReadResponse(AutomationElement window) =>
        UiTestSupport.Find(window, "ResponseTextBox")?.AsTextBox().Text
        ?? throw new XunitException("Could not read the app's API response.");
}
