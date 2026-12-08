using System.Text.Json.Serialization;

namespace Tab5Monitor;

internal sealed class DeviceResponse
{
    [JsonPropertyName("command")]
    public string? Command { get; set; }

    [JsonPropertyName("status")]
    public string? Status { get; set; }

    [JsonPropertyName("error")]
    public string? Error { get; set; }

    [JsonPropertyName("device")]
    public string? Device { get; set; }

    [JsonPropertyName("firmware")]
    public string? Firmware { get; set; }

    [JsonPropertyName("build_id")]
    public string? BuildId { get; set; }

    [JsonPropertyName("protocol")]
    public int? Protocol { get; set; }

    [JsonPropertyName("sensor")]
    public string? Sensor { get; set; }

    [JsonPropertyName("co2")]
    public int? Co2 { get; set; }

    [JsonPropertyName("temperature")]
    public double? Temperature { get; set; }

    [JsonPropertyName("humidity")]
    public double? Humidity { get; set; }

    [JsonPropertyName("age_ms")]
    public uint? AgeMs { get; set; }

    [JsonPropertyName("sensor_initialized")]
    public bool? SensorInitialized { get; set; }

    [JsonPropertyName("reading_available")]
    public bool? ReadingAvailable { get; set; }

    [JsonPropertyName("path")]
    public string? Path { get; set; }

    [JsonPropertyName("bytes")]
    public uint? Bytes { get; set; }

    [JsonPropertyName("width")]
    public int? Width { get; set; }

    [JsonPropertyName("height")]
    public int? Height { get; set; }

    [JsonPropertyName("meter")]
    public int? Meter { get; set; }

    [JsonPropertyName("exposure_lines")]
    public int? ExposureLines { get; set; }

    [JsonPropertyName("gain_x")]
    public int? GainX { get; set; }
}
