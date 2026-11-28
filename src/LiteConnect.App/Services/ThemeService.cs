using System.Windows;
using System.Windows.Media;
using MediaColor = System.Windows.Media.Color;
using WpfSystemColors = System.Windows.SystemColors;

namespace LiteConnect.App.Services;

/// <summary>
/// Switches application and shell <see cref="SolidColorBrush"/> resources between
/// Dark and Light themes at runtime (Phase 3).
/// </summary>
public static class ThemeService
{
    public static void ApplyTheme(bool isLight, Window? mainWindow = null)
    {
        var appRes = System.Windows.Application.Current?.Resources;
        if (appRes is not null)
        {
            if (isLight)
            {
                SetBrush(appRes, "Menu.Background", "#F3F3F3");
                SetBrush(appRes, "Menu.Popup.Background", "#FFFFFF");
                SetBrush(appRes, "Menu.Border", "#CCCCCC");
                SetBrush(appRes, "Menu.Foreground", "#1E1E1E");
                SetBrush(appRes, "Menu.Gesture.Foreground", "#666666");
                SetBrush(appRes, "Menu.Separator", "#DCDCDC");

                SetBrush(appRes, "Control.Background", "#FFFFFF");
                SetBrush(appRes, "Control.Hover.Background", "#E8E8E8");
                SetBrush(appRes, "Control.Border", "#BFBFBF");
                SetBrush(appRes, "Control.Foreground", "#1E1E1E");

                SetBrush(appRes, WpfSystemColors.WindowBrushKey, "#FFFFFF");
                SetBrush(appRes, WpfSystemColors.WindowTextBrushKey, "#1E1E1E");
                SetBrush(appRes, WpfSystemColors.ControlBrushKey, "#F3F3F3");
                SetBrush(appRes, WpfSystemColors.ControlTextBrushKey, "#1E1E1E");
                SetBrush(appRes, WpfSystemColors.MenuBrushKey, "#F3F3F3");
                SetBrush(appRes, WpfSystemColors.MenuBarBrushKey, "#F3F3F3");
                SetBrush(appRes, WpfSystemColors.MenuTextBrushKey, "#1E1E1E");
            }
            else
            {
                SetBrush(appRes, "Menu.Background", "#252526");
                SetBrush(appRes, "Menu.Popup.Background", "#252526");
                SetBrush(appRes, "Menu.Border", "#454545");
                SetBrush(appRes, "Menu.Foreground", "#F0F0F0");
                SetBrush(appRes, "Menu.Gesture.Foreground", "#9E9E9E");
                SetBrush(appRes, "Menu.Separator", "#3C3C3C");

                SetBrush(appRes, "Control.Background", "#3C3C3C");
                SetBrush(appRes, "Control.Hover.Background", "#484848");
                SetBrush(appRes, "Control.Border", "#555555");
                SetBrush(appRes, "Control.Foreground", "#F0F0F0");

                SetBrush(appRes, WpfSystemColors.WindowBrushKey, "#252526");
                SetBrush(appRes, WpfSystemColors.WindowTextBrushKey, "#F0F0F0");
                SetBrush(appRes, WpfSystemColors.ControlBrushKey, "#2D2D2D");
                SetBrush(appRes, WpfSystemColors.ControlTextBrushKey, "#F0F0F0");
                SetBrush(appRes, WpfSystemColors.MenuBrushKey, "#252526");
                SetBrush(appRes, WpfSystemColors.MenuBarBrushKey, "#252526");
                SetBrush(appRes, WpfSystemColors.MenuTextBrushKey, "#F0F0F0");
            }
        }

        var winRes = (mainWindow ?? System.Windows.Application.Current?.MainWindow)?.Resources;
        if (winRes is not null)
        {
            if (isLight)
            {
                SetBrush(winRes, "Shell.Background", "#FFFFFF");
                SetBrush(winRes, "Shell.Panel.Background", "#F3F3F3");
                SetBrush(winRes, "Shell.Border", "#D0D0D0");
                SetBrush(winRes, "Shell.Foreground", "#1E1E1E");
                SetBrush(winRes, "Shell.Foreground.Muted", "#555555");
                SetBrush(winRes, "Tab.Header.Background", "#ECECEC");
                SetBrush(winRes, "Tab.Header.Active", "#FFFFFF");
                SetBrush(winRes, "Tab.Header.Hover", "#E0E0E0");
                SetBrush(winRes, "Toolbar.Background", "#F3F3F3");
                SetBrush(winRes, "Input.Background", "#FFFFFF");
                SetBrush(winRes, "Input.Border", "#BFBFBF");
            }
            else
            {
                SetBrush(winRes, "Shell.Background", "#1E1E1E");
                SetBrush(winRes, "Shell.Panel.Background", "#252526");
                SetBrush(winRes, "Shell.Border", "#3C3C3C");
                SetBrush(winRes, "Shell.Foreground", "#F0F0F0");
                SetBrush(winRes, "Shell.Foreground.Muted", "#B8B8B8");
                SetBrush(winRes, "Tab.Header.Background", "#2D2D2D");
                SetBrush(winRes, "Tab.Header.Active", "#1E1E1E");
                SetBrush(winRes, "Tab.Header.Hover", "#3E3E3E");
                SetBrush(winRes, "Toolbar.Background", "#2D2D30");
                SetBrush(winRes, "Input.Background", "#1E1E1E");
                SetBrush(winRes, "Input.Border", "#555555");
            }
        }
    }

    private static void SetBrush(ResourceDictionary res, object key, string hex)
    {
        var color = (MediaColor)System.Windows.Media.ColorConverter.ConvertFromString(hex);
        res[key] = new SolidColorBrush(color);
    }
}
