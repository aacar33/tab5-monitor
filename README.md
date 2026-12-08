# Tab5 Sensor Monitor

[![.NET CI](https://github.com/aacar33/tab5-monitor/actions/workflows/ci.yml/badge.svg?branch=main)](https://github.com/aacar33/tab5-monitor/actions/workflows/ci.yml)
[![CodeQL](https://github.com/aacar33/tab5-monitor/actions/workflows/codeql.yml/badge.svg?branch=main)](https://github.com/aacar33/tab5-monitor/actions/workflows/codeql.yml)

A small Windows desktop client for the serial command API in the Tab5 Arduino firmware. The firmware uses USB serial at 115200 baud and accepts one newline-terminated command at a time; it does not expose an HTTP endpoint.

![Tab5 Sensor Monitor showing live CO2, temperature, and humidity readings](screenshots/tab5-monitor.png)

## Project overview

This is a personal hardware/software integration project developed with AI assistance to explore Windows desktop development and automated testing using C# and .NET.

It uses an M5Stack Tab5 development device to demonstrate communication between a Windows application and embedded hardware, including sensor monitoring, image acquisition, data verification, and automated end-to-end testing.

The project focuses on combining desktop UI automation, protocol testing, and hardware-dependent verification within a maintainable test environment.

## Development requirements

- Windows
- .NET 8 SDK

GitHub Actions runs on Windows and checks formatting, builds with the .NET SDK's recommended analyzers and warnings treated as errors, then runs the test suite. A separate CodeQL workflow analyzes C# on branch pushes, pull requests targeting `main`, and weekly. Live-device tests are skipped unless `TAB5_COM_PORT` is configured.

The `main` branch ruleset requires both `.NET CI / build-and-test` and `CodeQL / Analyze C#` to pass, and requires branches to be up to date before merging.

Run the same checks locally from the repository root:

```powershell
dotnet restore Tab5Monitor.sln
dotnet format Tab5Monitor.sln --verify-no-changes --no-restore
dotnet build Tab5Monitor.sln --configuration Release --no-restore
dotnet test Tab5Monitor.sln --configuration Release --no-restore
```

## Run the application

1. For camera support, build and flash the camera-enabled firmware (build ID 1.1.5), which implements the picture commands. Its source and firmware images are included in [firmware/tab5-camera-1.1.5](firmware/tab5-camera-1.1.5/README.md). The original sensor-only sketch does not implement them.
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

Press **Ctrl+Shift+S** to capture the app window and save it as a PNG.

Each connection, command sent (`TX`), response received (`RX`), and communication error is appended to the in-app communication log and to `%LOCALAPPDATA%\Tab5Monitor\communication.log`. Use **Open log file** in the app to view the saved log. Entries use UTC timestamps; sensor responses are logged as raw JSON.

## Test execution and validation

The test suite is divided into layers so protocol and UI behavior can be checked without hardware, while device-specific behavior is validated separately:

| Test layer | Purpose | Hardware required |
| --- | --- | --- |
| Unit/protocol | Validate device responses and errors, picture-transfer data, JPEG handling, and image comparison | No |
| Desktop UI | Validate dashboard controls, initial states, and port-refresh behavior | No |
| Hardware integration | Validate sensor readings, image acquisition and download, comparison display, and reconnection | Yes |
| Firmware update | Validate update transfer acknowledgements and post-reboot operation | Yes |

### Limitations

- The Tab5 is a development platform, not calibrated scientific equipment. Sensor tests verify valid responses and consistency between device readings and the UI; they do not establish measurement accuracy.
- Image comparison reports an SSIM score, but does not apply a pass/fail threshold. Meaningful acceptance criteria would require controlled reference images and capture conditions.
- Hardware-dependent tests require a connected Tab5 and are not executed in standard GitHub Actions CI.

Run the following hardware validation steps in order. The firmware update test intentionally rewrites and reboots the device, so it is isolated from the normal hardware tests and CI.

### 1. Update the device firmware

Connect the Tab5 over USB, close any other app using its COM port, and ensure the installed firmware already supports `UPDATE`. Then run:

```powershell
$env:TAB5_COM_PORT = "COM3"
$env:TAB5_FIRMWARE_UPDATE = "1"
dotnet test Tab5Monitor.sln --filter "Category=FirmwareUpdate"
```

The C# test transfers the bundled OTA image over serial, verifies every chunk acknowledgement, then checks the reported build ID and `PING` response after reboot. It is skipped unless both `TAB5_COM_PORT` and `TAB5_FIRMWARE_UPDATE=1` are set.

### 2. Test the app against the live device

After the firmware update passes, clear the update opt-in and run the app's hardware tests:

```powershell
Remove-Item Env:TAB5_FIRMWARE_UPDATE -ErrorAction SilentlyContinue
dotnet test Tab5Monitor.sln --filter "Category=Hardware"
```

These tests require the camera firmware and an interactive Windows desktop session. One test launches the app, connects to the configured port, checks `PING` and `GET_INFO`, waits up to 30 seconds for a sensor reading, then queries and verifies three actual readings and their displayed values. A second test uses the app to take two pictures, list the SD-card files, download a selected JPEG, and invoke **Compare last two captures**; it verifies the displayed SSIM score and saved report. A third test disconnects and reconnects the app's serial session while the Tab5 remains physically plugged in, then verifies `PING` works again. The comparison score has no pass/fail threshold because the expected scene and lighting have not been specified. Without `TAB5_COM_PORT`, all three hardware tests are skipped.

### 3. Run the app UI and protocol tests

Run `dotnet test Tab5Monitor.sln` on Windows. The FlaUI tests launch the app and check its initial dashboard, metric placeholders, connection-control states, and port-refresh behavior. Device-response unit tests cover valid `PING`, `GET_INFO`, `GET_SENSOR`, and `GET_SENSOR_STATUS` payloads, plus malformed, mismatched, incomplete, and device-error responses.

To launch a particular app build from the test, set `TAB5_MONITOR_EXE` to its full executable path.

### 4. Collect a camera repeatability baseline

Fix the Tab5 in place, aim it at a static scene, and keep the lighting steady. This opt-in trial captures 50 back-to-back photo pairs (100 photos total):

```powershell
$env:TAB5_COM_PORT = "COM3"
$env:TAB5_CAMERA_REPEATABILITY_TRIAL = "1"
dotnet test Tab5Monitor.sln --filter "Category=CameraRepeatability"
Remove-Item Env:TAB5_CAMERA_REPEATABILITY_TRIAL -ErrorAction SilentlyContinue
```

The trial reports SSIM, mean absolute grayscale difference, and the percentages of pixels whose difference exceeds 5, 10, and 20 gray levels. It saves a CSV, summary, and full-resolution difference PNG for each pair under `%LOCALAPPDATA%\Tab5Monitor\RepeatabilityTrials`. The app also saves the original images and per-pair comparison reports under `%LOCALAPPDATA%\Tab5Monitor\CameraComparisons`. These are baseline measurements only; no pass/fail threshold is applied, and the photos remain on the device's SD card.

To check whether a lighting change is distinguishable from the baseline, keep the Tab5 and scene fixed, change only the lighting, and compare 20 new captures with one JPEG from the baseline run:

```powershell
$env:TAB5_COM_PORT = "COM3"
$env:TAB5_CAMERA_REPEATABILITY_TRIAL = "1"
$env:TAB5_CAMERA_REFERENCE_IMAGE = "$env:LOCALAPPDATA\Tab5Monitor\CameraComparisons\<baseline-run>\<reference-photo>.jpg"
dotnet test Tab5Monitor.sln --filter "Category=CameraChangeControl"
Remove-Item Env:TAB5_CAMERA_REPEATABILITY_TRIAL -ErrorAction SilentlyContinue
Remove-Item Env:TAB5_CAMERA_REFERENCE_IMAGE -ErrorAction SilentlyContinue
```

Replace `<baseline-run>` and `<reference-photo>` with the directory and filename from the baseline comparison output. The control results are saved under `%LOCALAPPDATA%\Tab5Monitor\RepeatabilityTrials\lighting-change`; this also reports descriptive metrics only and applies no threshold.

To compare the static-scene and lighting-change distributions using the same reference image, run this offline analysis after both trials have completed:

```powershell
$env:TAB5_CAMERA_BASELINE_RESULTS = "$env:LOCALAPPDATA\Tab5Monitor\RepeatabilityTrials\<baseline-trial>\results.csv"
$env:TAB5_CAMERA_LIGHTING_RESULTS = "$env:LOCALAPPDATA\Tab5Monitor\RepeatabilityTrials\lighting-change\<lighting-trial>\results.csv"
$env:TAB5_CAMERA_REFERENCE_IMAGE = "$env:LOCALAPPDATA\Tab5Monitor\CameraComparisons\<baseline-run>\<reference-photo>.jpg"
dotnet test Tab5Monitor.sln --filter "Category=CameraMetricsAnalysis"
Remove-Item Env:TAB5_CAMERA_BASELINE_RESULTS -ErrorAction SilentlyContinue
Remove-Item Env:TAB5_CAMERA_LIGHTING_RESULTS -ErrorAction SilentlyContinue
Remove-Item Env:TAB5_CAMERA_REFERENCE_IMAGE -ErrorAction SilentlyContinue
```

The analysis reuses the saved baseline JPEGs and lighting metrics to write a combined CSV and summary under `%LOCALAPPDATA%\Tab5Monitor\RepeatabilityTrials\reference-analysis`. It applies no image-quality acceptance criteria.
