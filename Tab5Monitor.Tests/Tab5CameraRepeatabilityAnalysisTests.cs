using System.Globalization;
using System.IO;
using Xunit;
using Xunit.Abstractions;

namespace Tab5Monitor.Tests;

public sealed class Tab5CameraRepeatabilityAnalysisTests
{
    private readonly ITestOutputHelper _output;

    public Tab5CameraRepeatabilityAnalysisTests(ITestOutputHelper output)
    {
        _output = output;
    }

    [CameraMetricsAnalysisFact]
    [Trait("Category", "CameraMetricsAnalysis")]
    public async Task CompareStaticAndLightingRunsAgainstTheSameReference()
    {
        var baselineResultsPath = Environment.GetEnvironmentVariable("TAB5_CAMERA_BASELINE_RESULTS")!;
        var lightingResultsPath = Environment.GetEnvironmentVariable("TAB5_CAMERA_LIGHTING_RESULTS")!;
        var referencePath = Environment.GetEnvironmentVariable("TAB5_CAMERA_REFERENCE_IMAGE")!;
        Assert.True(File.Exists(baselineResultsPath), $"Baseline results file not found: {baselineResultsPath}");
        Assert.True(File.Exists(lightingResultsPath), $"Lighting results file not found: {lightingResultsPath}");
        Assert.True(File.Exists(referencePath), $"Reference image not found: {referencePath}");

        var referenceName = Path.GetFileName(referencePath);
        var referenceImage = await File.ReadAllBytesAsync(referencePath);
        PictureProtocol.ValidateJpeg(referenceImage);
        var baselineNames = File.ReadAllLines(baselineResultsPath)
            .Skip(1)
            .SelectMany(line =>
            {
                var fields = ParseCsvFields(line);
                Assert.True(fields.Length >= 3, $"Invalid baseline CSV row: {line}");
                return new[] { fields[1], fields[2] };
            })
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Where(name => !string.Equals(name, referenceName, StringComparison.OrdinalIgnoreCase))
            .ToArray();

        var lightingRows = File.ReadAllLines(lightingResultsPath)
            .Skip(1)
            .Select(line =>
            {
                var fields = ParseCsvFields(line);
                Assert.True(fields.Length >= 10, $"Invalid lighting CSV row: {line}");
                Assert.Equal(referenceName, fields[1]);
                return new MetricRow(
                    "Lighting change",
                    fields[2],
                    ParseMetric(fields[5]),
                    ParseMetric(fields[6]),
                    ParseMetric(fields[7]),
                    ParseMetric(fields[8]),
                    ParseMetric(fields[9]));
            })
            .ToArray();

        var comparisonsRoot = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Tab5Monitor",
            "CameraComparisons");
        var imagesByName = Directory.EnumerateFiles(comparisonsRoot, "*.jpg", SearchOption.AllDirectories)
            .GroupBy(path => Path.GetFileName(path)!, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.ToArray(), StringComparer.OrdinalIgnoreCase);
        var baselineRows = new List<MetricRow>(baselineNames.Length);
        foreach (var imageName in baselineNames)
        {
            Assert.True(imagesByName.TryGetValue(imageName, out var imagePaths), $"Baseline image not found: {imageName}");
            Assert.Single(imagePaths!);
            var comparison = ImageSimilarity.CompareJpegs(referenceImage, await File.ReadAllBytesAsync(imagePaths![0]));
            baselineRows.Add(new MetricRow(
                "Static scene",
                imageName,
                comparison.Ssim,
                comparison.PixelDifference.MeanAbsoluteError,
                comparison.PixelDifference.PercentPixelsAbove5,
                comparison.PixelDifference.PercentPixelsAbove10,
                comparison.PixelDifference.PercentPixelsAbove20));
        }

        var outputDirectory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Tab5Monitor",
            "RepeatabilityTrials",
            "reference-analysis",
            DateTimeOffset.UtcNow.ToString("yyyyMMdd'T'HHmmssfff'Z'", CultureInfo.InvariantCulture));
        Directory.CreateDirectory(outputDirectory);
        var csvPath = Path.Combine(outputDirectory, "results.csv");
        await using (var csv = new StreamWriter(csvPath))
        {
            await csv.WriteLineAsync(
                "Condition,Image,SSIM,MeanAbsoluteGrayDifference,PixelsAbove5GrayLevelsPercent," +
                "PixelsAbove10GrayLevelsPercent,PixelsAbove20GrayLevelsPercent");
            foreach (var row in baselineRows.Concat(lightingRows))
            {
                await csv.WriteLineAsync(string.Join(
                    ",",
                    CsvField(row.Condition),
                    CsvField(row.ImageName),
                    FormatMetric(row.Ssim),
                    FormatMetric(row.MeanAbsoluteError),
                    FormatMetric(row.PixelsAbove5),
                    FormatMetric(row.PixelsAbove10),
                    FormatMetric(row.PixelsAbove20)));
            }
        }

        var summary = string.Join(
            Environment.NewLine,
            "Matched-reference camera metrics analysis",
            $"Reference: {referencePath}",
            $"Static-scene captures: {baselineRows.Count}",
            $"Lighting-change captures: {lightingRows.Length}",
            "Both conditions are compared with the same reference image using the same metrics.",
            "Results are descriptive measurements; no pass/fail threshold is applied.",
            SummarizeMetric("Static scene SSIM", baselineRows.Select(row => row.Ssim)),
            SummarizeMetric("Lighting change SSIM", lightingRows.Select(row => row.Ssim)),
            SummarizeMetric("Static scene mean absolute grayscale difference", baselineRows.Select(row => row.MeanAbsoluteError)),
            SummarizeMetric("Lighting change mean absolute grayscale difference", lightingRows.Select(row => row.MeanAbsoluteError)),
            SummarizeMetric("Static scene pixels above 20 gray levels (%)", baselineRows.Select(row => row.PixelsAbove20)),
            SummarizeMetric("Lighting change pixels above 20 gray levels (%)", lightingRows.Select(row => row.PixelsAbove20)),
            $"CSV: {csvPath}");
        var summaryPath = Path.Combine(outputDirectory, "summary.txt");
        await File.WriteAllTextAsync(summaryPath, summary + Environment.NewLine);
        _output.WriteLine(summary);
    }

    private static string[] ParseCsvFields(string line) =>
        line.Split(',').Select(field => field.Trim().Trim('"')).ToArray();

    private static double ParseMetric(string value) =>
        double.Parse(value, NumberStyles.Float, CultureInfo.InvariantCulture);

    private static string CsvField(string value) =>
        $"\"{value.Replace("\"", "\"\"", StringComparison.Ordinal)}\"";

    private static string FormatMetric(double value) =>
        value.ToString("F6", CultureInfo.InvariantCulture);

    private static string SummarizeMetric(string name, IEnumerable<double> values)
    {
        var ordered = values.OrderBy(value => value).ToArray();
        Assert.NotEmpty(ordered);
        var median = ordered.Length % 2 == 0
            ? (ordered[ordered.Length / 2 - 1] + ordered[ordered.Length / 2]) / 2
            : ordered[ordered.Length / 2];
        var fifthPercentile = ordered[(int)Math.Ceiling(ordered.Length * 0.05) - 1];
        var ninetyFifthPercentile = ordered[(int)Math.Ceiling(ordered.Length * 0.95) - 1];
        return $"{name}: min={FormatMetric(ordered[0])}, p05={FormatMetric(fifthPercentile)}, " +
               $"median={FormatMetric(median)}, mean={FormatMetric(ordered.Average())}, " +
               $"p95={FormatMetric(ninetyFifthPercentile)}, max={FormatMetric(ordered[^1])}";
    }

    private sealed record MetricRow(
        string Condition,
        string ImageName,
        double Ssim,
        double MeanAbsoluteError,
        double PixelsAbove5,
        double PixelsAbove10,
        double PixelsAbove20);
}

public sealed class CameraMetricsAnalysisFactAttribute : FactAttribute
{
    public CameraMetricsAnalysisFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("TAB5_CAMERA_BASELINE_RESULTS")) ||
            string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("TAB5_CAMERA_LIGHTING_RESULTS")) ||
            string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("TAB5_CAMERA_REFERENCE_IMAGE")))
        {
            Skip =
                "Set TAB5_CAMERA_BASELINE_RESULTS, TAB5_CAMERA_LIGHTING_RESULTS, and " +
                "TAB5_CAMERA_REFERENCE_IMAGE to run the offline camera metrics analysis.";
        }
    }
}
