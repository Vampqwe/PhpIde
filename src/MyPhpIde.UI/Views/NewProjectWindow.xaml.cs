using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;

namespace MyPhpIde.UI.Views;

public partial class NewProjectWindow : Window
{
    public string ProjectName { get; private set; } = string.Empty;
    public string PhpVersion { get; private set; } = "8.4";
    public bool UseMvcTemplate { get; private set; }

    public NewProjectWindow()
    {
        InitializeComponent();
        ProjectNameBox.Focus();
        ProjectNameBox.SelectAll();
    }

    private void Create_Click(object sender, RoutedEventArgs e)
    {
        string rawName = ProjectNameBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(rawName) || !Regex.IsMatch(rawName, "^[a-zA-Z0-9_-]+$"))
        {
            MessageBox.Show("Введите корректное имя проекта (только латинские буквы, цифры, _ и -).", "Ошибка", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        ProjectName = rawName;
        PhpVersion = (PhpVersionBox.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "8.4";
        UseMvcTemplate = TemplateBox.SelectedIndex == 1;

        DialogResult = true;
        Close();
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }
}
