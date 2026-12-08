using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Tab5Monitor;

internal static class PictureProtocol
{
    public const int MaximumPhotoBytes = 1280 * 720 * 2;

    public static string ValidateFileName(string name)
    {
        if (name.Length != 12 || !name.EndsWith(".jpg", StringComparison.Ordinal))
        {
            throw new ArgumentException("Photo names must be eight lowercase hex digits followed by .jpg.", nameof(name));
        }

        for (var index = 0; index < 8; index++)
        {
            var character = name[index];
            if (!((character >= '0' && character <= '9') || (character >= 'a' && character <= 'f')))
            {
                throw new ArgumentException("Photo names must be eight lowercase hex digits followed by .jpg.", nameof(name));
            }
        }

        return name;
    }

    public static string GetFileName(string path)
    {
        var name = path[(path.LastIndexOf('/') + 1)..];
        return ValidateFileName(name);
    }

    public static PictureListRecord ParseListRecord(string json)
    {
        var record = JsonSerializer.Deserialize<PictureListRecord>(json)
            ?? throw new InvalidDataException("The picture list returned an empty JSON record.");

        if (record.Command != "LIST_PICTURES")
        {
            throw new InvalidDataException("The device returned an unexpected picture-list command.");
        }

        if (record.Status == "error")
        {
            throw new InvalidOperationException(record.Error ?? "The device could not list pictures.");
        }

        if (record.Status == "entry")
        {
            if (record.Name is null)
            {
                throw new InvalidDataException("A picture-list entry is missing its name.");
            }

            ValidateFileName(record.Name);
        }
        else if (record.Status == "done")
        {
            if (record.Count is null or < 0)
            {
                throw new InvalidDataException("The picture-list completion record has an invalid count.");
            }
        }
        else
        {
            throw new InvalidDataException("The device returned an unknown picture-list status.");
        }

        return record;
    }

    public static uint ParseTransferHeader(string json)
    {
        var header = JsonSerializer.Deserialize<PictureTransferMessage>(json)
            ?? throw new InvalidDataException("The picture transfer returned an empty header.");

        if (header.Command != "GET_PICTURE")
        {
            throw new InvalidDataException("The device returned an unexpected picture-transfer command.");
        }

        if (header.Status == "error")
        {
            throw new InvalidOperationException(header.Error ?? "The device could not retrieve the picture.");
        }

        if (header.Status != "ready" ||
            header.Bytes is not uint byteCount ||
            byteCount == 0 ||
            byteCount > MaximumPhotoBytes)
        {
            throw new InvalidDataException("The device returned an invalid picture-transfer header.");
        }

        return byteCount;
    }

    public static string ParseTransferTrailer(string json)
    {
        var trailer = JsonSerializer.Deserialize<PictureTransferMessage>(json)
            ?? throw new InvalidDataException("The picture transfer returned an empty checksum trailer.");

        if (trailer.Command != "GET_PICTURE")
        {
            throw new InvalidDataException("The device returned an unexpected picture-transfer command.");
        }

        if (trailer.Status == "error")
        {
            throw new InvalidOperationException(trailer.Error ?? "The device could not complete the picture transfer.");
        }

        if (trailer.Status != "ok" ||
            trailer.Sha256 is not { Length: 64 } hash ||
            hash.Any(character => !Uri.IsHexDigit(character)))
        {
            throw new InvalidDataException("The device returned an invalid picture checksum trailer.");
        }

        return hash.ToLowerInvariant();
    }

    public static void ValidateJpeg(byte[] image)
    {
        if (image.Length < 4 ||
            image[0] != 0xff ||
            image[1] != 0xd8 ||
            image[^2] != 0xff ||
            image[^1] != 0xd9)
        {
            throw new InvalidDataException("The downloaded file is missing JPEG markers.");
        }
    }

    public static string VerifyPayload(byte[] image, string expectedHash)
    {
        var actualHash = Convert.ToHexString(SHA256.HashData(image)).ToLowerInvariant();
        if (!string.Equals(expectedHash, actualHash, StringComparison.Ordinal))
        {
            throw new InvalidDataException("The downloaded picture failed its SHA-256 checksum.");
        }

        ValidateJpeg(image);
        return actualHash;
    }

    internal sealed class PictureListRecord
    {
        [JsonPropertyName("command")]
        public string? Command { get; set; }

        [JsonPropertyName("status")]
        public string? Status { get; set; }

        [JsonPropertyName("name")]
        public string? Name { get; set; }

        [JsonPropertyName("count")]
        public int? Count { get; set; }

        [JsonPropertyName("error")]
        public string? Error { get; set; }
    }

    private sealed class PictureTransferMessage
    {
        [JsonPropertyName("command")]
        public string? Command { get; set; }

        [JsonPropertyName("status")]
        public string? Status { get; set; }

        [JsonPropertyName("bytes")]
        public uint? Bytes { get; set; }

        [JsonPropertyName("sha256")]
        public string? Sha256 { get; set; }

        [JsonPropertyName("error")]
        public string? Error { get; set; }
    }
}
