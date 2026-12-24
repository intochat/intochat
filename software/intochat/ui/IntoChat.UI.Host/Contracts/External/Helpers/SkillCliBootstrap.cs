namespace IntoChat.Modules.Apps;

public static class SkillCliBootstrap
{
    public static Func<string, SoftwareSkillPackage?>? ShippedSkillResolver { get; set; }
}
