using SvoyaIgra.Shared.Entities;
using SvoyaIgra.Game.ViewModels.Helpers;
using SvoyaIgra.Shared.GameResults;
using System;

namespace SvoyaIgra.Game.Metadata
{

    public class Question : ViewModelBase
    {
        public string QuestionText { get; set; } = "";
        public string QuestionAnswer { get; set; } = "";
        public string TopicName { get; set; } = "";
        public string MediaLink { get; set; } = "00000000-0000-0000-0000-000000000000";
        public int Price { get; set; } = 0;

        /// <summary>The bank question behind it; null for test questions.</summary>
        public int? QuestionId { get; set; }

        /// <summary>Board cell of the stored board: round 1-3 (final 4), topic row, level 1-5 (final 6); 0 for test questions.</summary>
        public int Round { get; set; }
        public int TopicOrder { get; set; }
        public int Level { get; set; }

        /// <summary>As the results file keeps it; a Cat with what it was played for.</summary>
        public ResultsQuestion ForResults() => new()
        {
            Topic = TopicName,
            Price = SpecialityType == SpecialKind.Cat ? SpecialityCatPrice : Price,
            Type = QuestionType.ToString(),
            Special = IsSpecial ? SpecialityType.ToString() : "NotSpecial", // the word of every results file so far
            TopicOrder = Level > 0 ? TopicOrder : null,
            Level = Level > 0 ? Level : null,
        };

        public bool IsSpecial
        {
            get {  return SpecialityType== SpecialKind.None ? false:true;  }
        }


        private SpecialKind _specialityType = SpecialKind.None;
        public SpecialKind SpecialityType
        {
            get { return _specialityType; }
            set
            {
                if (_specialityType != value)
                {
                    _specialityType = value;
                    OnPropertyChanged(nameof(SpecialityType));
                    OnPropertyChanged(nameof(IsSpecial));
                }
            }
        }

        int _specialityCatPrice = 0;
        public int SpecialityCatPrice
        {
            get { return _specialityCatPrice; }
            set
            {
                if (_specialityCatPrice != value)
                {
                    _specialityCatPrice = value;
                    OnPropertyChanged(nameof(NotYetAsked));
                }
            }
        }


        bool _notYetAsked = true;
        public bool NotYetAsked 
        { 
            get { return _notYetAsked; }
            set 
            {
                if (_notYetAsked != value)
                {
                    _notYetAsked = value;
                    OnPropertyChanged(nameof(NotYetAsked));
                }                 
            } 
        }

        bool _specialIntroWasNotPlayed=true;
        public bool SpecialIntroWasNotPlayed
        {
            get { return _specialIntroWasNotPlayed; }
            set
            {
                if (_specialIntroWasNotPlayed != value)
                {
                    _specialIntroWasNotPlayed = value;
                    OnPropertyChanged(nameof(SpecialIntroWasNotPlayed));
                }
            }
        }


        public QuestionType QuestionType { get; set; } = QuestionType.Text;
       
        public Question(string questionText, string questionAnswer, int price, QuestionType questionType = QuestionType.Text, bool notYetAsked = true, string topicName="" )
        {
            QuestionText = questionText;
            QuestionAnswer = questionAnswer;
            Price = price;
            NotYetAsked = notYetAsked;
            QuestionType = questionType;
            TopicName=topicName;
        }
        public Question(string topicName, string questionText, string questionAnswer, int price, QuestionType questionType = QuestionType.Text, string mediaLink = "00000000-0000-0000-0000-000000000000")
        {
            TopicName = topicName;
            QuestionText = questionText;
            QuestionAnswer = questionAnswer;
            Price = price;
            QuestionType = questionType;
            MediaLink = mediaLink;
        }

        public Question()
        {

        }

    }
}
