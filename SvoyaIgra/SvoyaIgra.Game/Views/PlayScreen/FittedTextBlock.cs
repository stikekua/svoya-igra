using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace SvoyaIgra.Game.Views.PlayScreen;

/// <summary>
/// Text that takes the largest size up to <see cref="LargestSize"/> at which it fits a box of a fixed size, wrapping by
/// words: a long topic gets smaller letters, never a bigger cell.
/// </summary>
public class FittedTextBlock : TextBlock
{
    private const double SmallestSize = 10, LineHeightFactor = 1.16;

    private static DependencyProperty Register<T>(string name, T value) =>
        DependencyProperty.Register(name, typeof(T), typeof(FittedTextBlock), new FrameworkPropertyMetadata(value, (d, _) => ((FittedTextBlock)d).Fit()));

    public static readonly DependencyProperty SourceTextProperty = Register("SourceText", "");
    public static readonly DependencyProperty IsUppercaseProperty = Register("IsUppercase", false);
    public static readonly DependencyProperty BoxWidthProperty = Register("BoxWidth", 100.0);
    public static readonly DependencyProperty BoxHeightProperty = Register("BoxHeight", 100.0);
    public static readonly DependencyProperty LargestSizeProperty = Register("LargestSize", 48.0);

    public string SourceText { get => (string)GetValue(SourceTextProperty); set => SetValue(SourceTextProperty, value); }
    public bool IsUppercase { get => (bool)GetValue(IsUppercaseProperty); set => SetValue(IsUppercaseProperty, value); }
    public double BoxWidth { get => (double)GetValue(BoxWidthProperty); set => SetValue(BoxWidthProperty, value); }
    public double BoxHeight { get => (double)GetValue(BoxHeightProperty); set => SetValue(BoxHeightProperty, value); }
    public double LargestSize { get => (double)GetValue(LargestSizeProperty); set => SetValue(LargestSizeProperty, value); }

    public FittedTextBlock()
    {
        TextWrapping = TextWrapping.Wrap;
        HorizontalAlignment = HorizontalAlignment.Center;
        VerticalAlignment = VerticalAlignment.Center;
        LineStackingStrategy = LineStackingStrategy.BlockLineHeight; // the fonts have very different line heights of their own
    }

    static FittedTextBlock()
    {
        // A default, not a value set in the constructor: that one would win over what a data template asks for.
        TextAlignmentProperty.OverrideMetadata(typeof(FittedTextBlock), new FrameworkPropertyMetadata(TextAlignment.Center));
        // TextBlock seals OnPropertyChanged; metadata of a subclass adds its callback to the inherited ones.
        FontFamilyProperty.OverrideMetadata(typeof(FittedTextBlock), new FrameworkPropertyMetadata((d, _) => ((FittedTextBlock)d).Fit()));
        FontWeightProperty.OverrideMetadata(typeof(FittedTextBlock), new FrameworkPropertyMetadata((d, _) => ((FittedTextBlock)d).Fit()));
    }

    private void Fit()
    {
        var text = SourceText ?? "";
        Text = IsUppercase ? text.ToUpper(CultureInfo.CurrentCulture) : text;
        Width = BoxWidth;
        var size = LargestSize;
        while (size > SmallestSize && !Fits(size)) size -= 1;
        LineHeight = size * LineHeightFactor;
        FontSize = size;
    }

    private bool Fits(double size)
    {
        var formatted = new FormattedText(Text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
            new Typeface(FontFamily, FontStyle, FontWeight, FontStretch), size, Brushes.Black, 1)
        {
            LineHeight = size * LineHeightFactor,
        };
        if (formatted.MinWidth > BoxWidth) return false; // the longest word
        formatted.MaxTextWidth = BoxWidth;
        return formatted.Height <= BoxHeight;
    }
}
