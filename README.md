# Excalibur Power CLI

Standalone CLI tool for switching EC power profiles on Casper Excalibur G770 laptops from `cmd.exe` and automation scripts, without any dependency on the Excalibur Control Center directory or its DLLs.

## How It Works

Static analysis of `ControlCenter.exe` (`ControlCenterSpace.MainWindow` and `ControlCenterSpace.MyWmiBase`) shows:

- **EC Power Profile & Telemetry Driver**: Excalibur Control Center talks to the ACPI-WMI BIOS interface via WMI namespace `root\wmi`, class `RW_GMWMI` (`BufferBytes`, 32-byte `SMI_STRUCT_S` packet), not `ControlCenter64.sys` (`\\.\CCDRV1`, which is only used by `ControlCenterC64.dll` for CPU frequency measurement).
- **BIOS Compatibility Check**: Sends `a0=0xFA00, a1=0x0201` and verifies `a0 >= 262` (`IsNewPowerMode`) before issuing an EC power mode change.
- **EC Power Mode Command**: Sends `a0=0xFB00, a1=0x0300, a2=<mode>`:
  - `0` — High Performance (`a9932169-f1fb-4dff-9034-fe1c4ca1886e`)
  - `1` — Gaming (`653fbb7f-248b-41d0-aa49-03fabbfd5e8e`)
  - `2` — Office (`5da85d85-eb0c-4710-a805-6da8bbcf1f02`)
- **Windows Power Plan & Registry Sync (optional)**: By default, also activates the corresponding Windows power scheme (if installed) and updates `HKLM\SOFTWARE\WOW6432Node\CASPER EXCALIBUR\ControlCenter\ModeBeforeDC` (unless `--ec-only` is passed).

## Usage

Copy `bin\excalibur-power.exe` anywhere (for example, `C:\Windows\System32` or a folder on `PATH`) and run from `cmd.exe`:

```bat
excalibur-power set office
excalibur-power set gaming
excalibur-power set high

:: Shorthand
excalibur-power gaming
excalibur-power office --ec-only
excalibur-power high --quiet --json

:: Read-only status & sensor info
excalibur-power status
excalibur-power info
excalibur-power list
```

### Exit Codes

- `0`: Success
- `1`: Driver / WMI / runtime error (e.g., `root\wmi:RW_GMWMI` access denied when not elevated, or driver missing)
- `2`: Invalid CLI arguments

## Build

Requires Windows built-in .NET Framework 4.x `csc.exe`:

```bat
build.bat
```
