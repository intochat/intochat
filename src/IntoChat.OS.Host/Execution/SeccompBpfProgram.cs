using System.Buffers.Binary;
using System.Runtime.InteropServices;

namespace IntoChat.OS.Host.Execution;

/// <summary>
/// Deterministic <c>seccomp-bpf</c> (<c>struct sock_filter</c>, 8 bytes per instruction) compiler for
/// <c>IntoChat.OS.Sandbox</c> (<c>bwrap --seccomp &lt;fd&gt;</c>) and <c>intochat-gpu-ns</c> (#946).
/// <list type="bullet">
/// <item>Validates <c>seccomp_data.arch</c> (<c>AUDIT_ARCH_X86_64</c> or <c>AUDIT_ARCH_AARCH64</c>) and kills 32-bit compat / x32 ABI syscall bypasses immediately with <c>SECCOMP_RET_KILL_PROCESS</c>.</item>
/// <item>Blocks ring-0 exploit primitives (<c>bpf</c>, <c>ptrace</c>, <c>io_uring_setup</c>/<c>enter</c>/<c>register</c>, <c>userfaultfd</c>, <c>perf_event_open</c>, <c>kexec_load</c>, <c>kexec_file_load</c>, <c>mount</c>, <c>umount2</c>, <c>pivot_root</c>, <c>init_module</c>, <c>finit_module</c>, <c>delete_module</c>, <c>keyctl</c>, <c>add_key</c>, <c>request_key</c>, <c>unshare</c>, <c>setns</c>, <c>open_by_handle_at</c>) with <c>SECCOMP_RET_ERRNO(EPERM)</c>.</item>
/// <item>In <see cref="BuildSandboxFilter"/>, additionally filters <c>socket(domain, ...)</c> so ONLY <c>AF_UNIX</c> (<c>1</c>) and <c>AF_LOCAL</c> are permitted while <c>AF_INET</c> (<c>2</c>), <c>AF_INET6</c> (<c>10</c>), <c>AF_NETLINK</c> (<c>16</c>), <c>AF_PACKET</c> (<c>17</c>), and <c>AF_VSOCK</c> (<c>40</c>) return <c>EPERM</c>.</item>
/// </list>
/// </summary>
public static class SeccompBpfProgram
{
    public const uint AuditArchX86_64 = 0xC000003EU;
    public const uint AuditArchAarch64 = 0xC00000B7U;
    public const uint AuditArchI386 = 0x40000003U;
    public const uint X32SyscallBit = 0x40000000U;

    // Classic BPF instruction classes (<linux/filter.h>)
    public const ushort BpfLd = 0x00;
    public const ushort BpfW = 0x00;
    public const ushort BpfAbs = 0x20;
    public const ushort BpfJmp = 0x05;
    public const ushort BpfJeq = 0x10;
    public const ushort BpfJge = 0x30;
    public const ushort BpfK = 0x00;
    public const ushort BpfRet = 0x06;

    // struct seccomp_data field offsets (<linux/seccomp.h>)
    public const uint OffsetNr = 0;
    public const uint OffsetArch = 4;
    public const uint OffsetArg0Low = 16;

    // Return verdicts
    public const uint SeccompRetKillProcess = 0x80000000U;
    public const uint SeccompRetErrnoMask = 0x00050000U;
    public const uint SeccompRetAllow = 0x7FFF0000U;
    public const uint ErrnoEperm = 1U;
    public const uint SeccompRetEperm = SeccompRetErrnoMask | ErrnoEperm;

    // Address families (<bits/socket.h>)
    public const uint AfUnix = 1U;

    // Linux x86_64 syscall numbers
    private static readonly uint[] BlockedSyscallsX64 =
    [
        41,  // socket is handled specially in Sandbox; NOT in this unconditional array!
        101, // ptrace
        155, // pivot_root
        165, // mount
        166, // umount2
        175, // init_module
        176, // delete_module
        246, // kexec_load
        248, // add_key
        249, // request_key
        250, // keyctl
        272, // unshare
        298, // perf_event_open
        304, // open_by_handle_at
        308, // setns
        313, // finit_module
        320, // kexec_file_load
        321, // bpf
        323, // userfaultfd
        425, // io_uring_setup
        426, // io_uring_enter
        427, // io_uring_register
        430, // fsopen
        431, // fsconfig
        432, // fsmount
        442, // mount_setattr
    ];

    // Exact unconditional blocked list for x86_64 (without 41 socket)
    private static readonly uint[] UnconditionalBlockedX64 =
        [.. BlockedSyscallsX64.Where(static nr => nr != 41)];

    // Linux arm64 (generic asm-generic/unistd.h) syscall numbers
    private static readonly uint[] UnconditionalBlockedArm64 =
    [
        39,  // umount2
        40,  // mount
        41,  // pivot_root
        97,  // unshare
        104, // kexec_load
        105, // init_module
        106, // delete_module
        117, // ptrace
        217, // add_key
        218, // request_key
        219, // keyctl
        241, // perf_event_open
        265, // open_by_handle_at
        268, // setns
        273, // finit_module
        280, // bpf
        282, // userfaultfd
        294, // kexec_file_load
        425, // io_uring_setup
        426, // io_uring_enter
        427, // io_uring_register
        430, // fsopen
        431, // fsconfig
        432, // fsmount
        442, // mount_setattr
    ];

    public const uint SocketSyscallX64 = 41U;
    public const uint SocketSyscallArm64 = 198U;

    public static byte[] BuildSandboxFilter(Architecture architecture)
        => CompileFilter(architecture, restrictSocketToAfUnixOnly: true);

    public static byte[] BuildGpuJailFilter(Architecture architecture)
        => CompileFilter(architecture, restrictSocketToAfUnixOnly: false);

    private static byte[] CompileFilter(Architecture architecture, bool restrictSocketToAfUnixOnly)
    {
        var (expectedArch, blockedNrs, socketNr, rejectX32) = architecture switch
        {
            Architecture.X64 => (AuditArchX86_64, UnconditionalBlockedX64, SocketSyscallX64, true),
            Architecture.Arm64 => (AuditArchAarch64, UnconditionalBlockedArm64, SocketSyscallArm64, false),
            _ => throw new PlatformNotSupportedException($"Seccomp-BPF filter generation supports X64 and Arm64, got '{architecture}'."),
        };

        var insns = new List<(ushort Code, byte Jt, byte Jf, uint K)>(64)
        {
            // [0] Load seccomp_data.arch
            (BpfLd | BpfW | BpfAbs, 0, 0, OffsetArch),
            // [1] If arch == expectedArch jump +1 (skip kill), else fall through to kill
            (BpfJmp | BpfJeq | BpfK, 1, 0, expectedArch),
            // [2] Wrong architecture (e.g. i386 int 0x80) -> KILL_PROCESS
            (BpfRet | BpfK, 0, 0, SeccompRetKillProcess),
            // [3] Load seccomp_data.nr
            (BpfLd | BpfW | BpfAbs, 0, 0, OffsetNr),
        };

        if (rejectX32)
        {
            // Reject x32 ABI bit (>= 0x40000000) with KILL_PROCESS
            insns.Add((BpfJmp | BpfJge | BpfK, 0, 1, X32SyscallBit));
            insns.Add((BpfRet | BpfK, 0, 0, SeccompRetKillProcess));
        }

        // For each blocked syscall: JEQ nr -> EPERM (jt=0 -> next insn is RET EPERM; jf=1 -> skip RET EPERM)
        // Simple 2-instruction block per syscall keeps jump offsets trivial (0/1) and bug-free (< 70 insns total, well under 4096 BPF max).
        foreach (var nr in blockedNrs)
        {
            insns.Add((BpfJmp | BpfJeq | BpfK, 0, 1, nr));
            insns.Add((BpfRet | BpfK, 0, 0, SeccompRetEperm));
        }

        if (restrictSocketToAfUnixOnly)
        {
            // If nr == socketNr -> inspect arg0 (domain); else jump over 4 instructions to ALLOW
            insns.Add((BpfJmp | BpfJeq | BpfK, 0, 4, socketNr));
            insns.Add((BpfLd | BpfW | BpfAbs, 0, 0, OffsetArg0Low));
            // AF_UNIX == 1 (AF_LOCAL == 1): if domain == 1 -> ALLOW, else -> EPERM
            insns.Add((BpfJmp | BpfJeq | BpfK, 0, 1, AfUnix));
            insns.Add((BpfRet | BpfK, 0, 0, SeccompRetAllow));
            insns.Add((BpfRet | BpfK, 0, 0, SeccompRetEperm));
        }

        insns.Add((BpfRet | BpfK, 0, 0, SeccompRetAllow));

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

    /// <summary>
    /// Evaluates a compiled <c>sock_filter[]</c> program against a synthetic <c>(arch, syscallNr, arg0)</c> tuple.
    /// Used by unit verification and preflight self-checks.
    /// </summary>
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
            var insn = program.Slice(pc * 8, 8);
            var code = BinaryPrimitives.ReadUInt16LittleEndian(insn[..2]);
            var jt = insn[2];
            var jf = insn[3];
            var k = BinaryPrimitives.ReadUInt32LittleEndian(insn[4..8]);

            switch (code)
            {
                case BpfLd | BpfW | BpfAbs:
                    acc = k switch
                    {
                        OffsetNr => syscallNr,
                        OffsetArch => arch,
                        OffsetArg0Low => (uint)(arg0 & 0xFFFFFFFFUL),
                        _ => throw new InvalidOperationException($"Unsupported seccomp_data offset {k}."),
                    };
                    pc++;
                    break;

                case BpfJmp | BpfJeq | BpfK:
                    pc += 1 + (acc == k ? jt : jf);
                    break;

                case BpfJmp | BpfJge | BpfK:
                    pc += 1 + (acc >= k ? jt : jf);
                    break;

                case BpfRet | BpfK:
                    return k;

                default:
                    throw new InvalidOperationException($"Unsupported BPF opcode 0x{code:X4} at pc={pc}.");
            }
        }

        throw new InvalidOperationException("BPF filter terminated without a RET instruction.");
    }
}
