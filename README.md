# Melatonin++

A modern, open-source, Windows alternative for redshift.
Handle the color-temperature / blue-light filter.
Spiritual successor to the archived `jonls/redshift`, built from scratch in C#.

It warms the screen at night (by lowering the perceived color temperature) and
returns it to normal during the day, either on a sun-elevation schedule or on fixed local times. 
The filter is implemented with per-monitor Win32 gamma ramps, so it works for any application without hooks or overlays.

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
dotnet build MelatoninPP.slnx
dotnet test
dotnet run --project src\MelatoninPP.Cli
dotnet run --project src\MelatoninPP.Tray
```

To produce a ready-to-run folder (both executables side by side in `out\`):

```
powershell -ExecutionPolicy Bypass -File publish.ps1
```

## Running

There are two executables that share one core library
(`MelatoninPP.Core.dll`):

- `MelatoninPP.Cli.exe` — one-shot commands and a console scheduler.
- `MelatoninPP.Tray.exe` — the notification-area app for everyday use.

They take a **shared named mutex**, so only one scheduler can own the display at a time. 
If one is already running and you start the other, the second exits with a message.

### The CLI

The CLI is for scripting and for quick checks. 
Actions:

| Command | What it does |
|---|---|
| `melpp set <kelvin>` | apply a color temperature to all displays right now |
| `melpp set <kelvin> -t <seconds>` | same, but fade there over the given number of seconds |
| `melpp reset` | restore the original (unfiltered) gamma ramps |
| `melpp run` | run the schedule continuously in the console; Ctrl+C stops and restores |
| `melpp status` | show the effective config and what the schedule evaluates to right now |
| `melpp config` | show the config values and any validation warnings |
| `melpp devices` | list the displays Melatonin++ can control (primary marked `*`) |
| `melpp init` | write a default `config.json` next to the exe |
| `melpp --help` | show usage |

`melpp` is shorthand for the `MelatoninPP.Cli.exe` executable.
Run it from the folder it lives in, or add that folder to `PATH`.

Examples:

```
melpp set 3500          # tint the screen warm immediately
melpp set 3500 -t 30    # fade to 3500 K over 30 seconds
melpp reset             # back to normal
melpp status            # is it day or night, and at what temperature?
```

If a gamma call fails the CLI exits with code 2 and prints a hint.
The usual cause is HDR being enabled on the display.

### The tray app

Start `MelatoninPP.Tray.exe` and it adds an icon to the notification area.
Then starts following the schedule on its own.

- **Left-click** the icon: toggle pause / resume.
- **Right-click** the icon: open the menu:
  - a status line with the current target temperature,
  - **Pause** / **Resume**,
  - **Disable for** a while: 15 minutes, 30 minutes, 1 hour, 2 hours, 4 hours
    (the filter resumes by itself when the time is up),
  - **Quit** — stops the scheduler and restores the screen.

The tooltip shows the current temperature, phase and (in solar mode) the sun
elevation. The icon changes while the filter is paused.

### Both together

Day to day you only run the tray app.
`melpp run` is the console equivalent (useful for debugging or in a terminal-only session)
Tt holds the same mutex, so starting one while the other is running is refused.

## Configuration

The config is a single JSON file named `config.json`, 
located **next to the executable** (`MelatoninPP.Cli.exe` / `MelatoninPP.Tray.exe`). 
If the file does not exist the app runs with the built-in defaults below. 
`melpp init` writes a default file for you.
`melpp --config <path> <action>` points a CLI invocation at another file.

The file is **hot-reloaded**: edit it while the tray app or `melpp run` is running 
and the change takes effect immediately. 
Unknown fields are ignored.Out-of-range values are clamped to their allowed limits 
and a `warning:` is printed by `melpp config`.

```json
{
  "dayTemperature": 6500,
  "nightTemperature": 3500,
  "referenceTemperature": 6500,
  "transitionMinutes": 20,
  "scheduleMode": "Solar",
  "latitude": 45.98,
  "longitude": 13.73,
  "dayStart": "07:30",
  "nightStart": "21:00"
}
```

| Option | Default | Meaning |
|---|---|---|
| `dayTemperature` | `6500` | Temperature (K) used during the day, 1000–40000. 6500 K is neutral white, i.e. no visible filter. |
| `nightTemperature` | `3500` | Temperature (K) used at night, 1000–40000. Lower is warmer / more orange. |
| `referenceTemperature` | `6500` | The temperature the filter treats as "no filter". The adjustment is computed relative to this value. |
| `transitionMinutes` | `20` | How long the fade between day and night takes, in minutes, 0–240. `0` applies a change instantly. |
| `scheduleMode` | `"Solar"` | `"Solar"` — follow the sun using `latitude` / `longitude`. `"Fixed"` — use `dayStart` / `nightStart`. |
| `latitude` | `null` | Geographic latitude, −90 to 90. Required for `"Solar"`. |
| `longitude` | `null` | Geographic longitude, −180 to 180. Required for `"Solar"`. |
| `dayStart` | `"07:30"` | Local time (`HH:mm`) the day begins — `"Fixed"` mode only. |
| `nightStart` | `"21:00"` | Local time (`HH:mm`) the night begins — `"Fixed"` mode only. |

Notes on the options:

- **Solar mode** computes the sun's elevation for your `latitude` / `longitude` and time of day. 
  Sun elevation at or above +5° is full `dayTemperature` at or below −5° it is full `nightTemperature`.
- If `scheduleMode` is `"Solar"` but the coordinates are left `null`, 
  the app falls back to the fixed schedule (`dayStart` / `nightStart`) and warns.
- In `"Fixed"` mode the day range is `dayStart` to `nightStart` local time.
  A range that wraps midnight also works (e.g. `dayStart` 21:00, `nightStart` 07:30 for night-shift users).
- `nightTemperature` above `dayTemperature` is unusual but allowed (a warning is printed).

**Tip while testing:** the default `transitionMinutes` of 20 means a change starts almost invisibly.
Set it to `0` (or `1`) in the config file and restart, or use `melpp set <kelvin>` for an immediate, config-free check.

## Recovering the screen

The original gamma ramps are captured on first apply and saved to
`%LOCALAPPDATA%\melatoninpp\gamma-state.json`, so the screen can be restored
even after a crash or a hard kill:

```
melpp reset
```

## Author

Harris Arvanitis
