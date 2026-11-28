using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;

namespace MyPhpIde.UI.Models;

public partial class OpenFileTab : ObservableObject
{
    public string FilePath { get; }
    public string FileName { get; }

    [ObservableProperty]
    private string _content = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DisplayTitle))]
    private bool _isModified;

    public string DisplayTitle => IsModified ? $"{FileName} ●" : FileName;

    public OpenFileTab(string filePath, string content)
    {
        FilePath = filePath;
        FileName = Path.GetFileName(filePath);
        _content = content;
    }
}
