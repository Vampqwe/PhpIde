using System;
using System.IO;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using MyPhpIde.Core.Services;
using Serilog;

namespace MyPhpIde.Core.Models;

public class IdeSettings
{
    // Редактор
    [JsonPropertyName("editorFontFamily")] public string EditorFontFamily { get; set; } = "Consolas";
    [JsonPropertyName("editorFontSize")] public int EditorFontSize { get; set; } = 14;
    [JsonPropertyName("tabSize")] public int TabSize { get; set; } = 4;
    [JsonPropertyName("convertTabsToSpaces")] public bool ConvertTabsToSpaces { get; set; } = true;
    [JsonPropertyName("wordWrap")] public bool WordWrap { get; set; } = false;
    [JsonPropertyName("showLineNumbers")] public bool ShowLineNumbers { get; set; } = true;
    [JsonPropertyName("highlightCurrentLine")] public bool HighlightCurrentLine { get; set; } = true;
    [JsonPropertyName("autoSave")] public bool AutoSave { get; set; } = false;
    [JsonPropertyName("autoSaveIntervalSeconds")] public int AutoSaveIntervalSeconds { get; set; } = 30;
    [JsonPropertyName("maxOutputLines")] public int MaxOutputLines { get; set; } = 500;

    // Git / GitHub
    [JsonPropertyName("gitUserName")] public string GitUserName { get; set; } = "V-engine Developer";
    [JsonPropertyName("gitUserEmail")] public string GitUserEmail { get; set; } = "dev@v-engine.local";

    [JsonIgnore]
    public string GitHubToken { get; set; } = string.Empty;

    [JsonPropertyName("githubTokenProtected")]
    public string GitHubTokenProtected { get; set; } = string.Empty;

    // Поведение IDE
    [JsonPropertyName("autoStartServers")] public bool AutoStartServers { get; set; } = false;
    [JsonPropertyName("startMinimized")] public bool StartMinimized { get; set; } = false;
    [JsonPropertyName("restartServersOnProjectSwitch")] public bool RestartServersOnProjectSwitch { get; set; } = true;
    [JsonPropertyName("stopServersOnExit")] public bool StopServersOnExit { get; set; } = true;
    [JsonPropertyName("restoreLastProject")] public bool RestoreLastProject { get; set; } = true;
    [JsonPropertyName("restoreWindowLayout")] public bool RestoreWindowLayout { get; set; } = true;
    [JsonPropertyName("lastProjectName")] public string LastProjectName { get; set; } = string.Empty;
    [JsonPropertyName("windowLeft")] public double WindowLeft { get; set; } = -1;
    [JsonPropertyName("windowTop")] public double WindowTop { get; set; } = -1;
    [JsonPropertyName("windowWidth")] public double WindowWidth { get; set; } = 1440;
    [JsonPropertyName("windowHeight")] public double WindowHeight { get; set; } = 860;
    [JsonPropertyName("windowMaximized")] public bool WindowMaximized { get; set; } = false;
    [JsonPropertyName("clearTemporaryFilesOnExit")] public bool ClearTemporaryFilesOnExit { get; set; } = false;
    [JsonPropertyName("linterDelayMilliseconds")] public int LinterDelayMilliseconds { get; set; } = 300;

    private static string SettingsFilePath => Path.Combine(AppPaths.ConfDirectory, "ide-settings.json");

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    public void Save()
    {
        Directory.CreateDirectory(AppPaths.ConfDirectory);
        GitHubTokenProtected = ProtectString(GitHubToken);
        File.WriteAllText(SettingsFilePath, JsonSerializer.Serialize(this, JsonOptions));
    }

    public static IdeSettings Load()
    {
        if (!File.Exists(SettingsFilePath))
        {
            var def = new IdeSettings();
            def.Save();
            return def;
        }

        try
        {
            var json = File.ReadAllText(SettingsFilePath);
            var settings = JsonSerializer.Deserialize<IdeSettings>(json, JsonOptions) ?? new IdeSettings();
            settings.GitHubToken = UnprotectString(settings.GitHubTokenProtected);
            return settings;
        }
        catch (Exception ex)
        {
            Log.Error(ex, "[Настройки] Не удалось загрузить ide-settings.json; используются настройки по умолчанию.");
            return new IdeSettings();
        }
    }

    private static string ProtectString(string plainText)
    {
        if (string.IsNullOrEmpty(plainText)) return string.Empty;
        if (!OperatingSystem.IsWindows()) return plainText;
        try
        {
            byte[] bytes = Encoding.UTF8.GetBytes(plainText);
            byte[] protectedBytes = ProtectedData.Protect(bytes, null, DataProtectionScope.CurrentUser);
            return Convert.ToBase64String(protectedBytes);
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "[Настройки] Не удалось защитить GitHub-токен.");
            return string.Empty;
        }
    }

    private static string UnprotectString(string protectedBase64)
    {
        if (string.IsNullOrEmpty(protectedBase64)) return string.Empty;
        if (!OperatingSystem.IsWindows()) return protectedBase64;
        try
        {
            byte[] protectedBytes = Convert.FromBase64String(protectedBase64);
            byte[] bytes = ProtectedData.Unprotect(protectedBytes, null, DataProtectionScope.CurrentUser);
            return Encoding.UTF8.GetString(bytes);
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "[Настройки] Не удалось расшифровать GitHub-токен.");
            return string.Empty;
        }
    }
}
