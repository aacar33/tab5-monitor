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

[Collection(Tab5HardwareGroup.Name)]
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

    [CameraRepeatabilityTrialFact]
    [Trait("Category", "CameraRepeatability")]
    public async Task CollectFiftyBackToBackCameraRepeatabilityPairs()
    {
        const int pairCount = 50;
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

            var trialDirectory = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Tab5Monitor",
                "RepeatabilityTrials",
                DateTimeOffset.UtcNow.ToString("yyyyMMdd'T'HHmmssfff'Z'", CultureInfo.InvariantCulture));
            Directory.CreateDirectory(trialDirectory);
            var csvPath = Path.Combine(trialDirectory, "results.csv");
            var summaryPath = Path.Combine(trialDirectory, "summary.txt");
            var ssimValues = new List<double>(pairCount);
            var meanAbsoluteErrors = new List<double>(pairCount);
            var pixelsAbove5 = new List<double>(pairCount);
            var pixelsAbove10 = new List<double>(pairCount);
            var pixelsAbove20 = new List<double>(pairCount);
            var recoveredComparisonAttempts = 0;

            await using var csv = new StreamWriter(csvPath);
            await csv.WriteLineAsync(
                "Pair,FirstImage,SecondImage,Width,Height,SSIM,MeanAbsoluteGrayDifference," +
                "PixelsAbove5GrayLevelsPercent,PixelsAbove10GrayLevelsPercent," +
                "PixelsAbove20GrayLevelsPercent,DifferencePng");

            for (var pair = 1; pair <= pairCount; pair++)
            {
                await SendCommandAsync(mainWindow, "TakePictureButton", "TAKE_PICTURE");
                var firstCapture = DeviceResponseParser.Parse("TAKE_PICTURE", ReadResponse(mainWindow));
                var firstName = PictureProtocol.GetFileName(firstCapture.Path!);

                await SendCommandAsync(mainWindow, "TakePictureButton", "TAKE_PICTURE");
                var secondCapture = DeviceResponseParser.Parse("TAKE_PICTURE", ReadResponse(mainWindow));
                var secondName = PictureProtocol.GetFileName(secondCapture.Path!);
                Assert.NotEqual(firstName, secondName);

                Assert.True(UiTestSupport.Find(mainWindow, "ComparePicturesButton")!.IsEnabled);
                var (report, retryCount) = await CompareLatestPairAsync(mainWindow, portName);
                recoveredComparisonAttempts += retryCount;
                var firstPath = ReadReportPath(report, "First");
                var secondPath = ReadReportPath(report, "Second");
                var firstImage = await File.ReadAllBytesAsync(firstPath);
                var secondImage = await File.ReadAllBytesAsync(secondPath);
                var comparison = ImageSimilarity.CompareJpegs(firstImage, secondImage);
                var differencePath = Path.Combine(trialDirectory, $"pair-{pair:D3}-difference.png");
                await File.WriteAllBytesAsync(
                    differencePath,
                    ImageSimilarity.CreateDifferencePng(firstImage, secondImage));

                ssimValues.Add(comparison.Ssim);
                meanAbsoluteErrors.Add(comparison.PixelDifference.MeanAbsoluteError);
                pixelsAbove5.Add(comparison.PixelDifference.PercentPixelsAbove5);
                pixelsAbove10.Add(comparison.PixelDifference.PercentPixelsAbove10);
                pixelsAbove20.Add(comparison.PixelDifference.PercentPixelsAbove20);

                await csv.WriteLineAsync(string.Join(
                    ",",
                    pair.ToString(CultureInfo.InvariantCulture),
                    CsvField(firstName),
                    CsvField(secondName),
                    comparison.Width.ToString(CultureInfo.InvariantCulture),
                    comparison.Height.ToString(CultureInfo.InvariantCulture),
                    FormatMetric(comparison.Ssim),
                    FormatMetric(comparison.PixelDifference.MeanAbsoluteError),
                    FormatMetric(comparison.PixelDifference.PercentPixelsAbove5),
                    FormatMetric(comparison.PixelDifference.PercentPixelsAbove10),
                    FormatMetric(comparison.PixelDifference.PercentPixelsAbove20),
                    CsvField(differencePath)));

                if (pair % 5 == 0)
                {
                    await csv.FlushAsync();
                    _output.WriteLine($"Captured {pair}/{pairCount} pairs. Results: {trialDirectory}");
                }
            }

            var summary = string.Join(
                Environment.NewLine,
                "Static-scene back-to-back camera repeatability trial",
                $"Pairs: {pairCount}",
                "Pixel differences use full-resolution grayscale values from 0 to 255.",
                "Pixel percentages count absolute differences strictly greater than 5, 10, or 20 gray levels.",
                "These are descriptive baseline measurements; no pass/fail threshold is applied.",
                SummarizeMetric("SSIM (higher is more similar)", ssimValues),
                SummarizeMetric("Mean absolute grayscale difference (lower is better)", meanAbsoluteErrors),
                SummarizeMetric("Pixels above 5 gray levels (%)", pixelsAbove5),
                SummarizeMetric("Pixels above 10 gray levels (%)", pixelsAbove10),
                SummarizeMetric("Pixels above 20 gray levels (%)", pixelsAbove20),
                $"Recovered comparison retries after serial transfer failures: {recoveredComparisonAttempts}",
                $"CSV: {csvPath}");
            await File.WriteAllTextAsync(summaryPath, summary + Environment.NewLine);
            _output.WriteLine(summary);
            _output.WriteLine($"Difference PNGs and summary saved under {trialDirectory}");
        }
        finally
        {
            application.Close(killIfCloseFails: true);
        }
    }

    [CameraRepeatabilityTrialFact]
    [Trait("Category", "CameraChangeControl")]
    public async Task CompareTwentyLightingChangedCapturesAgainstBaseline()
    {
        const int sampleCount = 20;
        var portName = Environment.GetEnvironmentVariable("TAB5_COM_PORT")!;
        var referencePath = Environment.GetEnvironmentVariable("TAB5_CAMERA_REFERENCE_IMAGE");
        Assert.False(
            string.IsNullOrWhiteSpace(referencePath),
            "Set TAB5_CAMERA_REFERENCE_IMAGE to a JPEG from the static-scene baseline.");
        var referenceImage = await File.ReadAllBytesAsync(referencePath!);
        PictureProtocol.ValidateJpeg(referenceImage);
        var referenceName = Path.GetFileName(referencePath!)!;
        var capturedNames = new List<string>(sampleCount);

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

            for (var sample = 1; sample <= sampleCount; sample++)
            {
                await SendCommandAsync(mainWindow, "TakePictureButton", "TAKE_PICTURE");
                var capture = DeviceResponseParser.Parse("TAKE_PICTURE", ReadResponse(mainWindow));
                capturedNames.Add(PictureProtocol.GetFileName(capture.Path!));
                if (sample % 5 == 0)
                {
                    _output.WriteLine($"Captured {sample}/{sampleCount} lighting-change images.");
                }
            }
        }
        finally
        {
            application.Close(killIfCloseFails: true);
        }

        var trialDirectory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Tab5Monitor",
            "RepeatabilityTrials",
            "lighting-change",
            DateTimeOffset.UtcNow.ToString("yyyyMMdd'T'HHmmssfff'Z'", CultureInfo.InvariantCulture));
        Directory.CreateDirectory(trialDirectory);
        var csvPath = Path.Combine(trialDirectory, "results.csv");
        var summaryPath = Path.Combine(trialDirectory, "summary.txt");
        var ssimValues = new List<double>(sampleCount);
        var meanAbsoluteErrors = new List<double>(sampleCount);
        var pixelsAbove5 = new List<double>(sampleCount);
        var pixelsAbove10 = new List<double>(sampleCount);
        var pixelsAbove20 = new List<double>(sampleCount);

        await using (var csv = new StreamWriter(csvPath))
        {
            await csv.WriteLineAsync(
                "Sample,ReferenceImage,CapturedImage,Width,Height,SSIM,MeanAbsoluteGrayDifference," +
                "PixelsAbove5GrayLevelsPercent,PixelsAbove10GrayLevelsPercent," +
                "PixelsAbove20GrayLevelsPercent,DifferencePng");

            using var client = new SerialDeviceClient();
            client.Connect(portName);
            for (var sample = 1; sample <= sampleCount; sample++)
            {
                var capturedImage = await client.DownloadPictureAsync(capturedNames[sample - 1]);
                var comparison = ImageSimilarity.CompareJpegs(referenceImage, capturedImage);
                var differencePath = Path.Combine(trialDirectory, $"sample-{sample:D3}-difference.png");
                await File.WriteAllBytesAsync(
                    differencePath,
                    ImageSimilarity.CreateDifferencePng(referenceImage, capturedImage));

                ssimValues.Add(comparison.Ssim);
                meanAbsoluteErrors.Add(comparison.PixelDifference.MeanAbsoluteError);
                pixelsAbove5.Add(comparison.PixelDifference.PercentPixelsAbove5);
                pixelsAbove10.Add(comparison.PixelDifference.PercentPixelsAbove10);
                pixelsAbove20.Add(comparison.PixelDifference.PercentPixelsAbove20);

                await csv.WriteLineAsync(string.Join(
                    ",",
                    sample.ToString(CultureInfo.InvariantCulture),
                    CsvField(referenceName),
                    CsvField(capturedNames[sample - 1]),
                    comparison.Width.ToString(CultureInfo.InvariantCulture),
                    comparison.Height.ToString(CultureInfo.InvariantCulture),
                    FormatMetric(comparison.Ssim),
                    FormatMetric(comparison.PixelDifference.MeanAbsoluteError),
                    FormatMetric(comparison.PixelDifference.PercentPixelsAbove5),
                    FormatMetric(comparison.PixelDifference.PercentPixelsAbove10),
                    FormatMetric(comparison.PixelDifference.PercentPixelsAbove20),
                    CsvField(differencePath)));

                if (sample % 5 == 0)
                {
                    await csv.FlushAsync();
                    _output.WriteLine($"Analyzed {sample}/{sampleCount} lighting-change images.");
                }
            }
        }

        var summary = string.Join(
            Environment.NewLine,
            "Lighting-change control compared with one static-scene baseline reference",
            $"Samples: {sampleCount}",
            $"Reference: {referencePath}",
            "Pixel differences use full-resolution grayscale values from 0 to 255.",
            "Pixel percentages count absolute differences strictly greater than 5, 10, or 20 gray levels.",
            "These are descriptive control measurements; no pass/fail threshold is applied.",
            SummarizeMetric("SSIM (higher is more similar)", ssimValues),
            SummarizeMetric("Mean absolute grayscale difference (lower is more similar)", meanAbsoluteErrors),
            SummarizeMetric("Pixels above 5 gray levels (%)", pixelsAbove5),
            SummarizeMetric("Pixels above 10 gray levels (%)", pixelsAbove10),
            SummarizeMetric("Pixels above 20 gray levels (%)", pixelsAbove20),
            $"CSV: {csvPath}");
        await File.WriteAllTextAsync(summaryPath, summary + Environment.NewLine);
        _output.WriteLine(summary);
        _output.WriteLine($"Difference PNGs and summary saved under {trialDirectory}");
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

    private async Task<(string Report, int RetryCount)> CompareLatestPairAsync(
        AutomationElement window,
        string portName)
    {
        const int maxAttempts = 3;
        for (var attempt = 1; attempt <= maxAttempts; attempt++)
        {
            UiTestSupport.Find(window, "ComparePicturesButton")!.AsButton().Invoke();
            await WaitForTextAsync(
                window,
                "CameraStatusText",
                text => text.StartsWith("Compared the last two app captures.", StringComparison.Ordinal) ||
                        text.StartsWith("Picture comparison failed:", StringComparison.Ordinal));

            var status = ReadLabel(window, "CameraStatusText");
            if (status.StartsWith("Compared the last two app captures.", StringComparison.Ordinal))
            {
                var reportPathMatch = Regex.Match(status, @"Report: (?<path>.+)$");
                Assert.True(
                    reportPathMatch.Success,
                    $"Could not find the comparison report path in the camera status: {status}");
                return (await File.ReadAllTextAsync(reportPathMatch.Groups["path"].Value), attempt - 1);
            }

            if (attempt == maxAttempts)
            {
                throw new XunitException(
                    $"Comparison failed after {maxAttempts} attempts: {status}");
            }

            _output.WriteLine($"Comparison transfer failed on attempt {attempt}; reconnecting before retry.");
            await Task.Delay(TimeSpan.FromSeconds(1));
            UiTestSupport.Find(window, "DisconnectButton")!.AsButton().Invoke();
            await WaitForTextAsync(
                window,
                "ConnectionStatusText",
                text => text == "Disconnected" ||
                        text.StartsWith("Disconnect failed:", StringComparison.Ordinal));
            Assert.Equal("Disconnected", ReadLabel(window, "ConnectionStatusText"));

            UiTestSupport.Find(window, "ConnectButton")!.AsButton().Invoke();
            await WaitForTextAsync(
                window,
                "ConnectionStatusText",
                text => text == $"Connected to {portName}" ||
                        text.StartsWith("Connection failed:", StringComparison.Ordinal));
            Assert.Equal($"Connected to {portName}", ReadLabel(window, "ConnectionStatusText"));
            await SendCommandAsync(window, "PingButton", "PING");
        }

        throw new XunitException("Comparison retry loop ended unexpectedly.");
    }

    private static string ReadReportPath(string report, string label)
    {
        var match = Regex.Match(
            report,
            $"^{Regex.Escape(label)} file: (?<path>.+)$",
            RegexOptions.Multiline);
        Assert.True(match.Success, $"Could not find the {label.ToLowerInvariant()} image path in the comparison report.");
        return match.Groups["path"].Value.TrimEnd('\r');
    }

    private static string CsvField(string value) =>
        $"\"{value.Replace("\"", "\"\"", StringComparison.Ordinal)}\"";

    private static string FormatMetric(double value) =>
        value.ToString("F6", CultureInfo.InvariantCulture);

    private static string SummarizeMetric(string name, IReadOnlyCollection<double> values)
    {
        var ordered = values.OrderBy(value => value).ToArray();
        var median = ordered.Length % 2 == 0
            ? (ordered[ordered.Length / 2 - 1] + ordered[ordered.Length / 2]) / 2
            : ordered[ordered.Length / 2];
        var fifthPercentile = ordered[(int)Math.Ceiling(ordered.Length * 0.05) - 1];
        var ninetyFifthPercentile = ordered[(int)Math.Ceiling(ordered.Length * 0.95) - 1];
        var mean = ordered.Average();

        return $"{name}: min={FormatMetric(ordered[0])}, p05={FormatMetric(fifthPercentile)}, " +
               $"median={FormatMetric(median)}, mean={FormatMetric(mean)}, " +
               $"p95={FormatMetric(ninetyFifthPercentile)}, max={FormatMetric(ordered[^1])}";
    }
}

public sealed class CameraRepeatabilityTrialFactAttribute : FactAttribute
{
    public CameraRepeatabilityTrialFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("TAB5_COM_PORT")))
        {
            Skip = "Set TAB5_COM_PORT to the Tab5 COM port to run this hardware trial.";
        }
        else if (!string.Equals(
                     Environment.GetEnvironmentVariable("TAB5_CAMERA_REPEATABILITY_TRIAL"),
                     "1",
                     StringComparison.Ordinal))
        {
            Skip = "Set TAB5_CAMERA_REPEATABILITY_TRIAL=1 to opt in to the 50-pair camera trial.";
        }
    }
}
