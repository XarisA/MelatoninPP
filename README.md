# redshift++

A modern, open-source, Windows alternative for redshift.
Handle the color-temperature / blue-light filter.
Spiritual successor to the archived `jonls/redshift`, built from scratch in C#.

- Platform: Windows 10/11, x64
- License: Apache-2.0
- Language: C# / .NET 8+

> Status: pre-MVP

## Planned features (MVP)

- Per-monitor color temperature adjustment via Win32 gamma ramps
- Smooth transitions over configurable periods
- Sun-elevation-based scheduling (manual lat/long) with fixed-schedule fallback
- Hot-reloadable config file
- CLI and tray-icon sharing one core
- Reliable ramp restore on exit/crash


## Building

Requires .NET SDK 8.0+.

```
dotnet build RedshiftPlus.slnx
dotnet test
dotnet run --project src\RedshiftPlus.Cli
```

## Author

Harris Arvanitis
