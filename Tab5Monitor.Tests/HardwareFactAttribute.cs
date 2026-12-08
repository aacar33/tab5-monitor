using Xunit;

namespace Tab5Monitor.Tests;

public sealed class HardwareFactAttribute : FactAttribute
{
    public HardwareFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("TAB5_COM_PORT")))
        {
            Skip = "Set TAB5_COM_PORT to the Tab5 COM port to run this hardware test.";
        }
    }
}
