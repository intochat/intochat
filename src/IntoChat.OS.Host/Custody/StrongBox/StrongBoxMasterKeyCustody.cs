using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using DigitalBrain.Identity.Local.Custody;

namespace IntoChat.OS.Host.Custody.StrongBox;

public enum KeymintSecurityLevel
{
    Software = 0,
    TrustedEnvironment = 1,
    StrongBox = 2,
}

public enum AvbVerifiedBootState
{
    UnlockedOrange = 0,
    SelfSignedYellowVerified = 1,
    VendorGreenVerified = 2,
    RedCorrupted = 3,
}

public sealed record StrongBoxHardwareAttestationState(
    KeymintSecurityLevel SecurityLevel,
    AvbVerifiedBootState VerifiedBootState,
    bool BootloaderLocked,
    byte[] AvbVerifiedBootHash32,
    ulong AntiRollbackCounter);

public sealed record WeaverThrottleReply(
    bool PinAccepted,
    byte[]? WeaverSecret32,
    TimeSpan RetryDelayRequired,
    int RemainingAttemptsBeforeWipe);

public interface IStrongBoxKeymintTransport
{
    StrongBoxHardwareAttestationState QueryHardwareState();

    WeaverThrottleReply VerifyWeaverPin(uint slotId, ReadOnlySpan<byte> ownerPinUtf8);

    byte[] GenerateHardwareBoundKeyBlob(bool requireRollbackResistance, ReadOnlySpan<byte> verifiedBootHash32);

    byte[] HardwareAesGcmEncrypt(
        ReadOnlySpan<byte> keyBlob,
        ReadOnlySpan<byte> nonce12,
        ReadOnlySpan<byte> plaintext,
        ReadOnlySpan<byte> aad);

    byte[] HardwareAesGcmDecrypt(
        ReadOnlySpan<byte> keyBlob,
        ReadOnlySpan<byte> nonce12,
        ReadOnlySpan<byte> ciphertextWithTag,
        ReadOnlySpan<byte> aad);
}

/// <summary>
/// Smartphone hardware key custody (<see cref="MasterKeyCustodyKind.StrongBox"/>) backed by Google Titan M2 /
/// Qualcomm SPU StrongBox (<c>IKeyMintDevice/strongbox</c>, <c>SECURITY_LEVEL_STRONGBOX</c>) and hardware-timed
/// <c>android.hardware.weaver</c> PIN brute-force throttling (#983):
/// <list type="bullet">
/// <item>Refuses <see cref="KeymintSecurityLevel.Software"/> unconditionally (and requires explicit opt-in for TrustZone TEE fallback on non-StrongBox SoCs).</item>
/// <item>Requires a re-locked bootloader (<see cref="AvbVerifiedBootState.SelfSignedYellowVerified"/> or <see cref="AvbVerifiedBootState.VendorGreenVerified"/>) with <c>TAG_ROLLBACK_RESISTANCE</c>.</item>
/// <item>Zero plaintext root key ever enters ARM64 main CPU DRAM: AES-256-GCM wrapping executes inside the isolated StrongBox secure element with <c>AAD = (accountId | context | avbBootHash)</c>.</item>
/// </list>
/// </summary>
public sealed class StrongBoxMasterKeyCustody : IMasterKeyCustody
{
    public const byte CurrentVersion = 1;
    private static ReadOnlySpan<byte> Magic => "ICSB"u8;

    private readonly IStrongBoxKeymintTransport _keymint;
    private readonly bool _allowTrustZoneFallback;
    private readonly Lock _gate = new();
    private byte[]? _hardwareKeyBlob;
    private byte[]? _boundAvbHash32;

    public StrongBoxMasterKeyCustody(
        IStrongBoxKeymintTransport keymint,
        bool allowTrustZoneFallback = false)
    {
        _keymint = keymint ?? throw new ArgumentNullException(nameof(keymint));
        _allowTrustZoneFallback = allowTrustZoneFallback;
        ValidateHardwarePostureOrThrow();
    }

    public StrongBoxHardwareAttestationState ValidateHardwarePostureOrThrow()
    {
        var state = _keymint.QueryHardwareState();
        if (state.SecurityLevel == KeymintSecurityLevel.Software)
        {
            throw new CryptographicException(
                "StrongBoxMasterKeyCustody refuses SOFTWARE Keymint emulation; dedicated StrongBox SE (Titan M2 / Qualcomm SPU) is required.");
        }

        if (state.SecurityLevel == KeymintSecurityLevel.TrustedEnvironment && !_allowTrustZoneFallback)
        {
            throw new CryptographicException(
                "StrongBoxMasterKeyCustody requires SECURITY_LEVEL_STRONGBOX unless allowTrustZoneFallback is explicitly enabled.");
        }

        if (!state.BootloaderLocked
            || state.VerifiedBootState is not (AvbVerifiedBootState.SelfSignedYellowVerified or AvbVerifiedBootState.VendorGreenVerified))
        {
            throw new CryptographicException(
                $"StrongBoxMasterKeyCustody refuses unlocked or unverified AVB bootloader state ({state.VerifiedBootState}, locked={state.BootloaderLocked}). Re-lock Verified Boot with avb_pkmd.bin.");
        }

        if (state.AvbVerifiedBootHash32 is not { Length: 32 })
        {
            throw new CryptographicException("StrongBox hardware state is missing the 32-byte AVB VerifiedBootHash.");
        }

        return state;
    }

    public WeaverThrottleReply UnlockColdBootWithWeaverPin(uint weaverSlotId, string ownerPin)
    {
        ArgumentException.ThrowIfNullOrEmpty(ownerPin);
        _ = ValidateHardwarePostureOrThrow();
        var pinBytes = Encoding.UTF8.GetBytes(ownerPin);
        try
        {
            var reply = _keymint.VerifyWeaverPin(weaverSlotId, pinBytes);
            if (!reply.PinAccepted)
            {
                throw new CryptographicException(
                    $"StrongBox Weaver hardware PIN rejected; hardware delay {reply.RetryDelayRequired.TotalSeconds:0}s enforced ({reply.RemainingAttemptsBeforeWipe} attempts remaining).");
            }

            return reply;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(pinBytes);
        }
    }

    public byte[] Wrap(string accountId, string context, byte[] secret)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(accountId);
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(secret);

        var (keyBlob, avbHash) = EnsureHardwareKeyBlob();
        var nonce = RandomNumberGenerator.GetBytes(12);
        var aad = BuildAad(accountId, context, avbHash);
        var cipherWithTag = _keymint.HardwareAesGcmEncrypt(keyBlob, nonce, secret, aad);

        // Wire envelope: 'ICSB' (4B) | version=1 (1B) | keyBlobLen (2B BE) | keyBlob | nonce (12B) | cipherWithTag
        var output = new byte[4 + 1 + 2 + keyBlob.Length + 12 + cipherWithTag.Length];
        Magic.CopyTo(output.AsSpan(0, 4));
        output[4] = CurrentVersion;
        BinaryPrimitives.WriteUInt16BigEndian(output.AsSpan(5, 2), (ushort)keyBlob.Length);
        keyBlob.CopyTo(output.AsSpan(7, keyBlob.Length));
        nonce.CopyTo(output.AsSpan(7 + keyBlob.Length, 12));
        cipherWithTag.CopyTo(output.AsSpan(7 + keyBlob.Length + 12));
        return output;
    }

    public byte[] Unwrap(string accountId, string context, byte[] wrapped)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(accountId);
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(wrapped);

        if (wrapped.Length < 4 + 1 + 2 + 12 + 16 || !wrapped.AsSpan(0, 4).SequenceEqual(Magic))
        {
            throw new CryptographicException("Wrapped secret does not carry a valid ICSB StrongBox custody header.");
        }

        if (wrapped[4] != CurrentVersion)
        {
            throw new CryptographicException($"Unsupported ICSB StrongBox custody version {wrapped[4]}.");
        }

        var state = ValidateHardwarePostureOrThrow();
        var blobLen = BinaryPrimitives.ReadUInt16BigEndian(wrapped.AsSpan(5, 2));
        if (wrapped.Length < 7 + blobLen + 12 + 16)
        {
            throw new CryptographicException("Truncated ICSB StrongBox key blob envelope.");
        }

        var keyBlob = wrapped.AsSpan(7, blobLen);
        var nonce = wrapped.AsSpan(7 + blobLen, 12);
        var cipherWithTag = wrapped.AsSpan(7 + blobLen + 12);
        var aad = BuildAad(accountId, context, state.AvbVerifiedBootHash32);
        return _keymint.HardwareAesGcmDecrypt(keyBlob, nonce, cipherWithTag, aad);
    }

    private (byte[] KeyBlob, byte[] AvbHash32) EnsureHardwareKeyBlob()
    {
        var state = ValidateHardwarePostureOrThrow();
        lock (_gate)
        {
            if (_hardwareKeyBlob is null || _boundAvbHash32 is null
                || !CryptographicOperations.FixedTimeEquals(_boundAvbHash32, state.AvbVerifiedBootHash32))
            {
                _hardwareKeyBlob = _keymint.GenerateHardwareBoundKeyBlob(
                    requireRollbackResistance: true,
                    verifiedBootHash32: state.AvbVerifiedBootHash32);
                _boundAvbHash32 = (byte[])state.AvbVerifiedBootHash32.Clone();
            }

            return (_hardwareKeyBlob, _boundAvbHash32);
        }
    }

    private static byte[] BuildAad(string accountId, string context, ReadOnlySpan<byte> avbBootHash32)
    {
        var prefix = Encoding.UTF8.GetBytes($"strongbox-keymint-v1|{accountId}|{context}|");
        var aad = new byte[prefix.Length + avbBootHash32.Length];
        prefix.CopyTo(aad, 0);
        avbBootHash32.CopyTo(aad.AsSpan(prefix.Length));
        return aad;
    }
}
