using IntoChat.Access;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Friends;
using IntoChat.Sdk.Sandbox;
using IntoChat.Sdk.Sandbox.Catalog;
using IntoChat.Sdk.Sandbox.Marketplace;
using IntoChat.Sdk.Sandbox.Packages;
using Orleans;
using Orleans.Concurrency;

namespace IntoChat.Sdk.Sandbox.Apps;

[IntoChat.Contracts.NeuronAlias("apps.app2"), IntoChat.Contracts.DefaultNeuronType("apps.app2")]
public interface IApp : IGrainWithStringKey
{
    [ReadOnly, AlwaysInterleave] Task<AppSnapshot> Read();
    [ResponseTimeout("00:10:00")] Task<AppSnapshot> Configure(Dictionary<string, string> settings, Dictionary<string, string> connections);
    [ResponseTimeout("00:10:00")] Task<AppSnapshot> Rollback(string version);
    Task<SoftwareAppPackage> Export();
    Task<AppSnapshot> Publish();
    [Public] Task<SoftwareAppPackage> ExportPublished();
    [Public, ReadOnly] Task<SoftwareAppPackage> ExportRelease(string version, string digest);
    [ResponseTimeout("00:10:00")] Task<AppSnapshot> Import(SoftwareAppPackage bundle, AppOrigin? origin = null, AppInstallReceipt? installation = null);
    [ResponseTimeout("00:10:00")] Task<AppSnapshot> Replace(SoftwareAppPackage bundle, AppOrigin? origin = null);
    [ResponseTimeout("00:10:00")] Task Delete();
    Task<Guid> Request(string operation, string input);
    Task<Guid> Emit(string signal, string args);
}
