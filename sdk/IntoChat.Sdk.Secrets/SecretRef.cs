using System.Text.Json.Serialization;

namespace IntoChat.Capabilities.Secrets;

public enum SecretStatus
{
    Unset = 0,

    Set = 1,
}

[GenerateSerializer]
public sealed record SecretRef
{
    public const string NamedPrefix = "named:";

    [Id(0), JsonPropertyName("reference")]
    public string Reference { get; init; } = "";

    [Id(1), JsonPropertyName("label")]
    public string Label { get; init; } = "";

    [Id(2), JsonPropertyName("status")]
    public SecretStatus Status { get; init; }

    [JsonIgnore]
    public bool IsSet => Status == SecretStatus.Set;

    [JsonIgnore]
    public bool IsNamed => Reference?.StartsWith(NamedPrefix, StringComparison.Ordinal) == true;

    public static SecretRef Unset(string reference, string label) => new() { Reference = reference, Label = label, Status = SecretStatus.Unset };

    public override string ToString() => $"secret {Reference} ({(IsSet ? "set" : "unset")})";
}
