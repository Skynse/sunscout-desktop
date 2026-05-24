using System.Text.Json;
using SunScout.Desktop.Models;

namespace SunScout.Desktop.Services;

public sealed class ConfigService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    public AppConfig Current { get; private set; } = new();

    public void Load()
    {
        AppPaths.EnsureDataDirectories();
        if (!File.Exists(AppPaths.ConfigFile))
        {
            Current = new AppConfig();
            Save();
            AppPaths.Configure(Current);
            return;
        }

        try
        {
            var json = File.ReadAllText(AppPaths.ConfigFile);
            Current = JsonSerializer.Deserialize<AppConfig>(json, JsonOptions) ?? new AppConfig();
        }
        catch
        {
            Current = new AppConfig();
        }

        AppPaths.Configure(Current);
        AppPaths.EnsureDataDirectories();
    }

    public void Save()
    {
        AppPaths.EnsureDataDirectories();
        AppPaths.Configure(Current);
        var json = JsonSerializer.Serialize(Current, JsonOptions);
        File.WriteAllText(AppPaths.ConfigFile, json);
    }

    public void Update(Action<AppConfig> configure)
    {
        configure(Current);
        Save();
    }
}
