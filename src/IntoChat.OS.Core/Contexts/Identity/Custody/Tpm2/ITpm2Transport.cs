using System.Buffers.Binary;
using System.Net.Sockets;
using System.Security.Cryptography;

namespace IntoChat.OS.Host.Custody.Tpm2;

public enum Tpm2DiagnosticCode
{
    Unknown = 0,
    DeviceUnavailable = 1,
    DictionaryAttackLockout = 2,
    PolicyFail = 3,
    PcrChanged = 4,
    NvNotInitialized = 5,
    NvCounterRollbackRefused = 6,
    ProtocolError = 7,
}

public sealed class Tpm2CustodyException : CryptographicException
{
    public Tpm2DiagnosticCode Code { get; }

    public uint TpmResponseCode { get; }

    public Tpm2CustodyException(Tpm2DiagnosticCode code, uint tpmResponseCode, string message)
        : base(message)
    {
        Code = code;
        TpmResponseCode = tpmResponseCode;
    }

    public Tpm2CustodyException(Tpm2DiagnosticCode code, string message, Exception? inner = null)
        : base(message, inner)
    {
        Code = code;
        TpmResponseCode = 0;
    }

    public Tpm2CustodyException()
    {
        Code = Tpm2DiagnosticCode.Unknown;
    }

    public Tpm2CustodyException(string message) : base(message)
    {
        Code = Tpm2DiagnosticCode.Unknown;
    }

    public Tpm2CustodyException(string message, Exception inner) : base(message, inner)
    {
        Code = Tpm2DiagnosticCode.Unknown;
    }

    public static Tpm2CustodyException FromResponseCode(uint rc, string commandName)
    {
        const uint TpmRcLockout = 0x00000921;
        const uint TpmRcPolicyFail = 0x0000019D;
        const uint TpmRcPolicyFailFmt1Mask = 0x000000BF;
        const uint TpmRcPolicyFailBase = 0x0000009D;
        const uint TpmRcPcrChanged = 0x00000128;
        const uint TpmRcValueBase = 0x00000084;
        const uint TpmRcHandleNotFound = 0x0000018B;

        if (rc == TpmRcLockout)
        {
            return new Tpm2CustodyException(
                Tpm2DiagnosticCode.DictionaryAttackLockout,
                rc,
                $"TPM 2.0 chip is in dictionary-attack lockout (TPM_RC_LOCKOUT 0x{rc:X}) during {commandName}. Wait for the hardware lockout recovery interval or authorize owner lockout reset.");
        }

        if (rc == TpmRcPcrChanged)
        {
            return new Tpm2CustodyException(
                Tpm2DiagnosticCode.PcrChanged,
                rc,
                $"TPM 2.0 PCR register state changed mid-session (TPM_RC_PCR_CHANGED 0x{rc:X}) during {commandName}.");
        }

        if (rc == TpmRcPolicyFail
            || (rc & TpmRcPolicyFailFmt1Mask) == TpmRcPolicyFailBase
            || (rc & TpmRcPolicyFailFmt1Mask) == TpmRcValueBase)
        {
            return new Tpm2CustodyException(
                Tpm2DiagnosticCode.PolicyFail,
                rc,
                $"TPM 2.0 PCR 7 Secure Boot or signed PCR 11 UKI authorization failed (TPM_RC_POLICY_FAIL 0x{rc:X}) during {commandName}; boot chain measurement does not match sealed policy.");
        }

        if ((rc & 0xFF) == (TpmRcHandleNotFound & 0xFF))
        {
            return new Tpm2CustodyException(
                Tpm2DiagnosticCode.NvNotInitialized,
                rc,
                $"TPM 2.0 handle or NV index was not found (0x{rc:X}) during {commandName}.");
        }

        return new Tpm2CustodyException(
            Tpm2DiagnosticCode.ProtocolError,
            rc,
            $"TPM 2.0 command {commandName} failed with response code 0x{rc:X8}.");
    }
}

public readonly record struct TpmHandle(uint Value)
{
    public static readonly TpmHandle RhOwner = new(0x40000001);
    public static readonly TpmHandle RhNull = new(0x40000007);
    public static readonly TpmHandle RsPw = new(0x40000009);
}

public sealed record Tpm2SealedBlob(byte[] PrivateBlob, byte[] PublicBlob);

public sealed record Tpm2PcrPolicy(
    int[] RawPcrIndices,
    byte[]? AuthorizedSignerPublicKeySpki = null,
    byte[]? PolicyRef = null,
    int[]? SignedUkiPcrIndices = null,
    byte[]? SignedUkiPolicyDigestSignatureDer = null);

public interface ITpm2Transport : IDisposable
{
    ReadOnlySpan<byte> Transmit(ReadOnlySpan<byte> commandBuffer, Span<byte> responseBuffer);
}
