using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows;
using SvoyaIgra.Game.Metadata;
using SvoyaIgra.Game.Services;
using SvoyaIgra.Game.ViewModels.Helpers;
using SvoyaIgra.Shared.Constants;
using SvoyaIgra.Shared.Themes;

namespace SvoyaIgra.Game.ViewModels;

/// <summary>Setup step 7, Look: the theme of the play screen, and My theme made from a ready one. Every change shows at once.</summary>
public class ThemeViewModel : ViewModelBase
{
    private readonly PlayScreenThemeService _themes;

    public ThemeViewModel(PlayScreenThemeService themes)
    {
        _themes = themes;
        EditCommand = new RelayCommand(_ => Edit());
        ResetCommand = new RelayCommand(_ => Reset(), _ => IsMine);
        CloseEditorCommand = new RelayCommand(_ => IsEditing = false);
        _themes.Changed += Notify;
    }

    public PlayScreenTheme Current => _themes.Current;
    private bool IsMine => _themes.Settings.Mine != null && ReferenceEquals(Current, _themes.Settings.Mine);

    /// <summary>The ready themes, then My theme once there is one.</summary>
    public IReadOnlyList<string> Names =>
        PlayScreenThemes.Ready.Select(t => t.Name).Concat(_themes.Settings.Mine == null ? [] : [PlayScreenThemes.MyTheme]).ToList();

    public string Selected
    {
        get => Current.Name;
        set
        {
            if (value == null || value == Current.Name) return;
            IsEditing = false;
            _themes.Select(value);
        }
    }

    /// <summary>What the preview shows: the board and a question as the play screen draws them.</summary>
    public ThemeSample Sample { get; } = new();

    public string? Error => _themes.Error;

    /// <summary>My theme with a colour that is hard to read on what is under it.</summary>
    public string Warning
    {
        get
        {
            var bad = Current.Contrasts().Where(c => c.Ratio < ThemeColor.GoodContrast).ToList();
            return !IsMine || bad.Count == 0 ? ""
                : $"Hard to read from afar: {string.Join(", ", bad.Select(c => $"{c.What.ToLowerInvariant()} {c.Ratio:0.0}"))}. A contrast of {ThemeColor.GoodContrast:0.0} or more is good.";
        }
    }

    public string EditText => IsMine ? "Edit" : "Make my theme from this";

    /// <summary>Asks before something is lost; a MessageBox unless a test sets it.</summary>
    public Func<string, bool> Confirm { get; set; } = question =>
        MessageBox.Show(question, "Play screen", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;

    public RelayCommand EditCommand { get; }
    public RelayCommand ResetCommand { get; }
    public RelayCommand CloseEditorCommand { get; }

    private bool _isEditing;
    public bool IsEditing
    {
        get => _isEditing;
        private set
        {
            if (_isEditing == value) return;
            _isEditing = value;
            OnPropertyChanged(nameof(IsEditing));
        }
    }

    public ObservableCollection<ThemeColorField> Fields { get; } = [];

    public IReadOnlyList<KeyValuePair<ThemeFont, string>> Fonts { get; } =
    [
        new(ThemeFont.SegoeUi, "Segoe UI"), new(ThemeFont.FiraSansCondensed, "Fira Sans Condensed"),
        new(ThemeFont.Oswald, "Oswald"), new(ThemeFont.Montserrat, "Montserrat"),
    ];

    public ThemeFont BoardFont
    {
        get => Current.BoardFont;
        set { if (IsMine && value != BoardFont) _themes.SaveMine(Current with { BoardFont = value }); }
    }

    public ThemeFont QuestionFont
    {
        get => Current.QuestionFont;
        set { if (IsMine && value != QuestionFont) _themes.SaveMine(Current with { QuestionFont = value }); }
    }

    private void Edit()
    {
        if (!IsMine)
        {
            if (_themes.Settings.Mine is { } mine && !Confirm($"My theme (made from {mine.BasedOn}) will be replaced by a copy of {Current.Name}. Go on?")) return;
            _themes.SaveMine(Current with { BasedOn = Current.Name });
        }
        BuildFields();
        IsEditing = true;
    }

    private void Reset()
    {
        var based = PlayScreenThemes.Ready.FirstOrDefault(t => t.Name == Current.BasedOn) ?? PlayScreenThemes.Classic;
        _themes.SaveMine(based with { BasedOn = based.Name });
        BuildFields();
    }

    /// <summary>The colours this theme has: no tile colour in a theme of lines, no lines in one of tiles.</summary>
    private void BuildFields()
    {
        Fields.Clear();
        void Add(string label, IReadOnlyList<string>? value, bool many, Func<PlayScreenTheme, IReadOnlyList<string>, PlayScreenTheme> with)
        {
            if (value != null) Fields.Add(new ThemeColorField(label, value, many, colors => _themes.SaveMine(with(Current, colors))));
        }
        var t = Current;
        Add("Background", t.Background, true, (x, c) => x with
        {
            Background = c,
            BackgroundKind = c.Count == 1 || x.BackgroundKind != ThemeBackground.Solid ? x.BackgroundKind : ThemeBackground.Linear,
        });
        Add("Behind a picture", t.PictureBackground, true, (x, c) => x with { PictureBackground = c });
        Add("Board panel", t.Board, true, (x, c) => x with { Board = c });
        Add("Tiles", t.Tile == null ? null : [t.Tile], false, (x, c) => x with { Tile = c[0] });
        Add("Tile border", t.TileBorder == null ? null : [t.TileBorder], false, (x, c) => x with { TileBorder = c[0] });
        Add("Lines", t.GridLine == null ? null : [t.GridLine], false, (x, c) => x with { GridLine = c[0] });
        Add("Accent", t.Accent == null ? null : [t.Accent], false, (x, c) => x with { Accent = c[0] });
        Add("Topics", [t.Topic], false, (x, c) => x with { Topic = c[0] });
        Add("Prices", [t.Price], false, (x, c) => x with { Price = c[0] });
        Add("Question", [t.Question], false, (x, c) => x with { Question = c[0] });
        Add("Other text", [t.Text], false, (x, c) => x with { Text = c[0] });
    }

    private void Notify()
    {
        foreach (var name in new[] { nameof(Current), nameof(Names), nameof(Selected), nameof(Error), nameof(Warning), nameof(EditText), nameof(BoardFont), nameof(QuestionFont) })
            OnPropertyChanged(name);
        ResetCommand.RaiseCanExecuteChanged();
    }
}

/// <summary>A colour of My theme as the host types it, "#RRGGBB"; several with commas are a gradient. Only good colours are taken.</summary>
public class ThemeColorField : ViewModelBase
{
    private readonly bool _many;
    private readonly Action<IReadOnlyList<string>> _save;
    private string _text;

    public ThemeColorField(string label, IReadOnlyList<string> colors, bool many, Action<IReadOnlyList<string>> save)
    {
        (Label, Colors, _many, _save) = (label, colors, many, save);
        _text = string.Join(", ", colors);
    }

    public string Label { get; }
    public string Hint => _many ? "#RRGGBB, or several with commas for a gradient" : "#RRGGBB";

    /// <summary>The last good value.</summary>
    public IReadOnlyList<string> Colors { get; private set; }
    public bool IsValid { get; private set; } = true;

    public string Text
    {
        get => _text;
        set
        {
            if (_text == value) return;
            _text = value;
            var colors = value.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Select(c => c.ToUpperInvariant()).ToList();
            IsValid = colors.Count > 0 && (_many ? colors.Count <= 6 : colors.Count == 1) && colors.All(ThemeColor.IsColor);
            OnPropertyChanged(nameof(Text));
            OnPropertyChanged(nameof(IsValid));
            if (!IsValid || colors.SequenceEqual(Colors)) return;
            Colors = colors;
            OnPropertyChanged(nameof(Colors));
            _save(colors);
        }
    }
}

/// <summary>Made-up players, a board and a question, under the names the play screen's views bind to.</summary>
public class ThemeSample
{
    public ObservableCollection<Player> Players { get; } = new(DefaultPlayers.GetNames().Zip(DefaultPlayers.GetColors(), (n, c) => new Player(n, c)));

    public ObservableCollection<Topic> CurrentRoundQuestions { get; } = new(
        new[] { "Фильмы", "Памятники и статуи", "Персонаж русской классики", "Музыка 90-х", "Пути-дороги", "От Я до А" }.Select((name, row) =>
            new Topic(Enumerable.Range(1, 5).Select(i => new Question(name, "", "", i * 100) { NotYetAsked = (row + i) % 6 != 0 }).ToList(), name)));

    public Question CurrentQuestion { get; } = new("", "Этот город стал столицей Российской империи в 1712 году", "", 100);
    public bool IsTextAnswerShown => false;
}
