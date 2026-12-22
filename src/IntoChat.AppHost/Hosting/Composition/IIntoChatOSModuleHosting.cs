using IntoChat.Modules.Options;

namespace IntoChat.Aspire.Hosting;

public interface IIntoChatOSModuleHosting
{
    ModuleId Module { get; }
    void Configure(IntoChatOSBuilder brain);
}
