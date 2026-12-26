namespace SvoyaIgra.Agents;

/// <param name="Port">0: any free one.</param>
/// <param name="Key">Every request has to bring it: "Authorization: Bearer …".</param>
public sealed record AgentServerOptions(int Port, string Key);

/// <summary>One call of a tool, for the log on the screen.</summary>
/// <param name="Summary">What was asked, or why it failed.</param>
public sealed record AgentCall(DateTime At, string Tool, bool IsError, string Summary);
