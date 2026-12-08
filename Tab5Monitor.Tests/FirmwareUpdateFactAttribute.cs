using Xunit;

namespace Tab5Monitor.Tests;

public sealed class FirmwareUpdateFactAttribute : FactAttribute
{
    public FirmwareUpdateFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("TAB5_COM_PORT")))
        {
            Skip = "Set TAB5_COM_PORT to the Tab5 COM port to run this firmware update test.";
        }
        else if (!string.Equals(
                     Environment.GetEnvironmentVariable("TAB5_FIRMWARE_UPDATE"),
                     "1",
                     StringComparison.Ordinal))
        {
            Skip = "Set TAB5_FIRMWARE_UPDATE=1 to intentionally reflash the Tab5.";
        }
    }
}
