using SvoyaIgra.Game.ViewModels.Helpers;

namespace SvoyaIgra.Game.Metadata
{
    /// <summary>A topic of the final on the strike screen (cockpit and play screen).</summary>
    public class FinalTopic : ViewModelBase
    {
        public FinalTopic(Question question) => Question = question;

        public Question Question { get; }
        public int TopicOrder => Question.TopicOrder;
        public string Name => Question.TopicName;

        private bool _isStruck;
        public bool IsStruck
        {
            get => _isStruck;
            set { if (value == _isStruck) return; _isStruck = value; OnPropertyChanged(nameof(IsStruck)); }
        }

        private string _struckBy;
        /// <summary>Whose turn it was when the host struck the topic out; null for one struck because another was played.</summary>
        public string StruckBy
        {
            get => _struckBy;
            set { if (value == _struckBy) return; _struckBy = value; OnPropertyChanged(nameof(StruckBy)); }
        }

        private bool _isLast;
        /// <summary>The one topic left: the final.</summary>
        public bool IsLast
        {
            get => _isLast;
            set { if (value == _isLast) return; _isLast = value; OnPropertyChanged(nameof(IsLast)); }
        }
    }
}
