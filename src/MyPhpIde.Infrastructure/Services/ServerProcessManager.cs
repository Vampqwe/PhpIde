using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using MyPhpIde.Core.Models;
using MyPhpIde.Core.Services;
using Serilog;

namespace MyPhpIde.Infrastructure.Services;
public class ServerProcessManager : IDisposable, IAsyncDisposable
{
private readonly PortManager _portManager;
private readonly ConfigGenerator _configGenerator;
private readonly SemaphoreSlim _apacheLock = new(1, 1);
private readonly SemaphoreSlim _mariaDbLock = new(1, 1);
private readonly CancellationTokenSource _lifetimeCts = new();

private Process? _apacheProcess;
private Process? _mariaDbProcess;

private bool _disposed;
private bool _resourcesDisposed;

private static readonly TimeSpan ApacheProbeDelay = TimeSpan.FromMilliseconds(700);
private static readonly TimeSpan MariaDbProbeDelay = TimeSpan.FromMilliseconds(1000);
private static readonly TimeSpan MariaDbInitTimeout = TimeSpan.FromSeconds(90);
private static readonly TimeSpan MariaDbShutdownTimeout = TimeSpan.FromSeconds(8);
private static readonly TimeSpan KillWaitTimeout = TimeSpan.FromSeconds(3);

public event Action<bool>? ApacheStatusChanged;
public event Action<bool>? MariaDbStatusChanged;
public event Action<string>? LogReceived;

public bool IsApacheRunning => IsProcessAlive(_apacheProcess);
public bool IsMariaDbRunning => IsProcessAlive(_mariaDbProcess);
public int ActivePhpMyAdminPort { get; private set; } = 8081;

public ServerProcessManager(PortManager portManager, ConfigGenerator configGenerator)
{
    _portManager = portManager;
    _configGenerator = configGenerator;
}

public async Task StartAllAsync(ProjectManifest project, CancellationToken cancellationToken = default)
{
    await StartMariaDbAsync(project, cancellationToken).ConfigureAwait(false);
    await StartApacheAsync(project, cancellationToken).ConfigureAwait(false);
}

public async Task StopAllAsync(CancellationToken cancellationToken = default)
{
    await Task.WhenAll(
        StopApacheAsync(cancellationToken),
        StopMariaDbAsync(cancellationToken)
    ).ConfigureAwait(false);
}

public async Task StartApacheAsync(ProjectManifest project, CancellationToken cancellationToken = default)
{
    if (_disposed) return;

    await _apacheLock.WaitAsync(cancellationToken).ConfigureAwait(false);

    Process? startedProcess = null;

    try
    {
        if (_disposed) return;

        if (IsProcessAlive(_apacheProcess))
            return;

        DisposeProcess(_apacheProcess);
        _apacheProcess = null;

        string httpdExe = Path.Combine(AppPaths.ApacheDirectory, "bin", "httpd.exe");
        if (!File.Exists(httpdExe))
        {
            EmitLog($"[Apache] Ошибка: исполняемый файл не найден по пути {httpdExe}");
            return;
        }

        var reservedPorts = new HashSet<int>();
        project.ApachePort = _portManager.FindAvailablePort(project.ApachePort, reservedPorts);
        reservedPorts.Add(project.ApachePort);

        ActivePhpMyAdminPort = _portManager.FindAvailablePort(8081, reservedPorts);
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

        string phpDir = AppPaths.GetPhpDirectory(project.PhpVersion);
        string apacheBin = Path.Combine(AppPaths.ApacheDirectory, "bin");
        string currentPath = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
        psi.EnvironmentVariables["PATH"] = $"{phpDir};{apacheBin};{currentPath}";

        var process = new Process
        {
            StartInfo = psi,
            EnableRaisingEvents = true
        };

        process.OutputDataReceived += (_, e) =>
        {
            if (e.Data != null)
                EmitLog($"[Apache] {e.Data}");
        };

        process.ErrorDataReceived += (_, e) =>
        {
            if (e.Data != null)
                EmitLog($"[Apache] {e.Data}");
        };

        process.Exited += (_, _) =>
        {
            if (!ReferenceEquals(_apacheProcess, process))
                return;

            EmitLog("[Apache] Процесс остановлен.");
            SafeInvoke(ApacheStatusChanged, false);
        };

        startedProcess = process;
        _apacheProcess = process;

        if (!process.Start())
        {
            EmitLog("[Apache] Не удалось запустить процесс.");
            DisposeProcess(process);
            _apacheProcess = null;
            SafeInvoke(ApacheStatusChanged, false);
            return;
        }

        process.BeginOutputReadLine();
        process.BeginErrorReadLine();

        using var probeCts = CancellationTokenSource.CreateLinkedTokenSource(
            cancellationToken,
            _lifetimeCts.Token);

        await Task.Delay(ApacheProbeDelay, probeCts.Token).ConfigureAwait(false);

        if (!IsProcessAlive(process))
        {
            EmitLog($"[Apache] Процесс завершился сразу. Код выхода: {GetExitCodeSafe(process)}");
            DisposeProcess(process);
            _apacheProcess = null;
            SafeInvoke(ApacheStatusChanged, false);
            return;
        }

        EmitLog($"[Apache] Запущен на http://127.0.0.1:{project.ApachePort} (PHP {project.PhpVersion})");
        SafeInvoke(ApacheStatusChanged, true);
    }
    catch (OperationCanceledException)
    {
        EmitLog("[Apache] Запуск отменён.");

        await SafeKillProcessAsync(startedProcess).ConfigureAwait(false);
        DisposeProcess(startedProcess);

        if (ReferenceEquals(_apacheProcess, startedProcess))
            _apacheProcess = null;

        SafeInvoke(ApacheStatusChanged, false);
    }
    catch (Exception ex)
    {
        Log.Error(ex, "[Apache] Критическая ошибка при запуске");
        EmitLog($"[Apache] Ошибка: {ex.Message}");

        await SafeKillProcessAsync(startedProcess).ConfigureAwait(false);
        DisposeProcess(startedProcess);

        if (ReferenceEquals(_apacheProcess, startedProcess))
            _apacheProcess = null;

        SafeInvoke(ApacheStatusChanged, false);
    }
    finally
    {
        _apacheLock.Release();
    }
}

public async Task StopApacheAsync(CancellationToken cancellationToken = default)
{
    if (_resourcesDisposed) return;

    await _apacheLock.WaitAsync(cancellationToken).ConfigureAwait(false);

    Process? process = _apacheProcess;
    _apacheProcess = null;

    try
    {
        if (process == null)
            return;

        if (IsProcessAlive(process))
            EmitLog("[Apache] Остановка сервера...");

        await SafeKillProcessAsync(process).ConfigureAwait(false);
    }
    catch (Exception ex)
    {
        Log.Warning(ex, "Ошибка при остановке Apache");
        EmitLog($"[Apache] Ошибка остановки: {ex.Message}");
    }
    finally
    {
        if (process != null)
        {
            DisposeProcess(process);
            SafeInvoke(ApacheStatusChanged, false);
        }

        _apacheLock.Release();
    }
}

public async Task StartMariaDbAsync(ProjectManifest project, CancellationToken cancellationToken = default)
{
    if (_disposed) return;

    await _mariaDbLock.WaitAsync(cancellationToken).ConfigureAwait(false);

    Process? startedProcess = null;

    try
    {
        if (_disposed) return;

        if (IsProcessAlive(_mariaDbProcess))
            return;

        DisposeProcess(_mariaDbProcess);
        _mariaDbProcess = null;

        string mysqldExe = Path.Combine(AppPaths.MariaDbDirectory, "bin", "mysqld.exe");
        if (!File.Exists(mysqldExe))
        {
            EmitLog($"[MariaDB] Ошибка: исполняемый файл не найден по пути {mysqldExe}");
            return;
        }

        string dataDir = Path.Combine(AppPaths.MariaDbDirectory, "data");
        bool needsInitialization =
            !Directory.Exists(dataDir) ||
            !Directory.EnumerateFileSystemEntries(dataDir).Any();

        if (needsInitialization)
        {
            EmitLog("[MariaDB] Первичный запуск: инициализация системных баз данных...");
            await InitializeMariaDbDataAsync(dataDir, cancellationToken).ConfigureAwait(false);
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

        var process = new Process
        {
            StartInfo = psi,
            EnableRaisingEvents = true
        };

        process.OutputDataReceived += (_, e) =>
        {
            if (e.Data != null)
                EmitLog($"[MariaDB] {e.Data}");
        };

        process.ErrorDataReceived += (_, e) =>
        {
            if (e.Data != null)
                EmitLog($"[MariaDB] {e.Data}");
        };

        process.Exited += (_, _) =>
        {
            if (!ReferenceEquals(_mariaDbProcess, process))
                return;

            EmitLog("[MariaDB] Процесс остановлен.");
            SafeInvoke(MariaDbStatusChanged, false);
        };

        startedProcess = process;
        _mariaDbProcess = process;

        if (!process.Start())
        {
            EmitLog("[MariaDB] Не удалось запустить процесс.");
            DisposeProcess(process);
            _mariaDbProcess = null;
            SafeInvoke(MariaDbStatusChanged, false);
            return;
        }

        process.BeginOutputReadLine();
        process.BeginErrorReadLine();

        using var probeCts = CancellationTokenSource.CreateLinkedTokenSource(
            cancellationToken,
            _lifetimeCts.Token);

        await Task.Delay(MariaDbProbeDelay, probeCts.Token).ConfigureAwait(false);

        if (!IsProcessAlive(process))
        {
            EmitLog($"[MariaDB] Процесс завершился сразу. Код выхода: {GetExitCodeSafe(process)}");
            DisposeProcess(process);
            _mariaDbProcess = null;
            SafeInvoke(MariaDbStatusChanged, false);
            return;
        }

        EmitLog($"[MariaDB] Запущен на порту 127.0.0.1:{project.MySqlPort}");
        SafeInvoke(MariaDbStatusChanged, true);
    }
    catch (OperationCanceledException)
    {
        EmitLog("[MariaDB] Запуск отменён.");

        await SafeKillProcessAsync(startedProcess).ConfigureAwait(false);
        DisposeProcess(startedProcess);

        if (ReferenceEquals(_mariaDbProcess, startedProcess))
            _mariaDbProcess = null;

        SafeInvoke(MariaDbStatusChanged, false);
    }
    catch (Exception ex)
    {
        Log.Error(ex, "[MariaDB] Критическая ошибка при запуске");
        EmitLog($"[MariaDB] Ошибка: {ex.Message}");

        await SafeKillProcessAsync(startedProcess).ConfigureAwait(false);
        DisposeProcess(startedProcess);

        if (ReferenceEquals(_mariaDbProcess, startedProcess))
            _mariaDbProcess = null;

        SafeInvoke(MariaDbStatusChanged, false);
    }
    finally
    {
        _mariaDbLock.Release();
    }
}

public async Task StopMariaDbAsync(CancellationToken cancellationToken = default)
{
    if (_resourcesDisposed) return;

    await _mariaDbLock.WaitAsync(cancellationToken).ConfigureAwait(false);

    Process? process = _mariaDbProcess;
    _mariaDbProcess = null;

    try
    {
        if (process == null)
            return;

        if (!IsProcessAlive(process))
            return;

        EmitLog("[MariaDB] Корректное завершение работы СУБД...");

        string mysqlAdmin = Path.Combine(AppPaths.MariaDbDirectory, "bin", "mysqladmin.exe");

        if (File.Exists(mysqlAdmin))
        {
            try
            {
                using var shutdownCts = new CancellationTokenSource(MariaDbShutdownTimeout);

                using var shutdownProc = Process.Start(new ProcessStartInfo
                {
                    FileName = mysqlAdmin,
                    Arguments = $"--defaults-file=\"{_configGenerator.MyIniPath}\" --host=127.0.0.1 --protocol=tcp -u root shutdown",
                    WorkingDirectory = AppPaths.MariaDbDirectory,
                    CreateNoWindow = true,
                    UseShellExecute = false
                });

                if (shutdownProc != null)
                {
                    await shutdownProc.WaitForExitAsync(shutdownCts.Token).ConfigureAwait(false);
                    EmitLog("[MariaDB] Команда shutdown отправлена.");
                }
            }
            catch (OperationCanceledException)
            {
                EmitLog("[MariaDB] Таймаут graceful shutdown.");
            }
            catch (Exception ex)
            {
                Log.Warning(ex, "[MariaDB] Ошибка выполнения mysqladmin shutdown");
                EmitLog($"[MariaDB] Ошибка shutdown: {ex.Message}");
            }
        }

        if (IsProcessAlive(process))
        {
            try
            {
                using var waitCts = new CancellationTokenSource(TimeSpan.FromSeconds(2));
                await process.WaitForExitAsync(waitCts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // Переходим к принудительному завершению.
            }
        }

        if (IsProcessAlive(process))
        {
            EmitLog("[MariaDB] Принудительное завершение процесса.");
            await SafeKillProcessAsync(process).ConfigureAwait(false);
        }
    }
    catch (Exception ex)
    {
        Log.Warning(ex, "Ошибка при остановке MariaDB");
        EmitLog($"[MariaDB] Ошибка остановки: {ex.Message}");
        await SafeKillProcessAsync(process).ConfigureAwait(false);
    }
    finally
    {
        if (process != null)
        {
            DisposeProcess(process);
            SafeInvoke(MariaDbStatusChanged, false);
        }

        _mariaDbLock.Release();
    }
}

private async Task InitializeMariaDbDataAsync(string dataDir, CancellationToken cancellationToken)
{
    Directory.CreateDirectory(dataDir);

    string installDbExe = Path.Combine(AppPaths.MariaDbDirectory, "bin", "mariadb-install-db.exe");
    if (!File.Exists(installDbExe))
        installDbExe = Path.Combine(AppPaths.MariaDbDirectory, "bin", "mysql_install_db.exe");

    if (!File.Exists(installDbExe))
        throw new FileNotFoundException("[MariaDB] Установщик системных баз данных не найден.", installDbExe);

    using var initCts = CancellationTokenSource.CreateLinkedTokenSource(
        cancellationToken,
        _lifetimeCts.Token);

    initCts.CancelAfter(MariaDbInitTimeout);

    using var initProc = new Process
    {
        StartInfo = new ProcessStartInfo
        {
            FileName = installDbExe,
            Arguments = $"--datadir=\"{dataDir}\"",
            WorkingDirectory = AppPaths.MariaDbDirectory,
            CreateNoWindow = true,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        }
    };

    if (!initProc.Start())
        throw new InvalidOperationException("[MariaDB] Не удалось запустить инициализацию БД.");

    Task<string> stdoutTask = initProc.StandardOutput.ReadToEndAsync();
    Task<string> stderrTask = initProc.StandardError.ReadToEndAsync();

    try
    {
        await initProc.WaitForExitAsync(initCts.Token).ConfigureAwait(false);
    }
    catch (OperationCanceledException)
    {
        await SafeKillProcessAsync(initProc).ConfigureAwait(false);
        throw;
    }

    string stdout = await stdoutTask.ConfigureAwait(false);
    string stderr = await stderrTask.ConfigureAwait(false);

    if (initProc.ExitCode != 0)
    {
        string details = string.IsNullOrWhiteSpace(stderr) ? stdout : stderr;
        throw new InvalidOperationException(
            $"[MariaDB] Инициализация БД завершилась с кодом {initProc.ExitCode}. {details}");
    }

    EmitLog("[MariaDB] Системные таблицы успешно созданы.");
}

private static bool IsProcessAlive(Process? process)
{
    if (process == null)
        return false;

    try
    {
        return !process.HasExited;
    }
    catch (InvalidOperationException)
    {
        return false;
    }
    catch (System.ComponentModel.Win32Exception)
    {
        return false;
    }
}

private static int? GetExitCodeSafe(Process? process)
{
    if (process == null)
        return null;

    try
    {
        return process.ExitCode;
    }
    catch
    {
        return null;
    }
}

private static async Task SafeKillProcessAsync(Process? process)
{
    if (!IsProcessAlive(process))
        return;

    try
    {
        process!.Kill(entireProcessTree: true);

        using var waitCts = new CancellationTokenSource(KillWaitTimeout);
        await process.WaitForExitAsync(waitCts.Token).ConfigureAwait(false);
    }
    catch (OperationCanceledException)
    {
        // Процесс не успел завершиться за отведённый таймаут.
    }
    catch (InvalidOperationException)
    {
        // Процесс уже завершился.
    }
    catch (System.ComponentModel.Win32Exception ex)
    {
        Log.Warning(ex, "Win32 ошибка при завершении процесса");
    }
    catch (Exception ex)
    {
        Log.Warning(ex, "Неожиданная ошибка при завершении процесса");
    }
}

private static void DisposeProcess(Process? process)
{
    try
    {
        process?.Dispose();
    }
    catch
    {
        // Освобождение ресурсов не должно ронять приложение.
    }
}

private static void SafeInvoke(Action<bool>? handler, bool value)
{
    try
    {
        handler?.Invoke(value);
    }
    catch (Exception ex)
    {
        Log.Warning(ex, "Ошибка в обработчике изменения статуса сервера");
    }
}

private void EmitLog(string message)
{
    try
    {
        Log.Information(message);
        LogReceived?.Invoke($"{DateTime.Now:HH:mm:ss} {message}");
    }
    catch (Exception ex)
    {
        Log.Warning(ex, "Ошибка при отправке лога сервера");
    }
}

private void DisposeResources()
{
    if (_resourcesDisposed)
        return;

    _resourcesDisposed = true;

    try { _lifetimeCts.Cancel(); } catch { }
    try { _lifetimeCts.Dispose(); } catch { }
    try { _apacheLock.Dispose(); } catch { }
    try { _mariaDbLock.Dispose(); } catch { }
}

public void Dispose()
{
    if (_disposed)
        return;

    _disposed = true;

    try
    {
        Task.Run(() => StopAllAsync(CancellationToken.None))
            .ConfigureAwait(false)
            .GetAwaiter()
            .GetResult();
    }
    catch (Exception ex)
    {
        Log.Warning(ex, "Ошибка при синхронном Dispose ServerProcessManager");
    }
    finally
    {
        DisposeResources();
        GC.SuppressFinalize(this);
    }
}

public async ValueTask DisposeAsync()
{
    if (_disposed)
        return;

    _disposed = true;

    try
    {
        using var disposeCts = new CancellationTokenSource(TimeSpan.FromSeconds(12));
        await StopAllAsync(disposeCts.Token).ConfigureAwait(false);
    }
    catch (Exception ex)
    {
        Log.Warning(ex, "Ошибка при асинхронном Dispose ServerProcessManager");
    }
    finally
    {
        DisposeResources();
        GC.SuppressFinalize(this);
    }

}
}