using System.ComponentModel;
using ModelContextProtocol.Server;

namespace SvoyaIgra.Agents;

/// <summary>The commands of the agents. They decide nothing: every rule is behind <see cref="IAgentBank"/>.</summary>
[McpServerToolType]
public sealed class BankTools(IAgentBank bank)
{
    [McpServerTool(Name = "bank_overview", Title = "Topics of the bank", ReadOnly = true, OpenWorld = false)]
    [Description("All topics of the question bank with their Ids, how many questions they have and which levels lack one.")]
    public Task<IReadOnlyList<AgentTopic>> OverviewAsync(
        [Description("Only topics in this language, for example \"ru\"")] string? lang = null,
        [Description("Only round topics that lack a question for some level")] bool onlyIncomplete = false) => bank.GetTopicsAsync(lang, onlyIncomplete);
}
