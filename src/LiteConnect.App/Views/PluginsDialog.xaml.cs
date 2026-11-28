using System.Windows;
using LiteConnect.Core.Services;

namespace LiteConnect.App.Views;

public partial class PluginsDialog : Window
{
    private readonly PluginLoader _loader;

    public PluginsDialog(PluginLoader loader)
    {
        InitializeComponent();
        _loader = loader ?? throw new ArgumentNullException(nameof(loader));
        TxtPluginsDir.Text = $"Plugins folder: {_loader.PluginsDirectory}";
        RefreshList();
    }

    private void RefreshList()
    {
        LstPlugins.ItemsSource = null;
        LstPlugins.ItemsSource = _loader.LoadedPlugins;
    }

    private void BtnReload_Click(object sender, RoutedEventArgs e)
    {
        _loader.DiscoverAndLoad();
        RefreshList();
    }

    private void BtnClose_Click(object sender, RoutedEventArgs e) => Close();
}
