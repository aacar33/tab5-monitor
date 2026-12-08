using System.Diagnostics;
using System.IO;
using System.IO.Ports;
using System.Text;

namespace Tab5Monitor;

internal sealed class SerialDeviceClient : IDisposable
{
    private static readonly TimeSpan PictureTransferTimeout = TimeSpan.FromSeconds(90);
    private static readonly TimeSpan PictureTransferIdleTimeout = TimeSpan.FromSeconds(4);
    private const int MaximumLineBytes = 16 * 1024;
    private const int MaximumPictureListEntries = 100_000;

    private readonly SemaphoreSlim _commandLock = new(1, 1);
    private SerialPort? _port;

    public event Action<string, string>? Communication;

    public bool IsConnected => _port?.IsOpen == true;

    public static string[] GetPortNames() => SerialPort.GetPortNames();

    public void Connect(string portName)
    {
        if (string.IsNullOrWhiteSpace(portName))
        {
            throw new ArgumentException("Select a serial port first.", nameof(portName));
        }

        Disconnect();

        var port = new SerialPort(portName, 115200)
        {
            NewLine = "\n",
            ReadTimeout = 1000,
            WriteTimeout = 2000
        };

        try
        {
            port.Open();
            _port = port;
        }
        catch
        {
            port.Dispose();
            throw;
        }
    }

    public void Disconnect()
    {
        if (_port is null)
        {
            return;
        }

        _port.Close();
        _port.Dispose();
        _port = null;
    }

    public Task<string> SendCommandAsync(string command, int responseTimeoutMilliseconds = 3000) =>
        ExecuteAsync(port =>
        {
            port.DiscardInBuffer();
            WriteCommand(port, command);
            return ReadAndLogLine(port, responseTimeoutMilliseconds);
        });

    public Task<IReadOnlyList<string>> ListPicturesAsync() =>
        ExecuteAsync<IReadOnlyList<string>>(port =>
        {
            port.DiscardInBuffer();
            WriteCommand(port, "LIST_PICTURES");

            var names = new List<string>();
            var uniqueNames = new HashSet<string>(StringComparer.Ordinal);
            while (names.Count <= MaximumPictureListEntries)
            {
                var record = PictureProtocol.ParseListRecord(ReadAndLogLine(port, 15000));
                if (record.Status == "entry")
                {
                    if (!uniqueNames.Add(record.Name!))
                    {
                        throw new InvalidDataException($"The picture list contains duplicate name {record.Name}.");
                    }

                    names.Add(record.Name!);
                    continue;
                }

                if (record.Count != names.Count)
                {
                    throw new InvalidDataException(
                        $"The picture list reported {record.Count} entries but returned {names.Count}.");
                }

                return names;
            }

            throw new InvalidDataException("The picture list exceeded the supported entry limit.");
        });

    public Task<byte[]> DownloadPictureAsync(string name) =>
        ExecuteAsync(port => DownloadPicture(port, name));

    private async Task<T> ExecuteAsync<T>(Func<SerialPort, T> operation)
    {
        await _commandLock.WaitAsync();
        try
        {
            var port = _port;
            if (port?.IsOpen != true)
            {
                throw new InvalidOperationException("Connect to the Tab5 serial port first.");
            }

            return await Task.Run(() => operation(port));
        }
        finally
        {
            _commandLock.Release();
        }
    }

    private byte[] DownloadPicture(SerialPort port, string name)
    {
        var safeName = PictureProtocol.ValidateFileName(name);
        port.DiscardInBuffer();
        WriteCommand(port, $"GET_PICTURE {safeName}");

        var header = ReadAndLogLine(port, 10000);
        var size = PictureProtocol.ParseTransferHeader(header);
        var image = ReadPictureBytes(port, checked((int)size));
        Communication?.Invoke("RX-BINARY", $"{image.Length} bytes");

        var trailer = ReadAndLogLine(port, 5000);
        var expectedHash = PictureProtocol.ParseTransferTrailer(trailer);
        var actualHash = PictureProtocol.VerifyPayload(image, expectedHash);
        Communication?.Invoke("VERIFIED", $"GET_PICTURE {safeName} sha256={actualHash}");
        return image;
    }

    private void WriteCommand(SerialPort port, string command)
    {
        Communication?.Invoke("TX", command);
        port.WriteLine(command);
    }

    private string ReadAndLogLine(SerialPort port, int timeoutMilliseconds)
    {
        var line = ReadLine(port, timeoutMilliseconds);
        Communication?.Invoke("RX", line);
        return line;
    }

    private static string ReadLine(SerialPort port, int timeoutMilliseconds)
    {
        var bytes = new List<byte>();
        var oneByte = new byte[1];
        var stopwatch = Stopwatch.StartNew();

        while (stopwatch.ElapsedMilliseconds < timeoutMilliseconds)
        {
            if (port.BytesToRead == 0)
            {
                Thread.Sleep(1);
                continue;
            }

            var read = port.BaseStream.Read(oneByte, 0, 1);
            if (read == 0)
            {
                continue;
            }

            if (oneByte[0] == '\n')
            {
                return Encoding.ASCII.GetString(bytes.ToArray());
            }

            if (oneByte[0] != '\r')
            {
                bytes.Add(oneByte[0]);
                if (bytes.Count > MaximumLineBytes)
                {
                    throw new InvalidDataException("The device response exceeded the maximum line length.");
                }
            }
        }

        throw new TimeoutException($"Timed out waiting for a serial response line after {timeoutMilliseconds} ms.");
    }

    private static byte[] ReadPictureBytes(SerialPort port, int byteCount)
    {
        var image = new byte[byteCount];
        var offset = 0;
        var stopwatch = Stopwatch.StartNew();
        var idleStopwatch = Stopwatch.StartNew();

        while (offset < image.Length)
        {
            var available = port.BytesToRead;
            if (available == 0)
            {
                if (stopwatch.Elapsed > PictureTransferTimeout ||
                    idleStopwatch.Elapsed > PictureTransferIdleTimeout)
                {
                    throw new TimeoutException($"Received {offset}/{image.Length} picture bytes before the transfer timed out.");
                }

                Thread.Sleep(5);
                continue;
            }

            var read = port.BaseStream.Read(
                image,
                offset,
                Math.Min(available, image.Length - offset));
            if (read == 0)
            {
                continue;
            }

            offset += read;
            idleStopwatch.Restart();
        }

        return image;
    }

    public void Dispose()
    {
        Disconnect();
    }
}
