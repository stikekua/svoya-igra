using SvoyaIgra.Shared.Entities;
using System;
using System.Globalization;
using System.Windows.Data;
using System.Windows;

namespace SvoyaIgra.Game.ViewModels.Helpers
{
    public class SpecialityTypeButtonColorConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {         
            switch (value)
            {                    
                case SpecialKind.Cat:
                    return "#0000FF";
                case SpecialKind.Auction:
                    return "#FF0000";
                case SpecialKind.DailyDouble:
                    return "#C2410C";
                default:
                    return "#000000";
            }
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            return null;
            //throw new NotImplementedException();
        }
    }
}
