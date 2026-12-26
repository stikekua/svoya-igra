using SvoyaIgra.Game.Metadata;
using SvoyaIgra.Game.Services;
using SvoyaIgra.Shared.Entities;
using static SvoyaIgra.Game.Tests.TestGame;

namespace SvoyaIgra.Game.Tests;

/// <summary>Special questions, questions with options and the answer.</summary>
public sealed class QuestionTests : IDisposable
{
    private readonly TestGame _game = new TestGame().InRound();
    public void Dispose() => _game.Dispose();

    private Question OpenChoice(int topic = 0)
    {
        var question = _game.Vm.CurrentRoundQuestions[topic].Questions[0];
        (question.QuestionType, question.QuestionText, question.QuestionAnswer) = (QuestionType.Choice, "The longest river?\nA) Nile\nB) Amazon\nC) Volga", "Amazon");
        return _game.Open(topic, 1);
    }

    private void Special(SpecialKind special, int player, string? amount = null)
    {
        _game.Open(0, 3, special);
        _game.Vm.CloseSpecialIntroCommand.Execute(null);
        _game.Vm.ChooseSpecialPlayerCommand.Execute(player);
        if (amount != null) _game.Vm.ScoreBoardText = amount;
    }

    [Theory]
    [InlineData(SpecialKind.Cat)]
    [InlineData(SpecialKind.Auction)]
    [InlineData(SpecialKind.DailyDouble)]
    public void In_a_special_question_the_buttons_choose_nobody_and_after_a_wrong_answer_nobody_else_plays(SpecialKind special)
    {
        _game.Open(0, 3, special);
        _game.Hub(1, Blue);
        Assert.Equal(-1, _game.Vm.SelectedPlayerIndex);
        _game.Vm.CloseSpecialIntroCommand.Execute(null);

        _game.Vm.ChooseSpecialPlayerCommand.Execute(Green);
        _game.Vm.ScoreBoardText = "500";
        _game.Vm.SetReadyForAnswersCommand.Execute(null);
        Assert.True(_game.Vm.QuestionTime.IsRunning);
        _game.Wrong();

        Assert.Equal([0, -500, 0, 0], _game.Scores);
        Assert.False(_game.Vm.QuestionTime.IsRunning);
        Assert.Equal(-1, _game.Vm.SelectedPlayerIndex);
        _game.Close();
        Assert.Equal(["Player Green"], _game.Vm.Choosers.Select(p => p.Name));
    }

    [Theory]
    [InlineData(SpecialKind.Cat, 1)]
    [InlineData(SpecialKind.Cat, 0)]
    [InlineData(SpecialKind.Auction, 1)]
    [InlineData(SpecialKind.Auction, 0)]
    [InlineData(SpecialKind.DailyDouble, 1)]
    [InlineData(SpecialKind.DailyDouble, 0)]
    public void A_special_question_with_options_is_played_by_one_player_for_the_amount(SpecialKind special, int option)
    {
        var question = _game.Vm.CurrentRoundQuestions[0].Questions[2];
        (question.QuestionType, question.QuestionText, question.QuestionAnswer) = (QuestionType.Choice, "The longest river?\nA) Nile\nB) Amazon\nC) Volga", "Amazon");
        Special(special, Green, "500");
        Assert.True(_game.Vm.CanStartSpecialAnswer);
        _game.Vm.SetReadyForAnswersCommand.Execute(null);
        Assert.True(_game.Vm.QuestionTime.IsRunning && _game.Vm.CanChooseOption);

        _game.Vm.ChooseOption(option);

        var isRight = option == 1;
        Assert.Equal([0, isRight ? 500 : -500, 0, 0], _game.Scores);
        Assert.Equal((isRight, !isRight), (_game.Vm.ChoiceOptions[1].IsRevealed, _game.Vm.ChoiceOptions[0].IsStruck));
        Assert.False(_game.Vm.QuestionTime.IsRunning);
        _game.Hub(1, Blue);
        Assert.True(_game.Vm.IsQuestion && _game.Vm.SelectedPlayerIndex == -1 && !_game.Vm.CanChooseOption); // nobody else plays

        _game.Vm.ShowAnswerCommand.Execute(null);
        Assert.True(_game.Vm.ChoiceOptions[1].IsRevealed);
        _game.Close();
        Assert.Equal(["Player Green"], _game.Vm.Choosers.Select(p => p.Name));
    }

    [Theory]
    [InlineData("")]
    [InlineData("0")]
    [InlineData("-5")]
    [InlineData("300 ")]
    public void A_bid_that_is_no_amount_cannot_be_played(string amount)
    {
        Special(SpecialKind.Auction, Red, amount);

        Assert.False(_game.Vm.IsAvailableForScoreChange);
        Assert.False(_game.Vm.CanStartSpecialAnswer);
    }

    [Theory]
    [InlineData(SpecialKind.Cat)]
    [InlineData(SpecialKind.Auction)]
    [InlineData(SpecialKind.DailyDouble)]
    public void The_rule_names_who_opened_a_special_question_then_who_plays_it(SpecialKind special)
    {
        _game.Play(1, 1, Red, right: true); // so it is the turn of Red
        Assert.Equal("", _game.Vm.SpecialRuleText);

        _game.Open(0, 3, special);
        Assert.Contains("Player Red", _game.Vm.SpecialRuleText);
        _game.Vm.CloseSpecialIntroCommand.Execute(null);
        _game.Vm.ChooseSpecialPlayerCommand.Execute(Green);
        Assert.Contains("Player Green", _game.Vm.SpecialRuleText);
        Assert.DoesNotContain("Player Red", _game.Vm.SpecialRuleText);

        _game.Wrong(); // Green has answered now, but it was opened by Red
        Assert.Contains("Player Red", _game.Vm.SpecialRuleText);
        Assert.DoesNotContain("Player Green", _game.Vm.SpecialRuleText + _game.Vm.SpecialTitle);
        _game.Close();
        Assert.Equal("", _game.Vm.SpecialRuleText);
    }

    [Fact]
    public void The_rule_has_no_name_while_everybody_could_start_the_round()
    {
        _game.Open(0, 3, SpecialKind.Cat);

        Assert.StartsWith("Кто открыл вопрос", _game.Vm.SpecialRuleText);
    }

    [Fact]
    public void A_Daily_Double_above_1500_is_only_pointed_out()
    {
        Special(SpecialKind.DailyDouble, Red, "1501");

        Assert.Contains("above 1500", _game.Vm.SpecialHint);
        Assert.True(_game.Vm.CanStartSpecialAnswer);
    }

    [Fact]
    public void The_price_of_a_Cat_is_recorded_with_it()
    {
        Special(SpecialKind.Cat, Yellow, "100");
        _game.Right();

        var score = Assert.Single(_game.Events);
        Assert.Equal((100, 100, "Cat"), (score.Delta, score.Question!.Price, score.Question.Special));
    }

    [Fact]
    public void A_regular_question_is_recorded_with_the_word_of_the_files_so_far()
    {
        _game.Play(0, 2, Red, right: true);

        Assert.All(_game.Events, e => Assert.Equal(("Text", "NotSpecial"), (e.Question!.Type, e.Question.Special)));
    }

    [Fact]
    public void A_special_question_closed_without_a_score_counts_for_who_was_to_play_it()
    {
        _game.Play(1, 1, Red, right: true);
        Special(SpecialKind.Auction, Blue);
        _game.Close();

        Assert.Equal(["Player Blue"], _game.Vm.Choosers.Select(p => p.Name));
    }

    [Fact]
    public void The_intro_of_a_Cat_plays_until_it_is_closed_and_hides_the_answer()
    {
        _game.Open(0, 3, SpecialKind.Cat);
        Assert.Contains("Special Cat.wmv", _game.Media.Calls);
        _game.Vm.ShowAnswerCommand.Execute(null);
        Assert.False(_game.Vm.IsAnswerShown);

        _game.Vm.CloseSpecialIntroCommand.Execute(null);
        Assert.Contains("Stop Special", _game.Media.Calls);
        _game.Vm.ShowAnswerCommand.Execute(null);
        Assert.True(_game.Vm.IsAnswerShown);
    }

    [Fact]
    public void The_right_option_gives_the_price_and_is_shown_until_the_host_closes()
    {
        _game.Vm.AutoCloseQuestionOnPositiveAnswer = true;
        OpenChoice();
        _game.Hub(1, Red);
        _game.Vm.ChooseOption(1);

        Assert.Equal([100, 0, 0, 0], _game.Scores);
        Assert.True(_game.Vm.IsQuestion && _game.Vm.ChoiceOptions[1].IsRevealed);
        _game.Hub(1, Blue); // too late
        Assert.Equal(-1, _game.Vm.SelectedPlayerIndex);
    }

    [Fact]
    public void Wrong_options_are_struck_until_only_the_right_one_is_left_and_nobody_gets_it()
    {
        OpenChoice();
        _game.Hub(1, Red, Green);
        _game.Vm.ChooseOption(0);
        Assert.True(_game.Vm.ChoiceOptions[0].IsStruck);
        Assert.False(_game.Vm.IsChoiceDecided);

        _game.Hub(2, Red, Green);
        _game.Vm.ChooseOption(0); // struck already: no answer
        _game.Vm.ChooseOption(2);

        Assert.Equal([-100, -100, 0, 0], _game.Scores);
        Assert.True(_game.Vm.IsChoiceDecided);
        Assert.Equal(-1, _game.Vm.SelectedPlayerIndex);
    }

    [Fact]
    public void Nobody_answers_nobody_chooses_an_option()
    {
        OpenChoice();
        _game.Vm.ChooseOption(1);

        Assert.Equal([0, 0, 0, 0], _game.Scores);
        Assert.False(_game.Vm.IsChoiceDecided);
    }

    [Fact]
    public void An_answer_with_a_sound_plays_it_and_going_back_stops_it()
    {
        var question = _game.Vm.CurrentRoundQuestions[0].Questions[0];
        _game.Files.Add(question, MultimediaForEnum.Answer, "song.mp3", MediaType.Audio);
        _game.Open(0, 1);
        Assert.DoesNotContain("Answer song.mp3", _game.Media.Calls);

        _game.Vm.ShowAnswerCommand.Execute(null);
        Assert.Contains("Answer song.mp3", _game.Media.Calls);
        _game.Media.Calls.Clear();
        _game.Vm.ShowQuestionCommand.Execute(null);

        Assert.Contains("Stop", _game.Media.Calls);
        Assert.False(_game.Vm.IsAnswerShown);
    }

    [Fact]
    public void A_sound_that_cannot_be_played_leaves_the_text_of_the_answer()
    {
        var question = _game.Vm.CurrentRoundQuestions[0].Questions[0];
        _game.Files.Add(question, MultimediaForEnum.Answer, "song.mp3", MediaType.Audio);
        _game.Open(0, 1);
        _game.Vm.ShowAnswerCommand.Execute(null);
        _game.Media.GiveUp(MediaRole.Answer);

        Assert.True(_game.Vm.IsAnswerShown);
        Assert.Equal(MediaType.None, _game.Vm.AnswerMedia);
    }

    [Fact]
    public void Music_plays_when_the_host_says_so_and_a_new_question_starts_without_it()
    {
        var question = _game.Vm.CurrentRoundQuestions[0].Questions[0];
        question.QuestionType = QuestionType.Musical;
        _game.Files.Add(question, MultimediaForEnum.Question, "tune.mp3", MediaType.Audio);
        _game.Open(0, 1);
        Assert.DoesNotContain("Music tune.mp3", _game.Media.Calls);
        _game.Vm.PlayMediaInQuestionCommand.Execute(MultimediaForEnum.Question);
        Assert.Contains("Music tune.mp3", _game.Media.Calls);
        _game.Close();

        _game.Media.Calls.Clear();
        _game.Open(0, 2);
        Assert.Contains("Clear Music", _game.Media.Calls);
    }

    [Fact]
    public void A_question_without_its_file_says_so_in_the_log()
    {
        _game.Vm.CurrentRoundQuestions[0].Questions[0].QuestionType = QuestionType.Musical;
        _game.Open(0, 1);
        _game.Vm.PlayMediaInQuestionCommand.Execute(MultimediaForEnum.Question);

        Assert.Contains(_game.Vm.GameLog, e => e.Text.StartsWith("No question media file"));
    }
}
