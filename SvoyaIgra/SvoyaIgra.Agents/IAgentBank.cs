using ModelContextProtocol;

namespace SvoyaIgra.Agents;

/// <param name="Kind">"Round" or "Final".</param>
/// <param name="Rounds">The rounds the topic is for; empty: any.</param>
/// <param name="MissingLevels">Levels without a question; the topic cannot fill its row of the board.</param>
public sealed record AgentTopic(int Id, string Name, string Lang, string Kind, IReadOnlyList<int> Rounds, int Questions, IReadOnlyList<int> MissingLevels);

/// <summary>
/// The question bank as an agent sees it. No names of people, no notes of hosts, no paths and no addresses: what is returned
/// here leaves this PC with the model the agent uses.
/// </summary>
public interface IAgentBank
{
    Task<IReadOnlyList<AgentTopic>> GetTopicsAsync(string? lang, bool onlyIncomplete);
}

/// <summary>The bank says no; the agent gets the message. The text of any other exception stays here.</summary>
public sealed class AgentRefusedException(string message) : McpException(message);
