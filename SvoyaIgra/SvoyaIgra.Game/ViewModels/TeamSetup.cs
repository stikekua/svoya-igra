using System.Collections.ObjectModel;
using SvoyaIgra.Dal.Dto;
using SvoyaIgra.Game.ViewModels.Helpers;

namespace SvoyaIgra.Game.ViewModels;

/// <summary>A team in the People step of the Question setup: its slot (button colour), name and members.</summary>
public class TeamSetup : ViewModelBase
{
    private static readonly string[] Colors = ["#E53935", "#43A047", "#1E88E5", "#FDD835"];

    public int Index { get; }
    public string ColorCode => Colors[Index];

    private string _name;
    public string Name
    {
        get => _name;
        set
        {
            if (_name == value) return;
            _name = value;
            OnPropertyChanged(nameof(Name));
        }
    }

    public ObservableCollection<PersonDto> Members { get; } = [];

    /// <summary>Person chosen in the team's "add" combo box.</summary>
    private PersonDto? _candidate;
    public PersonDto? Candidate
    {
        get => _candidate;
        set
        {
            _candidate = value;
            OnPropertyChanged(nameof(Candidate));
        }
    }

    public RelayCommand AddMemberCommand { get; }
    public RelayCommand RemoveMemberCommand { get; }
    public RelayCommand RenameCommand { get; }

    public TeamSetup(QuestionsSetupViewModel setup, TeamDto team)
    {
        Index = team.Index;
        _name = team.Name;
        foreach (var m in team.Members) Members.Add(m);
        AddMemberCommand = new RelayCommand(async _ => { if (Candidate is { } p) await setup.AddMemberAsync(this, p); }, _ => !setup.IsReadOnly);
        RemoveMemberCommand = new RelayCommand(async p => { if (p is PersonDto person) await setup.RemoveMemberAsync(this, person); }, _ => !setup.IsReadOnly);
        RenameCommand = new RelayCommand(async _ => await setup.RenameTeamAsync(this, Name));
    }
}
