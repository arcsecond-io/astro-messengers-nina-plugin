using System;
using System.ComponentModel.Composition;
using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace AstroMessengers.NINA.Plugin.Ui;

/// <summary>
/// Exposes the plugin's WPF resources to NINA's PluginLoader, which composes [ImportMany]
/// ResourceDictionary parts into Application.Current.Resources.
/// </summary>
[Export(typeof(ResourceDictionary))]
public sealed class PluginResources : ResourceDictionary {
    public PluginResources() {
        Source = new Uri("/AstroMessengers.NINA.Plugin;component/Ui/PluginResources.xaml", UriKind.Relative);
    }
}

/// <summary>true → Collapsed, false → Visible.</summary>
public sealed class InverseBooleanToVisibilityConverter : IValueConverter {
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value is true ? Visibility.Collapsed : Visibility.Visible;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value is Visibility.Collapsed;
}
