using System;
using System.IO;

namespace MyPhpIde.Core.Services;

public static class AppPaths
{
    // Если запущено из папки "app", поднимаемся на уровень выше в корень дистрибутива
    public static string RootDirectory { get; } = ResolveRootDirectory();

    public static string LogsDirectory => Path.Combine(RootDirectory, "logs");
    public static string RuntimeDirectory => Path.Combine(RootDirectory, "runtime");
    public static string ProjectsDirectory => Path.Combine(RootDirectory, "projects");

    public static string ApacheDirectory => Path.Combine(RuntimeDirectory, "apache");
    public static string ConfDirectory => Path.Combine(RuntimeDirectory, "conf");
    public static string MariaDbDirectory => Path.Combine(RuntimeDirectory, "mariadb");
    public static string PhpMyAdminDirectory => Path.Combine(RuntimeDirectory, "phpmyadmin");
    public static string DocsDirectory => Path.Combine(RuntimeDirectory, "docs");
    public static string ToolsDirectory => Path.Combine(RuntimeDirectory, "tools");

    public static string GetPhpDirectory(string version) => Path.Combine(RuntimeDirectory, $"php-{version}");

    /// <summary>
    /// Преобразует обратные слеши Windows в прямые для конфигов Apache и PHP
    /// </summary>
    public static string ToUnixSlashes(string path) => path.Replace('\\', '/');

    private static string ResolveRootDirectory()
    {
        var baseDir = AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var dirInfo = new DirectoryInfo(baseDir);

        if (dirInfo.Name.Equals("app", StringComparison.OrdinalIgnoreCase) && dirInfo.Parent != null)
        {
            return dirInfo.Parent.FullName;
        }

        return baseDir;
    }
}
