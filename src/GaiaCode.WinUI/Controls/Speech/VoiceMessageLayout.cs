using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Data;

namespace GaiaCode.Controls;

/// <summary>Keep the same speaker alignment as typed messages while recycling call rows.</summary>
public sealed partial class VoiceMessageLayout : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language)
    {
        bool user = value is "user";
        return parameter switch
        {
            "Side" => user ? HorizontalAlignment.Right : HorizontalAlignment.Left,
            "Bubble" => user ? Visibility.Visible : Visibility.Collapsed,
            "Padding" => user ? new Thickness(12, 8, 12, 8) : new Thickness(0),
            _ => DependencyProperty.UnsetValue
        };
    }

    public object ConvertBack(object value, Type targetType, object parameter, string language) =>
        throw new NotSupportedException();
}
