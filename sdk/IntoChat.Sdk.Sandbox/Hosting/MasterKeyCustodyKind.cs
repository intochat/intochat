namespace IntoChat.Host.Custody;

public enum MasterKeyCustodyKind
{
    Configured = 0,
    Tpm = 1,
    File = 2,
    EphemeralRam = 3,
}
