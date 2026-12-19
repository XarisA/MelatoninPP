namespace MelatoninPP.Cli;

using MelatoninPP.Core;
using MelatoninPP.Core.Color;
using MelatoninPP.Core.Config;
using MelatoninPP.Core.Gamma;
using MelatoninPP.Core.Scheduling;
using MelatoninPP.Core.Transitions;

/// <summary>
/// Console client.
/// </summary>
public static class Program
{
    public static int Main(string[] args)
    {
        try
        {
            return Run(args);
        }
        catch (GammaOperationException ex)
        {
            Console.Error.WriteLine($"error: {ex.Message}");
            Console.Error.WriteLine("hint: if HDR is enabled, try disabling it for this display.");
            return 2;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"error: {ex.Message}");
            return 1;
        }
    }

    private static int Run(string[] args)
    {
        // Global --config <path> flag: strip it out before action handling.
        string? configPath = null;
        var rest = new List<string>(args);
        for (int i = 0; i < rest.Count - 1; i++)
        {
            if (rest[i] is "--config")
            {
                configPath = rest[i + 1];
                rest.RemoveRange(i, 2);
                break;
            }
        }

        if (rest.Count == 0 || rest[0] is "--help" or "-h")
        {
            PrintUsage();
            return 0;
        }

        string action = rest[0].ToLowerInvariant();

        using var config = new ConfigManager(configPath);

        switch (action)
        {
            case "init":
            {
                if (File.Exists(config.ConfigPath))
                {
                    Console.WriteLine($"Config already exists: {config.ConfigPath}");
                    Console.WriteLine("Delete it first if you want a fresh default.");
                    return 0;
                }
                config.Save(AppConfig.Default());
                Console.WriteLine($"Wrote default config: {config.ConfigPath}");
                return 0;
            }

            case "config":
            {
                Console.WriteLine($"path: {config.ConfigPath}");
                Console.WriteLine(Summarize(config.Current));
                foreach (var w in config.Current.ValidationWarnings)
                {
                    Console.WriteLine($"warning: {w}");
                }
                return 0;
            }

            case "run":
            {
                // Single scheduler owner: the tray app and `melpp run` share one
                // named mutex so two processes never fight over the gamma ramps.
                using var schedulerMutex = new Mutex(
                    initiallyOwned: true, AppIdentity.SchedulerMutexName, out bool createdNew);
                if (!createdNew)
                {
                    Console.Error.WriteLine(
                        "error: another Melatonin++ scheduler is already running (tray app or another `melpp run`).");
                    return 1;
                }

                using var controller = new GammaController();
                using var service = new ScheduleService(config, controller);
                using var quit = new CancellationTokenSource();

                Console.CancelKeyPress += (_, e) => { e.Cancel = true; quit.Cancel(); };

                service.Evaluated += ev =>
                {
                    var elev = ev.ElevationDegrees is null
                        ? ""
                        : $", sun {ev.ElevationDegrees:+0.0;-0.0}°";
                    Console.WriteLine(
                        $"[{DateTime.Now:HH:mm:ss}] {ev.Phase,-10} {ev.Temperature,6:0} K{elev}");
                };

                service.Start();
                Console.WriteLine("melatonin++ running (Ctrl+C to stop; gamma ramps are restored on exit).");

                try { quit.Token.WaitHandle.WaitOne(); }
                catch (OperationCanceledException) { }

                service.StopAsync().GetAwaiter().GetResult();
                controller.Reset();
                Console.WriteLine("\nStopped. Gamma ramps restored to baseline.");
                return 0;
            }

            case "status":
            {
                var c = config.Current;
                Console.WriteLine(Summarize(c));
                bool solar = c.ScheduleMode == ScheduleMode.Solar &&
                             c.Latitude is not null && c.Longitude is not null;
                Console.WriteLine($"mode: {(solar ? "solar" : "fixed")}");
                Console.WriteLine($"schedule: day {c.DayStart}, night {c.NightStart}");

                var ev = ScheduleEvaluator.Evaluate(c, DateTimeOffset.Now);
                var elev = ev.ElevationDegrees is null
                    ? ""
                    : $" (sun {ev.ElevationDegrees:+0.0;-0.0}°)";
                Console.WriteLine($"now: {ev.Phase} at {ev.Temperature:0} K{elev}");
                Console.WriteLine("run `melpp run` to follow this schedule continuously.");
                return 0;
            }

            case "devices":
            {
                using var controller = new GammaController();
                foreach (var d in controller.Displays)
                {
                    Console.WriteLine($"{(d.IsPrimary ? "*" : " ")} {d.Name}");
                }
                return 0;
            }

            case "reset":
            {
                using var controller = new GammaController();
                controller.Reset();
                Console.WriteLine("Gamma ramps restored to baseline on all displays.");
                return 0;
            }

            case "set":
            {
                if (rest.Count < 2)
                {
                    Console.Error.WriteLine("usage: melpp set <kelvin> [--transition <seconds>|-t <seconds>]");
                    return 1;
                }

                if (!int.TryParse(rest[1], out int kelvin) ||
                    kelvin is < ColorTemperature.MinKelvin or > ColorTemperature.MaxKelvin)
                {
                    Console.Error.WriteLine(
                        $"error: temperature must be {ColorTemperature.MinKelvin}-{ColorTemperature.MaxKelvin} K");
                    return 1;
                }

                int transitionSeconds = ParseTransition(rest.ToArray());
                var adjustment = ColorTemperature.FromKelvinRelative(kelvin, 6500);

                using var controller = new GammaController();
                if (transitionSeconds > 0)
                {
                    using var engine = new TransitionEngine(controller);
                    engine.TransitionAsync(
                        adjustment, TimeSpan.FromSeconds(transitionSeconds)).GetAwaiter().GetResult();
                }
                else
                {
                    controller.Apply(adjustment);
                }

                Console.WriteLine($"Applied {kelvin} K " +
                                  (transitionSeconds > 0 ? $"over {transitionSeconds}s." : "instantly."));
                Console.WriteLine("Run 'melpp reset' to restore original ramps.");
                return 0;
            }

            default:
            {
                // Convenience shortcut: `melpp 4200` === `melpp set 4200`.
                if (int.TryParse(action, out int kelvin) &&
                    kelvin is >= ColorTemperature.MinKelvin and <= ColorTemperature.MaxKelvin)
                {
                    var forwarded = new List<string> { "set", kelvin.ToString() };
                    forwarded.AddRange(rest.Skip(1));
                    return Run(forwarded.ToArray());
                }

                Console.Error.WriteLine($"error: unknown command '{rest[0]}'");
                PrintUsage();
                return 1;
            }
        }
    }

    private static string Summarize(AppConfig c) =>
        $"day: {c.DayTemperature} K, night: {c.NightTemperature} K, " +
        $"transition: {c.TransitionMinutes} min, reference: {c.ReferenceTemperature} K";

    private static int ParseTransition(string[] args)
    {
        for (int i = 2; i < args.Length - 1; i++)
        {
            if (args[i] is "--transition" or "-t" &&
                int.TryParse(args[i + 1], out int seconds) && seconds >= 0)
            {
                return Math.Min(seconds, 3600);
            }
        }
        return 0;
    }

    private static void PrintUsage()
    {
        Console.WriteLine("""
            melatonin++ CLI — Windows color temperature filter

            usage:
              melpp                                   show this help
              melpp set <kelvin> [-t <seconds>]        apply temperature to all displays
              melpp run                               run the schedule (Ctrl+C to stop)
              melpp reset                             restore original gamma ramps
              melpp devices                           list displays
              melpp status                            show effective config & mode
              melpp config                            show config values & warnings
              melpp init                              write default config file
              melpp --config <path> <verb>            use an alternate config file

            config file: config.json next to the exe (created by 'melpp init')
            """);
    }
}
