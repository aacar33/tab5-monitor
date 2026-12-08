using System.IO;
using System.Text;

namespace Tab5Monitor;

internal sealed class CommunicationLogger
{
    private readonly object _writeLock = new();

    public CommunicationLogger(string? logFilePath = null)
    {
        LogFilePath = logFilePath ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Tab5Monitor",
            "communication.log");
    }

    public string LogFilePath { get; }

    public string Append(string direction, string message)
    {
        var entry = $"{DateTimeOffset.UtcNow:O} [{direction}] {message}";
        var directory = Path.GetDirectoryName(LogFilePath)
            ?? throw new InvalidOperationException("The communication log path has no parent directory.");

        lock (_writeLock)
        {
            Directory.CreateDirectory(directory);
            File.AppendAllText(LogFilePath, entry + Environment.NewLine, new UTF8Encoding(false));
        }

        return entry;
    }
}
