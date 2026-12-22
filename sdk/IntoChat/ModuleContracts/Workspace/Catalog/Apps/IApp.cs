using IntoChat.Access;

namespace IntoChat.Modules.Apps;

[IntoChat.Contracts.NeuronAlias("apps.app2"), IntoChat.Contracts.DefaultNeuronType("apps.app2")]
public interface IApp
{
    [IntoChat.Contracts.ReadOnlyCall, IntoChat.Contracts.Interleaves] Task<AppSnapshot> Read();
    [IntoChat.Contracts.CallTimeout(600_000)] Task<AppSnapshot> Configure(Dictionary<string, string> settings, Dictionary<string, string> connections);
    [IntoChat.Contracts.CallTimeout(600_000)] Task<AppSnapshot> Rollback(string version);
    Task<AppBundle> Export();
    Task<AppSnapshot> Publish();
    [Public] Task<AppBundle> ExportPublished();
    [Public, IntoChat.Contracts.ReadOnlyCall] Task<AppBundle> ExportRelease(string version, string digest);
    [IntoChat.Contracts.CallTimeout(600_000)] Task<AppSnapshot> Import(AppBundle bundle, AppOrigin? origin = null, AppInstallReceipt? installation = null);
    [IntoChat.Contracts.CallTimeout(600_000)] Task<AppSnapshot> Replace(AppBundle bundle, AppOrigin? origin = null);
    [IntoChat.Contracts.CallTimeout(600_000)] Task Delete();
    Task<Guid> Request(string operation, string input);
    Task<Guid> Emit(string signal, string args);
}
