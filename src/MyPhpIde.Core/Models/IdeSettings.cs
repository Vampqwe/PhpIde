using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using MyPhpIde.Core.Services;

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

    // Git / GitHub
    [JsonPropertyName("gitUserName")] public string GitUserName { get; set; } = "V-engine Developer";
    [JsonPropertyName("gitUserEmail")] public string GitUserEmail { get; set; } = "dev@v-engine.local";
    [JsonPropertyName("githubToken")] public string GitHubToken { get; set; } = string.Empty;

    // Поведение IDE
    [JsonPropertyName("autoStartServers")] public bool AutoStartServers { get; set; } = false;
    [JsonPropertyName("restartServersOnProjectSwitch")] public bool RestartServersOnProjectSwitch { get; set; } = true;

    private static string SettingsFilePath => Path.Combine(AppPaths.ConfDirectory, "ide-settings.json");

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    public void Save()
    {
        Directory.CreateDirectory(AppPaths.ConfDirectory);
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
            return JsonSerializer.Deserialize<IdeSettings>(json, JsonOptions) ?? new IdeSettings();
        }
        catch
        {
            return new IdeSettings();
        }
    }
}
