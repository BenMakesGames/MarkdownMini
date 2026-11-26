using System.Text.Json;
using System.Text.Json.Serialization;
using Avalonia;
using Avalonia.Styling;
using Avalonia.Threading;

namespace MarkdownMini;

public enum AppearanceMode { Light, Dark, System }

/// <summary>User settings, persisted as JSON and shared by every running instance.</summary>
public sealed class AppSettings
{
    public AppearanceMode Appearance { get; set; } = AppearanceMode.Light;

    // Loaded lazily: a static initializer here would run before FilePath/JsonOptions below are set.
    private static AppSettings? _current;
    [JsonIgnore] public static AppSettings Current => _current ??= Load();

    public static event EventHandler? Changed;

    public static string FilePath { get; set; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MarkdownMini", "settings.json");

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    private static FileSystemWatcher? _watcher;

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(FilePath))
                return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath), JsonOptions) ?? new AppSettings();
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException)
        {
            // Corrupt or unreadable settings fall back to defaults.
        }
        return new AppSettings();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this, JsonOptions));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Not fatal: the setting still applies to this session.
        }
    }

    public static void Update(Action<AppSettings> change)
    {
        change(Current);
        Current.Save();
        Current.Apply();
        Changed?.Invoke(null, EventArgs.Empty);
    }

    public void Apply()
    {
        if (Application.Current is null) return;
        Application.Current.RequestedThemeVariant = Appearance switch
        {
            AppearanceMode.Dark => ThemeVariant.Dark,
            AppearanceMode.System => ThemeVariant.Default,
            _ => ThemeVariant.Light,
        };
    }

    /// <summary>Picks up changes made by other running instances so they all share the same appearance.</summary>
    public static void StartWatching()
    {
        try
        {
            var dir = Path.GetDirectoryName(FilePath)!;
            Directory.CreateDirectory(dir);
            _watcher = new FileSystemWatcher(dir, Path.GetFileName(FilePath))
            {
                NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.Size,
                EnableRaisingEvents = true,
            };
            _watcher.Changed += (_, _) => Dispatcher.UIThread.Post(Reload);
            _watcher.Created += (_, _) => Dispatcher.UIThread.Post(Reload);
            _watcher.Renamed += (_, _) => Dispatcher.UIThread.Post(Reload);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or PlatformNotSupportedException)
        {
            _watcher = null;
        }
    }

    private static void Reload()
    {
        var loaded = Load();
        if (loaded.Appearance == Current.Appearance) return;
        _current = loaded;
        loaded.Apply();
        Changed?.Invoke(null, EventArgs.Empty);
    }
}
