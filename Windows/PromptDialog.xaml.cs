using System.Windows;
using System.Windows.Input;

namespace FoldDesktop.Windows;

/// <summary>单行输入对话框（重命名等）。</summary>
public partial class PromptDialog : Window
{
    private PromptDialog(string title, string initial)
    {
        InitializeComponent();
        Title = title;
        InputBox.Text = initial;
        InputBox.SelectAll();
    }

    public static string? Show(string title, string initial, Window? owner = null)
    {
        var dlg = new PromptDialog(title, initial);
        if (owner != null)
        {
            dlg.Owner = owner;
            dlg.WindowStartupLocation = WindowStartupLocation.CenterOwner;
        }
        else
        {
            dlg.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        }
        return dlg.ShowDialog() == true ? dlg.InputBox.Text : null;
    }

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = true;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
    }

    private void Window_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) { DialogResult = true; e.Handled = true; }
        if (e.Key == Key.Escape) { DialogResult = false; e.Handled = true; }
    }
}
