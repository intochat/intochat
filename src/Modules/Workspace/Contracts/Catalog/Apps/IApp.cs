using IntoChat.OS.Access;

namespace IntoChat.OS.Modules.Apps;

[IntoChat.OS.Contracts.NeuronAlias("apps.app2"), IntoChat.OS.Contracts.DefaultNeuronType("apps.app2")]
public interface IApp
{
    [IntoChat.OS.Contracts.ReadOnlyCall, IntoChat.OS.Contracts.Interleaves] Task<AppSnapshot> Read();
    [IntoChat.OS.Contracts.CallTimeout(600_000)] Task<AppSnapshot> Configure(Dictionary<string, string> settings, Dictionary<string, string> connections);
    [IntoChat.OS.Contracts.CallTimeout(600_000)] Task<AppSnapshot> Rollback(string version);
    Task<AppBundle> Export();
    Task<AppSnapshot> Publish();
    [Public] Task<AppBundle> ExportPublished();
    [Public, IntoChat.OS.Contracts.ReadOnlyCall] Task<AppBundle> ExportRelease(string version, string digest);
    [IntoChat.OS.Contracts.CallTimeout(600_000)] Task<AppSnapshot> Import(AppBundle bundle, AppOrigin? origin = null, AppInstallReceipt? installation = null);
    [IntoChat.OS.Contracts.CallTimeout(600_000)] Task<AppSnapshot> Replace(AppBundle bundle, AppOrigin? origin = null);
    [IntoChat.OS.Contracts.CallTimeout(600_000)] Task Delete();
    Task<Guid> Request(string operation, string input);
    Task<Guid> Emit(string signal, string args);
}
