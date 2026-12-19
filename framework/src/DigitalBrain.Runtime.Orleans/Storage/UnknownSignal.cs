using System.Text.Json;
using DigitalBrain.Kernel;

namespace DigitalBrain.Runtime.Orleans.Storage;

internal sealed record UnknownSignal(string Type) : Signal, IUntypedSignal
{
    public byte[]? Json { get; init; }
    public string Alias => Type;
    public JsonElement Payload => JsonElement.Parse(Json ?? "null"u8);
    public bool Equals(UnknownSignal? other) => other is not null && string.Equals(Type, other.Type, StringComparison.Ordinal);
    public override int GetHashCode() => StringComparer.Ordinal.GetHashCode(Type);
}
