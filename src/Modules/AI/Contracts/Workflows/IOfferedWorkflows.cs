namespace IntoChat.OS.Modules.AI.Workflows;

public interface IOfferedWorkflows
{
    OfferedWorkflow[] List();
}

public sealed record OfferedWorkflow(string Name, string Description);
