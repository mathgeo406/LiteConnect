using System.Windows;

namespace LiteConnect.App.Views;

/// <summary>
/// Minimal dark-themed single-line text input dialog (used for SFTP New Folder / Rename).
/// </summary>
public partial class TextPromptDialog : Window
{
    public string InputText => TxtInput.Text.Trim();

    public TextPromptDialog(string title, string prompt, string initialValue = "")
    {
        InitializeComponent();
        Title = title;
        TxtPrompt.Text = prompt;
        TxtInput.Text = initialValue;

        Loaded += (_, _) =>
        {
            TxtInput.Focus();
            TxtInput.SelectAll();
        };
    }

    private void BtnOk_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(InputText))
            return;

        DialogResult = true;
    }

    private void BtnCancel_Click(object sender, RoutedEventArgs e)
        => DialogResult = false;
}
