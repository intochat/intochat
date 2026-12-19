using System.Buffers.Binary;
using System.Net.Sockets;

namespace IntoChat.OS.Host.Custody.Tpm2;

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

        return ReadRemaining(_stream, responseBuffer, totalRead, declaredSize);
    }

    private static ReadOnlySpan<byte> ReadRemaining(FileStream stream, Span<byte> responseBuffer, int totalRead, int declaredSize)
    {
        while (totalRead < declaredSize)
        {
            var n = stream.Read(responseBuffer[totalRead..declaredSize]);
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
            return TransmitRaw(commandBuffer, responseBuffer);
        }

        Span<byte> prefix = stackalloc byte[9];
        BinaryPrimitives.WriteUInt32BigEndian(prefix[0..4], TpmSendCommand);
        prefix[4] = 0;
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

    private ReadOnlySpan<byte> TransmitRaw(ReadOnlySpan<byte> commandBuffer, Span<byte> responseBuffer)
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
