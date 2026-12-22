using IntoChat.OS.Modules.Options;

namespace IntoChat.OS.Aspire.Hosting;

public interface IIntoChatOSModuleHosting
{
    ModuleId Module { get; }
    void Configure(IntoChatOSBuilder brain);
}
