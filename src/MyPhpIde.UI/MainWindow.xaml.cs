using System;
using System.IO;
using System.Diagnostics;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Input;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shell;
using AvalonDock;
using AvalonDock.Layout;
using AvalonDock.Themes;
using ICSharpCode.AvalonEdit;
using ICSharpCode.AvalonEdit.Highlighting;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using MyPhpIde.Core.Services;
using MyPhpIde.UI.Models;
using MyPhpIde.UI.ViewModels;
using MyPhpIde.UI.Views;
using Serilog;

namespace MyPhpIde.UI;

public partial class MainWindow : Window
{
    private readonly MainViewModel _viewModel;
    private DockingManager _dockManager = null!;
    private LayoutDocument _codeTab = null!;
    private LayoutDocument _settingsTab = null!;
    private LayoutAnchorable _explorerPane = null!;
    private TextEditor _codeEditor = null!;
    private WebView2 _previewWebView = null!;
    private WebView2 _pmaWebView = null!;
    private WebView2 _docsWebView = null!;
    private Button _maxBtn = null!;
    private bool _isLoadingTabText;
    private string? _clipboardSourcePath;
    private bool _clipboardIsCut;
    private Task? _webViewsInitializationTask;

    private const string DarkPlaceholderHtml = @"<!DOCTYPE html>
<html lang='ru'>
<head>
<meta charset='UTF-8'>
<style>
  * { margin: 0; padding: 0; box-sizing: border-box; }
  body {
    background: #F2F3F5;
    color: #24292F;
    font-family: -apple-system, BlinkMacSystemFont, 'Segoe UI', Roboto, sans-serif;
    display: flex;
    align-items: center;
    justify-content: center;
    min-height: 100vh;
    padding: 40px;
  }
  .container { text-align: center; max-width: 520px; }
  .icon { font-size: 64px; margin-bottom: 24px; opacity: 0.6; }
  h1 { font-size: 22px; font-weight: 600; color: #24292F; margin-bottom: 12px; }
  p { font-size: 15px; color: #57606A; line-height: 1.6; }
  .hint {
    margin-top: 20px;
    padding: 12px 16px;
    background: #FFFFFF;
    border: 1px solid #D0D7DE;
    border-radius: 8px;
    font-size: 13px;
    color: #57606A;
  }
  .hint strong { color: #E63946; }
</style>
</head>
<body>
  <div class='container'>
    <div class='icon'>🖥️</div>
    <h1>Локальный сервер остановлен</h1>
    <p>Запустите Apache на вкладке <strong>Сервер</strong>, чтобы увидеть предварительный просмотр вашего проекта.</p>
    <div class='hint'>
      Нажмите <strong>▶ Запустить всё</strong> на панели управления сервером
    </div>
  </div>
</body>
</html>";

    public MainWindow()
    {
        InitializeComponent();
        WindowChrome.SetWindowChrome(this, new WindowChrome
        {
            CaptionHeight = 38,
            ResizeBorderThickness = new Thickness(6),
            GlassFrameThickness = new Thickness(0),
            CornerRadius = new CornerRadius(0)
        });
        _viewModel = new MainViewModel();
        DataContext = _viewModel;
        BuildFullUi();
        ConfigureCodeEditor();
        BindEditorEvents();
        StateChanged += (senderObj, eventArgs) => UpdateWindowBounds();
        Deactivated += (senderObj, eventArgs) =>
        {
            if (_viewModel.Settings.AutoSave && _viewModel.SelectedTab?.IsModified == true)
                _viewModel.SaveActiveFileCommand.Execute(null);
        };
        RestoreWindowSettings();
        UpdateWindowBounds();
        string defaultIndex = Path.Combine(_viewModel.CurrentProject.RootPath, "index.php");
        if (File.Exists(defaultIndex))
            _viewModel.OpenFile(defaultIndex);

        if (_viewModel.Settings.AutoStartServers)
            _viewModel.StartAllServersCommand.Execute(null);
    }

    private static Brush BrushFromHex(string hex) => (Brush)new BrushConverter().ConvertFromString(hex)!;

    private void BuildFullUi()
    {
        var bgDefault = BrushFromHex("#0D1117");
        var bgSubtle = BrushFromHex("#161B22");
        var bgDeep = BrushFromHex("#010409");
        var borderBrush = BrushFromHex("#30363D");
        var textPrimary = BrushFromHex("#E6EDF3");
        var textSecondary = BrushFromHex("#8B949E");
        var crimson = BrushFromHex("#E63946");
        var btnStyle = (Style)FindResource("CrimsonActionBtnStyle");

        RootGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(38) });
        RootGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        RootGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(26) });

        // 1. Шапка окна
        var headerGrid = new Grid();
        var leftHeader = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
        WindowChrome.SetIsHitTestVisibleInChrome(leftHeader, true);
        var logoBadge = new Border { Background = crimson, CornerRadius = new CornerRadius(4), Padding = new Thickness(6, 2, 6, 2), Margin = new Thickness(0, 0, 10, 0) };
        logoBadge.Child = new TextBlock { Text = "V", FontWeight = FontWeights.Bold, Foreground = Brushes.White, FontSize = 12 };
        leftHeader.Children.Add(logoBadge);
        leftHeader.Children.Add(new TextBlock { Text = "V-engine:php-Ide", FontWeight = FontWeights.SemiBold, Foreground = textPrimary, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 16, 0) });

        var menu = new Menu { Background = Brushes.Transparent, Foreground = textSecondary, VerticalAlignment = VerticalAlignment.Center };
        var mFile = new MenuItem { Header = "Файл" };
        var miNew = new MenuItem { Header = "Новый проект..." }; miNew.Click += NewProject_Click;
        var miSave = new MenuItem { Header = "Сохранить (Ctrl+S)", Command = _viewModel.SaveActiveFileCommand };
        var miExit = new MenuItem { Header = "Выход" }; miExit.Click += (senderObj, eventArgs) => Close();
        mFile.Items.Add(miNew); mFile.Items.Add(miSave); mFile.Items.Add(new Separator()); mFile.Items.Add(miExit);

        var mRun = new MenuItem { Header = "Запуск" };
        mRun.Items.Add(new MenuItem { Header = "Запустить серверы (Apache + MariaDB)", Command = _viewModel.StartAllServersCommand });
        mRun.Items.Add(new MenuItem { Header = "Остановить серверы", Command = _viewModel.StopAllServersCommand });
        menu.Items.Add(mFile); menu.Items.Add(mRun);

        leftHeader.Children.Add(menu);

        var rightHeader = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        WindowChrome.SetIsHitTestVisibleInChrome(rightHeader, true);
        var minBtn = new Button { Content = "—", Width = 46, Background = Brushes.Transparent, Foreground = textSecondary, BorderThickness = new Thickness(0) };
        minBtn.Click += (senderObj, eventArgs) => WindowState = WindowState.Minimized;
        _maxBtn = new Button { Content = "□", Width = 46, Background = Brushes.Transparent, Foreground = textSecondary, BorderThickness = new Thickness(0) };
        _maxBtn.Click += (senderObj, eventArgs) => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
        var closeBtn = new Button { Content = "✕", Width = 46, Background = Brushes.Transparent, Foreground = textSecondary, BorderThickness = new Thickness(0) };
        closeBtn.Click += (senderObj, eventArgs) => Close();
        rightHeader.Children.Add(minBtn); rightHeader.Children.Add(_maxBtn); rightHeader.Children.Add(closeBtn);

        headerGrid.Children.Add(leftHeader);
        headerGrid.Children.Add(rightHeader);
        var headerBorder = new Border { Background = bgDeep, BorderBrush = borderBrush, BorderThickness = new Thickness(0, 0, 0, 1), Child = headerGrid };
        Grid.SetRow(headerBorder, 0);
        RootGrid.Children.Add(headerBorder);

        // 2. Рабочая зона (ActivityBar + AvalonDock)
        var bodyGrid = new Grid { Background = bgDefault };
        bodyGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(56) });
        bodyGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        Grid.SetRow(bodyGrid, 1);
        RootGrid.Children.Add(bodyGrid);

        var actDock = new DockPanel { LastChildFill = false };
        var topActs = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
        DockPanel.SetDock(topActs, Dock.Top);
        var explorerBtn = new Button { Content = "\uE8B7", ToolTip = "Проводник", Height = 46, Background = Brushes.Transparent, Foreground = textPrimary, BorderThickness = new Thickness(0), FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = 20 };
        explorerBtn.Click += (senderObj, eventArgs) =>
        {
            if (_explorerPane.IsVisible) _explorerPane.Hide();
            else _explorerPane.Show();
        };
        topActs.Children.Add(explorerBtn);

        var botActs = new StackPanel { Margin = new Thickness(0, 0, 0, 8) };
        DockPanel.SetDock(botActs, Dock.Bottom);
        var gearBtn = new Button { Content = "\uE713", ToolTip = "Настройки IDE и проекта", Height = 46, Background = Brushes.Transparent, Foreground = textSecondary, BorderThickness = new Thickness(0), FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = 20, Cursor = Cursors.Hand };
        gearBtn.Click += (senderObj, eventArgs) => _settingsTab.IsSelected = true;
        botActs.Children.Add(gearBtn);

        actDock.Children.Add(topActs); actDock.Children.Add(botActs);
        var actBorder = new Border { Background = bgDeep, BorderBrush = borderBrush, BorderThickness = new Thickness(0, 0, 1, 0), Child = actDock };
        Grid.SetColumn(actBorder, 0);
        bodyGrid.Children.Add(actBorder);

        // Проводник
        var expGrid = new Grid { Background = bgSubtle };
        expGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        expGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        var projBar = new Grid { Margin = new Thickness(10) };
        projBar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        projBar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var projCombo = new ComboBox { Height = 32, Padding = new Thickness(8, 4, 8, 4), FontWeight = FontWeights.SemiBold, FontSize = 13 };
        projCombo.SetBinding(ItemsControl.ItemsSourceProperty, new Binding("AvailableProjects"));
        projCombo.SetBinding(System.Windows.Controls.Primitives.Selector.SelectedItemProperty, new Binding("SelectedProjectName"));
        Grid.SetColumn(projCombo, 0);
        var addProjBtn = new Button { Content = "+", ToolTip = "Создать новый проект", Width = 30, Height = 30, Margin = new Thickness(6, 0, 0, 0), Style = btnStyle, FontSize = 16 };
        addProjBtn.Click += NewProject_Click;
        Grid.SetColumn(addProjBtn, 1);
        projBar.Children.Add(projCombo); projBar.Children.Add(addProjBtn);
        Grid.SetRow(projBar, 0);
        expGrid.Children.Add(projBar);

        var tree = new TreeView { Background = Brushes.Transparent, BorderThickness = new Thickness(0), Margin = new Thickness(6, 0, 6, 0), FontSize = 13 };
        tree.SetBinding(ItemsControl.ItemsSourceProperty, new Binding("ProjectFiles"));
        tree.SelectedItemChanged += (_, e) => { if (e.NewValue is FileTreeItem item && !item.IsDirectory) _viewModel.OpenFile(item.FullPath); };
        tree.PreviewMouseRightButtonDown += (_, e) =>
        {
            if (FindVisualParent<TreeViewItem>(e.OriginalSource as DependencyObject)?.DataContext is FileTreeItem item)
            {
                tree.ContextMenu = BuildFileContextMenu(item);
            }
            else
            {
                tree.ContextMenu = BuildEmptyContextMenu();
            }
        };

        var treeFactory = new FrameworkElementFactory(typeof(StackPanel));
        treeFactory.SetValue(StackPanel.OrientationProperty, Orientation.Horizontal);
        var icoF = new FrameworkElementFactory(typeof(TextBlock));
        icoF.SetBinding(TextBlock.TextProperty, new Binding("Icon"));
        icoF.SetValue(TextBlock.FontSizeProperty, 11.5);
        icoF.SetValue(TextBlock.FontWeightProperty, FontWeights.Bold);
        icoF.SetValue(TextBlock.ForegroundProperty, BrushFromHex("#7DD3FC"));
        icoF.SetValue(TextBlock.FontFamilyProperty, new FontFamily("Consolas"));
        icoF.SetValue(MarginProperty, new Thickness(0, 0, 6, 0));
        var namF = new FrameworkElementFactory(typeof(TextBlock));
        namF.SetBinding(TextBlock.TextProperty, new Binding("Name"));
        namF.SetValue(TextBlock.FontSizeProperty, 13.0);
        namF.SetValue(ForegroundProperty, textPrimary);
        treeFactory.AppendChild(icoF); treeFactory.AppendChild(namF);
        tree.ItemTemplate = new HierarchicalDataTemplate(typeof(FileTreeItem)) { ItemsSource = new Binding("Children"), VisualTree = treeFactory };
        Grid.SetRow(tree, 1);
        expGrid.Children.Add(tree);

        _explorerPane = new LayoutAnchorable { Title = "Проводник", CanClose = false, CanHide = true, Content = expGrid };
        var explorerPane = new LayoutAnchorablePane { DockWidth = new GridLength(260) };
        explorerPane.Children.Add(_explorerPane);

        // Вкладка Код с табами открытых файлов
        var codeGrid = new Grid { Background = bgDefault };
        codeGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(34) });
        codeGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        var tabsList = new ListBox { Background = Brushes.Transparent, BorderThickness = new Thickness(0) };
        tabsList.SetBinding(ItemsControl.ItemsSourceProperty, new Binding("OpenTabs"));
        tabsList.SetBinding(System.Windows.Controls.Primitives.Selector.SelectedItemProperty, new Binding("SelectedTab") { Mode = BindingMode.TwoWay });
        var pFactory = new FrameworkElementFactory(typeof(StackPanel));
        pFactory.SetValue(StackPanel.OrientationProperty, Orientation.Horizontal);
        tabsList.ItemsPanel = new ItemsPanelTemplate(pFactory);

        var tStack = new FrameworkElementFactory(typeof(StackPanel));
        tStack.SetValue(StackPanel.OrientationProperty, Orientation.Horizontal);
        tStack.SetValue(MarginProperty, new Thickness(6, 2, 6, 2));
        var tTxt = new FrameworkElementFactory(typeof(TextBlock));
        tTxt.SetBinding(TextBlock.TextProperty, new Binding("DisplayTitle"));
        tTxt.SetValue(ForegroundProperty, textPrimary);
        tTxt.SetValue(MarginProperty, new Thickness(0, 0, 8, 0));
        var tClose = new FrameworkElementFactory(typeof(Button));
        tClose.SetValue(ContentProperty, "×");
        tClose.SetValue(WidthProperty, 18.0); tClose.SetValue(HeightProperty, 18.0);
        tClose.SetValue(BackgroundProperty, Brushes.Transparent); tClose.SetValue(ForegroundProperty, textSecondary);
        tClose.SetValue(BorderThicknessProperty, new Thickness(0));
        tClose.AddHandler(System.Windows.Controls.Primitives.ButtonBase.ClickEvent, new RoutedEventHandler((s, eventArgs) => { if ((s as FrameworkElement)?.DataContext is OpenFileTab t) _viewModel.CloseTabCommand.Execute(t); }));
        tStack.AppendChild(tTxt); tStack.AppendChild(tClose);
        tabsList.ItemTemplate = new DataTemplate { VisualTree = tStack };

        var tabsBorder = new Border { Background = bgDeep, BorderBrush = borderBrush, BorderThickness = new Thickness(0, 0, 0, 1), MinHeight = 34, Child = tabsList };
        Grid.SetRow(tabsBorder, 0);
        codeGrid.Children.Add(tabsBorder);

        _codeEditor = new TextEditor { Background = bgDefault, Foreground = textPrimary, FontFamily = new FontFamily("Consolas"), FontSize = 14, ShowLineNumbers = true, LineNumbersForeground = BrushFromHex("#484F58"), Padding = new Thickness(10, 8, 10, 8) };
        Grid.SetRow(_codeEditor, 1);
        codeGrid.Children.Add(_codeEditor);

        _codeTab = new LayoutDocument { Title = "Код", CanClose = false, Content = codeGrid };

        // Просмотр
        var previewBackground = BrushFromHex("#F2F3F5");
        var prevGrid = new Grid { Background = previewBackground };
        prevGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(38) });
        prevGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        var navGrid = new Grid();
        navGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        navGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        navGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var navBtns = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 8, 0) };
        var bBack = new Button { Content = "←", Width = 28, Height = 26, Background = BrushFromHex("#21262D"), Foreground = textPrimary, BorderThickness = new Thickness(0), Margin = new Thickness(0, 0, 4, 0) };
        bBack.Click += (senderObj, eventArgs) => { if (_previewWebView.CanGoBack) _previewWebView.GoBack(); };
        var bFwd = new Button { Content = "→", Width = 28, Height = 26, Background = BrushFromHex("#21262D"), Foreground = textPrimary, BorderThickness = new Thickness(0), Margin = new Thickness(0, 0, 4, 0) };
        bFwd.Click += (senderObj, eventArgs) => { if (_previewWebView.CanGoForward) _previewWebView.GoForward(); };
        var bRel = new Button { Content = "↻", Width = 28, Height = 26, Background = BrushFromHex("#21262D"), Foreground = textPrimary, BorderThickness = new Thickness(0) };
        bRel.Click += (senderObj, eventArgs) => _previewWebView.Reload();
        navBtns.Children.Add(bBack); navBtns.Children.Add(bFwd); navBtns.Children.Add(bRel);
        Grid.SetColumn(navBtns, 0);

        var urlBox = new TextBox { Background = bgDefault, Foreground = textPrimary, BorderBrush = borderBrush, Padding = new Thickness(8, 3, 8, 3), VerticalContentAlignment = VerticalAlignment.Center, FontFamily = new FontFamily("Consolas") };
        urlBox.SetBinding(TextBox.TextProperty, new Binding("PreviewUrl") { UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged });
        urlBox.KeyDown += (_, e) => { if (e.Key == Key.Enter) _viewModel.NavigatePreviewCommand.Execute(null); };
        Grid.SetColumn(urlBox, 1);

        var goBtn = new Button { Content = "Перейти", Command = _viewModel.NavigatePreviewCommand, Style = btnStyle, Padding = new Thickness(12, 0, 12, 0), Height = 26, Margin = new Thickness(8, 0, 0, 0) };
        Grid.SetColumn(goBtn, 2);

        navGrid.Children.Add(navBtns); navGrid.Children.Add(urlBox); navGrid.Children.Add(goBtn);
        var navBorder = new Border { Background = bgSubtle, BorderBrush = borderBrush, BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(8, 4, 8, 4), Child = navGrid };
        Grid.SetRow(navBorder, 0);
        prevGrid.Children.Add(navBorder);

        _previewWebView = new WebView2 { DefaultBackgroundColor = System.Drawing.Color.FromArgb(242, 243, 245) };
        Grid.SetRow(_previewWebView, 1);
        prevGrid.Children.Add(_previewWebView);

        _pmaWebView = new WebView2 { DefaultBackgroundColor = System.Drawing.Color.FromArgb(13, 17, 23) };
        _docsWebView = new WebView2 { DefaultBackgroundColor = System.Drawing.Color.FromArgb(13, 17, 23) };

        // Вкладка Сервер
        var srvStack = new StackPanel { MaxWidth = 680, HorizontalAlignment = HorizontalAlignment.Left };
        srvStack.Children.Add(new TextBlock { Text = "Центр управления локальным сервером", FontSize = 18, FontWeight = FontWeights.SemiBold, Foreground = textPrimary, Margin = new Thickness(0, 0, 0, 16) });

        var srvBtns = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 20) };
        srvBtns.Children.Add(new Button { Content = "▶ Запустить всё", Command = _viewModel.StartAllServersCommand, Style = btnStyle, Padding = new Thickness(16, 8, 16, 8), Height = 36, Margin = new Thickness(0, 0, 12, 0) });
        srvBtns.Children.Add(new Button { Content = "■ Остановить всё", Command = _viewModel.StopAllServersCommand, Background = BrushFromHex("#21262D"), Foreground = textPrimary, BorderBrush = borderBrush, Padding = new Thickness(16, 8, 16, 8), Height = 36 });
        srvStack.Children.Add(srvBtns);

        var apCard = new Border { Background = bgSubtle, BorderBrush = borderBrush, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Padding = new Thickness(16), Margin = new Thickness(0, 0, 0, 14) };
        var apRow = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 0) };
        apRow.Children.Add(new TextBlock { Text = "Порт:", Foreground = textSecondary, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) });
        var apPort = new TextBox { Width = 70, Height = 28, Background = bgDefault, Foreground = textPrimary, BorderBrush = borderBrush, Padding = new Thickness(6, 3, 6, 3), Margin = new Thickness(0, 0, 20, 0) };
        apPort.SetBinding(TextBox.TextProperty, new Binding("ApachePort") { UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged });
        apRow.Children.Add(apPort);
        apRow.Children.Add(new TextBlock { Text = "PHP:", Foreground = textSecondary, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) });
        var phpCb = new ComboBox { Width = 90, Height = 28, Margin = new Thickness(0, 0, 20, 0) };
        phpCb.SetBinding(ItemsControl.ItemsSourceProperty, new Binding("AvailablePhpVersions"));
        phpCb.SetBinding(System.Windows.Controls.Primitives.Selector.SelectedItemProperty, new Binding("SelectedPhpVersion"));
        apRow.Children.Add(phpCb);
        apRow.Children.Add(new Button { Content = "Старт / Стоп", Command = _viewModel.ToggleApacheCommand, Width = 110, Height = 28, Background = BrushFromHex("#21262D"), Foreground = textPrimary, BorderBrush = borderBrush });

        var apInner = new StackPanel();
        apInner.Children.Add(new TextBlock { Text = "Apache HTTP Server + PHP", FontWeight = FontWeights.SemiBold, FontSize = 14.5, Foreground = textPrimary });
        apInner.Children.Add(apRow);
        apCard.Child = apInner;
        srvStack.Children.Add(apCard);

        var dbCard = new Border { Background = bgSubtle, BorderBrush = borderBrush, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Padding = new Thickness(16) };
        var dbRow = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 0) };
        dbRow.Children.Add(new TextBlock { Text = "Порт:", Foreground = textSecondary, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) });
        var dbPort = new TextBox { Width = 70, Height = 28, Background = bgDefault, Foreground = textPrimary, BorderBrush = borderBrush, Padding = new Thickness(6, 3, 6, 3), Margin = new Thickness(0, 0, 20, 0) };
        dbPort.SetBinding(TextBox.TextProperty, new Binding("MySqlPort") { UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged });
        dbRow.Children.Add(dbPort);
        dbRow.Children.Add(new Button { Content = "Старт / Стоп", Command = _viewModel.ToggleMariaDbCommand, Width = 110, Height = 28, Background = BrushFromHex("#21262D"), Foreground = textPrimary, BorderBrush = borderBrush });

        var dbInner = new StackPanel();
        dbInner.Children.Add(new TextBlock { Text = "MariaDB / MySQL Server", FontWeight = FontWeights.SemiBold, FontSize = 14.5, Foreground = textPrimary });
        dbInner.Children.Add(dbRow);
        dbCard.Child = dbInner;
        srvStack.Children.Add(dbCard);

        // Вкладка GitHub
        var gitStack = new StackPanel { MaxWidth = 720, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(24) };
        var gitHead = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 16) };
        gitHead.Children.Add(new TextBlock { Text = "Git / GitHub репозиторий", FontSize = 18, FontWeight = FontWeights.SemiBold, Foreground = textPrimary, Margin = new Thickness(0, 0, 20, 0) });
        gitHead.Children.Add(new Button { Content = "Git Init", Command = _viewModel.InitGitCommand, Background = BrushFromHex("#21262D"), Foreground = textPrimary, BorderBrush = borderBrush, Padding = new Thickness(12, 5, 12, 5), Margin = new Thickness(0, 0, 8, 0) });
        gitHead.Children.Add(new Button { Content = "Обновить", Command = _viewModel.RefreshGitStatusCommand, Background = BrushFromHex("#21262D"), Foreground = textPrimary, BorderBrush = borderBrush, Padding = new Thickness(12, 5, 12, 5) });
        gitStack.Children.Add(gitHead);

        var gitUrl = new TextBox { Height = 30, Background = bgSubtle, Foreground = textPrimary, BorderBrush = borderBrush, Padding = new Thickness(8, 4, 8, 4), Margin = new Thickness(0, 0, 0, 10) };
        gitUrl.SetBinding(TextBox.TextProperty, new Binding("GitRemoteUrl") { UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged });
        var gitTok = new PasswordBox { Height = 30, Background = bgSubtle, Foreground = textPrimary, BorderBrush = borderBrush, Padding = new Thickness(8, 4, 8, 4), Margin = new Thickness(0, 0, 0, 12) };
        gitTok.Loaded += (senderObj, eventArgs) =>
        {
            if (gitTok.Password != _viewModel.GitToken) gitTok.Password = _viewModel.GitToken;
        };
        gitTok.PasswordChanged += (senderObj, eventArgs) => _viewModel.GitToken = gitTok.Password;
        var gitList = new ListBox { Height = 110, Background = bgSubtle, Foreground = textPrimary, BorderBrush = borderBrush, Margin = new Thickness(0, 0, 0, 12) };
        gitList.SetBinding(ItemsControl.ItemsSourceProperty, new Binding("GitChanges"));
        var gitMsg = new TextBox { Height = 32, Background = bgSubtle, Foreground = textPrimary, BorderBrush = borderBrush, Padding = new Thickness(8, 5, 8, 5), Margin = new Thickness(0, 0, 0, 12) };
        gitMsg.SetBinding(TextBox.TextProperty, new Binding("CommitMessage") { UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged });

        var gitBtns = new StackPanel { Orientation = Orientation.Horizontal };
        gitBtns.Children.Add(new Button { Content = "Commit All", Command = _viewModel.CommitGitCommand, Style = btnStyle, Padding = new Thickness(16, 6, 16, 6), Height = 32, Margin = new Thickness(0, 0, 10, 0) });
        gitBtns.Children.Add(new Button { Content = "Push ↑", Command = _viewModel.PushGitCommand, Background = BrushFromHex("#21262D"), Foreground = textPrimary, BorderBrush = borderBrush, Padding = new Thickness(16, 6, 16, 6), Height = 32, Margin = new Thickness(0, 0, 10, 0) });
        gitBtns.Children.Add(new Button { Content = "Pull ↓", Command = _viewModel.PullGitCommand, Background = BrushFromHex("#21262D"), Foreground = textPrimary, BorderBrush = borderBrush, Padding = new Thickness(16, 6, 16, 6), Height = 32 });

        gitStack.Children.Add(new TextBlock { Text = "URL репозитория:", Foreground = textSecondary, FontSize = 12, Margin = new Thickness(0, 0, 0, 4) });
        gitStack.Children.Add(gitUrl);
        gitStack.Children.Add(new TextBlock { Text = "GitHub PAT:", Foreground = textSecondary, FontSize = 12, Margin = new Thickness(0, 0, 0, 4) });
        gitStack.Children.Add(gitTok); gitStack.Children.Add(gitList); gitStack.Children.Add(gitMsg); gitStack.Children.Add(gitBtns);

        _settingsTab = new LayoutDocument { Title = "Настройки", CanClose = false, Content = new SettingsView() };

        var docPane = new LayoutDocumentPane();
        docPane.Children.Add(_codeTab);
        var previewDocument = new LayoutDocument { Title = "Просмотр", CanClose = false, Content = prevGrid };
        var phpMyAdminDocument = new LayoutDocument { Title = "phpMyAdmin", CanClose = false, Content = _pmaWebView };
        var documentationDocument = new LayoutDocument { Title = "Документация", CanClose = false, Content = _docsWebView };
        previewDocument.IsSelectedChanged += (_, _) => EnsureWebViewsInitialized();
        phpMyAdminDocument.IsSelectedChanged += (_, _) => EnsureWebViewsInitialized();
        documentationDocument.IsSelectedChanged += (_, _) => EnsureWebViewsInitialized();
        docPane.Children.Add(previewDocument);
        docPane.Children.Add(phpMyAdminDocument);
        docPane.Children.Add(new LayoutDocument { Title = "GitHub", CanClose = false, Content = new ScrollViewer { Background = bgDefault, Content = gitStack } });
        docPane.Children.Add(new LayoutDocument
        {
            Title = "Сервер",
            CanClose = false,
            Content = new ScrollViewer
            {
                Background = bgDefault,
                Padding = new Thickness(24),
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Content = srvStack
            }
        });
        docPane.Children.Add(documentationDocument);
        docPane.Children.Add(_settingsTab);

        // Нижние панели
        var outBox = new TextBox { IsReadOnly = true, Background = Brushes.Transparent, BorderThickness = new Thickness(0), Foreground = textSecondary, FontFamily = new FontFamily("Consolas"), TextWrapping = TextWrapping.Wrap };
        outBox.SetBinding(TextBox.TextProperty, new Binding("OutputLogs") { Mode = BindingMode.OneWay });

        var termGrid = new Grid { Background = bgDeep, Margin = new Thickness(0) };
        termGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        termGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(30) });
        var termOut = new TextBox { IsReadOnly = true, Background = Brushes.Transparent, BorderThickness = new Thickness(0), Foreground = textPrimary, FontFamily = new FontFamily("Consolas"), FontSize = 12.5, TextWrapping = TextWrapping.Wrap };
        termOut.SetBinding(TextBox.TextProperty, new Binding("TerminalOutput") { Mode = BindingMode.OneWay });
        var termScroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = termOut };
        Grid.SetRow(termScroll, 0);

        var termInGrid = new Grid { Margin = new Thickness(0, 4, 0, 0) };
        termInGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        termInGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var psPrompt = new TextBlock { Text = "PS >", Foreground = BrushFromHex("#FF4D5A"), FontFamily = new FontFamily("Consolas"), FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
        var termIn = new TextBox { Background = bgDefault, Foreground = textPrimary, BorderBrush = borderBrush, Padding = new Thickness(6, 2, 6, 2), FontFamily = new FontFamily("Consolas") };
        termIn.SetBinding(TextBox.TextProperty, new Binding("TerminalInput") { UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged });
        termIn.KeyDown += (_, e) => { if (e.Key == Key.Enter) { _viewModel.ExecuteTerminalCommand.Execute(null); e.Handled = true; } };
        Grid.SetColumn(psPrompt, 0); Grid.SetColumn(termIn, 1);
        termInGrid.Children.Add(psPrompt); termInGrid.Children.Add(termIn);
        Grid.SetRow(termInGrid, 1);
        termGrid.Children.Add(termScroll); termGrid.Children.Add(termInGrid);

        var probList = new ListBox { Background = bgDeep, BorderThickness = new Thickness(0), Foreground = textPrimary, Margin = new Thickness(0), Padding = new Thickness(8) };
        probList.SetBinding(ItemsControl.ItemsSourceProperty, new Binding("Problems"));

        var dbgGrid = new Grid { Background = bgDeep, Margin = new Thickness(8) };
        dbgGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        dbgGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        var dbgBtns = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 6) };
        dbgBtns.Children.Add(new Button { Content = "Xdebug Start / Stop", Command = _viewModel.ToggleXdebugListenerCommand, Style = btnStyle, Padding = new Thickness(12, 4, 12, 4), Height = 26, Margin = new Thickness(0, 0, 10, 0) });
        dbgBtns.Children.Add(new Button { Content = "Step Over", Command = _viewModel.DebugStepOverCommand, Background = BrushFromHex("#21262D"), Foreground = textPrimary, BorderBrush = borderBrush, Padding = new Thickness(10, 4, 10, 4), Height = 26, Margin = new Thickness(0, 0, 6, 0) });
        dbgBtns.Children.Add(new Button { Content = "Step Into", Command = _viewModel.DebugStepIntoCommand, Background = BrushFromHex("#21262D"), Foreground = textPrimary, BorderBrush = borderBrush, Padding = new Thickness(10, 4, 10, 4), Height = 26, Margin = new Thickness(0, 0, 6, 0) });
        dbgBtns.Children.Add(new Button { Content = "Continue", Command = _viewModel.DebugContinueCommand, Background = BrushFromHex("#21262D"), Foreground = textPrimary, BorderBrush = borderBrush, Padding = new Thickness(10, 4, 10, 4), Height = 26, Margin = new Thickness(0, 0, 14, 0) });
        var dbgStatus = new TextBlock { Foreground = textSecondary, VerticalAlignment = VerticalAlignment.Center, FontSize = 12 };
        dbgStatus.SetBinding(TextBlock.TextProperty, new Binding("DebugStatusText"));
        dbgBtns.Children.Add(dbgStatus);
        Grid.SetRow(dbgBtns, 0);

        var dbgBody = new Grid();
        dbgBody.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        dbgBody.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
        dbgBody.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var dbgVars = new ListBox { Background = bgDefault, Foreground = textPrimary, BorderBrush = borderBrush };
        dbgVars.SetBinding(ItemsControl.ItemsSourceProperty, new Binding("DebugVariables"));
        var dbgLogs = new TextBox { IsReadOnly = true, Background = bgDefault, Foreground = textSecondary, BorderBrush = borderBrush, FontFamily = new FontFamily("Consolas"), FontSize = 12, TextWrapping = TextWrapping.Wrap };
        dbgLogs.SetBinding(TextBox.TextProperty, new Binding("DebugLogs") { Mode = BindingMode.OneWay });
        Grid.SetColumn(dbgVars, 0); Grid.SetColumn(dbgLogs, 2);
        dbgBody.Children.Add(dbgVars); dbgBody.Children.Add(dbgLogs);
        Grid.SetRow(dbgBody, 1);
        dbgGrid.Children.Add(dbgBtns); dbgGrid.Children.Add(dbgBody);

        var botPane = new LayoutAnchorablePane { DockHeight = new GridLength(180) };
        botPane.Children.Add(new LayoutAnchorable { Title = "OUTPUT", CanClose = false, Content = new ScrollViewer { Background = bgDeep, Padding = new Thickness(8), Content = outBox } });
        botPane.Children.Add(new LayoutAnchorable { Title = "TERMINAL", CanClose = false, Content = termGrid });
        botPane.Children.Add(new LayoutAnchorable { Title = "PROBLEMS", CanClose = false, Content = probList });
        botPane.Children.Add(new LayoutAnchorable { Title = "DEBUG", CanClose = false, Content = dbgGrid });

        var centerPanel = new LayoutPanel { Orientation = Orientation.Vertical };
        centerPanel.Children.Add(docPane);
        centerPanel.Children.Add(botPane);

        var mainPanel = new LayoutPanel { Orientation = Orientation.Horizontal };
        mainPanel.Children.Add(explorerPane);
        mainPanel.Children.Add(centerPanel);

        _dockManager = new DockingManager
        {
            Background = bgDefault,
            Foreground = textPrimary,
            Theme = new Vs2013DarkTheme(),
            AllowMixedOrientation = true,
            Layout = new LayoutRoot { RootPanel = mainPanel }
        };
        Grid.SetColumn(_dockManager, 1);
        bodyGrid.Children.Add(_dockManager);

        // 3. Статус-бар
        var sbGrid = new Grid();
        var sbLeft = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center };
        var apacheStatus = new TextBlock { Foreground = textSecondary, FontSize = 11.5, Margin = new Thickness(0, 0, 16, 0) };
        apacheStatus.SetBinding(TextBlock.TextProperty, new Binding("ApacheStatusText"));
        var mariaDbStatus = new TextBlock { Foreground = textSecondary, FontSize = 11.5, Margin = new Thickness(0, 0, 16, 0) };
        mariaDbStatus.SetBinding(TextBlock.TextProperty, new Binding("MariaDbStatusText"));
        sbLeft.Children.Add(apacheStatus);
        sbLeft.Children.Add(mariaDbStatus);
        var phpVerTxt = new TextBlock { Foreground = textPrimary, FontWeight = FontWeights.SemiBold, FontSize = 11.5 };
        phpVerTxt.SetBinding(TextBlock.TextProperty, new Binding("PhpVersionDisplay"));
        sbLeft.Children.Add(phpVerTxt);

        var sbRight = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
        var gitBrTxt = new TextBlock { Foreground = textSecondary, FontSize = 11.5, Margin = new Thickness(0, 0, 16, 0) };
        gitBrTxt.SetBinding(TextBlock.TextProperty, new Binding("GitBranchDisplay"));
        var curTxt = new TextBlock { Foreground = textSecondary, FontSize = 11.5, Margin = new Thickness(0, 0, 16, 0) };
        curTxt.SetBinding(TextBlock.TextProperty, new Binding("CursorPositionText"));
        sbRight.Children.Add(gitBrTxt); sbRight.Children.Add(curTxt);
        sbRight.Children.Add(new TextBlock { Text = "UTF-8", Foreground = textSecondary, FontSize = 11.5 });

        sbGrid.Children.Add(sbLeft); sbGrid.Children.Add(sbRight);
        var sbBorder = new Border { Background = bgDeep, BorderBrush = borderBrush, BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(12, 0, 12, 0), Child = sbGrid };
        Grid.SetRow(sbBorder, 2);
        RootGrid.Children.Add(sbBorder);
    }

    private void EnsureWebViewsInitialized()
    {
        _webViewsInitializationTask ??= InitializeWebViewsAsync();
    }

    private void ClearWebViewTemporaryFiles()
    {
        try
        {
            string webViewFolder = Path.Combine(AppPaths.RuntimeDirectory, "temp", "webview2");
            if (Directory.Exists(webViewFolder))
                Directory.Delete(webViewFolder, recursive: true);
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Не удалось очистить временные файлы WebView2.");
        }
    }

    private async Task InitializeWebViewsAsync()
    {
        try
        {
            string userDataFolder = Path.Combine(AppPaths.RuntimeDirectory, "temp", "webview2");
            Directory.CreateDirectory(userDataFolder);
            var env = await CoreWebView2Environment.CreateAsync(userDataFolder: userDataFolder);
            await _previewWebView.EnsureCoreWebView2Async(env);
            await _pmaWebView.EnsureCoreWebView2Async(env);
            await _docsWebView.EnsureCoreWebView2Async(env);

            // Тёмный HTML-placeholder вместо plain text
            _previewWebView.NavigateToString(DarkPlaceholderHtml);
            _pmaWebView.NavigateToString(DarkPlaceholderHtml);

            string docsIndex = Path.Combine(AppPaths.DocsDirectory, "index.html");
            if (File.Exists(docsIndex)) _docsWebView.Source = new Uri(docsIndex);

            _viewModel.NavigatePreviewRequested += url =>
            {
                if (_previewWebView.CoreWebView2 != null && Uri.TryCreate(url, UriKind.Absolute, out _))
                    _previewWebView.CoreWebView2.Navigate(url);
            };
            _viewModel.NavigatePhpMyAdminRequested += url =>
            {
                if (_pmaWebView.CoreWebView2 != null && Uri.TryCreate(url, UriKind.Absolute, out _))
                    _pmaWebView.CoreWebView2.Navigate(url);
            };

            if (_viewModel.IsApacheRunning)
            {
                _previewWebView.CoreWebView2?.Navigate(_viewModel.PreviewUrl);
                _pmaWebView.CoreWebView2?.Navigate(_viewModel.PhpMyAdminUrl);
            }
        }
        catch (Exception ex)
        {
            Log.Error(ex, "[WebView2] Не удалось инициализировать встроенные панели браузера.");

            string errorHtml = DarkPlaceholderHtml
                .Replace("Локальный сервер остановлен", "Не удалось открыть встроенную панель")
                .Replace(
                    "Запустите Apache на вкладке <strong>Сервер</strong>, чтобы увидеть предварительный просмотр вашего проекта.",
                    "Проверьте установленность WebView2 Runtime и журнал ide.log.")
                .Replace(
                    "Нажмите <strong>▶ Запустить всё</strong> на панели управления сервером",
                    "Подробности ошибки записаны в logs\\ide.log");

            _previewWebView.NavigateToString(errorHtml);
            _pmaWebView.NavigateToString(errorHtml);
            _docsWebView.NavigateToString(errorHtml);
        }
    }

    private void ApplyEditorSettings()
    {
        var s = _viewModel.Settings;
        _codeEditor.FontFamily = new FontFamily(s.EditorFontFamily);
        _codeEditor.FontSize = s.EditorFontSize;
        _codeEditor.WordWrap = s.WordWrap;
        _codeEditor.ShowLineNumbers = s.ShowLineNumbers;
        _codeEditor.Options.ConvertTabsToSpaces = s.ConvertTabsToSpaces;
        _codeEditor.Options.IndentationSize = s.TabSize;
        _codeEditor.Options.HighlightCurrentLine = s.HighlightCurrentLine;
    }

    private void ConfigureCodeEditor()
    {
        _codeEditor.Options.EnableHyperlinks = false;
        _codeEditor.Options.EnableEmailHyperlinks = false;
        ApplyEditorSettings();
        _codeEditor.TextArea.TextView.CurrentLineBackground = new SolidColorBrush(Color.FromArgb(40, 56, 139, 253));
        _codeEditor.TextArea.TextView.CurrentLineBorder = new Pen(new SolidColorBrush(Color.FromArgb(60, 56, 139, 253)), 1);
    }

    private void BindEditorEvents()
    {
        _viewModel.FileOpened += (filePath, content) =>
        {
            _isLoadingTabText = true;
            _codeEditor.Text = content;
            _isLoadingTabText = false;

            if (string.IsNullOrEmpty(filePath)) { _codeEditor.SyntaxHighlighting = null; return; }

            var def = HighlightingManager.Instance.GetDefinitionByExtension(Path.GetExtension(filePath));
            if (def != null)
            {
                foreach (var color in def.NamedHighlightingColors)
                {
                    string name = color.Name.ToLowerInvariant();
                    if (name.Contains("string") || name.Contains("char")) color.Foreground = new SimpleHighlightingBrush(Color.FromRgb(165, 214, 255));
                    else if (name.Contains("keyword") || name.Contains("modifier") || name.Contains("statement")) color.Foreground = new SimpleHighlightingBrush(Color.FromRgb(255, 123, 114));
                    else if (name.Contains("comment")) color.Foreground = new SimpleHighlightingBrush(Color.FromRgb(139, 148, 158));
                    else if (name.Contains("number") || name.Contains("digit") || name.Contains("bool")) color.Foreground = new SimpleHighlightingBrush(Color.FromRgb(121, 192, 255));
                    else if (name.Contains("method") || name.Contains("function")) color.Foreground = new SimpleHighlightingBrush(Color.FromRgb(210, 168, 255));
                    else if (name.Contains("var")) color.Foreground = new SimpleHighlightingBrush(Color.FromRgb(255, 166, 87));
                }
            }
            _codeEditor.SyntaxHighlighting = def;
            _codeTab.IsSelected = true;
        };

        _viewModel.RequestEditorText += () => _codeEditor.Text;
        _viewModel.EditorSettingsChanged += ApplyEditorSettings;

        _codeEditor.TextChanged += (senderObj, eventArgs) =>
        {
            if (!_isLoadingTabText && _viewModel.SelectedTab != null)
            {
                _viewModel.SelectedTab.Content = _codeEditor.Text;
                _viewModel.SelectedTab.IsModified = true;
            }
        };

        _codeEditor.TextArea.Caret.PositionChanged += (senderObj, eventArgs) =>
        {
            var loc = _codeEditor.TextArea.Caret.Location;
            _viewModel.CursorPositionText = $"Ln {loc.Line}, Col {loc.Column}";
        };
    }

    private void Window_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.S && Keyboard.Modifiers == ModifierKeys.Control)
        {
            _viewModel.SaveActiveFileCommand.Execute(null);
            e.Handled = true;
        }
    }

    private bool _isClosingConfirmed;
    private bool _isClosingInProgress;

    protected override async void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        if (_isClosingConfirmed)
        {
            base.OnClosing(e);
            return;
        }

        if (!_isClosingInProgress)
        {
            e.Cancel = true;

            if (!_viewModel.ConfirmDiscardOrSaveChanges(_viewModel.OpenTabs))
                return;

            _isClosingInProgress = true;
            IsEnabled = false;
            SaveWindowSettings();

            if (_viewModel.Settings.ClearTemporaryFilesOnExit)
                ClearWebViewTemporaryFiles();

            await (_viewModel.Settings.StopServersOnExit
                ? _viewModel.DisposeAsync()
                : _viewModel.ShutdownWithoutStoppingServersAsync());

            _isClosingConfirmed = true;
            await Dispatcher.InvokeAsync(() => Close(), System.Windows.Threading.DispatcherPriority.ContextIdle);
        }
        else
        {
            e.Cancel = true;
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        _viewModel.Dispose();
        base.OnClosed(e);
    }

    private void RestoreWindowSettings()
    {
        var settings = _viewModel.Settings;
        if (!settings.RestoreWindowLayout)
            return;

        Width = settings.WindowWidth > 0 ? settings.WindowWidth : 1440;
        Height = settings.WindowHeight > 0 ? settings.WindowHeight : 860;
        if (settings.WindowLeft >= 0 && settings.WindowTop >= 0)
        {
            Left = settings.WindowLeft;
            Top = settings.WindowTop;
        }
        if (settings.WindowMaximized)
            WindowState = WindowState.Maximized;
        if (settings.StartMinimized)
            WindowState = WindowState.Minimized;
    }

    private void SaveWindowSettings()
    {
        var settings = _viewModel.Settings;
        if (!settings.RestoreWindowLayout)
            return;

        settings.WindowMaximized = WindowState == WindowState.Maximized;
        if (WindowState == WindowState.Normal)
        {
            settings.WindowLeft = RestoreBounds.Left;
            settings.WindowTop = RestoreBounds.Top;
            settings.WindowWidth = RestoreBounds.Width;
            settings.WindowHeight = RestoreBounds.Height;
        }
        settings.Save();
    }

    private void UpdateWindowBounds()
    {
        if (WindowState == WindowState.Maximized)
        {
            MaxHeight = SystemParameters.MaximizedPrimaryScreenHeight;
            RootGrid.Margin = new Thickness(7);
            if (_maxBtn != null) _maxBtn.Content = "❐";
        }
        else
        {
            MaxHeight = double.PositiveInfinity;
            RootGrid.Margin = new Thickness(0);
            if (_maxBtn != null) _maxBtn.Content = "□";
        }
    }

    private static T? FindVisualParent<T>(DependencyObject? source) where T : DependencyObject
    {
        while (source != null)
        {
            if (source is T result) return result;
            source = VisualTreeHelper.GetParent(source);
        }
        return null;
    }

    private ContextMenu BuildFileContextMenu(FileTreeItem item)
    {
        var menu = new ContextMenu();

        if (!item.IsDirectory)
        {
            menu.Items.Add(new MenuItem { Header = "Открыть", Command = new RelayCommand(() => _viewModel.OpenFile(item.FullPath)) });
            menu.Items.Add(new Separator());
        }

        menu.Items.Add(new MenuItem { Header = "Открыть в проводнике", Command = new RelayCommand(() => RevealInExplorer(item.FullPath)) });
        menu.Items.Add(new MenuItem { Header = "Копировать путь", Command = new RelayCommand(() => Clipboard.SetText(item.FullPath)) });

        if (item.IsDirectory)
        {
            menu.Items.Add(new Separator());
            menu.Items.Add(new MenuItem { Header = "Новый файл", Command = new RelayCommand(() => CreateFileIn(item.FullPath)) });
            menu.Items.Add(new MenuItem { Header = "Новая папка", Command = new RelayCommand(() => CreateFolderIn(item.FullPath)) });
            menu.Items.Add(new MenuItem { Header = "Вставить", Command = new RelayCommand(() => PasteTo(item.FullPath)) });
        }
        else
        {
            menu.Items.Add(new MenuItem { Header = "Копировать", Command = new RelayCommand(() => SetClipboard(item.FullPath, false)) });
            menu.Items.Add(new MenuItem { Header = "Вырезать", Command = new RelayCommand(() => SetClipboard(item.FullPath, true)) });
        }

        menu.Items.Add(new Separator());
        menu.Items.Add(new MenuItem { Header = "Переименовать", Command = new RelayCommand(() => RenameItem(item)) });
        menu.Items.Add(new MenuItem { Header = "Удалить", Command = new RelayCommand(() => DeleteItem(item)) });
        return menu;
    }

    private ContextMenu BuildEmptyContextMenu()
    {
        string projectRoot = _viewModel.CurrentProject.RootPath;
        var menu = new ContextMenu();
        menu.Items.Add(new MenuItem { Header = "Новый файл", Command = new RelayCommand(() => CreateFileIn(projectRoot)) });
        menu.Items.Add(new MenuItem { Header = "Новая папка", Command = new RelayCommand(() => CreateFolderIn(projectRoot)) });
        menu.Items.Add(new Separator());
        menu.Items.Add(new MenuItem { Header = "Вставить", Command = new RelayCommand(() => PasteTo(projectRoot)) });
        menu.Items.Add(new Separator());
        menu.Items.Add(new MenuItem { Header = "Открыть папку проекта", Command = new RelayCommand(() => RevealInExplorer(projectRoot)) });
        menu.Items.Add(new MenuItem { Header = "Обновить проводник", Command = new RelayCommand(_viewModel.RefreshFileTree) });
        return menu;
    }

    private void SetClipboard(string path, bool isCut)
    {
        _clipboardSourcePath = path;
        _clipboardIsCut = isCut;
    }

    private void RevealInExplorer(string path)
    {
        if (Directory.Exists(path))
            Process.Start(new ProcessStartInfo { FileName = path, UseShellExecute = true });
        else if (File.Exists(path))
            Process.Start(new ProcessStartInfo { FileName = "explorer.exe", Arguments = $"/select,{path}", UseShellExecute = true });
    }

    private void CreateFileIn(string directory)
    {
        string? name = PromptForName("Новый файл", "filename.php");
        if (string.IsNullOrWhiteSpace(name) || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) return;

        string path = Path.Combine(directory, name);
        if (File.Exists(path) || Directory.Exists(path))
        {
            MessageBox.Show("Такой файл или папка уже существует.", "Проводник", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        File.WriteAllText(path, string.Empty, new System.Text.UTF8Encoding(false));
        _viewModel.RefreshFileTree();
        _viewModel.OpenFile(path);
    }

    private void CreateFolderIn(string directory)
    {
        string? name = PromptForName("Новая папка", "Новая папка");
        if (string.IsNullOrWhiteSpace(name) || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) return;

        string path = Path.Combine(directory, name);
        if (Directory.Exists(path) || File.Exists(path))
        {
            MessageBox.Show("Такой файл или папка уже существует.", "Проводник", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        Directory.CreateDirectory(path);
        _viewModel.RefreshFileTree();
    }

    private void RenameItem(FileTreeItem item)
    {
        if (item.FullPath.Equals(_viewModel.CurrentProject.RootPath, StringComparison.OrdinalIgnoreCase))
            return;

        string? name = PromptForName("Переименовать", item.Name);
        if (string.IsNullOrWhiteSpace(name) || name == item.Name || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) return;

        string destination = Path.Combine(Path.GetDirectoryName(item.FullPath)!, name);
        if (File.Exists(destination) || Directory.Exists(destination))
        {
            MessageBox.Show("Такое имя уже занято.", "Проводник", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (item.IsDirectory) Directory.Move(item.FullPath, destination);
        else
        {
            var openTab = _viewModel.OpenTabs.FirstOrDefault(tab => tab.FilePath.Equals(item.FullPath, StringComparison.OrdinalIgnoreCase));
            if (openTab?.IsModified == true)
            {
                var result = MessageBox.Show("Файл содержит несохранённые изменения. Переименовать его?", "Проводник", MessageBoxButton.YesNo, MessageBoxImage.Question);
                if (result != MessageBoxResult.Yes) return;
            }
            File.Move(item.FullPath, destination);
            if (openTab != null)
            {
                _viewModel.CloseTabCommand.Execute(openTab);
                _viewModel.OpenFile(destination);
            }
        }
        _viewModel.RefreshFileTree();
    }

    private void DeleteItem(FileTreeItem item)
    {
        if (item.FullPath.Equals(_viewModel.CurrentProject.RootPath, StringComparison.OrdinalIgnoreCase))
            return;

        var result = MessageBox.Show($"Удалить \"{item.Name}\"?", "Проводник", MessageBoxButton.YesNo, MessageBoxImage.Warning);
        if (result != MessageBoxResult.Yes) return;

        if (item.IsDirectory) Directory.Delete(item.FullPath, recursive: true);
        else
        {
            var openTab = _viewModel.OpenTabs.FirstOrDefault(tab => tab.FilePath.Equals(item.FullPath, StringComparison.OrdinalIgnoreCase));
            if (openTab != null) _viewModel.CloseTabCommand.Execute(openTab);
            if (File.Exists(item.FullPath)) File.Delete(item.FullPath);
        }
        _viewModel.RefreshFileTree();
    }

    private void PasteTo(string destinationDirectory)
    {
        if (string.IsNullOrEmpty(_clipboardSourcePath) || !File.Exists(_clipboardSourcePath) && !Directory.Exists(_clipboardSourcePath)) return;

        string name = Path.GetFileName(_clipboardSourcePath.TrimEnd(Path.DirectorySeparatorChar));
        string destination = Path.Combine(destinationDirectory, name);
        if (destination.Equals(_clipboardSourcePath, StringComparison.OrdinalIgnoreCase)) return;

        if (_clipboardIsCut)
        {
            if (File.Exists(destination) || Directory.Exists(destination))
                return;
            if (Directory.Exists(_clipboardSourcePath)) Directory.Move(_clipboardSourcePath, destination);
            else File.Move(_clipboardSourcePath, destination);
            _clipboardSourcePath = null;
        }
        else
        {
            if (Directory.Exists(_clipboardSourcePath)) CopyDirectory(_clipboardSourcePath, destination);
            else
            {
                if (File.Exists(destination))
                    destination = GetUniqueDestination(destination);
                File.Copy(_clipboardSourcePath, destination);
            }
        }
        _viewModel.RefreshFileTree();
    }

    private static string GetUniqueDestination(string destination)
    {
        string directory = Path.GetDirectoryName(destination)!;
        string name = Path.GetFileNameWithoutExtension(destination);
        string extension = Path.GetExtension(destination);
        int index = 1;
        string candidate;
        do
        {
            candidate = Path.Combine(directory, $"{name} - Copy {index}{extension}");
            index++;
        } while (File.Exists(candidate));
        return candidate;
    }

    private static void CopyDirectory(string source, string destination)
    {
        if (Directory.Exists(destination)) destination = GetUniqueDirectory(destination);
        Directory.CreateDirectory(destination);
        foreach (string file in Directory.GetFiles(source))
            File.Copy(file, Path.Combine(destination, Path.GetFileName(file)), true);
        foreach (string directory in Directory.GetDirectories(source))
            CopyDirectory(directory, Path.Combine(destination, Path.GetFileName(directory)));
    }

    private static string GetUniqueDirectory(string destination)
    {
        int index = 1;
        string candidate;
        do
        {
            candidate = destination + $" - Copy {index}";
            index++;
        } while (Directory.Exists(candidate));
        return candidate;
    }

    private string? PromptForName(string title, string defaultText)
    {
        var input = new TextBox { Text = defaultText, Height = 32, Margin = new Thickness(0, 0, 0, 12), Padding = new Thickness(8, 5, 8, 5) };
        var ok = new Button { Content = "OK", Width = 90, Height = 32, IsDefault = true, Background = BrushFromHex("#E63946"), Foreground = Brushes.White, BorderThickness = new Thickness(0) };
        var cancel = new Button { Content = "Отмена", Width = 90, Height = 32, IsCancel = true, Margin = new Thickness(8, 0, 0, 0), Background = BrushFromHex("#21262D"), Foreground = Brushes.White, BorderBrush = BrushFromHex("#30363D") };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);

        var window = new Window
        {
            Title = title,
            Owner = this,
            Width = 380,
            Height = 160,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ResizeMode = ResizeMode.NoResize,
            Background = BrushFromHex("#0D1117"),
            Foreground = Brushes.White,
            Content = new StackPanel { Margin = new Thickness(16), Children = { input, buttons } }
        };
        ok.Click += (_, _) => { window.DialogResult = true; };
        input.Focus();
        input.SelectAll();
        return window.ShowDialog() == true ? input.Text.Trim() : null;
    }

    private void NewProject_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new NewProjectWindow { Owner = this };
        if (dialog.ShowDialog() == true)
            _viewModel.CreateNewProject(dialog.ProjectName, dialog.PhpVersion, dialog.UseMvcTemplate);
    }
}