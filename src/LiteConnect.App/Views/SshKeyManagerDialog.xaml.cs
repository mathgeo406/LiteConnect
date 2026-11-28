using System.IO;
using System.Windows;
using System.Windows.Controls;
using LiteConnect.Core.Services;

namespace LiteConnect.App.Views;

public partial class SshKeyManagerDialog : Window
{
    private GeneratedSshKeyPair? _current;

    public SshKeyManagerDialog()
    {
        InitializeComponent();
        TxtComment.Text = $"liteconnect@{Environment.MachineName}";
    }

    private void CboAlgorithm_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (CboKeySize is null) return;
        string alg = (CboAlgorithm.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "RSA";
        CboKeySize.Items.Clear();
        if (alg == "ECDSA")
        {
            CboKeySize.Items.Add(new ComboBoxItem { Content = "256" });
            CboKeySize.Items.Add(new ComboBoxItem { Content = "384" });
            CboKeySize.Items.Add(new ComboBoxItem { Content = "521" });
            CboKeySize.SelectedIndex = 0;
        }
        else
        {
            CboKeySize.Items.Add(new ComboBoxItem { Content = "2048" });
            CboKeySize.Items.Add(new ComboBoxItem { Content = "4096" });
            CboKeySize.SelectedIndex = 1;
        }
    }

    private void BtnGenerate_Click(object sender, RoutedEventArgs e)
    {
        string alg = (CboAlgorithm.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "RSA";
        int bits = int.TryParse((CboKeySize.SelectedItem as ComboBoxItem)?.Content?.ToString(), out int b) ? b : 4096;

        _current = SshKeyService.GenerateKeyPair(alg, bits, PwdPassphrase.Password, TxtComment.Text);
        TxtPublicKey.Text = _current.PublicKeyOpenSsh;
        TxtPrivateKey.Text = _current.PrivateKeyPem;
        TxtFingerprint.Text = $"Fingerprint ({_current.Algorithm}): {_current.Sha256Fingerprint}";
        BtnSaveKeys.IsEnabled = true;
        BtnCopyPub.IsEnabled = true;
    }

    private void BtnSave_Click(object sender, RoutedEventArgs e)
    {
        if (_current is null) return;

        var dlg = new Microsoft.Win32.SaveFileDialog
        {
            Title = "Save Private Key",
            FileName = "id_liteconnect",
            Filter = "PEM Private Key (*.pem)|*.pem|All Files (*.*)|*.*"
        };

        if (dlg.ShowDialog() == true && !string.IsNullOrWhiteSpace(dlg.FileName))
        {
            File.WriteAllText(dlg.FileName, _current.PrivateKeyPem);
            File.WriteAllText(dlg.FileName + ".pub", _current.PublicKeyOpenSsh + Environment.NewLine);
            System.Windows.MessageBox.Show(
                $"Saved:\n{dlg.FileName}\n{dlg.FileName}.pub",
                "SSH Key Saved",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
        }
    }

    private void BtnCopyPub_Click(object sender, RoutedEventArgs e)
    {
        if (_current is not null)
            System.Windows.Clipboard.SetText(_current.PublicKeyOpenSsh);
    }

    private void BtnClose_Click(object sender, RoutedEventArgs e) => Close();
}
