using System.Windows;
using System.Windows.Controls;
using LiteConnect.App.ViewModels;

namespace LiteConnect.App.Views;

/// <summary>
/// Interaction logic for <see cref="TelnetTabView"/>.
/// </summary>
public partial class TelnetTabView : System.Windows.Controls.UserControl
{
    public TelnetTabView()
    {
        InitializeComponent();
    }

    private void TelnetTabView_DataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        TerminalHostContainer.Child = null;
        if (e.NewValue is TelnetSessionViewModel vm)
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

    private void TelnetTabView_Unloaded(object sender, RoutedEventArgs e)
        => TerminalHostContainer.Child = null;
}
