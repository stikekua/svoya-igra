using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows.Data;

namespace SvoyaIgra.Game.Views.PlayScreen;

/// <summary>The swatch beside a colour of My theme: one colour or a gradient.</summary>
public class ColorsToBrushConverter : IValueConverter
{
    public object? Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is IReadOnlyList<string> { Count: > 0 } colors ? ThemeResources.LeftToRight(colors) : null;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
}
