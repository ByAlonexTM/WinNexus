# WinNexus

WinNexus is a Turkish-language, dark-themed WPF utility for Windows 10/11. It focuses on real system data and explicit, limited actions rather than applying opaque "debloat" scripts.

## Download

Download the self-contained Windows x64 executable from the [latest GitHub Release](https://github.com/ByAlonexTM/WinNexus/releases/latest/download/WinNexus.exe).

## Features

- Two-second CPU, physical memory, and system-drive monitoring using Windows APIs.
- System summary and conservative, hardware-informed suggestions.
- Local synthetic CPU/memory benchmark with an actual elapsed-time score. It is not an FPS benchmark.
- First benchmark run is the baseline; later runs show the score delta. For a meaningful before/after check, run once, apply the reversible power plan, then run again.
- Process list (up to 250), confirmed process termination, and reversible-until-process-exit priority selection.
- Read-only startup entry and Windows service inventory.
- Size scan and confirmed cleanup of the current user's temporary directory to the Recycle Bin. Files in use and reparse-point directories are skipped.
- Opt-in Windows High Performance power plan, with the original active plan saved locally and a restore action.
- Explicitly elevated SFC and DISM health scan launch.
- Read-only TCP global configuration and `winget search` / `winget list`.

No security controls, Windows Update, Defender, Firewall, or services are disabled. This version does not implement FPS tweaks, privacy policy changes, service/startup disabling, registry tuning, GPU telemetry, or hardware-specific tuning profiles. Power plan is the only persistent system setting changed by the app; its previous value is backed up and can be restored. Cleanup can be undone through the Windows Recycle Bin.

## Build

On Windows with the .NET 8 SDK:

```powershell
dotnet publish .\WinNexus.csproj -c Release -r win-x64 --self-contained true /p:PublishSingleFile=true /p:IncludeNativeLibrariesForSelfExtract=true /p:DebugType=None
```

The output executable is placed under `bin\Release\net8.0-windows\win-x64\publish\WinNexus.exe`. Windows is required to run and validate Windows-specific functions. A Windows-targeted cross-build can also be attempted on Linux with `dotnet build -p:EnableWindowsTargeting=true`.

The benchmark is synthetic and should be run on the same machine and power state when comparing measurements. It is not a substitute for game-specific FPS capture.

## Validation status

The project has been cross-built for the Windows WPF target on Linux. Windows UI launch, native telemetry, elevated repair tools, `winget`, actual power-plan changes, and Recycle Bin behavior require a Windows 10/11 test machine and were not executable in the Linux build environment.
