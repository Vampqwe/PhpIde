using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using MyPhpIde.Core.Services;

namespace MyPhpIde.Infrastructure.Services;

public record PhpProblemItem(string Severity, string FileName, int Line, string Message, string FullPath);

public class PhpLinterService
{
    public async Task<List<PhpProblemItem>> LintFileAsync(string filePath, string phpVersion)
    {
        var problems = new List<PhpProblemItem>();
        if (!File.Exists(filePath) || !Path.GetExtension(filePath).Equals(".php", System.StringComparison.OrdinalIgnoreCase))
            return problems;

        string phpExe = Path.Combine(AppPaths.GetPhpDirectory(phpVersion), "php.exe");
        if (!File.Exists(phpExe))
            return problems;

        return await Task.Run(() =>
        {
            var psi = new ProcessStartInfo
            {
                FileName = phpExe,
                Arguments = $"-l -d display_errors=1 \"{filePath}\"",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8
            };

            using var proc = Process.Start(psi);
            if (proc == null) return problems;

            string output = proc.StandardOutput.ReadToEnd() + "\n" + proc.StandardError.ReadToEnd();
            proc.WaitForExit();

            if (proc.ExitCode != 0)
            {
                // Парсим стандартный вывод PHP: Parse error: syntax error, ... in /path/file.php on line 12
                var match = Regex.Match(output, @"(Parse|Fatal) error:\s*(.+?)\s+in\s+.+?\s+on line\s+(\d+)", RegexOptions.IgnoreCase);
                if (match.Success)
                {
                    int line = int.TryParse(match.Groups[3].Value, out var l) ? l : 1;
                    problems.Add(new PhpProblemItem("Error", Path.GetFileName(filePath), line, match.Groups[2].Value.Trim(), filePath));
                }
                else if (!string.IsNullOrWhiteSpace(output))
                {
                    problems.Add(new PhpProblemItem("Error", Path.GetFileName(filePath), 1, output.Trim(), filePath));
                }
            }

            return problems;
        });
    }
}
