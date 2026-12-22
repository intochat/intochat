namespace IntoChat.Modules.Apps.Tests.Unit;

public sealed class ShellAppFacts
{
    [Fact]
    public void ModuleListNamesTheAppsModuleAndNoSecretFields()
    {
        _ = typeof(IntoChat.Modules.Apps.WorkspaceModule);
        var rows = InstalledModulesNeuron.ListModules();
        var apps = Assert.Single(rows, row => row.Id == "apps");
        Assert.Equal(nameof(WorkspaceModule), apps.Name);
        var json = InstalledModulesNeuron.Json();
        Assert.Contains("\"id\":\"apps\"", json, StringComparison.Ordinal);
        Assert.DoesNotContain("\"secret\"", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("\"token\"", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("\"account\"", json, StringComparison.OrdinalIgnoreCase);
    }
}
