using DigitalBrain.Access;
using DigitalBrain.Units;

namespace IntoChat.OS.Modules.Apps;

[DigitalBrain.Contracts.NeuronAlias("apps.app2"), DigitalBrain.Contracts.DefaultNeuronType("apps.app2")]
public interface IApp
{
    [DigitalBrain.Contracts.ReadOnlyCall, DigitalBrain.Contracts.Interleaves] Task<AppSnapshot> Read();
    [DigitalBrain.Contracts.CallTimeout(600_000)] Task<AppSnapshot> Configure(Dictionary<string, string> settings, Dictionary<string, string> connections);
    [DigitalBrain.Contracts.CallTimeout(600_000)] Task<AppSnapshot> Rollback(string version);
    Task<AppBundle> Export();
    Task<AppSnapshot> Publish();
    [Public] Task<AppBundle> ExportPublished();
    [Public, DigitalBrain.Contracts.ReadOnlyCall] Task<AppBundle> ExportRelease(string version, string digest);
    [DigitalBrain.Contracts.CallTimeout(600_000)] Task<AppSnapshot> Import(AppBundle bundle, AppOrigin? origin = null, AppInstallReceipt? installation = null);
    [DigitalBrain.Contracts.CallTimeout(600_000)] Task<AppSnapshot> Replace(AppBundle bundle, AppOrigin? origin = null);
    [DigitalBrain.Contracts.CallTimeout(600_000)] Task Delete();
    Task<Guid> Request(string operation, string input);
    Task<Guid> Emit(string signal, string args);
}
