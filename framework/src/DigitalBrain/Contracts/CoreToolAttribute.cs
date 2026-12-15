namespace DigitalBrain.Contracts;

/// <summary>
/// Marks a neuron contract method as a language-agnostic core agent tool: it stays offered when an agent turn narrows a large
/// tool set for a prompt that matches no tool lexically. Tool-selection metadata only; it never grants access to a caller.
/// </summary>
[AttributeUsage(AttributeTargets.Method, Inherited = false)]
public sealed class CoreToolAttribute : Attribute;
