using System.Globalization;
using Microsoft.Maui.Controls;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.UI.DesignSystem.Converters;

/// <summary>Inverts a <see cref="bool"/> or Tier-1 <see cref="PlainBool"/> value for XAML bindings.</summary>
public class InvertedBoolConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is PlainBool pb) return !pb.Value;
        if (value is bool b) return !b;
        return value!;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        Convert(value, targetType, parameter, culture);
}

/// <summary>
/// Unwraps a nullable <see cref="UtcTimestamp"/> to <see cref="DateTimeOffset"/> for MAUI controls
/// whose bindable property expects <see cref="DateTimeOffset"/>.
/// </summary>
public sealed class UtcTimestampToDateTimeOffsetConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => value switch
    {
        UtcTimestamp ts => (DateTimeOffset?)ts.Primitive.Value,
        DateTimeOffset dto => (DateTimeOffset?)dto,
        _ => null,
    };

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => value switch
    {
        DateTimeOffset dto => (UtcTimestamp?)UtcTimestamp.From(UtcInstant.From(dto)),
        UtcTimestamp ts => (UtcTimestamp?)ts,
        _ => null,
    };
}
