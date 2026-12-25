using SvoyaIgra.Shared.Constants;
using SvoyaIgra.Game.ViewModels.Helpers;

namespace SvoyaIgra.Game.Metadata
{
    public class Player : ViewModelBase
    {
        string _name { get; set; }
        /// <summary>
        /// The name on the play screen and of the session's team: set by Update names, a loaded session or a restored
        /// results file. Another name also replaces <see cref="DraftName"/>; the same one leaves what the host is typing:
        /// before the start every change in the Question setup loads the session again.
        /// </summary>
        public string Name
        {
            get { return _name; }
            set
            {
                value ??= string.Empty;
                if (value == _name) return;
                _name = value;
                OnPropertyChanged(nameof(Name));
                DraftName = _name;
            }
        }

        string _draftName = string.Empty;
        /// <summary>The name in the setup box as the host types it (an empty one stays empty while editing); Update names makes it the Name.</summary>
        public string DraftName
        {
            get => _draftName;
            set
            {
                value ??= string.Empty;
                if (value.Length > DbConstants.StringLength) value = value[..DbConstants.StringLength]; // a longer one is not saved
                if (value == _draftName) return;
                _draftName = value;
                OnPropertyChanged(nameof(DraftName));
            }
        }
        int _score = 0;
        public int Score 
        { 
            get
            {
                return _score;
            }
            set
            {
                if (_score != value)
                {
                    _score = value;
                    OnPropertyChanged(nameof(Score));
                }
                
            }
        }
        public string ColorCode { get; set; }
        public bool isActive { get; set; } = true;

        bool _isInQueue = true;
        public bool isInQueue
        {
            get => _isInQueue;
            set { if (value == _isInQueue) return; _isInQueue = value; OnPropertyChanged(nameof(isInQueue)); }
        }

        bool _isSelected;
        public bool isSelected
        {
            get => _isSelected;
            set { if (value == _isSelected) return; _isSelected = value; OnPropertyChanged(nameof(isSelected)); }
        }

        public Player(string name, string colorCode)
        {
            Name = name;
            ColorCode = colorCode;
        }
    }
}
