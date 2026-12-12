namespace DigitalBrain.UI;

/// <summary>
/// Binds a declarative server-driven UI contract, builder, or view node to its corresponding
/// design-system component and client primitive symbol for CodeConnect manifest generation and SDK documentation.
/// </summary>
/// <param name="component">Canonical design-system component path (for example <c>"Control/Button"</c> or <c>"Feedback/Toast"</c>).</param>
/// <param name="flutterSymbol">Public client primitive class or widget name exported by the UI barrel (for example <c>"UiMixButton"</c>).</param>
/// <param name="csharpSnippet">Canonical C# DSL snippet demonstrating the server-driven UI builder or node.</param>
/// <param name="flutterTemplate">Client CodeConnect widget template with property placeholders.</param>
[AttributeUsage(AttributeTargets.Method | AttributeTargets.Class | AttributeTargets.Struct, Inherited = false, AllowMultiple = true)]
public sealed class DesignComponentAttribute(
    string component,
    string flutterSymbol,
    string csharpSnippet,
    string flutterTemplate) : Attribute
{
    /// <summary>Canonical design-system component path.</summary>
    public string Component { get; } = string.IsNullOrWhiteSpace(component)
        ? throw new ArgumentException("Design component name cannot be empty.", nameof(component))
        : component.Trim();

    /// <summary>Public client primitive class or widget name exported by the UI barrel.</summary>
    public string FlutterSymbol { get; } = string.IsNullOrWhiteSpace(flutterSymbol)
        ? throw new ArgumentException("Client primitive symbol cannot be empty.", nameof(flutterSymbol))
        : flutterSymbol.Trim();

    /// <summary>Canonical C# DSL snippet demonstrating the server-driven UI builder or node.</summary>
    public string CSharpSnippet { get; } = string.IsNullOrWhiteSpace(csharpSnippet)
        ? throw new ArgumentException("C# snippet cannot be empty.", nameof(csharpSnippet))
        : csharpSnippet.Trim();

    /// <summary>Client CodeConnect widget template with property placeholders.</summary>
    public string FlutterTemplate { get; } = string.IsNullOrWhiteSpace(flutterTemplate)
        ? throw new ArgumentException("Client template cannot be empty.", nameof(flutterTemplate))
        : flutterTemplate.Trim();

    /// <summary>Optional view-node or control-neuron catalog kind (for example <c>"control.button"</c>, <c>"infoBar"</c>) linking live UI Gallery documentation.</summary>
    public string? CatalogKind { get; init; }
}
