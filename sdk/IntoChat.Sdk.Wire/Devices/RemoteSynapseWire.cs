namespace IntoChat.Modules.Devices.Link;

public enum LinkState { NotJoined = 0, Connected = 1, Offline = 2, Revoked = 3 }

public sealed record LinkStatus(
    LinkState State, Uri? Server, string DeviceName, DateTimeOffset? LastContactedAt,
    bool AllowClientCodeSandbox = false, string[]? AdvertisedCapabilities = null, string? CircleId = null,
    bool AllowWindowsFolderGateway = false, bool AllowConsole = false, string[]? ConsentedFolderRoots = null,
    bool AllowConnectedEngineering = false);

public sealed record RemoteSynapseCall(string CallId, string Capability, string PayloadJson, bool Streaming, string? TargetMachineId = null);
public sealed record RemoteSynapseResult(string CallId, bool Ok, string? PayloadJson, string? Error);
public sealed record RemoteSynapseChunk(string CallId, long Seq, string? PayloadJson, bool Done, string? Error);

public static class RemoteSynapseCapabilities
{
    public const string Chat = "chat";
    public const string Sandbox = "sandbox";
    public const string Engineering = "engineering";
    public const string PcResource = "pc-resource";
}
