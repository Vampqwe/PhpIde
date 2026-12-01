using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;

namespace MyPhpIde.UI.Views;

public partial class SettingsView : UserControl
{
    public SettingsView()
    {
        InitializeComponent();
        BuildSettingsUi();
    }

    private static Brush B(string hex) => (Brush)new BrushConverter().ConvertFromString(hex)!;

    private static TextBlock Lbl(string text) => new() { Text = text, Foreground = B("#8B949E"), FontSize = 12, Margin = new Thickness(0, 0, 0, 6) };

    private static TextBox Box(string path, double bottom = 14)
    {
        var tb = new TextBox { Height = 30, Background = B("#161B22"), Foreground = B("#E6EDF3"), BorderBrush = B("#30363D"), Padding = new Thickness(8, 4, 8, 4), Margin = new Thickness(0, 0, 0, bottom) };
        tb.SetBinding(TextBox.TextProperty, new Binding(path) { UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged });
        return tb;
    }

    private static CheckBox Chk(string text, string path)
    {
        var cb = new CheckBox { Content = text, Foreground = B("#E6EDF3"), Margin = new Thickness(0, 0, 0, 10) };
        cb.SetBinding(ToggleButton.IsCheckedProperty, new Binding(path));
        return cb;
    }

    private static Style CreateDarkTabItemStyle()
    {
        var style = new Style(typeof(TabItem));
        style.Setters.Add(new Setter(ForegroundProperty, B("#8B949E")));
        style.Setters.Add(new Setter(BackgroundProperty, Brushes.Transparent));
        style.Setters.Add(new Setter(CursorProperty, Cursors.Hand));

        var borderFactory = new FrameworkElementFactory(typeof(Border), "Bd");
        borderFactory.SetValue(Border.BackgroundProperty, Brushes.Transparent);
        borderFactory.SetValue(Border.BorderThicknessProperty, new Thickness(2, 0, 0, 0));
        borderFactory.SetValue(Border.BorderBrushProperty, Brushes.Transparent);
        borderFactory.SetValue(Border.PaddingProperty, new Thickness(14, 9, 14, 9));
        borderFactory.SetValue(Border.MarginProperty, new Thickness(0, 0, 0, 4));

        var contentFactory = new FrameworkElementFactory(typeof(ContentPresenter));
        contentFactory.SetValue(ContentPresenter.ContentSourceProperty, "Header");
        contentFactory.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Left);
        borderFactory.AppendChild(contentFactory);

        var template = new ControlTemplate(typeof(TabItem)) { VisualTree = borderFactory };

        var hoverTrigger = new Trigger { Property = IsMouseOverProperty, Value = true };
        hoverTrigger.Setters.Add(new Setter(Border.BackgroundProperty, B("#161B22"), "Bd"));
        hoverTrigger.Setters.Add(new Setter(ForegroundProperty, B("#E6EDF3")));

        var selectedTrigger = new Trigger { Property = TabItem.IsSelectedProperty, Value = true };
        selectedTrigger.Setters.Add(new Setter(Border.BackgroundProperty, B("#161B22"), "Bd"));
        selectedTrigger.Setters.Add(new Setter(Border.BorderBrushProperty, B("#E63946"), "Bd"));
        selectedTrigger.Setters.Add(new Setter(ForegroundProperty, Brushes.White));
        selectedTrigger.Setters.Add(new Setter(FontWeightProperty, FontWeights.SemiBold));

        template.Triggers.Add(hoverTrigger);
        template.Triggers.Add(selectedTrigger);
        style.Setters.Add(new Setter(TemplateProperty, template));
        return style;
    }

    private void BuildSettingsUi()
    {
        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(56) });

        var tabs = new TabControl { TabStripPlacement = Dock.Left, Background = B("#0D1117"), BorderThickness = new Thickness(0), Margin = new Thickness(16) };
        tabs.Resources.Add(typeof(TabItem), CreateDarkTabItemStyle());

        // 1. Редактор
        var s1 = new StackPanel { MaxWidth = 540, HorizontalAlignment = HorizontalAlignment.Left };
        s1.Children.Add(new TextBlock { Text = "Параметры редактора AvalonEdit", FontSize = 16, FontWeight = FontWeights.SemiBold, Foreground = B("#E6EDF3"), Margin = new Thickness(0, 0, 0, 16) });
        s1.Children.Add(Lbl("Шрифт кода:"));
        var cbFont = new ComboBox { Height = 30, Margin = new Thickness(0, 0, 0, 14) };
        cbFont.SetBinding(ItemsControl.ItemsSourceProperty, new Binding("AvailableFonts"));
        cbFont.SetBinding(Selector.SelectedItemProperty, new Binding("Settings.EditorFontFamily"));
        s1.Children.Add(cbFont);
        s1.Children.Add(Lbl("Размер шрифта:"));
        s1.Children.Add(Box("Settings.EditorFontSize"));
        s1.Children.Add(Lbl("Размер табуляции (пробелы):"));
        s1.Children.Add(Box("Settings.TabSize"));
        s1.Children.Add(Chk("Заменять табуляцию пробелами", "Settings.ConvertTabsToSpaces"));
        s1.Children.Add(Chk("Переносить длинные строки (Word Wrap)", "Settings.WordWrap"));
        s1.Children.Add(Chk("Отображать номера строк", "Settings.ShowLineNumbers"));
        s1.Children.Add(Chk("Подсвечивать текущую строку", "Settings.HighlightCurrentLine"));
        s1.Children.Add(Chk("Автоматически сохранять изменённые файлы", "Settings.AutoSave"));
        s1.Children.Add(Lbl("Интервал автосохранения (секунды):"));
        s1.Children.Add(Box("Settings.AutoSaveIntervalSeconds"));
        tabs.Items.Add(new TabItem { Header = "Редактор кода", Content = new ScrollViewer { Padding = new Thickness(16, 8, 16, 8), Content = s1 } });

        // 2. PHP и Проект
        var s2 = new StackPanel { MaxWidth = 540, HorizontalAlignment = HorizontalAlignment.Left };
        s2.Children.Add(new TextBlock { Text = "Настройки PHP и проекта (php.ini)", FontSize = 16, FontWeight = FontWeights.SemiBold, Foreground = B("#E6EDF3"), Margin = new Thickness(0, 0, 0, 16) });
        s2.Children.Add(Lbl("Корневая директория сайта (DocumentRoot):"));
        s2.Children.Add(Box("CurrentProject.DocumentRoot"));
        s2.Children.Add(Lbl("Лимит памяти (memory_limit):"));
        var cbMem = new ComboBox { Height = 30, Margin = new Thickness(0, 0, 0, 14) };
        cbMem.SetBinding(ItemsControl.ItemsSourceProperty, new Binding("AvailableMemoryLimits"));
        cbMem.SetBinding(Selector.SelectedItemProperty, new Binding("CurrentProject.MemoryLimit"));
        s2.Children.Add(cbMem);
        s2.Children.Add(Lbl("Макс. загрузка (upload_max_filesize):"));
        var cbUp = new ComboBox { Height = 30, Margin = new Thickness(0, 0, 0, 14) };
        cbUp.SetBinding(ItemsControl.ItemsSourceProperty, new Binding("AvailableUploadSizes"));
        cbUp.SetBinding(Selector.SelectedItemProperty, new Binding("CurrentProject.UploadMaxFilesize"));
        s2.Children.Add(cbUp);
        s2.Children.Add(Lbl("Часовой пояс (date.timezone):"));
        s2.Children.Add(Box("CurrentProject.Timezone"));
        s2.Children.Add(Chk("Включить расширение Xdebug 3 (порт 9003)", "CurrentProject.XdebugEnabled"));
        tabs.Items.Add(new TabItem { Header = "PHP и Проект", Content = new ScrollViewer { Padding = new Thickness(16, 8, 16, 8), Content = s2 } });

        // 3. Git / GitHub
        var s3 = new StackPanel { MaxWidth = 540, HorizontalAlignment = HorizontalAlignment.Left };
        s3.Children.Add(new TextBlock { Text = "Профиль автора и авторизация GitHub", FontSize = 16, FontWeight = FontWeights.SemiBold, Foreground = B("#E6EDF3"), Margin = new Thickness(0, 0, 0, 16) });
        s3.Children.Add(Lbl("Имя пользователя (git user.name):"));
        s3.Children.Add(Box("Settings.GitUserName"));
        s3.Children.Add(Lbl("Email автора (git user.email):"));
        s3.Children.Add(Box("Settings.GitUserEmail"));
        s3.Children.Add(Lbl("GitHub Personal Access Token (PAT):"));
        var patBox = new PasswordBox { Height = 30, Background = B("#161B22"), Foreground = B("#E6EDF3"), BorderBrush = B("#30363D"), Padding = new Thickness(8, 4, 8, 4) };
        patBox.Loaded += (sender, args) => { if (DataContext is ViewModels.MainViewModel vm && patBox.Password != vm.GitToken) patBox.Password = vm.GitToken; };
        patBox.PasswordChanged += (sender, args) => { if (DataContext is ViewModels.MainViewModel vm) vm.GitToken = patBox.Password; };
        s3.Children.Add(patBox);
        tabs.Items.Add(new TabItem { Header = "Git / GitHub", Content = new ScrollViewer { Padding = new Thickness(16, 8, 16, 8), Content = s3 } });

        // 4. Запуск IDE и серверов
        var s4 = new StackPanel { MaxWidth = 540, HorizontalAlignment = HorizontalAlignment.Left };
        s4.Children.Add(new TextBlock { Text = "Поведение и директории V-engine", FontSize = 16, FontWeight = FontWeights.SemiBold, Foreground = B("#E6EDF3"), Margin = new Thickness(0, 0, 0, 16) });
        s4.Children.Add(Chk("Запускать Apache и MariaDB при открытии IDE", "Settings.AutoStartServers"));
        s4.Children.Add(Chk("Запускать IDE свёрнутой", "Settings.StartMinimized"));
        s4.Children.Add(Chk("Останавливать серверы при закрытии IDE", "Settings.StopServersOnExit"));
        s4.Children.Add(Chk("Открывать последний проект", "Settings.RestoreLastProject"));
        s4.Children.Add(Chk("Автоматически перезапускать серверы при переключении проекта", "Settings.RestartServersOnProjectSwitch"));
        s4.Children.Add(Lbl("Быстрый доступ к папкам окружения:"));
        var dirBtns = new StackPanel { Orientation = Orientation.Horizontal };
        var bLogs = new Button { Content = "Открыть папку Logs", Background = B("#21262D"), Foreground = B("#E6EDF3"), BorderBrush = B("#30363D"), Padding = new Thickness(14, 6, 14, 6), Margin = new Thickness(0, 0, 10, 0), Cursor = Cursors.Hand };
        bLogs.SetBinding(ButtonBase.CommandProperty, new Binding("OpenLogsFolderCommand"));
        var bRun = new Button { Content = "Открыть папку Runtime", Background = B("#21262D"), Foreground = B("#E6EDF3"), BorderBrush = B("#30363D"), Padding = new Thickness(14, 6, 14, 6), Cursor = Cursors.Hand };
        bRun.SetBinding(ButtonBase.CommandProperty, new Binding("OpenRuntimeFolderCommand"));
        dirBtns.Children.Add(bLogs); dirBtns.Children.Add(bRun);
        s4.Children.Add(dirBtns);
        tabs.Items.Add(new TabItem { Header = "Запуск IDE", Content = new ScrollViewer { Padding = new Thickness(16, 8, 16, 8), Content = s4 } });

        // 5. Окно и восстановление
        var s5 = new StackPanel { MaxWidth = 540, HorizontalAlignment = HorizontalAlignment.Left };
        s5.Children.Add(new TextBlock { Text = "Окно и состояние рабочего места", FontSize = 16, FontWeight = FontWeights.SemiBold, Foreground = B("#E6EDF3"), Margin = new Thickness(0, 0, 0, 16) });
        s5.Children.Add(Chk("Восстанавливать размер и положение окна", "Settings.RestoreWindowLayout"));
        s5.Children.Add(Lbl("Последний проект сохраняется автоматически при переключении."));
        tabs.Items.Add(new TabItem { Header = "Окно и состояние", Content = new ScrollViewer { Padding = new Thickness(16, 8, 16, 8), Content = s5 } });

        // 6. Производительность и логи
        var s6 = new StackPanel { MaxWidth = 540, HorizontalAlignment = HorizontalAlignment.Left };
        s6.Children.Add(new TextBlock { Text = "Производительность и журналы", FontSize = 16, FontWeight = FontWeights.SemiBold, Foreground = B("#E6EDF3"), Margin = new Thickness(0, 0, 0, 16) });
        s6.Children.Add(Lbl("Задержка проверки PHP перед запуском линтера (мс):"));
        s6.Children.Add(Box("Settings.LinterDelayMilliseconds"));
        s6.Children.Add(Lbl("Максимум строк в панели OUTPUT:"));
        s6.Children.Add(Box("Settings.MaxOutputLines"));
        s6.Children.Add(Chk("Очищать временные файлы WebView при выходе", "Settings.ClearTemporaryFilesOnExit"));
        tabs.Items.Add(new TabItem { Header = "Логи и производительность", Content = new ScrollViewer { Padding = new Thickness(16, 8, 16, 8), Content = s6 } });

        Grid.SetRow(tabs, 0);
        root.Children.Add(tabs);

var saveBtn = new Button { Content = "Сохранить настройки", Style = (Style)FindResource("CrimsonActionBtnStyle"), Padding = new Thickness(18, 7, 18, 7), Height = 34 };
saveBtn.SetBinding(ButtonBase.CommandProperty, new Binding("SaveAllSettingsCommand"));
var foot = new Border { Background = B("#010409"), BorderBrush = B("#30363D"), BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(20, 0, 20, 0), Child = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Children = { saveBtn } } };
Grid.SetRow(foot, 1);
root.Children.Add(foot);
Content = root;
}
}
