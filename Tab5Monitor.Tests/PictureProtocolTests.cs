using System.IO;
using System.Security.Cryptography;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Xunit;

namespace Tab5Monitor.Tests;

public sealed class PictureProtocolTests
{
    [Fact]
    public void ParsePictureCaptureReadsPathAndExposureDetails()
    {
        var response = DeviceResponseParser.Parse(
            "TAKE_PICTURE",
            """
            {"command":"TAKE_PICTURE","status":"ok","path":"/image/a1b2c3d4.jpg","bytes":123456,"width":1280,"height":720,"meter":103,"exposure_lines":956,"gain_x":2}
            """);

        Assert.Equal("/image/a1b2c3d4.jpg", response.Path);
        Assert.Equal((uint)123456, response.Bytes);
        Assert.Equal(1280, response.Width);
        Assert.Equal(720, response.Height);
        Assert.Equal(956, response.ExposureLines);
        Assert.Equal(2, response.GainX);
        Assert.Equal("a1b2c3d4.jpg", PictureProtocol.GetFileName(response.Path!));
    }

    [Fact]
    public void ParsePictureCaptureSurfacesDeviceErrors()
    {
        var exception = Assert.Throws<InvalidOperationException>(() =>
            DeviceResponseParser.Parse(
                "TAKE_PICTURE",
                """{"command":"TAKE_PICTURE","status":"error","error":"SD_WRITE"}"""));

        Assert.Equal("SD_WRITE", exception.Message);
    }

    [Fact]
    public void ParsePictureListEntryAndCompletionRecord()
    {
        var entry = PictureProtocol.ParseListRecord(
            """{"command":"LIST_PICTURES","status":"entry","name":"a1b2c3d4.jpg"}""");
        var done = PictureProtocol.ParseListRecord(
            """{"command":"LIST_PICTURES","status":"done","count":1}""");

        Assert.Equal("a1b2c3d4.jpg", entry.Name);
        Assert.Equal(1, done.Count);
    }

    [Fact]
    public void PictureNameValidationRejectsPathTraversal()
    {
        Assert.Throws<ArgumentException>(() => PictureProtocol.ValidateFileName("../secret.jpg"));
    }

    [Fact]
    public void ParseTransferHeaderRequiresBoundedPositiveLength()
    {
        var length = PictureProtocol.ParseTransferHeader(
            """{"command":"GET_PICTURE","status":"ready","bytes":1024}""");

        Assert.Equal((uint)1024, length);
        Assert.Throws<InvalidDataException>(() =>
            PictureProtocol.ParseTransferHeader(
                """{"command":"GET_PICTURE","status":"ready","bytes":0}"""));
    }

    [Fact]
    public void ParseTransferTrailerRequiresSha256()
    {
        var hash = new string('A', 64);
        var parsed = PictureProtocol.ParseTransferTrailer(
            $$"""{"command":"GET_PICTURE","status":"ok","sha256":"{{hash}}"}""");

        Assert.Equal(hash.ToLowerInvariant(), parsed);
    }

    [Fact]
    public void ValidateJpegRequiresStartAndEndMarkers()
    {
        PictureProtocol.ValidateJpeg([0xff, 0xd8, 0x01, 0xff, 0xd9]);

        Assert.Throws<InvalidDataException>(() =>
            PictureProtocol.ValidateJpeg([0x00, 0xd8, 0x01, 0xff, 0xd9]));
    }

    [Fact]
    public void VerifyPayloadChecksChecksumAndJpegMarkers()
    {
        var image = new byte[] { 0xff, 0xd8, 0x01, 0xff, 0xd9 };
        var hash = Convert.ToHexString(SHA256.HashData(image)).ToLowerInvariant();

        Assert.Equal(hash, PictureProtocol.VerifyPayload(image, hash));
        Assert.Throws<InvalidDataException>(() => PictureProtocol.VerifyPayload(image, new string('0', 64)));
    }

    [Fact]
    public void SsimIsOneForIdenticalPixels()
    {
        var pixels = Enumerable.Range(0, 16 * 16).Select(index => (byte)(index % 256)).ToArray();

        var score = ImageSimilarity.CalculateSsim(pixels, pixels, 16, 16);

        Assert.Equal(1, score, precision: 12);
    }

    [Fact]
    public void SsimDetectsAChangedImage()
    {
        var dark = Enumerable.Repeat((byte)30, 16 * 16).ToArray();
        var bright = Enumerable.Repeat((byte)220, 16 * 16).ToArray();

        var score = ImageSimilarity.CalculateSsim(dark, bright, 16, 16);

        Assert.InRange(score, 0, 0.3);
    }

    [Fact]
    public void SsimGivesHighScoreToSmallBrightnessChange()
    {
        var original = Enumerable.Range(0, 32 * 24)
            .Select(index => (byte)(40 + index % 120))
            .ToArray();
        var brighter = original.Select(pixel => (byte)Math.Min(255, pixel + 3)).ToArray();

        var score = ImageSimilarity.CalculateSsim(original, brighter, 32, 24);

        Assert.InRange(score, 0.9, 1);
    }

    [Fact]
    public void CompareJpegsDecodesImagesAndReportsDimensions()
    {
        const int width = 16;
        const int height = 16;
        var pixels = Enumerable.Range(0, width * height)
            .Select(index => (byte)(index % 256))
            .ToArray();
        var jpeg = EncodeJpeg(pixels, width, height);

        var result = ImageSimilarity.CompareJpegs(jpeg, jpeg);

        Assert.Equal(width, result.Width);
        Assert.Equal(height, result.Height);
        Assert.Equal(1, result.Ssim, precision: 12);
        Assert.Equal(0, result.PixelDifference.MeanAbsoluteError);
        Assert.Equal(0, result.PixelDifference.PercentPixelsAbove5);
        Assert.Equal(0, result.PixelDifference.PercentPixelsAbove10);
        Assert.Equal(0, result.PixelDifference.PercentPixelsAbove20);
    }

    [Fact]
    public void PixelDifferenceReportsMeanAndCandidateThresholdPercentages()
    {
        var result = ImageSimilarity.CalculatePixelDifference(
            [0, 0, 0, 0, 0],
            [5, 6, 11, 21, 255]);

        Assert.Equal(59.6, result.MeanAbsoluteError, precision: 12);
        Assert.Equal(80, result.PercentPixelsAbove5, precision: 12);
        Assert.Equal(60, result.PercentPixelsAbove10, precision: 12);
        Assert.Equal(40, result.PercentPixelsAbove20, precision: 12);
    }

    [Fact]
    public void DifferencePngIsAFullResolutionGrayscaleImage()
    {
        const int width = 16;
        const int height = 16;
        var first = EncodeJpeg(Enumerable.Repeat((byte)80, width * height).ToArray(), width, height);
        var second = EncodeJpeg(Enumerable.Repeat((byte)100, width * height).ToArray(), width, height);

        var differencePng = ImageSimilarity.CreateDifferencePng(first, second);
        using var stream = new MemoryStream(differencePng);
        var frame = BitmapDecoder.Create(
            stream,
            BitmapCreateOptions.PreservePixelFormat,
            BitmapCacheOption.OnLoad).Frames[0];

        Assert.Equal(width, frame.PixelWidth);
        Assert.Equal(height, frame.PixelHeight);
        Assert.Equal(PixelFormats.Gray8, frame.Format);
    }

    private static byte[] EncodeJpeg(byte[] pixels, int width, int height)
    {
        var bitmap = BitmapSource.Create(
            width,
            height,
            96,
            96,
            PixelFormats.Gray8,
            null,
            pixels,
            width);
        bitmap.Freeze();
        var encoder = new JpegBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));

        using var stream = new MemoryStream();
        encoder.Save(stream);
        return stream.ToArray();
    }
}
