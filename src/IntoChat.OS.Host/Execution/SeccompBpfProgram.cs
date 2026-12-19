using System.Buffers.Binary;
using System.Runtime.InteropServices;

namespace IntoChat.OS.Host.Execution;

public static class SeccompBpfProgram
{
    public const uint AuditArchX86_64 = 0xC000003EU;
    public const uint AuditArchAarch64 = 0xC00000B7U;
    public const uint AuditArchI386 = 0x40000003U;
    public const uint X32SyscallBit = 0x40000000U;

    public const ushort BpfLd = 0x00;
    public const ushort BpfW = 0x00;
    public const ushort BpfAbs = 0x20;
    public const ushort BpfJmp = 0x05;
    public const ushort BpfJeq = 0x10;
    public const ushort BpfJge = 0x30;
    public const ushort BpfK = 0x00;
    public const ushort BpfRet = 0x06;

    public const uint OffsetNr = 0;
    public const uint OffsetArch = 4;
    public const uint OffsetArg0Low = 16;

    public const uint SeccompRetKillProcess = 0x80000000U;
    public const uint SeccompRetErrnoMask = 0x00050000U;
    public const uint SeccompRetAllow = 0x7FFF0000U;
    public const uint ErrnoEperm = 1U;
    public const uint SeccompRetEperm = SeccompRetErrnoMask | ErrnoEperm;

    public const uint AfUnix = 1U;
    public const uint SocketSyscallX64 = 41U;
    public const uint SocketSyscallArm64 = 198U;

    private static readonly uint[] UnconditionalBlockedX64 =
    [
        101, 155, 165, 166, 175, 176, 246, 248, 249, 250, 272, 298,
        304, 308, 313, 320, 321, 323, 425, 426, 427, 430, 431, 432, 442,
    ];

    private static readonly uint[] UnconditionalBlockedArm64 =
    [
        39, 40, 41, 97, 104, 105, 106, 117, 217, 218, 219, 241,
        265, 268, 273, 280, 282, 294, 425, 426, 427, 430, 431, 432, 442,
    ];

    public static byte[] BuildSandboxFilter(Architecture architecture)
        => CompileFilter(architecture, restrictSocketToAfUnixOnly: true);

    public static byte[] BuildGpuJailFilter(Architecture architecture)
        => CompileFilter(architecture, restrictSocketToAfUnixOnly: false);

    public static uint EvaluateFilter(ReadOnlySpan<byte> program, uint arch, uint syscallNr, ulong arg0 = 0)
    {
        if (program.IsEmpty || program.Length % 8 != 0)
        {
            throw new ArgumentException("Invalid BPF program byte length.", nameof(program));
        }

        var count = program.Length / 8;
        var pc = 0;
        uint acc = 0;

        while (pc >= 0 && pc < count)
        {
            var verdict = StepInstruction(program.Slice(pc * 8, 8), arch, syscallNr, arg0, ref pc, ref acc);
            if (verdict is { } result)
            {
                return result;
            }
        }

        throw new InvalidOperationException("BPF filter terminated without a RET instruction.");
    }

    private static byte[] CompileFilter(Architecture architecture, bool restrictSocketToAfUnixOnly)
    {
        var (expectedArch, blockedNrs, socketNr, rejectX32) = architecture switch
        {
            Architecture.X64 => (AuditArchX86_64, UnconditionalBlockedX64, SocketSyscallX64, true),
            Architecture.Arm64 => (AuditArchAarch64, UnconditionalBlockedArm64, SocketSyscallArm64, false),
            _ => throw new PlatformNotSupportedException($"Seccomp-BPF filter generation supports X64 and Arm64, got '{architecture}'."),
        };

        var insns = BuildInstructions(expectedArch, blockedNrs, socketNr, rejectX32, restrictSocketToAfUnixOnly);
        return SerializeInstructions(insns);
    }

    private static List<(ushort Code, byte Jt, byte Jf, uint K)> BuildInstructions(
        uint expectedArch, uint[] blockedNrs, uint socketNr, bool rejectX32, bool restrictSocketToAfUnixOnly)
    {
        var insns = new List<(ushort Code, byte Jt, byte Jf, uint K)>(64)
        {
            (BpfLd | BpfW | BpfAbs, 0, 0, OffsetArch), (BpfJmp | BpfJeq | BpfK, 1, 0, expectedArch),
            (BpfRet | BpfK, 0, 0, SeccompRetKillProcess), (BpfLd | BpfW | BpfAbs, 0, 0, OffsetNr),
        };
        if (rejectX32) { insns.Add((BpfJmp | BpfJge | BpfK, 0, 1, X32SyscallBit)); insns.Add((BpfRet | BpfK, 0, 0, SeccompRetKillProcess)); }
        foreach (var nr in blockedNrs) { insns.Add((BpfJmp | BpfJeq | BpfK, 0, 1, nr)); insns.Add((BpfRet | BpfK, 0, 0, SeccompRetEperm)); }
        if (restrictSocketToAfUnixOnly)
        {
            insns.Add((BpfJmp | BpfJeq | BpfK, 0, 4, socketNr)); insns.Add((BpfLd | BpfW | BpfAbs, 0, 0, OffsetArg0Low));
            insns.Add((BpfJmp | BpfJeq | BpfK, 0, 1, AfUnix)); insns.Add((BpfRet | BpfK, 0, 0, SeccompRetAllow));
            insns.Add((BpfRet | BpfK, 0, 0, SeccompRetEperm));
        }
        insns.Add((BpfRet | BpfK, 0, 0, SeccompRetAllow));
        return insns;
    }

    private static byte[] SerializeInstructions(List<(ushort Code, byte Jt, byte Jf, uint K)> insns)
    {
        var bytes = new byte[insns.Count * 8];
        for (var i = 0; i < insns.Count; i++)
        {
            var span = bytes.AsSpan(i * 8, 8);
            BinaryPrimitives.WriteUInt16LittleEndian(span[..2], insns[i].Code);
            span[2] = insns[i].Jt;
            span[3] = insns[i].Jf;
            BinaryPrimitives.WriteUInt32LittleEndian(span[4..8], insns[i].K);
        }

        return bytes;
    }

    private static uint? StepInstruction(
        ReadOnlySpan<byte> insn, uint arch, uint syscallNr, ulong arg0, ref int pc, ref uint acc)
    {
        var (code, jt, jf, k) = (BinaryPrimitives.ReadUInt16LittleEndian(insn[..2]), insn[2], insn[3], BinaryPrimitives.ReadUInt32LittleEndian(insn[4..8]));
        switch (code)
        {
            case BpfLd | BpfW | BpfAbs:
                acc = k switch { OffsetNr => syscallNr, OffsetArch => arch, OffsetArg0Low => (uint)(arg0 & 0xFFFFFFFFUL), _ => throw new InvalidOperationException($"Unsupported seccomp_data offset {k}.") };
                pc++;
                return null;
            case BpfJmp | BpfJeq | BpfK: pc += 1 + (acc == k ? jt : jf); return null;
            case BpfJmp | BpfJge | BpfK: pc += 1 + (acc >= k ? jt : jf); return null;
            case BpfRet | BpfK: return k;
            default: throw new InvalidOperationException($"Unsupported BPF opcode 0x{code:X4} at pc={pc}.");
        }
    }
}
