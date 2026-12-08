using System.Globalization;
using FlaUI.Core;
using FlaUI.Core.AutomationElements;
using FlaUI.UIA3;
using Xunit;
using Xunit.Sdk;

namespace Tab5Monitor.Tests;

[Collection(Tab5HardwareGroup.Name)]
public sealed class Tab5LiveDeviceTests
{
    private static readonly TimeSpan UiTimeout = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan SensorReadyTimeout = TimeSpan.FromSeconds(30);

    [HardwareFact]
    [Trait("Category", "Hardware")]
    public async Task AppConnectsToTab5AndDisplaysFreshSensorReadings()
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
                text => text == $"Connected to {portName}" || text.StartsWith("Connection failed:", StringComparison.Ordinal));

            var connectionStatus = ReadLabel(mainWindow, "ConnectionStatusText");
            Assert.Equal($"Connected to {portName}", connectionStatus);
            Assert.True(UiTestSupport.Find(mainWindow, "PingButton")!.IsEnabled);
            Assert.True(UiTestSupport.Find(mainWindow, "DisconnectButton")!.IsEnabled);

            await SendCommandAsync(mainWindow, "PingButton", "PING");
            Assert.Equal("PING", DeviceResponseParser.Parse("PING", ReadResponse(mainWindow)).Command);

            await SendCommandAsync(mainWindow, "InfoButton", "GET_INFO");
            var info = DeviceResponseParser.Parse("GET_INFO", ReadResponse(mainWindow));
            Assert.False(string.IsNullOrWhiteSpace(info.Device));
            Assert.False(string.IsNullOrWhiteSpace(info.Firmware));

            await SendCommandAsync(mainWindow, "SensorStatusButton", "GET_SENSOR_STATUS");
            var sensorStatus = ReadSensorStatus(mainWindow);
            Assert.Contains("Sensor initialized: True", sensorStatus);

            var readyBy = DateTime.UtcNow + SensorReadyTimeout;
            while (!sensorStatus.Contains("reading available: True", StringComparison.Ordinal))
            {
                if (DateTime.UtcNow >= readyBy)
                {
                    throw new XunitException(
                        $"The Tab5 did not report a sensor reading within {SensorReadyTimeout.TotalSeconds} seconds. " +
                        $"Last status: {sensorStatus}");
                }

                await Task.Delay(TimeSpan.FromSeconds(1));
                await SendCommandAsync(mainWindow, "SensorStatusButton", "GET_SENSOR_STATUS");
                sensorStatus = ReadSensorStatus(mainWindow);
            }

            DeviceResponse? reading = null;
            for (var sample = 0; sample < 3; sample++)
            {
                if (sample > 0)
                {
                    await Task.Delay(TimeSpan.FromSeconds(1));
                }

                await SendCommandAsync(mainWindow, "SensorButton", "GET_SENSOR");
                reading = DeviceResponseParser.Parse("GET_SENSOR", ReadResponse(mainWindow));
                AssertValidReading(reading);
                AssertDisplayedReading(mainWindow, reading);
            }
        }
        finally
        {
            application.Close(killIfCloseFails: true);
        }
    }

    [HardwareFact]
    [Trait("Category", "Hardware")]
    public async Task AppCanDisconnectAndReconnectWhileTab5RemainsPluggedIn()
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

            await SendCommandAsync(mainWindow, "PingButton", "PING");
            UiTestSupport.Find(mainWindow, "DisconnectButton")!.AsButton().Invoke();
            await WaitForTextAsync(
                mainWindow,
                "ConnectionStatusText",
                text => text == "Disconnected" ||
                        text.StartsWith("Disconnect failed:", StringComparison.Ordinal));
            Assert.Equal("Disconnected", ReadLabel(mainWindow, "ConnectionStatusText"));
            Assert.True(UiTestSupport.Find(mainWindow, "ConnectButton")!.IsEnabled);
            Assert.False(UiTestSupport.Find(mainWindow, "PingButton")!.IsEnabled);

            UiTestSupport.Find(mainWindow, "ConnectButton")!.AsButton().Invoke();
            await WaitForTextAsync(
                mainWindow,
                "ConnectionStatusText",
                text => text == $"Connected to {portName}" ||
                        text.StartsWith("Connection failed:", StringComparison.Ordinal));
            Assert.Equal($"Connected to {portName}", ReadLabel(mainWindow, "ConnectionStatusText"));

            await SendCommandAsync(mainWindow, "PingButton", "PING");
            Assert.Equal("PING", DeviceResponseParser.Parse("PING", ReadResponse(mainWindow)).Command);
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

    private static string ReadSensorStatus(AutomationElement window) =>
        ReadLabel(window, "SensorStatusText");

    private static void AssertValidReading(DeviceResponse response)
    {
        Assert.InRange(response.Co2!.Value, 1, ushort.MaxValue);
        Assert.InRange(response.Temperature!.Value, -40, 85);
        Assert.InRange(response.Humidity!.Value, 0, 100);
        Assert.NotNull(response.AgeMs);
        Assert.InRange(response.AgeMs!.Value, 0u, 15000u);
    }

    private static void AssertDisplayedReading(AutomationElement window, DeviceResponse reading)
    {
        Assert.Equal($"{reading.Co2} ppm", ReadLabel(window, "Co2ValueText"));
        Assert.Equal(
            $"{reading.Temperature!.Value.ToString("F2", CultureInfo.InvariantCulture)} °C",
            ReadLabel(window, "TemperatureValueText"));
        Assert.Equal(
            $"{reading.Humidity!.Value.ToString("F2", CultureInfo.InvariantCulture)} %",
            ReadLabel(window, "HumidityValueText"));
    }
}
