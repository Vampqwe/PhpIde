using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using MyPhpIde.Core.Models;
using MyPhpIde.Core.Services;
using Serilog;

namespace MyPhpIde.Infrastructure.Services;

public class ServerProcessManager : IDisposable
{
    private readonly PortManager _portManager;
    private readonly ConfigGenerator _configGenerator;

    private Process? _apacheProcess;
    private Process? _mariaDbProcess;

    public event Action<bool>? ApacheStatusChanged;
    public event Action<bool>? MariaDbStatusChanged;
    public event Action<string>? LogReceived;

    public bool IsApacheRunning => _apacheProcess != null && !_apacheProcess.HasExited;
    public bool IsMariaDbRunning => _mariaDbProcess != null && !_mariaDbProcess.HasExited;

    public int ActivePhpMyAdminPort { get; private set; } = 8081;

    public ServerProcessManager(PortManager portManager, ConfigGenerator configGenerator)
    {
        _portManager = portManager;
        _configGenerator = configGenerator;
    }

    public async Task StartAllAsync(ProjectManifest project)
    {
        await StartMariaDbAsync(project);
        await StartApacheAsync(project);
    }

    public async Task StopAllAsync()
    {
        await StopApacheAsync();
        await StopMariaDbAsync();
    }

    public Task StartApacheAsync(ProjectManifest project)
    {
        if (IsApacheRunning) return Task.CompletedTask;

        string httpdExe = Path.Combine(AppPaths.ApacheDirectory, "bin", "httpd.exe");
        if (!File.Exists(httpdExe))
        {
            EmitLog($"[Apache] Ошибка: исполняемый файл не найден по пути {httpdExe}");
            return Task.CompletedTask;
        }

        // Проверяем и при необходимости обновляем порты
        var reserved = new HashSet<int>();
        project.ApachePort = _portManager.FindAvailablePort(project.ApachePort, reserved);
        reserved.Add(project.ApachePort);

        ActivePhpMyAdminPort = _portManager.FindAvailablePort(8081, reserved);
        _configGenerator.GenerateAll(project, ActivePhpMyAdminPort);

        var psi = new ProcessStartInfo
        {
            FileName = httpdExe,
            Arguments = $"-f \"{_configGenerator.HttpdConfPath}\"",
            WorkingDirectory = AppPaths.ApacheDirectory,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };

        // Добавляем папку PHP в PATH процесса Apache, чтобы корректно загрузились libpq/libssl/icu
        string phpDir = AppPaths.GetPhpDirectory(project.PhpVersion);
        string currentPath = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
        psi.EnvironmentVariables["PATH"] = $"{phpDir};{Path.Combine(AppPaths.ApacheDirectory, "bin")};{currentPath}";

        _apacheProcess = new Process { StartInfo = psi, EnableRaisingEvents = true };
        _apacheProcess.OutputDataReceived += (_, e) => { if (e.Data != null) EmitLog($"[Apache] {e.Data}"); };
        _apacheProcess.ErrorDataReceived += (_, e) => { if (e.Data != null) EmitLog($"[Apache] {e.Data}"); };
        _apacheProcess.Exited += (_, _) =>
        {
            EmitLog("[Apache] Процесс остановлен.");
            ApacheStatusChanged?.Invoke(false);
        };

        if (_apacheProcess.Start())
        {
            _apacheProcess.BeginOutputReadLine();
            _apacheProcess.BeginErrorReadLine();
            EmitLog($"[Apache] Запущен на http://127.0.0.1:{project.ApachePort} (PHP {project.PhpVersion})");
            ApacheStatusChanged?.Invoke(true);
        }

        return Task.CompletedTask;
    }

    public Task StopApacheAsync()
    {
        if (!IsApacheRunning || _apacheProcess == null) return Task.CompletedTask;

        try
        {
            EmitLog("[Apache] Остановка сервера...");
            _apacheProcess.Kill(entireProcessTree: true);
            _apacheProcess.Dispose();
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Ошибка при остановке Apache");
        }
        finally
        {
            _apacheProcess = null;
            ApacheStatusChanged?.Invoke(false);
        }

        return Task.CompletedTask;
    }

        public async Task StartMariaDbAsync(ProjectManifest project)
    {
        if (IsMariaDbRunning) return;

        string mysqldExe = Path.Combine(AppPaths.MariaDbDirectory, "bin", "mysqld.exe");
        if (!File.Exists(mysqldExe))
        {
            EmitLog($"[MariaDB] Ошибка: исполняемый файл не найден по пути {mysqldExe}");
            return;
        }

        // Проверяем, инициализирована ли папка data (первый запуск)
        string dataDir = Path.Combine(AppPaths.MariaDbDirectory, "data");
        if (!Directory.Exists(dataDir) || Directory.GetFiles(dataDir).Length == 0)
        {
            EmitLog("[MariaDB] Первичный запуск: инициализация системных баз данных...");
            string installDbExe = Path.Combine(AppPaths.MariaDbDirectory, "bin", "mariadb-install-db.exe");
            if (!File.Exists(installDbExe))
                installDbExe = Path.Combine(AppPaths.MariaDbDirectory, "bin", "mysql_install_db.exe");

            if (File.Exists(installDbExe))
            {
                using var initProc = Process.Start(new ProcessStartInfo
                {
                    FileName = installDbExe,
                    Arguments = $"--datadir=\"{dataDir}\"",
                    WorkingDirectory = AppPaths.MariaDbDirectory,
                    CreateNoWindow = true,
                    UseShellExecute = false
                });
                if (initProc != null) await initProc.WaitForExitAsync().ConfigureAwait(false);
                EmitLog("[MariaDB] Системные таблицы успешно созданы.");
            }
        }

        project.MySqlPort = _portManager.FindAvailablePort(project.MySqlPort);
        _configGenerator.GenerateMyIni(project);

        var psi = new ProcessStartInfo
        {
            FileName = mysqldExe,
            Arguments = $"--defaults-file=\"{_configGenerator.MyIniPath}\" --console",
            WorkingDirectory = AppPaths.MariaDbDirectory,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };

        _mariaDbProcess = new Process { StartInfo = psi, EnableRaisingEvents = true };
        _mariaDbProcess.OutputDataReceived += (_, e) => { if (e.Data != null) EmitLog($"[MariaDB] {e.Data}"); };
        _mariaDbProcess.ErrorDataReceived += (_, e) => { if (e.Data != null) EmitLog($"[MariaDB] {e.Data}"); };
        _mariaDbProcess.Exited += (_, _) =>
        {
            EmitLog("[MariaDB] Процесс остановлен.");
            MariaDbStatusChanged?.Invoke(false);
        };

        if (_mariaDbProcess.Start())
        {
            _mariaDbProcess.BeginOutputReadLine();
            _mariaDbProcess.BeginErrorReadLine();
            EmitLog($"[MariaDB] Запущен на порту 127.0.0.1:{project.MySqlPort}");
            MariaDbStatusChanged?.Invoke(true);
        }

        }

    public async Task StopMariaDbAsync()
    {
        if (!IsMariaDbRunning || _mariaDbProcess == null) return;

        try
        {
            EmitLog("[MariaDB] Корректное завершение работы СУБД...");
            string mysqlAdmin = Path.Combine(AppPaths.MariaDbDirectory, "bin", "mysqladmin.exe");

            if (File.Exists(mysqlAdmin))
            {
                using var shutdownProc = Process.Start(new ProcessStartInfo
                {
                    FileName = mysqlAdmin,
                    Arguments = $"--defaults-file=\"{_configGenerator.MyIniPath}\" -u root shutdown",
                    CreateNoWindow = true,
                    UseShellExecute = false
                });

                if (shutdownProc != null)
                {
                    using var cts = new System.Threading.CancellationTokenSource(TimeSpan.FromSeconds(5));
                    try { await shutdownProc.WaitForExitAsync(cts.Token).ConfigureAwait(false); }
                    catch (OperationCanceledException) { EmitLog("[MariaDB] Таймаут остановки, принудительное завершение..."); }
                }
            }

            if (_mariaDbProcess != null && !_mariaDbProcess.HasExited)
            {
                await Task.Delay(300).ConfigureAwait(false);
                if (!_mariaDbProcess.HasExited)
                    _mariaDbProcess.Kill(entireProcessTree: true);
            }
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Ошибка при остановке MariaDB");
        }
        finally
        {
            _mariaDbProcess?.Dispose();
            _mariaDbProcess = null;
            MariaDbStatusChanged?.Invoke(false);
        }
    }

    private void EmitLog(string message)
    {
        Log.Information(message);
        LogReceived?.Invoke($"{DateTime.Now:HH:mm:ss} {message}");
    }

    public void Dispose()
    {
        if (IsApacheRunning || IsMariaDbRunning)
        {
            Task.Run(StopAllAsync).GetAwaiter().GetResult();
        }
        GC.SuppressFinalize(this);
    }
}


