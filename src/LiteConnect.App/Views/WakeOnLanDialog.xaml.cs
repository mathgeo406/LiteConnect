using System.Windows;
using LiteConnect.Core.Services;

namespace LiteConnect.App.Views;

public partial class WakeOnLanDialog : Window
{
    public WakeOnLanDialog(string? initialMac = null)
    {
        InitializeComponent();
        if (!string.IsNullOrWhiteSpace(initialMac))
            TxtMac.Text = initialMac;
        Loaded += (_, _) => TxtMac.Focus();
    }

    private async void BtnSend_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            int port = int.TryParse(TxtPort.Text.Trim(), out int p) ? p : 9;
            await WakeOnLanService.SendMagicPacketAsync(TxtMac.Text.Trim(), TxtBroadcastIp.Text.Trim(), port);
            TxtStatus.Foreground = System.Windows.Media.Brushes.LightGreen;
            TxtStatus.Text = $"Magic packet sent to {TxtMac.Text.Trim()} ({TxtBroadcastIp.Text.Trim()}:{port}).";
        }
        catch (Exception ex)
        {
            TxtStatus.Foreground = System.Windows.Media.Brushes.Salmon;
            TxtStatus.Text = ex.Message;
        }
    }

    private void BtnClose_Click(object sender, RoutedEventArgs e) => Close();
}
