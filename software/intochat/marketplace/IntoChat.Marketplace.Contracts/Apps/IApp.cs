using IntoChat.Access;

namespace IntoChat.Modules.Apps;

[IntoChat.Contracts.NeuronAlias("apps.app2"), IntoChat.Contracts.DefaultNeuronType("apps.app2")]
public interface IApp : Orleans.IGrainWithStringKey
{
    [Orleans.Concurrency.ReadOnly, Orleans.Concurrency.AlwaysInterleave] Task<AppSnapshot> Read();
    [Orleans.ResponseTimeout("00:10:00")] Task<AppSnapshot> Configure(Dictionary<string, string> settings, Dictionary<string, string> connections);
    [Orleans.ResponseTimeout("00:10:00")] Task<AppSnapshot> Rollback(string version);
    Task<SoftwareAppPackage> Export();
    Task<AppSnapshot> Publish();
    [Public] Task<SoftwareAppPackage> ExportPublished();
    [Public, Orleans.Concurrency.ReadOnly] Task<SoftwareAppPackage> ExportRelease(string version, string digest);
    [Orleans.ResponseTimeout("00:10:00")] Task<AppSnapshot> Import(SoftwareAppPackage bundle, AppOrigin? origin = null, AppInstallReceipt? installation = null);
    [Orleans.ResponseTimeout("00:10:00")] Task<AppSnapshot> Replace(SoftwareAppPackage bundle, AppOrigin? origin = null);
    [Orleans.ResponseTimeout("00:10:00")] Task Delete();
    Task<Guid> Request(string operation, string input);
    Task<Guid> Emit(string signal, string args);
}
