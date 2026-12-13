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

/// <summary>
/// Signed UKI PCR 11 + raw Secure Boot PCR 7 policy descriptor for <c>TPM2_PolicyPCR</c> and <c>TPM2_PolicyAuthorize</c>.
/// </summary>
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

/// <summary>
/// Direct file-descriptor transport for the Linux kernel in-kernel TPM 2.0 Resource Manager (<c>/dev/tpmrm0</c>).
/// </summary>
public sealed class DevTpmRm0Transport : ITpm2Transport
{
    public const string DefaultDevicePath = "/dev/tpmrm0";

    private readonly FileStream _stream;

    public DevTpmRm0Transport(string devicePath = DefaultDevicePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(devicePath);
        if (!File.Exists(devicePath))
        {
            throw new Tpm2CustodyException(Tpm2DiagnosticCode.DeviceUnavailable, $"Linux TPM 2.0 Resource Manager '{devicePath}' is not present.");
        }

        _stream = new FileStream(devicePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None, bufferSize: 0);
    }

    public static bool IsAvailable(string devicePath = DefaultDevicePath)
        => OperatingSystem.IsLinux() && File.Exists(devicePath);

    public ReadOnlySpan<byte> Transmit(ReadOnlySpan<byte> commandBuffer, Span<byte> responseBuffer)
    {
        if (commandBuffer.Length < 10)
        {
            throw new ArgumentException("TPM 2.0 command header must be at least 10 bytes.", nameof(commandBuffer));
        }

        if (responseBuffer.Length < 10)
        {
            throw new ArgumentException("TPM 2.0 response buffer must be at least 10 bytes.", nameof(responseBuffer));
        }

        _stream.Write(commandBuffer);
        _stream.Flush();

        var totalRead = _stream.Read(responseBuffer);
        if (totalRead < 10)
        {
            throw new Tpm2CustodyException(Tpm2DiagnosticCode.ProtocolError, $"Truncated TPM 2.0 response header ({totalRead} bytes).");
        }

        var declaredSize = (int)BinaryPrimitives.ReadUInt32BigEndian(responseBuffer[2..6]);
        if (declaredSize < 10 || declaredSize > responseBuffer.Length)
        {
            throw new Tpm2CustodyException(Tpm2DiagnosticCode.ProtocolError, $"Invalid TPM 2.0 response length {declaredSize}.");
        }

        while (totalRead < declaredSize)
        {
            var n = _stream.Read(responseBuffer[totalRead..declaredSize]);
            if (n <= 0)
            {
                throw new Tpm2CustodyException(Tpm2DiagnosticCode.ProtocolError, "Unexpected EOF reading TPM 2.0 response.");
            }

            totalRead += n;
        }

        return responseBuffer[..declaredSize];
    }

    public void Dispose() => _stream.Dispose();
}

/// <summary>
/// TCP / Unix Domain Socket transport speaking the Microsoft/IBM/swtpm TPM 2.0 simulator framing
/// (<c>TPM_SEND_COMMAND = 8</c>, locality <c>0</c>, 4-byte command size, command bytes, 4-byte response size, response bytes, 4-byte trailer ack).
/// Also supports raw unframed <c>swtpm socket --tpm2</c> channels when <paramref name="useSimulatorFraming"/> is <see langword="false"/>.
/// </summary>
public sealed class SwtpmSocketTransport : ITpm2Transport
{
    private const uint TpmSignalPowerOn = 1;
    private const uint TpmSignalNvOn = 11;
    private const uint TpmSendCommand = 8;

    private readonly Socket _dataSocket;
    private readonly Socket? _controlSocket;
    private readonly bool _useSimulatorFraming;

    public SwtpmSocketTransport(Socket dataSocket, Socket? controlSocket = null, bool useSimulatorFraming = true)
    {
        _dataSocket = dataSocket ?? throw new ArgumentNullException(nameof(dataSocket));
        _controlSocket = controlSocket;
        _useSimulatorFraming = useSimulatorFraming;
    }

    public static SwtpmSocketTransport ConnectTcp(string host, int commandPort, int? controlPort = null, bool useSimulatorFraming = true)
    {
        var data = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        data.Connect(host, commandPort);

        Socket? ctrl = null;
        if (controlPort is { } cp)
        {
            ctrl = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
            ctrl.Connect(host, cp);
            SendControlCommand(ctrl, TpmSignalPowerOn);
            SendControlCommand(ctrl, TpmSignalNvOn);
        }

        return new SwtpmSocketTransport(data, ctrl, useSimulatorFraming);
    }

    private static void SendControlCommand(Socket ctrl, uint cmd)
    {
        Span<byte> buf = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(buf, cmd);
        ctrl.Send(buf);
        ReadExact(ctrl, buf);
    }

    public ReadOnlySpan<byte> Transmit(ReadOnlySpan<byte> commandBuffer, Span<byte> responseBuffer)
    {
        if (!_useSimulatorFraming)
        {
            _dataSocket.Send(commandBuffer);
            ReadExact(_dataSocket, responseBuffer[..10]);
            var rawLen = (int)BinaryPrimitives.ReadUInt32BigEndian(responseBuffer[2..6]);
            if (rawLen < 10 || rawLen > responseBuffer.Length)
            {
                throw new Tpm2CustodyException(Tpm2DiagnosticCode.ProtocolError, $"Invalid swtpm raw response size {rawLen}.");
            }

            if (rawLen > 10)
            {
                ReadExact(_dataSocket, responseBuffer[10..rawLen]);
            }

            return responseBuffer[..rawLen];
        }

        Span<byte> prefix = stackalloc byte[9];
        BinaryPrimitives.WriteUInt32BigEndian(prefix[0..4], TpmSendCommand);
        prefix[4] = 0; // Locality 0
        BinaryPrimitives.WriteUInt32BigEndian(prefix[5..9], (uint)commandBuffer.Length);
        _dataSocket.Send(prefix);
        _dataSocket.Send(commandBuffer);

        Span<byte> sizeBuf = stackalloc byte[4];
        ReadExact(_dataSocket, sizeBuf);
        var respLen = (int)BinaryPrimitives.ReadUInt32BigEndian(sizeBuf);
        if (respLen < 10 || respLen > responseBuffer.Length)
        {
            throw new Tpm2CustodyException(Tpm2DiagnosticCode.ProtocolError, $"Invalid swtpm simulator response size {respLen}.");
        }

        ReadExact(_dataSocket, responseBuffer[..respLen]);
        Span<byte> ack = stackalloc byte[4];
        ReadExact(_dataSocket, ack);
        return responseBuffer[..respLen];
    }

    private static void ReadExact(Socket socket, Span<byte> target)
    {
        var offset = 0;
        while (offset < target.Length)
        {
            var n = socket.Receive(target[offset..]);
            if (n <= 0)
            {
                throw new Tpm2CustodyException(Tpm2DiagnosticCode.ProtocolError, "Unexpected EOF from swtpm socket.");
            }

            offset += n;
        }
    }

    public void Dispose()
    {
        _dataSocket.Dispose();
        _controlSocket?.Dispose();
    }
}
