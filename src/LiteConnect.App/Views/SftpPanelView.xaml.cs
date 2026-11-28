using System.Windows;
using System.Windows.Input;
using LiteConnect.App.ViewModels;
using LiteConnect.Protocols.Ssh;

namespace LiteConnect.App.Views;

/// <summary>
/// Interaction logic for <see cref="SftpPanelView"/>.
/// Handles double-click navigation/download and drag-and-drop file uploads.
/// </summary>
public partial class SftpPanelView : System.Windows.Controls.UserControl
{
    public SftpPanelView()
    {
        InitializeComponent();
    }

    private async void FileListView_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (DataContext is SftpPanelViewModel vm && FileListView.SelectedItem is SftpFileItem item)
        {
            await vm.OpenItemAsync(item);
        }
    }

    private void SftpPanel_DragOver(object sender, System.Windows.DragEventArgs e)
    {
        if (e.Data.GetDataPresent(System.Windows.DataFormats.FileDrop))
        {
            e.Effects = System.Windows.DragDropEffects.Copy;
            e.Handled = true;
        }
        else
        {
            e.Effects = System.Windows.DragDropEffects.None;
        }
    }

    private async void SftpPanel_Drop(object sender, System.Windows.DragEventArgs e)
    {
        if (DataContext is SftpPanelViewModel vm &&
            e.Data.GetDataPresent(System.Windows.DataFormats.FileDrop) &&
            e.Data.GetData(System.Windows.DataFormats.FileDrop) is string[] files)
        {
            await vm.UploadFilePathsAsync(files);
        }
    }
}
