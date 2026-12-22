namespace DigitalBrain.UI;

[AttributeUsage(AttributeTargets.Method | AttributeTargets.Class | AttributeTargets.Struct, Inherited = false, AllowMultiple = true)]
public sealed class DesignComponentAttribute(
    string component,
    string flutterSymbol,
    string csharpSnippet,
    string flutterTemplate) : Attribute
{
    public string Component { get; } = string.IsNullOrWhiteSpace(component)
        ? throw new ArgumentException("Design component name cannot be empty.", nameof(component))
        : component.Trim();

    public string FlutterSymbol { get; } = string.IsNullOrWhiteSpace(flutterSymbol)
        ? throw new ArgumentException("Client primitive symbol cannot be empty.", nameof(flutterSymbol))
        : flutterSymbol.Trim();

    public string CSharpSnippet { get; } = string.IsNullOrWhiteSpace(csharpSnippet)
        ? throw new ArgumentException("C# snippet cannot be empty.", nameof(csharpSnippet))
        : csharpSnippet.Trim();

    public string FlutterTemplate { get; } = string.IsNullOrWhiteSpace(flutterTemplate)
        ? throw new ArgumentException("Client template cannot be empty.", nameof(flutterTemplate))
        : flutterTemplate.Trim();

    public string? CatalogKind { get; init; }
}
