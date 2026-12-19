using Aspire.Hosting.ApplicationModel;

namespace IntoChat.OS.Aspire.Hosting;

public sealed class IntoChatOSModuleBuilder<TModule>(IntoChatOSBuilder intoChatOSBuilder)
    where TModule : IIntoChatOSModuleHosting, new()
{
    private static readonly string ModuleId = new TModule().Module.ToString();

    public IntoChatOSBuilder IntoChatOSBuilder { get; } = intoChatOSBuilder;

    public IResourceBuilder<IntoChatOSModuleResource> Resource
        => IntoChatOSBuilder.GetOrAddModuleNode(ModuleId);

    public void AddProjection(IntoChatOSModuleProjection projection)
        => IntoChatOSBuilder.AddProjection(projection);

    public TState GetOrAddProjection<TState>(Func<IntoChatOSBuilder, TState> create)
        where TState : IntoChatOSModuleProjection
    {
        var state = IntoChatOSBuilder.GetOrAddState(create, out var added);
        if (added)
        {
            AddProjection(state);
        }

        return state;
    }
}
