namespace SvoyaIgra.Shared.Entities;

/// <summary>The rounds a topic is for. The digits of the number are the rounds; it is stored in the database and written in a CSV.</summary>
public enum TopicRounds
{
    /// <summary>Not said: any round. Always so for a final topic.</summary>
    Any = 0,
    First = 1,
    Second = 2,
    Third = 3,
    FirstOrSecond = 12,
    SecondOrThird = 23,
}
