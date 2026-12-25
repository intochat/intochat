using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;

namespace IntoChat.Signals;

[JsonConverter(typeof(JsonStringEnumConverter<WorkStatus>))]
public enum WorkStatus
{
    [JsonStringEnumMemberName("running")] Running = 0,
    [JsonStringEnumMemberName("waiting_input")] WaitingInput = 1,
    [JsonStringEnumMemberName("completed")] Completed = 2,
    [JsonStringEnumMemberName("failed")] Failed = 3,
    [JsonStringEnumMemberName("cancelled")] Cancelled = 4,
}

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
