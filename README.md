# Melatonin++ <img width="48" height="48" alt="" src="https://github.com/user-attachments/assets/ce7484cc-c733-4ef3-b863-46928d8e52a9" />

A modern, open-source, Windows alternative for redshift/f.lux.
Built from scratch in C# so that I can handle the color-temperature / blue-light filter.

It warms the screen at night (by lowering the perceived color temperature) and returns it to normal during the day, 
either on a sun-elevation schedule or on fixed local times. 
The filter is implemented with per-monitor Win32 gamma ramps, so it works for any application without hooks or overlays.

- Platform: Windows 10/11, x64
- License: Apache-2.0
- Language: C# / .NET 8+

> Status: 1st release (gets the job done accurately)

## Download

**[Download the latest release](https://github.com/XarisA/MelatoninPP/releases/tag/v1.0.1)**. The zip has both executables (`MelatoninPP.Cli.exe` and `MelatoninPP.Tray.exe`) side by side.

It needs the [.NET 8 Runtime](https://dotnet.microsoft.com/download/dotnet/8.0) installed.

## Screenshots

| Tray app | CLI |
|---|---|
| <img width="210" height="105" alt="Melatonin_tray" src="https://github.com/user-attachments/assets/92c0b27a-2b17-42f1-8527-d4e1e641d65c" /> | <img width="528" height="214" alt="Melatonin_cli" src="https://github.com/user-attachments/assets/9b98c87f-000a-42d1-8f67-3971de924b36" /> |


## Why this was built

After Caffeine++ I wanted the next one in the series. Something small and useful that Windows still does not do properly
so I went for this real blue-light filter.
Redshift is the tool for this on Linux, and on Windows the choices are closed-source f.lux, the basic Night Light and a few open-source projects. 
I wanted one from a .NET developer's perspective: two small executables over one core library, a plain JSON config that reloads as you edit it, and a CLI you can script.
I missed the good old open-source one that just works, so Melatonin++ is my take on it... same shape as Caffeine++, written from scratch.

## How this was built

All the important parts of this project [algorithms aside] are mine: 
the requirements, the design analysis, the implementation plan, the architecture 
(one core library behind both a CLI and a tray app, Win32 gamma ramps, a hot-reloaded JSON config), plus a large part of the code. 
The AI helped with the implementation of the algorithms [the color-temperature conversion and the NOAA solar position equations] 
and with a part of the code around them. 

Not because I could not do it myself. Writing all of this alone just takes longer, and in 2026 that is the whole difference:
>the same dev, the same decisions but a fraction of the time.

But there is a catch here. Does this still feel like my project?
Well, yes because I got involved in every part of the code, even the parts I did not write. 
I made the decisions, provided the steps and guided the tool so the result is the one I had in mind.

I still miss debuging though.

## Features

- Smooth transitions over configurable periods
- Scheduling based on sun elevation (manual lat/long) with fixed-schedule fallback
- Hot reloadable config file
- CLI and tray icon sharing one core library
- Reliable ramp restore on exit/crash

## Building

Requires .NET SDK 8.0+.

```
dotnet build MelatoninPP.slnx
dotnet test
dotnet run --project src\MelatoninPP.Cli
dotnet run --project src\MelatoninPP.Tray
```

To produce a **ready to run** folder (both executables side by side in `out\`):

```
powershell -ExecutionPolicy Bypass -File publish.ps1
```

## Running

There are two executables that share one core library (`MelatoninPP.Core.dll`):

- `MelatoninPP.Cli.exe` — one-shot commands and a console scheduler.
- `MelatoninPP.Tray.exe` — the notification-area app for everyday use.

They take a **shared named mutex**, so only one scheduler can own the display at a time. 
If one is already running and you start the other, the second exits with a message.

### The CLI

The CLI is for scripting and for quick checks. Actions:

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

>`melpp` is shorthand for the `MelatoninPP.Cli.exe` executable. Run it from the folder it lives in, or add that folder to `PATH`.

Examples:

```
melpp set 3500          # tint the screen warm immediately
melpp set 3500 -t 30    # fade to 3500 K over 30 seconds
melpp reset             # back to normal
melpp status            # is it day or night, and at what temperature?
```

If a gamma call fails the CLI exits with code 2 and prints a hint. The usual cause is HDR being enabled on the display.

### The tray app

Start `MelatoninPP.Tray.exe` and it adds an icon to the notification area, then starts following the schedule on its own.

- **Left-click** the icon: toggle pause / resume
- **Right-click** the icon: open the menu:
  - a status line with the current target temperature
  - **Pause** / **Resume**
  - **Disable for**: 15 minutes, 30 minutes, 1 hour, 2 hours, 4 hours
  - **Quit**: stops the scheduler and restores the screen

The tooltip shows the current temperature, phase and (in solar mode) the sun elevation. The icon changes while the filter is paused.

### How to use

Day to day you only run the tray app. `melpp run` is the console equivalent (useful for debugging or in a terminal-only session). 
It holds the same mutex, so starting one while the other is running is refused.

## Configuration

The config is a single JSON file named `config.json`, located **next to the executable** (`MelatoninPP.Cli.exe` / `MelatoninPP.Tray.exe`). 
If the file does not exist the app runs with the built-in defaults below. 
`melpp init` writes a default file for you and `melpp --config <path> <action>` points a CLI invocation at another file.

The file is **hot-reloaded**: edit it while the tray app or `melpp run` is running and the change takes effect immediately. 
Unknown fields are ignored. Out of range values are clamped to their allowed limits and a `warning:` is printed by `melpp config`.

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

- **Solar mode** computes the sun's elevation for your `latitude` / `longitude` and time of day. Sun elevation at or above +5° is full `dayTemperature`, at or below −5° it is full `nightTemperature`.
- If `scheduleMode` is `"Solar"` but the coordinates are left `null`, the app falls back to the fixed schedule (`dayStart` / `nightStart`) and warns.
- In `"Fixed"` mode the day range is `dayStart` to `nightStart` local time. A range that wraps midnight also works (e.g. `dayStart` 21:00, `nightStart` 07:30 for night-shift users).
- `nightTemperature` above `dayTemperature` is unusual but allowed (a warning is printed).

**Tip while testing:** the default `transitionMinutes` of 20 means a change starts almost invisibly. 
Set it to `0` (or `1`) in the config file and restart, or use `melpp set <kelvin>` for an immediate, config check.

## Recovering the screen

The original gamma ramps are captured on first apply and saved to `%LOCALAPPDATA%\melatoninpp\gamma-state.json`, 
so the screen can be restored even after a crash or a hard kill:

```
melpp reset
```

## Known limitations of this Version

- **HDR displays**: gamma ramps do not apply while HDR is enabled on a screen. A gamma call then fails and the CLI exits with code 2 and a hint to turn HDR off for that display or skip it.
- **No installer**: the release is a zip with the executables. It needs the [.NET 8 Runtime](https://dotnet.microsoft.com/download/dotnet/8.0), and `config.json` lives next to the exe, so keep the folder somewhere you can write to.
- **No auto-start with Windows option**: put a shortcut to `MelatoninPP.Tray.exe` in your Startup folder if you want it at login.
- **No per-app or fullscreen pause**: the filter stays on until you *pause* from the tray or pick *Disable for*.

## Algorithms and public-domain sources

Melatonin++ is a clean-room implementation. No source code was copied from redshift or any other project. 
The mathematical equations come from public-domain sources, restated here for reference but the code that implements them is new.

### Color temperature to RGB (Planckian-locus approximation)

A Kelvin temperature is turned into normalized RGB channel multipliers using the widely published approximation, 
popularized by **Tanner Helland** (originally for blackbody color temperatures, 1000-40000K), which follows the Planckian locus:

    t = kelvin / 100

    R = 255                                           (t <= 66)
        329.698727446 * (t - 60)^-0.1332047592        (t > 66)

    G = 99.4708025861 * ln(t) - 161.1195681661        (t <= 66)
        288.1221695283 * (t - 60)^-0.0755148492       (t > 66)

    B = 255                                           (t >= 66)
        0                                             (t <= 19)
        138.5177312231 * ln(t - 10) - 305.0447927307  (otherwise)

(R, G, B are clamped to 0–255 and divided by the maximum, so the strongest channel is 1.0.) 
The filter's multipliers are then taken **relative to a reference temperature** (`referenceTemperature`, default 6500 K).

### Solar position (NOAA)

Sun elevation is computed from the **NOAA Solar Calculator** equations (public-domain astronomy, published by the NOAA Global Monitoring Division).
This is used for a UTC instant and a geographic location. Key steps:

    Julian centuries since J2000:   t = (JD - 2451545.0) / 36525.0

    Geometric mean longitude (deg):  L0 = 280.46646 + t*(36000.76983 + 0.0003032*t)
    Mean anomaly (deg):              M  = 357.52911 + t*(35999.05029 - 0.0001537*t)
    Eccentricity of Earth's orbit:   e  = 0.016708634 - t*(0.000042037 + 0.0000001267*t)

    Equation of the center (deg):
      C = sin M * (1.914602 - t*(0.004817 + 0.000014*t))
        + sin 2M * (0.019993 - 0.000101*t)
        + sin 3M * 0.000289

    True longitude:      Ltrue = L0 + C
    Apparent longitude:  Lapp  = Ltrue - 0.00569 - 0.00478*sin(Omega),  Omega = 125.04 - 1934.136*t
    Mean obliquity (deg): e0 = 23 + (26 + (21.448 - t*(46.815 + t*(0.00059 - t*0.001813)))/60)/60
    Obliquity (deg):     e = e0 + 0.00256*cos(Omega)
    Declination (rad):   d = asin(sin e * sin Lapp)

    Equation of time (min):
      EoT = 4 * deg( y*sin 2L0 - 2e*sin M + 4e*y*sin M*cos 2L0
                     - 0.5*y^2*sin 4L0 - 1.25*e^2*sin 2M )
      with y = tan(e/2)

    True solar time:  TST = UTC minutes of day + EoT + 4*longitude
    Hour angle (deg): H = TST/4 - 180
    Zenith:           cos Z = sin(lat)*sin(d) + cos(lat)*cos(d)*cos(H)
    Elevation:        elev = 90 - Z

The elevation drives the schedule with two thresholds: 
- at or above **+5 deg** the filter uses the full day temperature
- at or below **-5 deg** the full night temperature
- in between it blends linearly

### Other public-domain material

- **Smoothstep easing** (`t^2 * (3 - 2t)`) for transition ramps [textbook interpolation]
- **Gamma ramp structure** (3 x 256 entries of 16-bit words, applied through the Win32 `GetDeviceGammaRamp` / `SetDeviceGammaRamp` APIs) [documented Windows platform behaviour]
- **Redshift's elevation band convention** (the +/-5 deg day/night thresholds) is documented behaviour of `jonls/redshift` and is re-implemented here from its description, not its source.

## References

- Tanner Helland - *How to Convert Temperature (K) to RGB: Algorithm and Sample Code*:
  https://tannerhelland.com/2012/09/18/convert-temperature-rgb-algorithm-code.html
- NOAA GML - *General Solar Position Calculations* (equations, PDF):
  https://gml.noaa.gov/grad/solcalc/solareqns.PDF
- NOAA GML - *Solar Calculation Details*:
  https://gml.noaa.gov/grad/solcalc/calcdetails.html
- Microsoft - `SetDeviceGammaRamp` (wingdi.h):
  https://learn.microsoft.com/en-us/windows/win32/api/wingdi/nf-wingdi-setdevicegammaramp
- Jean Meeus - *Astronomical Algorithms* (the basis of the NOAA equations)
- jonls/redshift (original project, behavioural reference only):
  https://github.com/jonls/redshift
- Smoothstep (easing):
  https://en.wikipedia.org/wiki/Smoothstep
- Apache License 2.0:
  https://www.apache.org/licenses/LICENSE-2.0
