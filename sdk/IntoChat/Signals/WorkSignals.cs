using System.Security.Cryptography;
using System.Text;
using IntoChat.Sdk.Wire;

namespace IntoChat.Signals;

[Signal("work.updated")]
public sealed record WorkUpdated(
    string WorkId,
    string Owner,
    string Title,
    WorkStatus Status,
    int Done = 0,
    int Total = 1,
    string? Detail = null) : Signal
{
    public static string IdFor(string owner, string key)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(owner);
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        var bytes = Encoding.UTF8.GetBytes($"{owner.Trim()}|{key.Trim()}");
        return Convert.ToHexStringLower(SHA256.HashData(bytes))[..24];
    }
}

[Signal("work.input")]
public sealed record WorkInputProvided(
    string WorkId,
    string Action,
    string? Input = null) : Signal;
