namespace IntoChat.Sdk.AI.Ino;

public sealed record InoToolResult(string Text, InoCard? Card = null, bool Ok = true);
