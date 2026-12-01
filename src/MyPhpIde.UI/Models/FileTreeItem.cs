using System.Collections.ObjectModel;
using System.IO;
using System.Linq;

namespace MyPhpIde.UI.Models;

public class FileTreeItem
{
    public string Name { get; set; } = string.Empty;
    public string FullPath { get; set; } = string.Empty;
    public bool IsDirectory { get; set; }
    public bool IsExpanded { get; set; }
    public ObservableCollection<FileTreeItem> Children { get; } = new();

    public string Icon => IsDirectory ? "\uE8B7" : GetFileIcon(Name);

    private static string GetFileIcon(string fileName)
    {
        string ext = Path.GetExtension(fileName).ToLowerInvariant();
        return ext switch
        {
            ".php" => "PHP",
            ".html" or ".htm" => "HTML",
            ".css" => "CSS",
            ".js" => "JS",
            ".json" or ".phpideproj" => "JSON",
            ".sql" => "SQL",
            _ => "FILE"
        };
    }

    public static FileTreeItem BuildTree(string rootPath, bool isRoot = true)
    {
        var dirInfo = new DirectoryInfo(rootPath);
        var rootItem = new FileTreeItem
        {
            Name = dirInfo.Name,
            FullPath = dirInfo.FullName,
            IsDirectory = true,
            IsExpanded = isRoot
        };

        if (!dirInfo.Exists) return rootItem;

        // Сначала папки по алфавиту (пропускаем .git)
        foreach (var dir in dirInfo.GetDirectories().Where(d => !d.Name.Equals(".git")).OrderBy(d => d.Name))
        {
            rootItem.Children.Add(BuildTree(dir.FullName, false));
        }

        // Затем файлы по алфавиту
        foreach (var file in dirInfo.GetFiles().OrderBy(f => f.Name))
        {
            rootItem.Children.Add(new FileTreeItem
            {
                Name = file.Name,
                FullPath = file.FullName,
                IsDirectory = false
            });
        }

        return rootItem;
    }
}
