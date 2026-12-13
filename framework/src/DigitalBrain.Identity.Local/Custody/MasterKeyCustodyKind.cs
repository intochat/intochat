namespace DigitalBrain.Identity.Local.Custody;

/// <summary>Where a host's master-key custody root lives.</summary>
public enum MasterKeyCustodyKind
{
    /// <summary>Derived from a configured root key.</summary>
    Configured = 0,

    /// <summary>Held in hardware (TPM).</summary>
    Tpm = 1,

    /// <summary>Stored in an owner-only file under the host's state directory.</summary>
    File = 2,

    /// <summary>Held purely in non-swappable mlock()ed volatile RAM (zeroed on USB yank or shutdown).</summary>
    EphemeralRam = 3,

    /// <summary>Derived at boot from high-memory Argon2id passphrase + optional CTAP2 FIDO2 hmac-secret hardware token.</summary>
    PortableFido2 = 4,

    /// <summary>Held in ARM64 mobile discrete hardware security module (Titan M2 / StrongBox Keymaster).</summary>
    StrongBox = 5,
}
