namespace IntoChat.OS.Modules.AI.Workflows;

internal sealed class OfferedWorkflows(IEnumerable<WorkflowDefinition> definitions) : IOfferedWorkflows
{
    public OfferedWorkflow[] List() => [.. definitions.Select(definition => new OfferedWorkflow(definition.Name, definition.Description))];
}
