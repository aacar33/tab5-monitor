# Tab5 Sensor Monitor

A small Windows desktop client for the serial command API in the Tab5 Arduino firmware. The firmware uses USB serial at 115200 baud and accepts one newline-terminated command at a time; it does not expose an HTTP endpoint.

## Development requirements

- Windows
- .NET 8 SDK

This is a C#/.NET solution, so Python virtual environments and Ruff do not apply to the application or its tests. GitHub Actions runs on Windows and checks formatting, builds with the .NET SDK's recommended analyzers and warnings treated as errors, then runs the test suite. A separate CodeQL workflow analyzes C# on branch pushes, pull requests targeting `main`, and weekly. Live-device tests are skipped unless `TAB5_COM_PORT` is configured.

The `main` branch ruleset requires both `.NET CI / build-and-test` and `CodeQL / Analyze C#` to pass, and requires branches to be up to date before merging.

Run the same checks locally from the repository root:

```powershell
dotnet restore Tab5Monitor.sln
dotnet format Tab5Monitor.sln --verify-no-changes --no-restore
dotnet build Tab5Monitor.sln --configuration Release --no-restore
dotnet test Tab5Monitor.sln --configuration Release --no-restore
```

## Run the application

1. For camera support, build and flash the camera-enabled firmware (build ID 1.1.5), which implements the picture commands. The original sensor-only sketch does not implement them.
2. Connect the Tab5 to the PC over USB and close any other program using its serial port.
3. From this directory, run `dotnet run --project Tab5Monitor`.
4. Select the device's COM port, connect, then choose a command:
   - `PING`
   - `GET_INFO`
   - `GET_SENSOR`
   - `GET_SENSOR_STATUS`
   - `TAKE_PICTURE` (take a photo and save it to the device SD card)

Sensor values update when `GET_SENSOR` succeeds. Responses and device errors are shown in the last-response area.
The camera controls can take a picture, list SD-card pictures (`LIST_PICTURES`), and download a selected JPEG (`GET_PICTURE <filename>`). Downloads are stored under `%LOCALAPPDATA%\Tab5Monitor\Pictures`; each binary transfer is size-checked, SHA-256 verified, and checked for JPEG start/end markers. **Compare last two captures** compares the two most recent photos taken during the current app session using SSIM. It saves the images and a `comparison.txt` report under `%LOCALAPPDATA%\Tab5Monitor\CameraComparisons`. The displayed score is informational; no pass/fail similarity threshold is currently applied.

Each connection, command sent (`TX`), response received (`RX`), and communication error is appended to the in-app communication log and to `%LOCALAPPDATA%\Tab5Monitor\communication.log`. Use **Open log file** in the app to view the saved log. Entries use UTC timestamps; sensor responses are logged as raw JSON.

## Run the FlaUI smoke test

Run `dotnet test Tab5Monitor.sln` on Windows. The FlaUI tests launch the app and check its initial dashboard, metric placeholders, connection-control states, and port-refresh behavior. Device-response unit tests cover valid `PING`, `GET_INFO`, `GET_SENSOR`, and `GET_SENSOR_STATUS` payloads, plus malformed, mismatched, incomplete, and device-error responses.

For an end-to-end live-device test, connect the Tab5 over USB, close other apps using its COM port, then set the port and run the hardware test:

```powershell
$env:TAB5_COM_PORT = "COM3"
dotnet test Tab5Monitor.sln --filter "Category=Hardware"
```

The hardware tests require the camera firmware and an interactive Windows desktop session. One test launches the app, connects to the configured port, checks `PING` and `GET_INFO`, waits up to 30 seconds for a sensor reading, then queries and verifies three actual readings and their displayed values. A second test uses the app to take two pictures, list the SD-card files, download a selected JPEG, and invoke **Compare last two captures**; it verifies the displayed SSIM score and saved report. The comparison score has no pass/fail threshold because the expected scene and lighting have not been specified. Without `TAB5_COM_PORT`, both hardware tests are skipped.

To launch a particular app build from the test, set `TAB5_MONITOR_EXE` to its full executable path.
