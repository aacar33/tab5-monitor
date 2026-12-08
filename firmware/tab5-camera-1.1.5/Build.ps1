param([string]$BuildId = '1.1.5', [string]$ToolchainPath)
$ErrorActionPreference = 'Stop'
if ($BuildId -notmatch '^[a-zA-Z0-9._-]{1,50}$') {throw 'Invalid build identifier'}
$cli=(Get-Command arduino-cli -ErrorAction SilentlyContinue).Source
if (!$cli) {$cli=Join-Path $env:USERPROFILE 'AppData/Local/Programs/Arduino IDE/resources/app/lib/backend/resources/arduino-cli.exe'}
$env:ARDUINO_DIRECTORIES_DATA=Join-Path $env:USERPROFILE 'AppData/Local/Arduino15'
$env:ARDUINO_DIRECTORIES_USER=Join-Path $env:USERPROFILE 'OneDrive/Documents/Arduino'
$env:ARDUINO_DIRECTORIES_DOWNLOADS=Join-Path $PSScriptRoot 'downloads'
$env:ARDUINO_BUILD_CACHE_PATH=Join-Path $PSScriptRoot 'cache'
$versionHeader = Join-Path $PSScriptRoot 'api_test/build_id.h'
@(
    '#define TAB5_FIRMWARE_VERSION "1.1.5"'
    "#define TAB5_BUILD_ID `"$BuildId`""
) | Set-Content -Encoding ascii $versionHeader
$options=@()
if ($ToolchainPath) { $options=@('--build-property', "tools.riscv32-esp-elf-gcc.path=$ToolchainPath") }
& $cli compile @options --jobs 6 --fqbn 'm5stack:esp32:m5stack_tab5:ChipVariant=prev3,PartitionScheme=default,PSRAM=enabled,USBMode=hwcdc,CDCOnBoot=cdc' --build-path "$PSScriptRoot/build" --output-dir "$PSScriptRoot/firmware" "$PSScriptRoot/api_test"
if ($LASTEXITCODE) {throw "Compile failed ($LASTEXITCODE)"}
