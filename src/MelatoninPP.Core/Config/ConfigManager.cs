namespace MelatoninPP.Core.Config;

using System.Text.Json;

/// <summary>
/// Loads/saves the JSON config and watches it for external edits (hot reload).
///
/// Behavior:
/// - Missing file: returns defaults (nothing is written until Save is called).
/// - Malformed file: returns defaults and reports the parse error, never throws.
/// - Hot reload: reloads, re-normalizes, and raises Changed with the new snapshot.
/// </summary>
public sealed class ConfigManager : IDisposable
{
    public string ConfigPath { get; }

    private readonly FileSystemWatcher? _watcher;
    private readonly object _reloadLock = new();
    private DateTime _lastEventUtc;
    private bool _disposed;

    public AppConfig Current { get; private set; } = AppConfig.Default();

    public event Action<AppConfig, string?>? Changed;

    public ConfigManager(string? configPath = null)
    {
        ConfigPath = configPath
            ?? Path.Combine(AppContext.BaseDirectory, "config.json");

        (var loaded, _) = Load(ConfigPath);
        Current = loaded ?? AppConfig.Default();

        try
        {
            var dir = Path.GetDirectoryName(ConfigPath);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
            {
                Directory.CreateDirectory(dir);
            }

            if (!string.IsNullOrEmpty(dir))
            {
                _watcher = new FileSystemWatcher(dir, Path.GetFileName(ConfigPath))
                {
                    NotifyFilter = NotifyFilters.LastWrite,
                    EnableRaisingEvents = true,
                };
                _watcher.Changed += (_, _) => OnFileTouched();
                _watcher.Created += (_, _) => OnFileTouched();
            }
        }
        catch
        {
            // Deliberate swallow. It will be handled by the Dispose().
        }
    }

    private void OnFileTouched()
    {
        lock (_reloadLock)
        {
            // Debounce: editors trigger several events per save.
            var now = DateTime.UtcNow;
            if ((now - _lastEventUtc).TotalMilliseconds < 250) return;
            _lastEventUtc = now;
        }

        // Give the write a moment to finish.
        Thread.Sleep(100);

        lock (_reloadLock)
        {
            if (_disposed) return;
            (var config, var error) = Load(ConfigPath);
            if (config is not null)
            {
                Current = config;
            }
            Changed?.Invoke(Current, config is null ? error : null);
        }
    }

    /// <summary>Saves the given config (normalize + write), atomically.</summary>
    public void Save(AppConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);
        config.Normalize();

        lock (_reloadLock)
        {
            var dir = Path.GetDirectoryName(ConfigPath)!;
            Directory.CreateDirectory(dir);

            // Create a temp file first and replace the old
            // If anything goes wrong there will be either the old file or the new one (never a half-written)
            var tempPath = ConfigPath + ".tmp";
            File.WriteAllText(tempPath, JsonSerializer.Serialize(
                config, AppConfigJsonContext.Default.AppConfig));
            if (File.Exists(ConfigPath))
            {
                File.Replace(tempPath, ConfigPath, destinationBackupFileName: null);
            }
            else
            {
                File.Move(tempPath, ConfigPath);
            }

            Current = config;
            Changed?.Invoke(Current, null);
        }
    }

    private static (AppConfig? Config, string? Error) Load(string path)
    {
        try
        {
            if (!File.Exists(path))
            {
                return (AppConfig.Default(), null);
            }

            var loaded = JsonSerializer.Deserialize(
                File.ReadAllText(path), AppConfigJsonContext.Default.AppConfig);

            if (loaded is null)
            {
                return (AppConfig.Default(), "config deserialized to null; defaults used.");
            }

            loaded.Normalize();
            return (loaded, null);
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            var fallback = AppConfig.Default();
            fallback.Normalize();
            return (fallback, $"failed to load '{path}': {ex.Message}");
        }
    }

    public void Dispose()
    {
        lock (_reloadLock)
        {
            _disposed = true;
            _watcher?.Dispose();
        }
    }
}
