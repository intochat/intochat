using System.Text.Json.Serialization;

namespace IntoChat.Modules.Apps;

[GenerateSerializer]
[JsonPolymorphic(TypeDiscriminatorPropertyName = "$source")]
[JsonDerivedType(typeof(Brain), "brain")]
[JsonDerivedType(typeof(Shipped), "shipped")]
public abstract record AppSource
{
    [GenerateSerializer]
    public sealed record Brain([property: Id(0)] string AccountId, [property: Id(1)] string BrainId) : AppSource;

    [GenerateSerializer]
    public sealed record Shipped : AppSource;
}
