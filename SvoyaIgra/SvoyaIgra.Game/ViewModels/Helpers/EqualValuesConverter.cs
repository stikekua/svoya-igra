using System;
using System.Globalization;
using System.Windows.Data;

namespace SvoyaIgra.Game.ViewModels.Helpers
{
    /// <summary>True when all bound values are equal (compared as text), e.g. an item's index and the selected index.</summary>
    public class EqualValuesConverter : IMultiValueConverter
    {
        public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
        {
            if (values.Length < 2) return false;
            var first = System.Convert.ToString(values[0], CultureInfo.InvariantCulture);
            for (var i = 1; i < values.Length; i++)
                if (System.Convert.ToString(values[i], CultureInfo.InvariantCulture) != first) return false;
            return true;
        }

        public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) =>
            throw new NotSupportedException();
    }
}
