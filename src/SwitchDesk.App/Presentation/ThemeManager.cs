using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using Microsoft.Win32;

namespace SwitchDesk.App;
public sealed class Visible : IValueConverter
{
    public object Convert(object value, Type type, object parameter, CultureInfo culture) => (parameter is string match ? match == "not" ? value is false : value?.ToString() == match : value is true) ? Visibility.Visible : Visibility.Collapsed;
    public object ConvertBack(object value, Type type, object parameter, CultureInfo culture) => Binding.DoNothing;
}
public static class ThemeManager
{
    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr handle, int attribute, ref int value, int size);
    public static void ApplyCaption(Window window)
    {
        var handle = new System.Windows.Interop.WindowInteropHelper(window).Handle;
        if (handle == IntPtr.Zero) return;
        var enabled = Dark && !SystemParameters.HighContrast ? 1 : 0;
        _ = DwmSetWindowAttribute(handle, 20, ref enabled, sizeof(int));
    }
    public static string Preference { get; private set; } = "System";
    public static bool Dark { get; private set; }
    private static bool listening;
    public static void Apply(string preference)
    {
        Preference = preference;
        if (!listening) { SystemEvents.UserPreferenceChanged += (_, _) => Application.Current?.Dispatcher.BeginInvoke(() => Apply(Preference)); listening = true; }
        var setting = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 1);
        Dark = preference == "Dark" || preference == "System" && setting is int n && n == 0;
        // Keep each role's light, dark and Windows high-contrast colors together.
        void Set(string key, string light, string dark, Brush highContrast)
        {
            var brush = SystemParameters.HighContrast ? highContrast :
                new SolidColorBrush((Color)ColorConverter.ConvertFromString(Dark ? dark : light));
            if (brush.CanFreeze) brush.Freeze();
            Application.Current.Resources[key] = brush;
        }
        Set("Canvas",         "#F5F6F8", "#12151C", SystemColors.WindowBrush);
        Set("Surface",        "#FFFFFF", "#1D222C", SystemColors.WindowBrush);
        Set("Subtle",         "#EDF0F4", "#282E3A", SystemColors.ControlBrush);
        Set("Hover",          "#FFF1EA", "#343038", SystemColors.ControlBrush);
        Set("Text",           "#1B2331", "#F5F7FB", SystemColors.WindowTextBrush);
        Set("Secondary",      "#59677B", "#ABB5C6", SystemColors.WindowTextBrush);
        Set("Line",           "#DCE1E8", "#353E4C", SystemColors.WindowTextBrush);
        Set("Accent",         "#BE421B", "#FF9B70", SystemColors.HighlightBrush);
        Set("AccentHover",    "#993516", "#FFB28D", SystemColors.HighlightBrush);
        Set("OnAccent",       "#FFFFFF", "#2E1C14", SystemColors.HighlightTextBrush);
        Set("Selected",       "#FFE7D8", "#493029", SystemColors.ControlBrush);
        Set("Error",          "#B83240", "#FFB4AB", SystemColors.WindowTextBrush);
        Set("Success",        "#187C6A", "#70D5B7", SystemColors.WindowTextBrush);
        Set("Rail",           "#1B202B", "#0D1017", SystemColors.WindowBrush);
        Set("RailSurface",    "#272E3C", "#1A202D", SystemColors.WindowBrush);
        Set("RailText",       "#F5F7FB", "#F5F7FB", SystemColors.WindowTextBrush);
        Set("RailMuted",      "#B9C3D4", "#B9C3D4", SystemColors.WindowTextBrush);
        Set("RailLine",       "#384151", "#384151", SystemColors.WindowTextBrush);
        Set("RailSelected",   "#FF9A68", "#FF9A68", SystemColors.HighlightBrush);
        Set("RailActiveText", "#2D1C18", "#2D1C18", SystemColors.HighlightTextBrush);
        foreach (Window window in Application.Current.Windows) ApplyCaption(window);
    }
}
