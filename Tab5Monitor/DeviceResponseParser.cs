using System.IO;
using System.Text.Json;

namespace Tab5Monitor;

internal static class DeviceResponseParser
{
    private static readonly string[] Commands =
    [
        "PING",
        "GET_INFO",
        "TAKE_PICTURE",
        "GET_SENSOR",
        "GET_SENSOR_STATUS"
    ];

    public static DeviceResponse Parse(string expectedCommand, string json)
    {
        if (!Commands.Contains(expectedCommand, StringComparer.Ordinal))
        {
            throw new ArgumentOutOfRangeException(
                nameof(expectedCommand),
                expectedCommand,
                "Unsupported API command.");
        }

        var response = JsonSerializer.Deserialize<DeviceResponse>(json)
            ?? throw new InvalidDataException("The device returned an empty JSON response.");

        if (!string.Equals(response.Command, expectedCommand, StringComparison.Ordinal))
        {
            throw new InvalidDataException(
                $"Expected a {expectedCommand} response, but received {response.Command ?? "no command"}.");
        }

        if (response.Status == "error")
        {
            throw new InvalidOperationException(
                response.Error ?? "The device reported an unspecified error.");
        }

        if (response.Status != "ok")
        {
            throw new InvalidDataException("The device response did not contain a valid status.");
        }

        switch (expectedCommand)
        {
            case "GET_INFO":
                RequireText(response.Device, "device");
                RequireText(response.Firmware, "firmware");
                RequireValue(response.Protocol, "protocol");
                RequireText(response.Sensor, "sensor");
                break;
            case "GET_SENSOR":
                RequireValue(response.Co2, "co2");
                RequireValue(response.Temperature, "temperature");
                RequireValue(response.Humidity, "humidity");
                break;
            case "GET_SENSOR_STATUS":
                RequireValue(response.SensorInitialized, "sensor_initialized");
                RequireValue(response.ReadingAvailable, "reading_available");
                break;
            case "TAKE_PICTURE":
                RequireText(response.Path, "path");
                RequireValue(response.Bytes, "bytes");
                RequireValue(response.Width, "width");
                RequireValue(response.Height, "height");
                RequireValue(response.Meter, "meter");
                RequireValue(response.ExposureLines, "exposure_lines");
                RequireValue(response.GainX, "gain_x");
                break;
        }

        return response;
    }

    private static void RequireText(string? value, string propertyName)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new InvalidDataException($"The device response is missing {propertyName}.");
        }
    }

    private static T RequireValue<T>(T? value, string propertyName)
        where T : struct =>
        value ?? throw new InvalidDataException($"The device response is missing {propertyName}.");
}
