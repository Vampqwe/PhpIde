using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using AvalonDock.Themes;
using ICSharpCode.AvalonEdit.Highlighting;
using Microsoft.Web.WebView2.Core;
using MyPhpIde.Core.Services;
using MyPhpIde.UI.Models;
using MyPhpIde.UI.ViewModels;

namespace MyPhpIde.UI;

public partial class MainWindow : Window
{
    private readonly MainViewModel _viewModel;

    public MainWindow()
    {
        InitializeComponent();
        DockManager.Theme = new Vs2013DarkTheme();

        _viewModel = new MainViewModel();
        DataContext = _viewModel;

        ConfigureCodeEditor();
        BindEditorEvents();
        _ = InitializeWebViewsAsync();

        StateChanged += MainWindow_StateChanged;
        Deactivated += (_, _) => { if (_viewModel.Settings.AutoSave && _viewModel.SelectedTab?.IsModified == true) _viewModel.SaveActiveFileCommand.Execute(null); };
        UpdateWindowBounds();

        string defaultIndex = Path.Combine(_viewModel.CurrentProject.RootPath, "index.php");
        if (File.Exists(defaultIndex))
        {
            _viewModel.OpenFile(defaultIndex);
        }
    }

    private async Task InitializeWebViewsAsync()
    {
        try
        {
            string userDataFolder = Path.Combine(AppPaths.RuntimeDirectory, "temp", "webview2");
            Directory.CreateDirectory(userDataFolder);
            var env = await CoreWebView2Environment.CreateAsync(userDataFolder: userDataFolder);

            await PreviewWebView.EnsureCoreWebView2Async(env);
            await PmaWebView.EnsureCoreWebView2Async(env);
            await DocsWebView.EnsureCoreWebView2Async(env);

            // Стартовые страницы в стиле GitHub Dark, пока сервер не запущен
            string placeholderHtml = @"<html><body style='background:#0D1117;color:#8B949E;font-family:Segoe UI,sans-serif;display:flex;align-items:center;justify-content:center;height:90vh;margin:0;'>
                <div style='text-align:center;'>
                    <h2 style='color:#E6EDF3;margin-bottom:8px;'>Локальный сервер остановлен</h2>
                    <p>Запустите Apache на вкладке <b>Сервер</b>, чтобы открыть страницу.</p>
                </div></body></html>";

            PreviewWebView.NavigateToString(placeholderHtml);
            PmaWebView.NavigateToString(placeholderHtml);

            // Проверяем наличие офлайн-документации PHP
            string docsIndex = Path.Combine(AppPaths.DocsDirectory, "index.html");
            if (File.Exists(docsIndex))
            {
                DocsWebView.Source = new Uri(docsIndex);
            }
            else
            {
                string docsEmptyHtml = @"<html><body style='background:#0D1117;color:#8B949E;font-family:Segoe UI,sans-serif;display:flex;align-items:center;justify-content:center;height:90vh;margin:0;'>
                    <div style='text-align:center;'>
                        <h2 style='color:#E6EDF3;margin-bottom:8px;'>Офлайн-документация PHP</h2>
                        <p>Поместите распакованный HTML-справочник в папку <code>runtime\docs\index.html</code>.</p>
                    </div></body></html>";
                DocsWebView.NavigateToString(docsEmptyHtml);
            }

            _viewModel.NavigatePreviewRequested += url =>
            {
                if (PreviewWebView.CoreWebView2 != null && Uri.TryCreate(url, UriKind.Absolute, out _))
                    PreviewWebView.CoreWebView2.Navigate(url);
            };

            _viewModel.NavigatePhpMyAdminRequested += url =>
            {
                if (PmaWebView.CoreWebView2 != null && Uri.TryCreate(url, UriKind.Absolute, out _))
                    PmaWebView.CoreWebView2.Navigate(url);
            };

            // Если серверы уже были запущены к моменту инициализации браузера, открываем сразу
            if (_viewModel.IsApacheRunning)
            {
                PreviewWebView.CoreWebView2?.Navigate(_viewModel.PreviewUrl);
                PmaWebView.CoreWebView2?.Navigate(_viewModel.PhpMyAdminUrl);
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Не удалось инициализировать WebView2 Runtime: {ex.Message}", "Внимание", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

        private void ApplyEditorSettings()
    {
        var s = _viewModel.Settings;
        CodeEditor.FontFamily = new FontFamily(s.EditorFontFamily);
        CodeEditor.FontSize = s.EditorFontSize;
        CodeEditor.WordWrap = s.WordWrap;
        CodeEditor.ShowLineNumbers = s.ShowLineNumbers;
        CodeEditor.Options.ConvertTabsToSpaces = s.ConvertTabsToSpaces;
        CodeEditor.Options.IndentationSize = s.TabSize;
        CodeEditor.Options.HighlightCurrentLine = s.HighlightCurrentLine;
    }

    private void ConfigureCodeEditor()
    {
        CodeEditor.Options.EnableHyperlinks = false;
        CodeEditor.Options.EnableEmailHyperlinks = false;
        ApplyEditorSettings();
        CodeEditor.Options.EnableHyperlinks = false;
        CodeEditor.Options.EnableEmailHyperlinks = false;
        CodeEditor.Options.ConvertTabsToSpaces = true;
        CodeEditor.Options.IndentationSize = 4;
        CodeEditor.Options.HighlightCurrentLine = true;

        CodeEditor.TextArea.TextView.CurrentLineBackground = new SolidColorBrush(Color.FromArgb(40, 56, 139, 253));
        CodeEditor.TextArea.TextView.CurrentLineBorder = new Pen(new SolidColorBrush(Color.FromArgb(60, 56, 139, 253)), 1);
    }

        private bool _isLoadingTabText;

    private void BindEditorEvents()
    {
        _viewModel.FileOpened += (filePath, content) =>
        {
            _isLoadingTabText = true;
            CodeEditor.Text = content;
            _isLoadingTabText = false;

            if (string.IsNullOrEmpty(filePath))
            {
                CodeEditor.SyntaxHighlighting = null;
                return;
            }

            string ext = Path.GetExtension(filePath);
            var def = HighlightingManager.Instance.GetDefinitionByExtension(ext);
            if (def != null)
            {
                foreach (var color in def.NamedHighlightingColors)
                {
                    string name = color.Name.ToLowerInvariant();
                    if (name.Contains("string") || name.Contains("char"))
                        color.Foreground = new SimpleHighlightingBrush(Color.FromRgb(165, 214, 255));
                    else if (name.Contains("keyword") || name.Contains("modifier") || name.Contains("statement"))
                        color.Foreground = new SimpleHighlightingBrush(Color.FromRgb(255, 123, 114));
                    else if (name.Contains("comment"))
                        color.Foreground = new SimpleHighlightingBrush(Color.FromRgb(139, 148, 158));
                    else if (name.Contains("number") || name.Contains("digit") || name.Contains("bool"))
                        color.Foreground = new SimpleHighlightingBrush(Color.FromRgb(121, 192, 255));
                    else if (name.Contains("method") || name.Contains("function"))
                        color.Foreground = new SimpleHighlightingBrush(Color.FromRgb(210, 168, 255));
                    else if (name.Contains("var"))
                        color.Foreground = new SimpleHighlightingBrush(Color.FromRgb(255, 166, 87));
                }
            }
            CodeEditor.SyntaxHighlighting = def;
            CodeTab.IsSelected = true;
        };

        _viewModel.RequestEditorText += () => CodeEditor.Text;
        _viewModel.EditorSettingsChanged += ApplyEditorSettings;

        CodeEditor.TextChanged += (_, _) =>
        {
            if (!_isLoadingTabText && _viewModel.SelectedTab != null)
            {
                _viewModel.SelectedTab.Content = CodeEditor.Text;
                _viewModel.SelectedTab.IsModified = true;
            }
        };

        CodeEditor.TextArea.Caret.PositionChanged += (_, _) =>
        {
            var loc = CodeEditor.TextArea.Caret.Location;
            _viewModel.CursorPositionText = $"Ln {loc.Line}, Col {loc.Column}";
        };
    }

    private void FileTree_SelectedItemChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
    {
        if (e.NewValue is FileTreeItem item && !item.IsDirectory)
        {
            _viewModel.OpenFile(item.FullPath);
        }
    }

    private void PreviewBack_Click(object sender, RoutedEventArgs e)
    {
        if (PreviewWebView.CanGoBack) PreviewWebView.GoBack();
    }

    private void PreviewForward_Click(object sender, RoutedEventArgs e)
    {
        if (PreviewWebView.CanGoForward) PreviewWebView.GoForward();
    }

    private void PreviewReload_Click(object sender, RoutedEventArgs e) => PreviewWebView.Reload();

    private void PreviewUrl_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            _viewModel.NavigatePreviewCommand.Execute(null);
        }
    }

    private void TerminalInput_KeyDown(object sender, KeyEventArgs e)
{
if (e.Key == Key.Enter)
{
_viewModel.ExecuteTerminalCommand.Execute(null);
e.Handled = true;
}
}
private void Window_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.S && Keyboard.Modifiers == ModifierKeys.Control)
        {
            _viewModel.SaveActiveFileCommand.Execute(null);
            e.Handled = true;
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        _viewModel.Dispose();
        base.OnClosed(e);
    }

    private void MainWindow_StateChanged(object? sender, EventArgs e) => UpdateWindowBounds();

    private void UpdateWindowBounds()
    {
        if (WindowState == WindowState.Maximized)
        {
            MaxHeight = SystemParameters.MaximizedPrimaryScreenHeight;
            RootGrid.Margin = new Thickness(7);
            MaxBtn.Content = "❐";
        }
        else
        {
            MaxHeight = double.PositiveInfinity;
            RootGrid.Margin = new Thickness(0);
            MaxBtn.Content = "□";
        }
    }

            private void OpenSettings_Click(object sender, RoutedEventArgs e)
    {
        if (FindName("SettingsTab") is AvalonDock.Layout.LayoutDocument tab) tab.IsSelected = true;
    }

    private void NewProject_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Views.NewProjectWindow { Owner = this };
        if (dialog.ShowDialog() == true)
        {
            _viewModel.CreateNewProject(dialog.ProjectName, dialog.PhpVersion, dialog.UseMvcTemplate);
        }
    }

    private void RefreshTree_Click(object sender, RoutedEventArgs e) => _viewModel.RefreshFileTree();

    private void Minimize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void Maximize_Click(object sender, RoutedEventArgs e) =>
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}







