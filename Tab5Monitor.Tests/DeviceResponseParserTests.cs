using System.IO;
using System.Text.Json;
using Xunit;

namespace Tab5Monitor.Tests;

public sealed class DeviceResponseParserTests
{
    [Fact]
    public void ParseSensorResponseReturnsAllMetricsAndReadingAge()
    {
        var response = DeviceResponseParser.Parse(
            "GET_SENSOR",
            """
            {"command":"GET_SENSOR","status":"ok","co2":650,"temperature":22.75,"humidity":41.2,"age_ms":125}
            """);

        Assert.Equal(650, response.Co2);
        Assert.Equal(22.75, response.Temperature);
        Assert.Equal(41.2, response.Humidity);
        Assert.Equal((uint)125, response.AgeMs);
    }

    [Fact]
    public void ParseSensorStatusAllowsUnavailableReadingAndNullAge()
    {
        var response = DeviceResponseParser.Parse(
            "GET_SENSOR_STATUS",
            """
            {"command":"GET_SENSOR_STATUS","status":"ok","sensor_initialized":true,"reading_available":false,"age_ms":null}
            """);

        Assert.True(response.SensorInitialized);
        Assert.False(response.ReadingAvailable);
        Assert.Null(response.AgeMs);
    }

    [Fact]
    public void ParseInfoResponseAcceptsFirmwareMetadata()
    {
        var response = DeviceResponseParser.Parse(
            "GET_INFO",
            """
            {"command":"GET_INFO","status":"ok","device":"M5Stack Tab5","firmware":"1.0.0","protocol":1,"sensor":"SCD40"}
            """);

        Assert.Equal("M5Stack Tab5", response.Device);
        Assert.Equal("1.0.0", response.Firmware);
        Assert.Equal(1, response.Protocol);
        Assert.Equal("SCD40", response.Sensor);
    }

    [Fact]
    public void ParsePingResponseAcceptsSuccess()
    {
        var response = DeviceResponseParser.Parse(
            "PING",
            """{"command":"PING","status":"ok"}""");

        Assert.Equal("PING", response.Command);
    }

    [Fact]
    public void ParseDeviceErrorSurfacesFirmwareErrorCode()
    {
        var exception = Assert.Throws<InvalidOperationException>(() =>
            DeviceResponseParser.Parse(
                "GET_SENSOR",
                """{"command":"GET_SENSOR","status":"error","error":"SENSOR_NOT_READY"}"""));

        Assert.Equal("SENSOR_NOT_READY", exception.Message);
    }

    [Fact]
    public void ParseRejectsMalformedJson()
    {
        Assert.Throws<JsonException>(() => DeviceResponseParser.Parse("PING", "{invalid"));
    }

    [Fact]
    public void ParseRejectsResponseForDifferentCommand()
    {
        var exception = Assert.Throws<InvalidDataException>(() =>
            DeviceResponseParser.Parse("PING", """{"command":"GET_INFO","status":"ok"}"""));

        Assert.Contains("Expected a PING response", exception.Message);
    }

    [Fact]
    public void ParseRejectsSuccessfulSensorResponseWithMissingMetric()
    {
        var exception = Assert.Throws<InvalidDataException>(() =>
            DeviceResponseParser.Parse(
                "GET_SENSOR",
                """{"command":"GET_SENSOR","status":"ok","co2":650,"temperature":22.75}"""));

        Assert.Contains("humidity", exception.Message);
    }

    [Fact]
    public void ParseRejectsSuccessfulSensorStatusMissingAvailability()
    {
        var exception = Assert.Throws<InvalidDataException>(() =>
            DeviceResponseParser.Parse(
                "GET_SENSOR_STATUS",
                """{"command":"GET_SENSOR_STATUS","status":"ok","sensor_initialized":true}"""));

        Assert.Contains("reading_available", exception.Message);
    }

    [Fact]
    public void ParseRejectsUnexpectedStatus()
    {
        Assert.Throws<InvalidDataException>(() =>
            DeviceResponseParser.Parse("PING", """{"command":"PING","status":"unknown"}"""));
    }

    [Fact]
    public void ParseRejectsUnsupportedCommand()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            DeviceResponseParser.Parse("RESET", """{"command":"RESET","status":"ok"}"""));
    }
}
