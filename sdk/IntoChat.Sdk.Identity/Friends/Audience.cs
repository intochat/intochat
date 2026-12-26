using System.Text.Json.Serialization;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;

namespace IntoChat.Sdk.Identity.Friends;

[GenerateSerializer, Alias("identity.audience")]
[JsonPolymorphic(TypeDiscriminatorPropertyName = "kind")]
[JsonDerivedType(typeof(Public), "public")]
[JsonDerivedType(typeof(Friends), "friends")]
[JsonDerivedType(typeof(Only), "only")]
public abstract record Audience
{
    [GenerateSerializer, Alias("identity.audience.public")]
    public sealed record Public : Audience;

    [GenerateSerializer, Alias("identity.audience.friends")]
    public sealed record Friends : Audience;

    [GenerateSerializer, Alias("identity.audience.only")]
    public sealed record Only([property: Id(0)] AccountId[] Accounts) : Audience;

    public static Audience FromLegacy(string? circle) => circle?.Trim().ToLowerInvariant() switch
    {
        null or "" or "public" => new Public(),
        "friends" => new Friends(),
        _ => new Only([]),
    };
}
