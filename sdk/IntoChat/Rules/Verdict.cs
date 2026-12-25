namespace IntoChat;

[GenerateSerializer, Alias("brain.verdict")]
public sealed record Verdict([property: Id(0)] bool Allowed, [property: Id(1)] string Reason)
{
    [Id(2)] public string Rule { get; init; } = "";

    public static Verdict Allow() => new(true, "");
    public static Verdict Reject(string reason) => new(false, reason);
}
