namespace IntoChat.OS.Modules.AI.Memory;

/// <summary>
/// Marks a contract whose operation keys follow the agent's assigned <see cref="MemoryScope"/> when the runtime exposes it
/// as model tools: a specialist's memory, working-memory and session-journal tools are keyed to its own scope, never chosen by
/// the model.
/// </summary>
[AttributeUsage(AttributeTargets.Interface, Inherited = false)]
public sealed class MemoryScopedAttribute : Attribute;
