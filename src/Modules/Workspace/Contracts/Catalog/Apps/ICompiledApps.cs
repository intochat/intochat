namespace IntoChat.OS.Modules.Apps;

public sealed record CompiledApp(string Name, string Title);

public interface ICompiledApps
{
    IReadOnlyList<CompiledApp> List();
}
