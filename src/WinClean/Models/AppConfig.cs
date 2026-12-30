using System.IO;
using System.Text.Json;

namespace WinClean.Models;

public sealed class AppConfig
{
    public UpdateSettings Update { get; set; } = new();
}

public sealed class UpdateSettings
{
    public bool AutoCheckOnStartup { get; set; } = true;
    public bool AutoDownloadAndRestart { get; set; } = true;
    public int RestartDelaySeconds { get; set; } = 5;
    public bool IncludePrereleases { get; set; } = false;
}

public static class AppConfigStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = true
    };

    public static string UserSettingsPath =>
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "WinClean",
            "user-settings.json");

    public static AppConfig Load()
    {
        var config = new AppConfig();

        var bundledPath = Path.Combine(AppContext.BaseDirectory, "appsettings.json");
        if (File.Exists(bundledPath))
        {
            TryMergeFromFile(config, bundledPath);
        }

        if (File.Exists(UserSettingsPath))
        {
            TryMergeFromFile(config, UserSettingsPath);
        }

        if (config.Update.RestartDelaySeconds < 2)
        {
            config.Update.RestartDelaySeconds = 2;
        }

        return config;
    }

    public static void SaveUserOverrides(AppConfig config)
    {
        try
        {
            var dir = Path.GetDirectoryName(UserSettingsPath);
            if (!string.IsNullOrWhiteSpace(dir))
            {
                Directory.CreateDirectory(dir);
            }

            var json = JsonSerializer.Serialize(config, JsonOptions);
            File.WriteAllText(UserSettingsPath, json);
        }
        catch
        {
            // Ignore write errors in read-only environments
        }
    }

    private static void TryMergeFromFile(AppConfig target, string filePath)
    {
        try
        {
            var json = File.ReadAllText(filePath);
            var loaded = JsonSerializer.Deserialize<AppConfig>(json, JsonOptions);
            if (loaded?.Update is null) return;

            target.Update.AutoCheckOnStartup = loaded.Update.AutoCheckOnStartup;
            target.Update.AutoDownloadAndRestart = loaded.Update.AutoDownloadAndRestart;
            target.Update.RestartDelaySeconds = loaded.Update.RestartDelaySeconds;
            target.Update.IncludePrereleases = loaded.Update.IncludePrereleases;
        }
        catch
        {
            // Keep defaults if settings file is malformed
        }
    }
}
