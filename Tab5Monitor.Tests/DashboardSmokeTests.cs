using FlaUI.Core;
using FlaUI.Core.AutomationElements;
using System.Windows.Input;
using FlaUI.UIA3;
using Tab5Monitor;
using Xunit;

namespace Tab5Monitor.Tests;

public sealed class DashboardSmokeTests
{
    [Fact]
    public void DashboardStartsWithAccessibleMetricsAndAllApiCommands()
    {
        var executablePath = UiTestSupport.FindApplicationExecutable();
        using var application = Application.Launch(executablePath);
        using var automation = new UIA3Automation();

        var window = application.GetMainWindow(automation);
        try
        {
            Assert.NotNull(window);
            var mainWindow = window!;
            Assert.Equal("Tab5 Sensor Monitor", mainWindow.Title);

            Assert.NotNull(UiTestSupport.Find(mainWindow, "Co2ValueText"));
            Assert.NotNull(UiTestSupport.Find(mainWindow, "TemperatureValueText"));
            Assert.NotNull(UiTestSupport.Find(mainWindow, "HumidityValueText"));
            Assert.NotNull(UiTestSupport.Find(mainWindow, "ConnectionStatusText"));
            Assert.Equal("-- ppm", UiTestSupport.Find(mainWindow, "Co2ValueText")!.AsLabel().Text);
            Assert.Equal("-- °C", UiTestSupport.Find(mainWindow, "TemperatureValueText")!.AsLabel().Text);
            Assert.Equal("-- %", UiTestSupport.Find(mainWindow, "HumidityValueText")!.AsLabel().Text);
            Assert.Equal("Disconnected", UiTestSupport.Find(mainWindow, "ConnectionStatusText")!.AsLabel().Text);
            Assert.NotNull(UiTestSupport.Find(mainWindow, "PingButton"));
            Assert.NotNull(UiTestSupport.Find(mainWindow, "InfoButton"));
            Assert.NotNull(UiTestSupport.Find(mainWindow, "SensorButton"));
            Assert.NotNull(UiTestSupport.Find(mainWindow, "SensorStatusButton"));
            Assert.NotNull(UiTestSupport.Find(mainWindow, "TakePictureButton"));
            Assert.NotNull(UiTestSupport.Find(mainWindow, "ListPicturesButton"));
            Assert.NotNull(UiTestSupport.Find(mainWindow, "PictureListBox"));
            Assert.NotNull(UiTestSupport.Find(mainWindow, "DownloadPictureButton"));
            Assert.NotNull(UiTestSupport.Find(mainWindow, "ComparePicturesButton"));
            Assert.NotNull(UiTestSupport.Find(mainWindow, "CommunicationLogTextBox"));
            Assert.NotNull(UiTestSupport.Find(mainWindow, "LogStatusText"));
            Assert.NotNull(UiTestSupport.Find(mainWindow, "OpenLogButton"));
            Assert.False(UiTestSupport.Find(mainWindow, "PingButton")!.IsEnabled);
            Assert.False(UiTestSupport.Find(mainWindow, "SensorButton")!.IsEnabled);
            Assert.False(UiTestSupport.Find(mainWindow, "TakePictureButton")!.IsEnabled);
            Assert.False(UiTestSupport.Find(mainWindow, "ListPicturesButton")!.IsEnabled);
            Assert.False(UiTestSupport.Find(mainWindow, "DownloadPictureButton")!.IsEnabled);
            Assert.False(UiTestSupport.Find(mainWindow, "ComparePicturesButton")!.IsEnabled);
            Assert.True(UiTestSupport.Find(mainWindow, "ConnectButton")!.IsEnabled);
            Assert.True(UiTestSupport.Find(mainWindow, "RefreshPortsButton")!.IsEnabled);
            Assert.False(UiTestSupport.Find(mainWindow, "DisconnectButton")!.IsEnabled);
        }
        finally
        {
            application.Close(killIfCloseFails: true);
        }
    }

    [Fact]
    public void RefreshingPortsLeavesTheDashboardDisconnected()
    {
        var executablePath = UiTestSupport.FindApplicationExecutable();
        using var application = Application.Launch(executablePath);
        using var automation = new UIA3Automation();

        var window = application.GetMainWindow(automation);
        try
        {
            Assert.NotNull(window);
            var mainWindow = window!;
            UiTestSupport.Find(mainWindow, "RefreshPortsButton")!.AsButton().Invoke();

            Assert.Equal("Disconnected", UiTestSupport.Find(mainWindow, "ConnectionStatusText")!.AsLabel().Text);
            Assert.True(UiTestSupport.Find(mainWindow, "ConnectButton")!.IsEnabled);
            Assert.False(UiTestSupport.Find(mainWindow, "PingButton")!.IsEnabled);
        }
        finally
        {
            application.Close(killIfCloseFails: true);
        }
    }

    [Fact]
    public void ScreenshotShortcutRequiresControlShiftS()
    {
        Assert.True(MainWindow.IsScreenshotShortcut(Key.S, ModifierKeys.Control | ModifierKeys.Shift));
        Assert.False(MainWindow.IsScreenshotShortcut(Key.S, ModifierKeys.Control));
        Assert.False(MainWindow.IsScreenshotShortcut(
            Key.S,
            ModifierKeys.Control | ModifierKeys.Shift | ModifierKeys.Alt));
        Assert.False(MainWindow.IsScreenshotShortcut(Key.P, ModifierKeys.Control | ModifierKeys.Shift));
    }

}
