using System.Windows;
using System.Windows.Controls;
using LiteConnect.App.ViewModels;

namespace LiteConnect.App.Views;

/// <summary>
/// Interaction logic for <see cref="VncTabView"/>.
/// </summary>
public partial class VncTabView : System.Windows.Controls.UserControl
{
    public VncTabView()
    {
        InitializeComponent();
    }

    private void VncTabView_DataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        VncHostContainer.Child = null;
        if (e.NewValue is VncSessionViewModel vm)
            AttachVncControl(vm.SessionControl);
    }

    private void AttachVncControl(FrameworkElement control)
    {
        if (control.Parent is Decorator oldDecorator && !ReferenceEquals(oldDecorator, VncHostContainer))
            oldDecorator.Child = null;
        else if (control.Parent is ContentControl oldContent)
            oldContent.Content = null;
        else if (control.Parent is System.Windows.Controls.Panel oldPanel)
            oldPanel.Children.Remove(control);

        VncHostContainer.Child = control;
    }

    private void VncTabView_Unloaded(object sender, RoutedEventArgs e)
        => VncHostContainer.Child = null;
}
