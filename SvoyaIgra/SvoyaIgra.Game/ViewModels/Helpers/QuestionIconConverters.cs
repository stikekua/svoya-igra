using SvoyaIgra.Shared.Entities;
using System;
using System.Globalization;
using System.Windows.Data;

namespace SvoyaIgra.Game.ViewModels.Helpers
{
    /// <summary>Round board icon of a question type; a text question has none (null).</summary>
    public class QuestionTypeIconConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => value switch
        {
            QuestionType.Picture => "🖼",
            QuestionType.PictureSeries => "🎞",
            QuestionType.Musical => "🎵",
            QuestionType.Video => "🎬",
            QuestionType.Choice => "☑",
            _ => null,
        };

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
    }

    /// <summary>Round board icon of a special question: Cat in a bag, Auction or Daily Double; none (null) otherwise.</summary>
    public class SpecialityIconConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => value switch
        {
            SpecialKind.Cat => "🐱",
            SpecialKind.Auction => "🔨",
            SpecialKind.DailyDouble => "⚡",
            _ => null,
        };

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
    }
}
