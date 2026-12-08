using System.IO;
using System.Globalization;
using Xunit;

namespace Tab5Monitor.Tests;

public sealed class CommunicationLoggerTests
{
    [Fact]
    public void AppendWritesTimestampedEntriesInOrder()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"Tab5MonitorTests-{Guid.NewGuid():N}");
        var logPath = Path.Combine(directory, "communication.log");

        try
        {
            var logger = new CommunicationLogger(logPath);
            var sent = logger.Append("TX", "PING");
            var received = logger.Append("RX", """{"command":"PING","status":"ok"}""");
            var lines = File.ReadAllLines(logPath);

            Assert.Equal(2, lines.Length);
            Assert.Equal(sent, lines[0]);
            Assert.Equal(received, lines[1]);
            Assert.Contains("[TX] PING", lines[0]);
            Assert.Contains("""[RX] {"command":"PING","status":"ok"}""", lines[1]);
            Assert.StartsWith(DateTimeOffset.UtcNow.Year.ToString(CultureInfo.InvariantCulture), lines[0]);
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }
}
