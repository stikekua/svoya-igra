using System;
using System.Globalization;
using System.Windows.Data;
using SvoyaIgra.Game.Enums;

namespace SvoyaIgra.Game.ViewModels.Helpers
{
    /// <summary>Round board icon of a question type; a text question has none (null).</summary>
    public class QuestionTypeIconConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => value switch
        {
            QuestionTypeEnum.Picture => "🖼",
            QuestionTypeEnum.PictureSeries => "🎞",
            QuestionTypeEnum.Musical => "🎵",
            QuestionTypeEnum.Video => "🎬",
            QuestionTypeEnum.Choice => "☑",
            _ => null,
        };

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
    }

    /// <summary>Round board icon of a special question: Cat in a bag, Auction or Daily Double; none (null) otherwise.</summary>
    public class SpecialityIconConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => value switch
        {
            SpecialityTypesEnum.Cat => "🐱",
            SpecialityTypesEnum.Auction => "🔨",
            SpecialityTypesEnum.DailyDouble => "⚡",
            _ => null,
        };

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
    }
}
