using System.IO;
using System.Text.Json;

namespace WinClean.Models;

public sealed class AppConfig
{
    public UpdateSettings Update { get; set; } = new();
}

public sealed class UpdateSettings
{
    public string GitHubRepoUrl { get; set; } = "https://github.com/envisionxgroupdev/WinClean";
    public string LocalFeedPath { get; set; } = string.Empty;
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

        var envOverride = Environment.GetEnvironmentVariable("WINCLEAN_UPDATE_SOURCE");
        if (!string.IsNullOrWhiteSpace(envOverride))
        {
            if (envOverride.StartsWith("https://github.com/", StringComparison.OrdinalIgnoreCase))
            {
                config.Update.GitHubRepoUrl = envOverride.Trim();
                config.Update.LocalFeedPath = string.Empty;
            }
            else
            {
                config.Update.LocalFeedPath = envOverride.Trim();
            }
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

            if (!string.IsNullOrWhiteSpace(loaded.Update.GitHubRepoUrl))
                target.Update.GitHubRepoUrl = loaded.Update.GitHubRepoUrl;

            target.Update.LocalFeedPath = loaded.Update.LocalFeedPath ?? string.Empty;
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
