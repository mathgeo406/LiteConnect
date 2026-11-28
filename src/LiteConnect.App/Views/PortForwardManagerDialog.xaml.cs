using System.Windows;
using System.Windows.Controls;
using LiteConnect.Core.Models;
using LiteConnect.Protocols.Ssh;

namespace LiteConnect.App.Views;

/// <summary>
/// Dialog to inspect, start, and stop live SSH port forwarding rules on an active <see cref="SshSession"/>.
/// </summary>
public partial class PortForwardManagerDialog : Window
{
    private readonly SshSession _session;

    public PortForwardManagerDialog(SshSession session)
    {
        InitializeComponent();
        _session = session ?? throw new ArgumentNullException(nameof(session));
        RefreshList();
    }

    private void RefreshList()
    {
        LstTunnels.ItemsSource = null;
        LstTunnels.ItemsSource = _session.GetActivePortForwards();
    }

    private void BtnAdd_Click(object sender, RoutedEventArgs e)
    {
        if (!int.TryParse(TxtBoundPort.Text.Trim(), out int boundPort) || boundPort is < 1 or > 65535)
        {
            System.Windows.MessageBox.Show("Please enter a valid listen port (1–65535).", "Invalid Port", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        string typeStr = (CboType.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "Local";
        var type = typeStr switch
        {
            "Remote"  => PortForwardType.Remote,
            "Dynamic" => PortForwardType.Dynamic,
            _         => PortForwardType.Local
        };

        int targetPort = 0;
        if (type != PortForwardType.Dynamic)
        {
            if (!int.TryParse(TxtTargetPort.Text.Trim(), out targetPort) || targetPort is < 1 or > 65535)
            {
                System.Windows.MessageBox.Show("Please enter a valid target port (1–65535).", "Invalid Port", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
        }

        var rule = new PortForwardRule
        {
            Type = type,
            BindAddress = string.IsNullOrWhiteSpace(TxtBindAddr.Text) ? "127.0.0.1" : TxtBindAddr.Text.Trim(),
            BoundPort = boundPort,
            TargetHost = type == PortForwardType.Dynamic ? string.Empty : TxtTargetHost.Text.Trim(),
            TargetPort = targetPort,
            Enabled = true
        };

        try
        {
            _session.AddAndStartPortForward(rule);
            RefreshList();
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show($"Failed to start tunnel:\n\n{ex.Message}", "Tunnel Error", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void BtnStop_Click(object sender, RoutedEventArgs e)
    {
        if (LstTunnels.SelectedItem is not PortForwardRule rule)
            return;

        _session.StopAndRemovePortForward(rule);
        RefreshList();
    }

    private void BtnClose_Click(object sender, RoutedEventArgs e) => Close();
}
