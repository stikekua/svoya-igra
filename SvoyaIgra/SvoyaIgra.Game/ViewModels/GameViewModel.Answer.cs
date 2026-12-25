using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using SvoyaIgra.Game.Enums;
using SvoyaIgra.Game.ViewModels.Helpers;
using SvoyaIgra.MultimediaProvider;
using SvoyaIgra.Shared.Entities;
using SvoyaIgra.Shared.Rules;

namespace SvoyaIgra.Game.ViewModels
{
    /// <summary>
    /// The answer of the open question on the play screen. Its kind does not depend on the kind of the question (as in
    /// sibot): the text is always there, a file in the question's Answer folder adds a picture, a sound or a video.
    /// </summary>
    public partial class GameViewModel
    {
        private string _answerPath;
        private MediaType _answerMedia = MediaType.None;

        /// <summary>What the answer has besides its text: nothing, a picture, a sound or a video; by the file, not by the question.</summary>
        public MediaType AnswerMedia => _answerMedia;

        /// <summary>For the host, next to Show answer.</summary>
        public string AnswerMediaText => _answerMedia switch
        {
            MediaType.Image => "🖼 with a picture",
            MediaType.Audio => "🎵 with a sound",
            MediaType.Video => "🎬 with a video",
            _ => "text only",
        };

        private bool _isAnswerShown;
        /// <summary>The play screen shows the answer in place of the question; of a question with options, the right option.</summary>
        public bool IsAnswerShown
        {
            get => _isAnswerShown;
            private set
            {
                if (_isAnswerShown == value) return;
                _isAnswerShown = value;
                NotifyAnswer();
            }
        }

        /// <summary>The answer has the panel to itself: every question but one with options, which lights the right one up.</summary>
        public bool IsAnswerScreenShown => IsQuestion && IsAnswerShown && !IsChoiceQuestionOpen;

        public ImageSource AnswerImage { get; private set; }

        /// <summary>Plays the sound or the video of an answer; the play screen gives it (null without a play screen).</summary>
        public MediaElement AnswerMediaElement { get; private set; }

        /// <summary>Not under a special question's intro or the final's topic: there it would only spoil the question.</summary>
        public bool CanShowAnswer =>
            IsQuestion && !(CurrentQuestion.IsSpecial && CurrentQuestion.SpecialIntroWasNotPlayed)
            && !(IsFinalQuestionOpen && FinalStage == FinalStage.Bets);

        /// <summary>The answer block of a round question; a question with options and the final have buttons of their own.</summary>
        public bool ShowAnswerBlock => IsQuestion && !IsFinalQuestionOpen && !IsChoiceQuestionOpen;

        public RelayCommand ShowAnswerCommand { get; private set; }
        public RelayCommand ShowQuestionCommand { get; private set; }
        public RelayCommand AnswerMediaElementLoadedCommand { get; private set; }

        private void InitAnswerCommands()
        {
            ShowAnswerCommand = new RelayCommand(_ => ShowAnswer(), _ => CanShowAnswer);
            ShowQuestionCommand = new RelayCommand(_ => HideAnswer(), _ => IsAnswerScreenShown);
            AnswerMediaElementLoadedCommand = new RelayCommand(e => AnswerMediaElement = WatchFailures((MediaElement)e));
        }

        /// <summary>A sound or a video that cannot be played says so in the log; an answer is then its text alone.</summary>
        private MediaElement WatchFailures(MediaElement element)
        {
            element.MediaFailed -= OnMediaFailed; // the same element is loaded again when its view comes back
            element.MediaFailed += OnMediaFailed;
            return element;
        }

        /// <summary>Counts opened questions: a second try must not start in the next one.</summary>
        private int _mediaQuestion;
        private Uri _mediaTriedAgain;

        private async void OnMediaFailed(object sender, ExceptionRoutedEventArgs e)
        {
            var element = (MediaElement)sender;
            if (element.Source is not { } source) return; // the failure of a file already taken away
            var reason = e.ErrorException?.Message;
            if (_mediaTriedAgain == source)
            {
                GiveUpMedia(element, source, reason);
                return;
            }
            // The Windows player sometimes fails on a good file: once more, a moment later, before giving up.
            _mediaTriedAgain = source;
            Log($"{Path.GetFileName(source.OriginalString)}: the player failed, once more");
            var question = _mediaQuestion;
            element.Source = null;
            await Task.Delay(300);
            // Closed, another question or back to the question meanwhile: nothing may start to play.
            if (!IsQuestion || question != _mediaQuestion || element.Source != null || (element == AnswerMediaElement && !IsAnswerShown)) return;
            element.Source = source;
            element.Play();
            await Task.Delay(2500); // the second failure is not always told
            if (question == _mediaQuestion && element.Source == source && !element.NaturalDuration.HasTimeSpan) GiveUpMedia(element, source, reason);
        }

        private void GiveUpMedia(MediaElement element, Uri source, string reason)
        {
            Log($"{Path.GetFileName(source.OriginalString)} cannot be played: {reason}");
            if (element == AnswerMediaElement) ForgetAnswerMedia();
            else element.Source = null;
        }

        private void ForgetAnswerMedia()
        {
            (_answerPath, _answerMedia, AnswerImage) = (null, MediaType.None, null);
            if (AnswerMediaElement != null) AnswerMediaElement.Source = null;
            NotifyAnswer();
        }

        /// <summary>A question opens: hides the last answer and looks what the new one has.</summary>
        private void LoadAnswer()
        {
            (_answerPath, _answerMedia) = (null, MediaType.None);
            if (Guid.TryParse(CurrentQuestion?.MediaLink, out var media) && media != Guid.Empty)
            {
                try { (_answerPath, _answerMedia) = FirstMediaFile(MultimediaForEnum.Answer); }
                catch (Exception e) { Log($"Answer media of {CurrentQuestion.TopicName} {CurrentQuestion.Price}: {e.Message}"); }
            }
            _isAnswerShown = false;
            _mediaTriedAgain = null;
            _mediaQuestion++;
            // The picture is read now: the host sees at once if there is only the text.
            AnswerImage = _answerMedia == MediaType.Image ? GetBitmapImage(_answerPath) : null;
            if (_answerPath == null || (_answerMedia == MediaType.Image && AnswerImage == null)) _answerMedia = MediaType.None;
            if (AnswerMediaElement != null) AnswerMediaElement.Source = null;
            NotifyAnswer();
        }

        private void ShowAnswer()
        {
            if (!CanShowAnswer) return;
            HideQuestionIntro();
            StopMediaInQustionMethod(null);
            StopQuestionTimer();
            if (_answerMedia == MediaType.Image)
            {
                if (IsChoiceQuestionOpen) ImageSourceQuestion = AnswerImage; // beside the options, where the question's picture is
            }
            else if (_answerMedia is MediaType.Audio or MediaType.Video)
            {
                PlayFrom(AnswerMediaElement, _answerPath);
            }
            if (IsChoiceQuestionOpen) RevealChoice();
            IsAnswerShown = true;
        }

        /// <summary>Back to the question.</summary>
        private void HideAnswer()
        {
            StopMediaInQustionMethod(null);
            if (IsAnswerShown && IsChoiceQuestionOpen && _answerMedia == MediaType.Image)
            {
                ImageSourceQuestion = null;
                ShowChoicePicture();
            }
            IsAnswerShown = false;
        }

        private void NotifyAnswer()
        {
            OnPropertyChanged(nameof(IsAnswerShown));
            OnPropertyChanged(nameof(IsAnswerScreenShown));
            OnPropertyChanged(nameof(AnswerImage));
            OnPropertyChanged(nameof(AnswerMedia));
            OnPropertyChanged(nameof(AnswerMediaText));
            OnPropertyChanged(nameof(CanShowAnswer));
            OnPropertyChanged(nameof(ShowAnswerBlock));
            OnPropertyChanged(nameof(IsPictureOnScreen));
            NotifyReadingCue();
            ShowAnswerCommand?.RaiseCanExecuteChanged();
        }
    }
}
