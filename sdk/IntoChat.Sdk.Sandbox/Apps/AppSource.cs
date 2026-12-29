using System.Text.Json.Serialization;
using IntoChat.Sdk.Sandbox;
using IntoChat.Sdk.Sandbox.Catalog;
using IntoChat.Sdk.Sandbox.Marketplace;
using IntoChat.Sdk.Sandbox.Packages;

namespace IntoChat.Sdk.Sandbox.Apps;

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
