using System.Windows;
using System.Windows.Controls;
using LiteConnect.App.ViewModels;

namespace LiteConnect.App.Views;

/// <summary>
/// Interaction logic for <see cref="SerialTabView"/>.
/// </summary>
public partial class SerialTabView : System.Windows.Controls.UserControl
{
    public SerialTabView()
    {
        InitializeComponent();
    }

    private void SerialTabView_DataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        TerminalHostContainer.Child = null;
        if (e.NewValue is SerialSessionViewModel vm)
            AttachTerminal(vm.SessionControl);
    }

    private void AttachTerminal(FrameworkElement control)
    {
        if (control.Parent is Decorator oldDecorator && !ReferenceEquals(oldDecorator, TerminalHostContainer))
            oldDecorator.Child = null;
        else if (control.Parent is ContentControl oldContent)
            oldContent.Content = null;
        else if (control.Parent is System.Windows.Controls.Panel oldPanel)
            oldPanel.Children.Remove(control);

        TerminalHostContainer.Child = control;
    }

    private void SerialTabView_Unloaded(object sender, RoutedEventArgs e)
        => TerminalHostContainer.Child = null;
}
