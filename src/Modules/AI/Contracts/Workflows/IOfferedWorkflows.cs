namespace IntoChat.OS.Modules.AI.Workflows;

// The workflows this host offers, by name and description. The definitions, with their Agent Framework factories, stay in the AI
// module; other modules list them through this.
public interface IOfferedWorkflows
{
    OfferedWorkflow[] List();
}

public sealed record OfferedWorkflow(string Name, string Description);
