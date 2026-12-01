using System.Collections.Generic;
using System;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MyPhpIde.Core.Models;
using MyPhpIde.Core.Services;
using MyPhpIde.Infrastructure.Services;
using MyPhpIde.UI.Models;

namespace MyPhpIde.UI.ViewModels;

public partial class MainViewModel : ObservableObject, IDisposable
{
        private readonly ServerProcessManager _serverManager;
    private readonly GitService _gitService = new();
    private readonly PhpLinterService _linterService = new();
    private readonly XdebugServer _xdebugServer = new();
    private readonly StringBuilder _outputBuilder = new();
    private readonly StringBuilder _terminalBuilder = new();
    private readonly StringBuilder _debugLogBuilder = new();
    private bool _isSwitchingProject;
    private int _linterRequestId;

    private bool _disposed;
    private readonly DispatcherTimer _autoSaveTimer;

    [ObservableProperty] private bool _isXdebugListening;
    [ObservableProperty] private bool _isDebugPaused;
    [ObservableProperty] private string _debugStatusText = "Отладчик выключен";
    [ObservableProperty] private string _debugLogs = string.Empty;

        [ObservableProperty] private IdeSettings _settings = IdeSettings.Load();
    [ObservableProperty] private ProjectManifest _currentProject;
    [ObservableProperty] private string _selectedProjectName = string.Empty;
    [ObservableProperty] private bool _isApacheRunning;
    [ObservableProperty] private bool _isMariaDbRunning;
    [ObservableProperty] private string _apacheStatusText = "● Apache: остановлен";
    [ObservableProperty] private string _mariaDbStatusText = "● MySQL: остановлен";
    [ObservableProperty] private string _outputLogs = "Готово к работе.\r\n";
    [ObservableProperty] private string _phpVersionDisplay = "PHP 8.4";
    [ObservableProperty] private int _apachePort;
    [ObservableProperty] private int _mySqlPort;
    [ObservableProperty] private string _selectedPhpVersion = "8.4";

        [ObservableProperty] private OpenFileTab? _selectedTab;
    [ObservableProperty] private string _cursorPositionText = "Ln 1, Col 1";

    [ObservableProperty] private string _previewUrl = "http://127.0.0.1:8080";
    [ObservableProperty] private string _phpMyAdminUrl = "http://127.0.0.1:8081";

    [ObservableProperty] private bool _isGitInitialized;
    [ObservableProperty] private string _gitBranchDisplay = "Git: не инициализирован";
    [ObservableProperty] private string _gitRemoteUrl = string.Empty;
    [ObservableProperty] private string _gitToken = string.Empty;
    [ObservableProperty] private string _commitMessage = string.Empty;

    [ObservableProperty] private string _terminalOutput = string.Empty;
    [ObservableProperty] private string _terminalInput = string.Empty;

        public ObservableCollection<string> AvailableProjects { get; } = new();
        public ObservableCollection<string> AvailablePhpVersions { get; } = new() { "8.4", "8.3" };
    public ObservableCollection<string> AvailableFonts { get; } = new() { "Consolas", "Cascadia Code", "JetBrains Mono", "Courier New" };
    public ObservableCollection<string> AvailableMemoryLimits { get; } = new() { "256M", "512M", "1024M", "2048M" };
    public ObservableCollection<string> AvailableUploadSizes { get; } = new() { "16M", "64M", "256M", "512M" };
    public ObservableCollection<FileTreeItem> ProjectFiles { get; } = new();
    public ObservableCollection<OpenFileTab> OpenTabs { get; } = new();
    public ObservableCollection<GitFileChange> GitChanges { get; } = new();
    public ObservableCollection<PhpProblemItem> Problems { get; } = new();
    public ObservableCollection<DebugVariable> DebugVariables { get; } = new();

    public event Action<string, string>? FileOpened;
    public event Action? EditorSettingsChanged;
    public event Func<string>? RequestEditorText;
    public event Action<string>? NavigatePreviewRequested;
    public event Action<string>? NavigatePhpMyAdminRequested;

    public MainViewModel()
    {
        int autoSaveSeconds = Math.Clamp(Settings.AutoSaveIntervalSeconds, 5, 3600);
        _autoSaveTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromSeconds(autoSaveSeconds)
        };
        _autoSaveTimer.Tick += (_, _) =>
        {
            if (Settings.AutoSave && SelectedTab?.IsModified == true)
                SaveActiveFileCommand.Execute(null);
        };
        if (Settings.AutoSave)
            _autoSaveTimer.Start();

        var portManager = new PortManager();
        var configGen = new ConfigGenerator();
        _serverManager = new ServerProcessManager(portManager, configGen);

        _serverManager.ApacheStatusChanged += status =>
            Application.Current?.Dispatcher.InvokeAsync(() =>
            {
                IsApacheRunning = status;
                ApacheStatusText = status ? "● Apache: запущен" : "● Apache: остановлен";
                if (status)
                {
                    PreviewUrl = $"http://127.0.0.1:{CurrentProject.ApachePort}";
                    PhpMyAdminUrl = $"http://127.0.0.1:{_serverManager.ActivePhpMyAdminPort}";
                    NavigatePreviewRequested?.Invoke(PreviewUrl);
                    NavigatePhpMyAdminRequested?.Invoke(PhpMyAdminUrl);
                }
            });

        _serverManager.MariaDbStatusChanged += status =>
            Application.Current?.Dispatcher.InvokeAsync(() =>
            {
                IsMariaDbRunning = status;
                MariaDbStatusText = status ? "● MySQL: запущен" : "● MySQL: остановлен";
            });

        _serverManager.LogReceived += msg =>
            Application.Current?.Dispatcher.InvokeAsync(() => AppendOutput(msg));

                _xdebugServer.DebugLog += msg =>
            Application.Current?.Dispatcher.InvokeAsync(() =>
            {
                _debugLogBuilder.AppendLine($"{DateTime.Now:HH:mm:ss} {msg}");
                DebugLogs = _debugLogBuilder.ToString();
            });

        _xdebugServer.BreakHit += (file, line) =>
            Application.Current?.Dispatcher.InvokeAsync(() =>
            {
                IsDebugPaused = true;
                DebugStatusText = $"Пауза: {Path.GetFileName(file)} (строка {line})";
                string localPath = file.StartsWith("file:///") ? new Uri(file).LocalPath : file;
                if (File.Exists(localPath)) OpenFile(localPath);
            });

        _xdebugServer.VariablesUpdated += vars =>
            Application.Current?.Dispatcher.InvokeAsync(() =>
            {
                DebugVariables.Clear();
                foreach (var v in vars) DebugVariables.Add(v);
            });

        _xdebugServer.SessionEnded += () =>
            Application.Current?.Dispatcher.InvokeAsync(() =>
            {
                IsDebugPaused = false;
                DebugVariables.Clear();
                DebugStatusText = IsXdebugListening ? "Ожидание подключения (порт 9003)..." : "Отладчик выключен";
            });

        _currentProject = LoadInitialProject();
        RefreshProjectsList();

        _isSwitchingProject = true;
        SelectedProjectName = _currentProject.Name;
        _isSwitchingProject = false;

        SyncProjectFields();
        RefreshFileTree();
        GitToken = Settings.GitHubToken;
        RefreshGitStatus();

        _terminalBuilder.AppendLine($"V-engine Terminal [Рабочая папка: {_currentProject.RootPath}]");
        _terminalBuilder.AppendLine("Доступны команды Windows CMD, PHP CLI и Composer.\r\n");
        TerminalOutput = _terminalBuilder.ToString();
    }

    public void RefreshProjectsList()
    {
        Directory.CreateDirectory(AppPaths.ProjectsDirectory);
        AvailableProjects.Clear();
        foreach (var dir in Directory.GetDirectories(AppPaths.ProjectsDirectory).OrderBy(d => d))
        {
            AvailableProjects.Add(Path.GetFileName(dir));
        }
    }

    async partial void OnSelectedProjectNameChanged(string value)
    {
        if (_isSwitchingProject || string.IsNullOrWhiteSpace(value)) return;

        string targetDir = Path.Combine(AppPaths.ProjectsDirectory, value);
        if (!Directory.Exists(targetDir)) return;

        bool wasApacheRunning = IsApacheRunning;
        bool wasMariaDbRunning = IsMariaDbRunning;

        // Останавливаем текущие службы в фоновом потоке, чтобы не блокировать UI
        if (wasApacheRunning || wasMariaDbRunning)
        {
            await Task.Run(async () => await _serverManager.StopAllAsync());
        }

        if (!ConfirmDiscardOrSaveChanges(OpenTabs))
        {
            _isSwitchingProject = true;
            SelectedProjectName = CurrentProject.Name;
            _isSwitchingProject = false;
            return;
        }

        // Очищаем открытые вкладки предыдущего проекта
        OpenTabs.Clear();
        SelectedTab = null;

        string manifestPath = Path.Combine(targetDir, $"{value}.phpideproj");
        var loaded = ProjectManifest.Load(manifestPath) ?? new ProjectManifest
        {
            Name = value,
            RootPath = targetDir
        };
        loaded.RootPath = targetDir;

        CurrentProject = loaded;
        Settings.LastProjectName = loaded.Name;
        Settings.Save();
        GitRemoteUrl = string.Empty;
        SyncProjectFields();
        RefreshFileTree();
        GitToken = Settings.GitHubToken;
        RefreshGitStatus();

        AppendOutput($"[Проект] Переключено на проект: {value}");

        string entryFile = File.Exists(Path.Combine(targetDir, "public", "index.php"))
            ? Path.Combine(targetDir, "public", "index.php")
            : Path.Combine(targetDir, "index.php");

        if (File.Exists(entryFile))
        {
            OpenFile(entryFile);
        }

        // Если серверы были запущены на прошлом проекте, автоматически поднимаем их для нового
        if (wasMariaDbRunning && Settings.RestartServersOnProjectSwitch)
        {
            await _serverManager.StartMariaDbAsync(CurrentProject);
        }
        if (wasApacheRunning && Settings.RestartServersOnProjectSwitch)
        {
            await _serverManager.StartApacheAsync(CurrentProject);
        }
    }

    public void CreateNewProject(string name, string phpVersion, bool useMvc)
    {
        string projDir = Path.Combine(AppPaths.ProjectsDirectory, name);
        Directory.CreateDirectory(projDir);

        string docRoot = "/";
        if (useMvc)
        {
            Directory.CreateDirectory(Path.Combine(projDir, "public"));
            Directory.CreateDirectory(Path.Combine(projDir, "app", "Controllers"));
            Directory.CreateDirectory(Path.Combine(projDir, "app", "Models"));
            Directory.CreateDirectory(Path.Combine(projDir, "app", "Views"));
            docRoot = "/public";

            File.WriteAllText(Path.Combine(projDir, "public", "index.php"),
                $"<?php\n\ndeclare(strict_types=1);\n\necho '<h1>MVC-проект {name} готов к работе!</h1>';\n");
        }
        else
        {
            File.WriteAllText(Path.Combine(projDir, "index.php"),
                $"<?php\n\necho '<h1>Проект {name} успешно создан в V-engine:php-Ide!</h1>';\n");
        }

        var manifest = new ProjectManifest
        {
            Name = name,
            RootPath = projDir,
            PhpVersion = phpVersion,
            ApachePort = 8080,
            MySqlPort = 3307,
            DocumentRoot = docRoot,
            XdebugEnabled = true
        };
        manifest.Save(Path.Combine(projDir, $"{name}.phpideproj"));

        RefreshProjectsList();
        Settings.LastProjectName = name;
        Settings.Save();
        SelectedProjectName = name;
    }

    private ProjectManifest LoadInitialProject()
    {
        if (Settings.RestoreLastProject && !string.IsNullOrWhiteSpace(Settings.LastProjectName))
        {
            string lastProjectDirectory = Path.Combine(AppPaths.ProjectsDirectory, Settings.LastProjectName);
            string lastManifestPath = Path.Combine(lastProjectDirectory, $"{Settings.LastProjectName}.phpideproj");
            if (Directory.Exists(lastProjectDirectory))
            {
                var lastManifest = ProjectManifest.Load(lastManifestPath);
                if (lastManifest != null)
                {
                    lastManifest.RootPath = lastProjectDirectory;
                    return lastManifest;
                }
            }
        }

        return LoadOrCreateDefaultProject();
    }

    private ProjectManifest LoadOrCreateDefaultProject()
    {
        Directory.CreateDirectory(AppPaths.ProjectsDirectory);
        string defaultDir = Path.Combine(AppPaths.ProjectsDirectory, "test_project");
        string manifestPath = Path.Combine(defaultDir, "test_project.phpideproj");

        var loaded = ProjectManifest.Load(manifestPath);
        if (loaded != null)
        {
            loaded.RootPath = defaultDir;
            return loaded;
        }

        Directory.CreateDirectory(defaultDir);
        string indexPhp = Path.Combine(defaultDir, "index.php");
        if (!File.Exists(indexPhp))
        {
            File.WriteAllText(indexPhp, "<?php\n\necho '<h1>Проект test_project успешно запущен!</h1>';\n");
        }

        var manifest = new ProjectManifest
        {
            Name = "test_project",
            RootPath = defaultDir,
            PhpVersion = "8.4",
            ApachePort = 8080,
            MySqlPort = 3307,
            DocumentRoot = "/",
            XdebugEnabled = true
        };
        manifest.Save(manifestPath);
        return manifest;
    }

    public void RefreshFileTree()
    {
        ProjectFiles.Clear();
        if (Directory.Exists(CurrentProject.RootPath))
        {
            ProjectFiles.Add(FileTreeItem.BuildTree(CurrentProject.RootPath));
        }
    }

        partial void OnSelectedTabChanged(OpenFileTab? value)
    {
        if (value != null)
        {
            FileOpened?.Invoke(value.FilePath, value.Content);
            _ = RunLinterAsync(value.FilePath);
        }
        else
        {
            FileOpened?.Invoke(string.Empty, string.Empty);
        }
    }

    public void OpenFile(string filePath)
    {
        if (!File.Exists(filePath)) return;

        var existing = OpenTabs.FirstOrDefault(t => t.FilePath.Equals(filePath, StringComparison.OrdinalIgnoreCase));
        if (existing != null)
        {
            SelectedTab = existing;
            return;
        }

        try
        {
            string content = File.ReadAllText(filePath, Encoding.UTF8);
            var newTab = new OpenFileTab(filePath, content);
            OpenTabs.Add(newTab);
            SelectedTab = newTab;
        }
        catch (Exception ex)
        {
            AppendOutput($"[Ошибка] Не удалось открыть файл {filePath}: {ex.Message}");
        }
    }

        public bool ConfirmDiscardOrSaveChanges(IEnumerable<OpenFileTab> tabsToCheck)
    {
        var modified = tabsToCheck.Where(t => t.IsModified).ToList();
        if (modified.Count == 0) return true;
        string names = string.Join(", ", modified.Select(t => t.FileName));
        var result = MessageBox.Show($"Сохранить изменения в файлах перед закрытием?\n({names})", "Несохранённые изменения", MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
        if (result == MessageBoxResult.Cancel) return false;
        if (result == MessageBoxResult.Yes)
        {
            foreach (var tab in modified)
            {
                if (tab == SelectedTab && RequestEditorText != null) tab.Content = RequestEditorText.Invoke();
                File.WriteAllText(tab.FilePath, tab.Content, new UTF8Encoding(false));
                tab.IsModified = false;
                AppendOutput($"[Файл] Сохранено: {tab.FileName}");
            }
        }
        return true;
    }

    [RelayCommand]
    private void CloseTab(OpenFileTab? tab)
    {
        if (tab == null || !ConfirmDiscardOrSaveChanges(new[] { tab })) return;
        int idx = OpenTabs.IndexOf(tab);
        OpenTabs.Remove(tab);

        if (SelectedTab == tab)
        {
            SelectedTab = OpenTabs.Count > 0
                ? OpenTabs[Math.Clamp(idx - 1, 0, OpenTabs.Count - 1)]
                : null;
        }
    }

    [RelayCommand]
    private void SaveActiveFile()
    {
        if (SelectedTab == null || RequestEditorText == null) return;

        try
        {
            string content = RequestEditorText.Invoke();
            SelectedTab.Content = content;
            File.WriteAllText(SelectedTab.FilePath, content, new UTF8Encoding(false));
            SelectedTab.IsModified = false;
            AppendOutput($"[Файл] Сохранено: {SelectedTab.FileName}");
            GitToken = Settings.GitHubToken;
        RefreshGitStatus();
            _ = RunLinterAsync(SelectedTab.FilePath);
        }
        catch (Exception ex)
        {
            AppendOutput($"[Ошибка] Не удалось сохранить файл: {ex.Message}");
        }
    }

    [RelayCommand]
    private void InitGit()
    {
        try
        {
            _gitService.InitRepository(CurrentProject.RootPath);
            GitToken = Settings.GitHubToken;
        RefreshGitStatus();
            RefreshFileTree();
            AppendOutput("[Git] Локальный репозиторий успешно инициализирован.");
        }
        catch (Exception ex)
        {
            AppendOutput($"[Git Ошибка] {ex.Message}");
        }
    }

    [RelayCommand]
    private void RefreshGitStatus()
    {
        IsGitInitialized = _gitService.IsRepository(CurrentProject.RootPath);
        GitChanges.Clear();

        if (!IsGitInitialized)
        {
            GitBranchDisplay = "Git: не инициализирован";
            return;
        }

        string branch = _gitService.GetCurrentBranch(CurrentProject.RootPath);
        GitBranchDisplay = $"GitHub ({branch})";

        if (string.IsNullOrEmpty(GitRemoteUrl))
        {
            GitRemoteUrl = _gitService.GetRemoteUrl(CurrentProject.RootPath);
        }

        foreach (var change in _gitService.GetChanges(CurrentProject.RootPath))
        {
            GitChanges.Add(change);
        }
    }

    [RelayCommand]
    private void CommitGit()
    {
        try
        {
            _gitService.CommitAll(CurrentProject.RootPath, CommitMessage, Settings.GitUserName, Settings.GitUserEmail);
            CommitMessage = string.Empty;
            GitToken = Settings.GitHubToken;
        RefreshGitStatus();
            AppendOutput("[Git] Коммит успешно создан.");
        }
        catch (Exception ex)
        {
            AppendOutput($"[Git Ошибка] {ex.Message}");
        }
    }

    [RelayCommand]
    private async Task PushGitAsync()
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(GitRemoteUrl))
                _gitService.SetRemoteUrl(CurrentProject.RootPath, GitRemoteUrl.Trim());

            AppendOutput("[Git] Отправка изменений на GitHub (Push)...");
            await Task.Run(() => _gitService.Push(CurrentProject.RootPath, GitToken.Trim()));
            AppendOutput("[Git] Изменения успешно отправлены на GitHub!");
        }
        catch (Exception ex)
        {
            AppendOutput($"[Git Push Ошибка] {ex.Message}");
        }
    }

    [RelayCommand]
    private async Task PullGitAsync()
    {
        try
        {
            if (!string.IsNullOrEmpty(GitRemoteUrl)){
                _gitService.SetRemoteUrl(CurrentProject.RootPath, GitRemoteUrl.Trim());
            }

            AppendOutput("[Git] Получение изменений с GitHub (Pull)...");
            await Task.Run(() => _gitService.Pull(CurrentProject.RootPath, GitToken.Trim(), Settings.GitUserName, Settings.GitUserEmail));
            RefreshFileTree();
            GitToken = Settings.GitHubToken;
        RefreshGitStatus();
            AppendOutput("[Git] Репозиторий успешно обновлён!");
        }
        catch (Exception ex)
        {
            AppendOutput($"[Git Pull Ошибка] {ex.Message}");
        }
    }

    [RelayCommand]
    private async Task ExecuteTerminalAsync()
    {
        string cmd = TerminalInput.Trim();
        if (string.IsNullOrEmpty(cmd)) return;

        TerminalInput = string.Empty;
        _terminalBuilder.AppendLine("> " + cmd);
        TerminalOutput = _terminalBuilder.ToString();

        if (cmd.Equals("cls", StringComparison.OrdinalIgnoreCase) || cmd.Equals("clear", StringComparison.OrdinalIgnoreCase))
        {
            _terminalBuilder.Clear();
            TerminalOutput = string.Empty;
            return;
        }

        await Task.Run(() =>
        {
            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = "cmd.exe",
                    Arguments = "/c " + cmd,
                    WorkingDirectory = CurrentProject.RootPath,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    StandardOutputEncoding = Encoding.UTF8,
                    StandardErrorEncoding = Encoding.UTF8
                };

                string phpDir = AppPaths.GetPhpDirectory(CurrentProject.PhpVersion);
                string toolsDir = AppPaths.ToolsDirectory;
                string currentPath = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
                psi.EnvironmentVariables["PATH"] = $"{phpDir};{toolsDir};{currentPath}";

                using var proc = Process.Start(psi);
                if (proc != null)
                {
                    string stdout = proc.StandardOutput.ReadToEnd();
                    string stderr = proc.StandardError.ReadToEnd();
                    proc.WaitForExit();

                    Application.Current?.Dispatcher.InvokeAsync(() =>
                    {
                        if (!string.IsNullOrWhiteSpace(stdout)) _terminalBuilder.AppendLine(stdout.TrimEnd());
                        if (!string.IsNullOrEmpty(stderr)) _terminalBuilder.AppendLine(stderr.TrimEnd());
                        _terminalBuilder.AppendLine();
                        TerminalOutput = _terminalBuilder.ToString();
                    });
                }
            }
            catch (Exception ex)
            {
                Application.Current?.Dispatcher.InvokeAsync(() =>
                {
                    _terminalBuilder.AppendLine("Error: " + ex.Message);
                    TerminalOutput = _terminalBuilder.ToString();
                });
            }
        });
    }

    private void SyncProjectFields()
    {
        ApacheStatusText = IsApacheRunning ? "● Apache: запущен" : "● Apache: остановлен";
        MariaDbStatusText = IsMariaDbRunning ? "● MySQL: запущен" : "● MySQL: остановлен";
        ApachePort = CurrentProject.ApachePort;
        MySqlPort = CurrentProject.MySqlPort;
        SelectedPhpVersion = CurrentProject.PhpVersion;
        PhpVersionDisplay = $"PHP {CurrentProject.PhpVersion}";
    }

    partial void OnSelectedPhpVersionChanged(string value)
    {
        if (CurrentProject != null && !string.IsNullOrEmpty(value))
        {
            CurrentProject.PhpVersion = value;
            PhpVersionDisplay = $"PHP {value}";
            SaveCurrentManifest();
        }
    }

    partial void OnApachePortChanged(int value)
    {
        if (CurrentProject != null && value > 0)
        {
            CurrentProject.ApachePort = value;
            SaveCurrentManifest();
        }
    }

    partial void OnMySqlPortChanged(int value)
    {
        if (CurrentProject != null && value > 0)
        {
            CurrentProject.MySqlPort = value;
            SaveCurrentManifest();
        }
    }

    private void SaveCurrentManifest()
    {
        string manifestPath = Path.Combine(CurrentProject.RootPath, $"{CurrentProject.Name}.phpideproj");
        CurrentProject.Save(manifestPath);
    }

    private void AppendOutput(string line)
    {
        _outputBuilder.AppendLine(line);
        int maxLines = Math.Clamp(Settings.MaxOutputLines, 100, 5000);
        string[] lines = _outputBuilder.ToString().Split('\n');
        if (lines.Length > maxLines)
        {
            _outputBuilder.Clear();
            _outputBuilder.AppendJoin('\n', lines.Skip(lines.Length - maxLines));
        }
        OutputLogs = _outputBuilder.ToString();
    }

    [RelayCommand]
    private void NavigatePreview() => NavigatePreviewRequested?.Invoke(PreviewUrl);

    [RelayCommand]
    private async Task StartAllServersAsync() => await _serverManager.StartAllAsync(CurrentProject);

    [RelayCommand]
    private async Task StopAllServersAsync() => await _serverManager.StopAllAsync();

    [RelayCommand]
    private async Task ToggleApacheAsync()
    {
        if (IsApacheRunning)
            await _serverManager.StopApacheAsync();
        else
            await _serverManager.StartApacheAsync(CurrentProject);
    }

    [RelayCommand]
    private async Task ToggleMariaDbAsync()
    {
        if (IsMariaDbRunning)
            await _serverManager.StopMariaDbAsync();
        else
            await _serverManager.StartMariaDbAsync(CurrentProject);
    }

        private async Task RunLinterAsync(string filePath)
    {
        int requestId = ++_linterRequestId;
        int delay = Math.Clamp(Settings.LinterDelayMilliseconds, 0, 5000);
        if (delay > 0)
            await Task.Delay(delay);
        var found = await _linterService.LintFileAsync(filePath, CurrentProject.PhpVersion);
        Application.Current?.Dispatcher.InvokeAsync(() =>
        {
            if (requestId != _linterRequestId || SelectedTab?.FilePath != filePath)
                return;

            Problems.Clear();
            foreach (var p in found) Problems.Add(p);
        });
    }

    [RelayCommand]
    private void ToggleXdebugListener()
    {
        if (IsXdebugListening)
        {
            _xdebugServer.StopListening();
            IsXdebugListening = false;
            IsDebugPaused = false;
            DebugStatusText = "Отладчик выключен";
        }
        else
        {
            _xdebugServer.StartListening(9003);
            IsXdebugListening = true;
            DebugStatusText = "Ожидание подключения (порт 9003)...";
            PreviewUrl = $"http://127.0.0.1:{CurrentProject.ApachePort}/?XDEBUG_TRIGGER=1";
            NavigatePreviewRequested?.Invoke(PreviewUrl);
        }
    }

    [RelayCommand]
    private async Task DebugStepOverAsync() => await _xdebugServer.SendStepCommandAsync("step_over");

    [RelayCommand]
    private async Task DebugStepIntoAsync() => await _xdebugServer.SendStepCommandAsync("step_into");

    [RelayCommand]
    private async Task DebugContinueAsync() => await _xdebugServer.SendStepCommandAsync("run");

        [RelayCommand]
    private void SaveAllSettings()
    {
        Settings.GitHubToken = GitToken;
        Settings.Save();
        if (Settings.AutoSave)
        {
            int seconds = Math.Clamp(Settings.AutoSaveIntervalSeconds, 5, 3600);
            _autoSaveTimer.Interval = TimeSpan.FromSeconds(seconds);
            if (!_autoSaveTimer.IsEnabled)
                _autoSaveTimer.Start();
        }
        else
        {
            _autoSaveTimer.Stop();
        }
        SaveCurrentManifest();
        PhpVersionDisplay = $"PHP {CurrentProject.PhpVersion}";
        EditorSettingsChanged?.Invoke();
        AppendOutput("[Настройки] Параметры IDE и проекта успешно сохранены.");
    }

    [RelayCommand]
    private void OpenLogsFolder()
    {
        Directory.CreateDirectory(AppPaths.LogsDirectory);
        Process.Start(new ProcessStartInfo { FileName = AppPaths.LogsDirectory, UseShellExecute = true });
    }

    [RelayCommand]
    private void OpenRuntimeFolder()
    {
        Directory.CreateDirectory(AppPaths.RuntimeDirectory);
        Process.Start(new ProcessStartInfo { FileName = AppPaths.RuntimeDirectory, UseShellExecute = true });
    }

    public Task ShutdownWithoutStoppingServersAsync()
    {
        if (_disposed)
            return Task.CompletedTask;

        _xdebugServer.Dispose();
        _disposed = true;
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
{
    _autoSaveTimer.Stop();
    if (_disposed) return;
    _disposed = true;

    try
    {
            await _serverManager.DisposeAsync().ConfigureAwait(false);
    }
    catch (Exception ex)
    {
        Serilog.Log.Warning(ex, "Ошибка при остановке серверов в DisposeAsync");
    }

    _xdebugServer.Dispose();
}

public void Dispose()
{
    _autoSaveTimer.Stop();
    if (_disposed) return;
    _disposed = true;

    try
    {
            _serverManager.Dispose();
    }
    catch (Exception ex)
    {
        Serilog.Log.Warning(ex, "Ошибка при синхронном Dispose");
    }

    _xdebugServer.Dispose();
    _serverManager.Dispose();

    GC.SuppressFinalize(this);
}
}









