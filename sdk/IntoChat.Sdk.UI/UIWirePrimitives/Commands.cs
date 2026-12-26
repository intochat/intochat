using IntoChat.Sdk.UI.Screens;
using IntoChat.Sdk.UI.Signals;
using IntoChat.Sdk.UI.WebView;
using IntoChat.Sdk.UI.Kit;
using IntoChat.Sdk.UI.Models;
using IntoChat.Sdk.UI.Nodes;
using IntoChat.Sdk.UI.Synapses;
using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace IntoChat.Sdk.UI.UIWirePrimitives;

[GenerateSerializer, Alias("ui.command")]
public sealed record Command(
    [property: Id(0)] string Target,
    [property: Id(1)] string Signal,
    [property: Id(2)] JsonElement? Args = null,
    [property: Id(3), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] JsonElement? Props = null)
{
    [JsonConstructor]
    [SuppressMessage("CodeQuality", "IDE0051:Remove unused private members", Justification = "Bound by System.Text.Json deserialization.")]
    private Command(string? target, string signal, JsonElement? args, JsonElement? props, string? owner)
        : this(target ?? (owner is not null ? "." : null!), signal, args, props)
    {
    }

    [JsonInclude, JsonPropertyName("owner"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    [SuppressMessage("Performance", "CA1822:Mark members as static", Justification = "Instance member required by JsonConstructor parameter binding.")]
    [SuppressMessage("CodeQuality", "IDE0051:Remove unused private members", Justification = "Bound by JsonConstructor for legacy wire views.")]
    private string? Owner => null;

    public bool Equals(Command? other) => other is not null && Target == other.Target && Signal == other.Signal
        && Args?.GetRawText() == other.Args?.GetRawText() && Props?.GetRawText() == other.Props?.GetRawText();

    public override int GetHashCode() => HashCode.Combine(Target, Signal, Args?.GetRawText(), Props?.GetRawText());
}

[AttributeUsage(AttributeTargets.Parameter | AttributeTargets.Property, AllowMultiple = true)]
public sealed class ShowcaseAttribute(string exampleJson) : Attribute
{
    public string ExampleJson { get; } = exampleJson;
}

[AttributeUsage(AttributeTargets.Parameter | AttributeTargets.Property)]
public sealed class EphemeralAttribute : Attribute;

[AttributeUsage(AttributeTargets.Class, AllowMultiple = true, Inherited = false)]
public sealed class PublishesAttribute(Type signal) : Attribute
{
    public Type Signal { get; } = signal;
}
