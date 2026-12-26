namespace IntoChat.Treg;

internal sealed record SkillFile(
    string Name,
    string Content,
    string? Source = null);