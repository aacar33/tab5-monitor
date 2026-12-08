using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Ports;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using Xunit;

namespace Tab5Monitor.Tests;

[Collection(Tab5HardwareGroup.Name)]
public sealed class FirmwareUpdateTests
{
    private const int BaudRate = 115200;
    private const int PacketSize = 64;
    private const int UpdateChunkSize = 1024;
    private static readonly TimeSpan RebootTimeout = TimeSpan.FromSeconds(45);

    [FirmwareUpdateFact]
    [Trait("Category", "FirmwareUpdate")]
    public async Task CameraFirmwareCanBeUpdatedOverUsbAndRespondsToPing()
    {
        var portName = Environment.GetEnvironmentVariable("TAB5_COM_PORT")!;
        var firmwareDirectory = Path.Combine(
            UiTestSupport.FindSolutionDirectory(),
            "firmware",
            "tab5-camera-1.1.5");
        var imagePath = Path.Combine(firmwareDirectory, "firmware", "api_test.ino.bin");
        var buildIdPath = Path.Combine(firmwareDirectory, "api_test", "build_id.h");

        Assert.True(File.Exists(imagePath), $"Firmware image was not found: {imagePath}");
        var buildIdMatch = Regex.Match(
            File.ReadAllText(buildIdPath),
            "^#define TAB5_BUILD_ID \"(?<id>[^\"]+)\"\\r?$",
            RegexOptions.Multiline);
        Assert.True(buildIdMatch.Success, $"Could not read the firmware build ID from {buildIdPath}.");
        var buildId = buildIdMatch.Groups["id"].Value;
        var image = await File.ReadAllBytesAsync(imagePath);
        Assert.NotEmpty(image);
        Assert.Equal((byte)0xE9, image[0]);

        var hash = Convert.ToHexString(SHA256.HashData(image)).ToLowerInvariant();
        using (var port = CreatePort(portName))
        {
            port.Open();
            port.DiscardInBuffer();
            port.WriteLine("GET_INFO");
            var currentInfo = ReadReply(port, "GET_INFO", TimeSpan.FromSeconds(3));
            Assert.Equal("M5Stack Tab5", GetString(currentInfo, "device"));

            port.WriteLine(
                $"UPDATE {image.Length.ToString(CultureInfo.InvariantCulture)} {hash}");
            var ready = ReadReply(port, "UPDATE", TimeSpan.FromSeconds(30));
            Assert.Equal("ready", GetString(ready, "status"));
            Assert.Equal(UpdateChunkSize, ready.GetProperty("chunk").GetInt32());

            for (var offset = 0; offset < image.Length;)
            {
                var chunkLength = Math.Min(UpdateChunkSize, image.Length - offset);
                for (var packetOffset = 0; packetOffset < chunkLength; packetOffset += PacketSize)
                {
                    var packetLength = Math.Min(PacketSize, chunkLength - packetOffset);
                    port.Write(image, offset + packetOffset, packetLength);
                    Thread.Sleep(TimeSpan.FromMilliseconds(5));
                }

                var acknowledgement = ReadReply(port, "UPDATE", TimeSpan.FromSeconds(10));
                if (!acknowledgement.TryGetProperty("received", out var receivedValue) ||
                    !receivedValue.TryGetInt32(out var received))
                {
                    throw new InvalidDataException(
                        "The firmware update acknowledgement did not contain a byte count.");
                }

                Assert.Equal(offset + chunkLength, received);
                offset += chunkLength;
            }

            var completion = ReadReply(port, "UPDATE", TimeSpan.FromSeconds(20));
            Assert.Equal("rebooting", GetString(completion, "status"));
        }

        await WaitForUpdatedFirmwareAsync(portName, buildId);
    }

    private static SerialPort CreatePort(string portName) =>
        new(portName, BaudRate)
        {
            NewLine = "\n",
            ReadTimeout = 1000,
            WriteTimeout = 8000,
            DtrEnable = false,
            RtsEnable = false
        };

    private static JsonElement ReadReply(SerialPort port, string command, TimeSpan timeout)
    {
        var stopwatch = Stopwatch.StartNew();
        while (stopwatch.Elapsed < timeout)
        {
            string line;
            try
            {
                line = port.ReadLine();
            }
            catch (TimeoutException)
            {
                continue;
            }

            JsonDocument document;
            try
            {
                document = JsonDocument.Parse(line);
            }
            catch (JsonException)
            {
                continue;
            }

            using (document)
            {
                var response = document.RootElement;
                if (response.ValueKind != JsonValueKind.Object ||
                    GetString(response, "command") != command)
                {
                    continue;
                }

                if (GetString(response, "status") == "error")
                {
                    throw new InvalidDataException($"Firmware update failed: {line}");
                }

                return response.Clone();
            }
        }

        throw new TimeoutException($"Timed out waiting for the {command} firmware response.");
    }

    private static string? GetString(JsonElement record, string property) =>
        record.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static async Task WaitForUpdatedFirmwareAsync(string portName, string buildId)
    {
        Exception? lastError = null;
        string? lastBuildId = null;
        var deadline = DateTime.UtcNow + RebootTimeout;

        while (DateTime.UtcNow < deadline)
        {
            try
            {
                using var port = CreatePort(portName);
                port.Open();
                port.DiscardInBuffer();
                port.WriteLine("GET_INFO");
                var info = ReadReply(port, "GET_INFO", TimeSpan.FromSeconds(3));
                lastBuildId = GetString(info, "build_id");
                if (lastBuildId == buildId)
                {
                    port.WriteLine("PING");
                    var ping = ReadReply(port, "PING", TimeSpan.FromSeconds(3));
                    Assert.Equal("ok", GetString(ping, "status"));
                    return;
                }
            }
            catch (IOException exception)
            {
                lastError = exception;
            }
            catch (UnauthorizedAccessException exception)
            {
                lastError = exception;
            }
            catch (TimeoutException exception)
            {
                lastError = exception;
            }

            await Task.Delay(TimeSpan.FromSeconds(1));
        }

        throw new TimeoutException(
            $"The Tab5 did not return with build ID {buildId}. Last reported build ID: {lastBuildId ?? "unknown"}.",
            lastError);
    }
}
