using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Tab5Monitor;

internal sealed record ImagePixelDifference(
    double MeanAbsoluteError,
    double PercentPixelsAbove5,
    double PercentPixelsAbove10,
    double PercentPixelsAbove20);

internal sealed record ImageSimilarityResult(
    int Width,
    int Height,
    double Ssim,
    ImagePixelDifference PixelDifference);

internal static class ImageSimilarity
{
    private const int GaussianRadius = 5;
    private const double GaussianSigma = 1.5;
    private const double C1 = (0.01 * 255) * (0.01 * 255);
    private const double C2 = (0.03 * 255) * (0.03 * 255);
    private static readonly double[] GaussianWeights = CreateGaussianWeights();

    public static ImageSimilarityResult CompareJpegs(byte[] firstJpeg, byte[] secondJpeg)
    {
        var first = DecodeJpeg(firstJpeg);
        var second = DecodeJpeg(secondJpeg);
        EnsureMatchingDimensions(first, second);

        var scale = Math.Max(1, (int)Math.Ceiling(Math.Min(first.Width, first.Height) / 256d));
        var firstScaled = Downsample(first.Pixels, first.Width, first.Height, scale);
        var secondScaled = Downsample(second.Pixels, second.Width, second.Height, scale);
        var score = CalculateSsim(firstScaled.Pixels, secondScaled.Pixels, firstScaled.Width, firstScaled.Height);
        var pixelDifference = CalculatePixelDifference(first.Pixels, second.Pixels);
        return new ImageSimilarityResult(first.Width, first.Height, score, pixelDifference);
    }

    public static ImagePixelDifference CalculatePixelDifference(byte[] first, byte[] second)
    {
        if (first.Length == 0 || first.Length != second.Length)
        {
            throw new ArgumentException("Pixel buffers must have the same non-empty length.");
        }

        long totalDifference = 0;
        var above5 = 0;
        var above10 = 0;
        var above20 = 0;

        for (var index = 0; index < first.Length; index++)
        {
            var difference = Math.Abs(first[index] - second[index]);
            totalDifference += difference;
            if (difference > 5)
            {
                above5++;
            }

            if (difference > 10)
            {
                above10++;
            }

            if (difference > 20)
            {
                above20++;
            }
        }

        var pixelCount = first.Length;
        return new ImagePixelDifference(
            totalDifference / (double)pixelCount,
            above5 * 100d / pixelCount,
            above10 * 100d / pixelCount,
            above20 * 100d / pixelCount);
    }

    public static byte[] CreateDifferencePng(byte[] firstJpeg, byte[] secondJpeg)
    {
        var first = DecodeJpeg(firstJpeg);
        var second = DecodeJpeg(secondJpeg);
        EnsureMatchingDimensions(first, second);

        var differencePixels = new byte[first.Pixels.Length];
        for (var index = 0; index < differencePixels.Length; index++)
        {
            differencePixels[index] = (byte)Math.Abs(first.Pixels[index] - second.Pixels[index]);
        }

        var bitmap = BitmapSource.Create(
            first.Width,
            first.Height,
            96,
            96,
            PixelFormats.Gray8,
            null,
            differencePixels,
            first.Width);
        bitmap.Freeze();
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));

        using var stream = new MemoryStream();
        encoder.Save(stream);
        return stream.ToArray();
    }

    public static double CalculateSsim(byte[] first, byte[] second, int width, int height)
    {
        if (width <= 0 || height <= 0 ||
            first.Length != checked(width * height) ||
            second.Length != checked(width * height))
        {
            throw new ArgumentException("Pixel buffers must match the specified non-empty image dimensions.");
        }

        var total = 0d;
        for (var centerY = 0; centerY < height; centerY++)
        {
            for (var centerX = 0; centerX < width; centerX++)
            {
                total += CompareWindow(first, second, width, height, centerX, centerY);
            }
        }

        return Math.Clamp(total / (width * (double)height), 0, 1);
    }

    private static (byte[] Pixels, int Width, int Height) DecodeJpeg(byte[] image)
    {
        PictureProtocol.ValidateJpeg(image);
        using var stream = new MemoryStream(image, writable: false);
        var frame = BitmapDecoder.Create(
            stream,
            BitmapCreateOptions.PreservePixelFormat,
            BitmapCacheOption.OnLoad).Frames[0];
        var grayscale = new FormatConvertedBitmap(frame, PixelFormats.Gray8, null, 0);
        grayscale.Freeze();

        var pixels = new byte[checked(grayscale.PixelWidth * grayscale.PixelHeight)];
        grayscale.CopyPixels(pixels, grayscale.PixelWidth, 0);
        return (pixels, grayscale.PixelWidth, grayscale.PixelHeight);
    }

    private static void EnsureMatchingDimensions(
        (byte[] Pixels, int Width, int Height) first,
        (byte[] Pixels, int Width, int Height) second)
    {
        if (first.Width != second.Width || first.Height != second.Height)
        {
            throw new InvalidDataException(
                $"Image dimensions do not match: {first.Width}x{first.Height} and {second.Width}x{second.Height}.");
        }
    }

    private static (byte[] Pixels, int Width, int Height) Downsample(
        byte[] source,
        int width,
        int height,
        int scale)
    {
        if (scale == 1)
        {
            return (source, width, height);
        }

        var scaledWidth = (width + scale - 1) / scale;
        var scaledHeight = (height + scale - 1) / scale;
        var scaled = new byte[scaledWidth * scaledHeight];

        for (var targetY = 0; targetY < scaledHeight; targetY++)
        {
            for (var targetX = 0; targetX < scaledWidth; targetX++)
            {
                var sum = 0;
                var samples = 0;
                var startX = targetX * scale;
                var startY = targetY * scale;
                for (var y = startY; y < Math.Min(startY + scale, height); y++)
                {
                    for (var x = startX; x < Math.Min(startX + scale, width); x++)
                    {
                        sum += source[y * width + x];
                        samples++;
                    }
                }

                scaled[targetY * scaledWidth + targetX] = (byte)(sum / samples);
            }
        }

        return (scaled, scaledWidth, scaledHeight);
    }

    private static double CompareWindow(
        byte[] first,
        byte[] second,
        int stride,
        int height,
        int centerX,
        int centerY)
    {
        var sumFirst = 0d;
        var sumSecond = 0d;
        var sumFirstSquared = 0d;
        var sumSecondSquared = 0d;
        var sumProduct = 0d;
        var weightSum = 0d;

        for (var offsetY = -GaussianRadius; offsetY <= GaussianRadius; offsetY++)
        {
            var y = Math.Clamp(centerY + offsetY, 0, height - 1);
            var weightY = GaussianWeights[offsetY + GaussianRadius];
            for (var offsetX = -GaussianRadius; offsetX <= GaussianRadius; offsetX++)
            {
                var x = Math.Clamp(centerX + offsetX, 0, stride - 1);
                var weight = weightY * GaussianWeights[offsetX + GaussianRadius];
                var firstValue = (double)first[y * stride + x];
                var secondValue = (double)second[y * stride + x];
                sumFirst += weight * firstValue;
                sumSecond += weight * secondValue;
                sumFirstSquared += weight * firstValue * firstValue;
                sumSecondSquared += weight * secondValue * secondValue;
                sumProduct += weight * firstValue * secondValue;
                weightSum += weight;
            }
        }

        var meanFirst = sumFirst / weightSum;
        var meanSecond = sumSecond / weightSum;
        var varianceFirst = Math.Max(0, sumFirstSquared / weightSum - meanFirst * meanFirst);
        var varianceSecond = Math.Max(0, sumSecondSquared / weightSum - meanSecond * meanSecond);
        var covariance = sumProduct / weightSum - meanFirst * meanSecond;

        var numerator = (2 * meanFirst * meanSecond + C1) * (2 * covariance + C2);
        var denominator =
            (meanFirst * meanFirst + meanSecond * meanSecond + C1) *
            (varianceFirst + varianceSecond + C2);
        return numerator / denominator;
    }

    private static double[] CreateGaussianWeights()
    {
        var weights = new double[GaussianRadius * 2 + 1];
        var total = 0d;
        for (var index = -GaussianRadius; index <= GaussianRadius; index++)
        {
            var weight = Math.Exp(-(index * index) / (2 * GaussianSigma * GaussianSigma));
            weights[index + GaussianRadius] = weight;
            total += weight;
        }

        for (var index = 0; index < weights.Length; index++)
        {
            weights[index] /= total;
        }

        return weights;
    }
}
