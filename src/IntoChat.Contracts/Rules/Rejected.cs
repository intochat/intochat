namespace IntoChat.Rules;

[Signal("rule.rejected")]
public sealed record Rejected(string Operation, string[] Rules, string[] Messages) : Signal;
