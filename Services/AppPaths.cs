using SunScout.Desktop.Models;

namespace SunScout.Desktop.Services;

public static class AppPaths
{
    private static AppConfig? _config;

    public static void Configure(AppConfig config) => _config = config;

    public static string DataDirectory =>
        _config?.DataDirectory ??
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SunScout");

    public static string ConfigFile => Path.Combine(DataDirectory, "config.json");
    public static string DatabasePath => Path.Combine(DataDirectory, "solarcheck.db");
    public static string ImagesDirectory => Path.Combine(DataDirectory, "images");

    public static string ResolveAssetPath(string relativeOrAbsolute)
    {
        if (Path.IsPathRooted(relativeOrAbsolute))
        {
            return relativeOrAbsolute;
        }

        return Path.Combine(DataDirectory, relativeOrAbsolute);
    }

    public static string ResolveModelPath(string configuredPath)
    {
        if (Path.IsPathRooted(configuredPath) && File.Exists(configuredPath))
        {
            return configuredPath;
        }

        var candidates = new[]
        {
            Path.Combine(AppContext.BaseDirectory, configuredPath),
            Path.Combine(Directory.GetCurrentDirectory(), configuredPath),
            Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", configuredPath)),
        };

        foreach (var path in candidates)
        {
            if (File.Exists(path))
            {
                return path;
            }
        }

        return Path.Combine(AppContext.BaseDirectory, configuredPath);
    }

    public static void EnsureDataDirectories()
    {
        Directory.CreateDirectory(DataDirectory);
        Directory.CreateDirectory(ImagesDirectory);
    }
}
