# Tab5 camera firmware 1.1.5

This directory contains the camera-enabled Tab5 firmware source and prebuilt images. The images were freshly built from this source using Arduino CLI and the M5Stack ESP32 3.3.10 board core.

- `api_test/` contains the Arduino sketch and its camera, sensor, and update implementation.
- `firmware/api_test.ino.merged.bin` is the complete flash image produced by the build.
- `firmware/api_test.ino.bin` is the application image for devices already running firmware that supports the `UPDATE` command.
- `Build.ps1` rebuilds the images with Arduino CLI. The M5Stack ESP32 board core and sketch libraries must be installed locally.
- `LICENSE-camera.txt` contains the firmware license.

To rebuild from this directory on Windows:

```powershell
.\Build.ps1
```

The opt-in C# firmware update test in `Tab5Monitor.Tests` implements the OTA transfer, verifies chunk acknowledgements, and checks the reported build ID and `PING` response after reboot. Run it from the repository root as documented in the main README. The supplied `upload.py` and `download.py` scripts are optional standalone helpers and are not used by the app or tests. For initial flashing, use the merged image with the M5Stack Tab5 flashing procedure; the test only works with a device whose currently installed firmware implements `UPDATE`.
