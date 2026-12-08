# SysSpecs

A portable, single-file Windows hardware information viewer written in C# (.NET 8, WinForms).

![SysSpecs screenshot](screenshot.png)

## Features

- Sections for Operating System, CPU, RAM, Motherboard, Graphics, Storage, Optical Drives, Audio, Peripherals and Network
- Live temperatures with color coding (under 65 °C green, 65–79 °C amber, 80 °C and above red) via LibreHardwareMonitor
- Runs elevated by default for full sensor access; falls back to standard-user mode if UAC is declined
- Export to text report, PNG/JPG/PDF snapshot
- Keyboard shortcuts: `F5` refresh, `Ctrl+C` copy section, `Ctrl+Shift+C` copy all, `Ctrl+S` save, `Ctrl+Shift+S` save snapshot, `Ctrl+0` fit to summary
- Headless modes for scripting

## Requirements

- Windows 10/11 (x64)
- .NET 8 SDK to build from source (the published exe is self-contained)

## Build

```bat
build.bat
```

This produces a single-file `publish\SysSpecs.exe`. Or run `dotnet publish SysSpecs.csproj -c Release -o publish` directly.

## Run

```bat
run.bat
```

Or start `publish\SysSpecs.exe` directly.

### Headless usage

```bat
SysSpecs.exe --report   "C:\path\report.txt"
SysSpecs.exe --snapshot "C:\path\snapshot.png"
```

The snapshot format follows the file extension (`.png`, `.jpg` or `.pdf`).

## Data location

Settings and cache are stored in a `.cache` folder next to the executable, so the app stays portable.

## Dependencies

- [LibreHardwareMonitorLib](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor) (MPL-2.0) for sensor readings

## License

Released under the [MIT License](LICENSE).
