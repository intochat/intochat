using Microsoft.Agents.AI.Workflows;

namespace IntoChat.OS.Modules.AI.Workflows;

public sealed record WorkflowDefinition(string Name, string Description, Func<Workflow> Build);
