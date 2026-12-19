# Melatonin++

A modern, open-source, Windows alternative for redshift.
Handle the color-temperature / blue-light filter.
Built from scratch in C#.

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

## Algorithms and public-domain sources

Melatonin++ is a clean-room implementation - no source code was copied from
redshift or any other project. The mathematical building blocks come from
public-domain sources, restated here for reference (the equations are not
copyrightable; the code that implements them is our own).

### Color temperature to RGB (Planckian-locus approximation)

A Kelvin temperature is turned into normalized RGB channel multipliers using
the widely published approximation popularized by **Tanner Helland**
(originally for blackbody color temperatures, 1000-40000 K - public domain),
which follows the Planckian locus:

    t = kelvin / 100

    R = 255                                           (t <= 66)
        329.698727446 * (t - 60)^-0.1332047592        (t > 66)

    G = 99.4708025861 * ln(t) - 161.1195681661        (t <= 66)
        288.1221695283 * (t - 60)^-0.0755148492       (t > 66)

    B = 255                                           (t >= 66)
        0                                             (t <= 19)
        138.5177312231 * ln(t - 10) - 305.0447927307  (otherwise)

(R, G, B are clamped to 0β€“255 and divided by the maximum, so the strongest
channel is 1.0.) The filter's multipliers are then taken **relative to a
reference temperature** (`referenceTemperature`, default 6500 K) - channel-wise
division so the reference is exactly identity, re-normalized so the strongest
channel stays 1.0 (the warm channel never dims; only the cooler channels
attenuate).

### Solar position (NOAA)

Sun elevation is computed from the **NOAA Solar Calculator** equations
(public-domain astronomy; published by the NOAA Global Monitoring Division),
for a UTC instant and a geographic location. Key steps:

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

The elevation drives the schedule with two thresholds: at or above **+5 deg** the
filter uses the full day temperature, at or below **-5 deg** the full night
temperature, and in between it blends linearly.

### Other public-domain material

- **Smoothstep easing** (`t^2 * (3 - 2t)`) for transition ramps - textbook
  interpolation, public domain.
- **Gamma ramp structure** (3 x 256 entries of 16-bit words, applied through
  the Win32 `GetDeviceGammaRamp` / `SetDeviceGammaRamp` APIs) - documented
  Windows platform behaviour, not third-party code.
- **Redshift's elevation-band convention** (the +/-5 deg day/night thresholds) is
  documented behaviour of `jonls/redshift` and is re-implemented here from its
  description, not its source.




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


## Author

Harris Arvanitis
