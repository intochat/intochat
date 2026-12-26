namespace IntoChat.Sdk.Sandbox.Hosting;

public enum MasterKeyCustodyKind
{
    Configured = 0,
    Tpm = 1,
    File = 2,
    EphemeralRam = 3,
}
