using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace MyPhpIde.Core.Models;

public class ProjectManifest
{
    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("rootPath")]
    public string RootPath { get; set; } = string.Empty;

    [JsonPropertyName("phpVersion")]
    public string PhpVersion { get; set; } = "8.4";

    [JsonPropertyName("apachePort")]
    public int ApachePort { get; set; } = 8080;

    [JsonPropertyName("mysqlPort")]
    public int MySqlPort { get; set; } = 3307;

    [JsonPropertyName("documentRoot")]
    public string DocumentRoot { get; set; } = "/public";

        [JsonPropertyName("xdebugEnabled")]
    public bool XdebugEnabled { get; set; } = true;

    [JsonPropertyName("memoryLimit")]
    public string MemoryLimit { get; set; } = "512M";

    [JsonPropertyName("uploadMaxFilesize")]
    public string UploadMaxFilesize { get; set; } = "64M";

    [JsonPropertyName("timezone")]
    public string Timezone { get; set; } = "Europe/Minsk";

    [JsonPropertyName("lastOpenedFiles")]
    public List<string> LastOpenedFiles { get; set; } = new();

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    public void Save(string filePath)
    {
        var json = JsonSerializer.Serialize(this, JsonOptions);
        File.WriteAllText(filePath, json);
    }

    public static ProjectManifest? Load(string filePath)
    {
        if (!File.Exists(filePath)) return null;
        var json = File.ReadAllText(filePath);
        return JsonSerializer.Deserialize<ProjectManifest>(json, JsonOptions);
    }
}

