using System.Text.Json.Serialization;
using Orleans;

namespace IntoChat.OS.Modules.Apps;

[GenerateSerializer, Alias("apps.source")]
[JsonPolymorphic(TypeDiscriminatorPropertyName = "$source")]
[JsonDerivedType(typeof(Brain), "brain")]
[JsonDerivedType(typeof(Shipped), "shipped")]
public abstract record AppSource
{
    [GenerateSerializer, Alias("apps.source-brain")]
    public sealed record Brain([property: Id(0)] string AccountId, [property: Id(1)] string BrainId) : AppSource;

    [GenerateSerializer, Alias("apps.source-shipped")]
    public sealed record Shipped : AppSource;
}
