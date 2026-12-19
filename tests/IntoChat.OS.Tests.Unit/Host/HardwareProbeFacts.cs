using System.ComponentModel;
using IntoChat.OS.Host.Devices;
using IntoChat.OS.Host.Execution;

namespace IntoChat.OS.Tests.Unit.Host;

public sealed class HardwareProbeFacts
{
    private const long MiB = 1024L * 1024L;

    [Fact]
    public void NvidiaSmiReadsNameAndMemoryOfEveryGpu()
    {
        var gpus = NvidiaSmi.Parse("NVIDIA GeForce RTX 4070, 12288\r\n\r\n  RTX A6000, 24576 MiB \n");

        Assert.Equal([new NvidiaGpu("NVIDIA GeForce RTX 4070", 12288 * MiB), new NvidiaGpu("RTX A6000", 24576 * MiB)], gpus);
        Assert.Equal(36L * 1024 * MiB, gpus.Sum(static gpu => gpu.MemoryBytes));
        Assert.Equal("RTX A6000, 24576 MiB", gpus[1].ToString());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" \n \r\n")]
    [InlineData(", 8192")]
    public void NvidiaSmiWithoutAGpuNameReadsNoGpu(string? output) => Assert.Empty(NvidiaSmi.Parse(output));

    [Fact]
    public void NvidiaSmiKeepsAGpuWhoseMemoryIsUnreadable()
        => Assert.Equal([new NvidiaGpu("Tesla T4", 0)], NvidiaSmi.Parse("Tesla T4, [N/A]"));

    [Fact]
    public void NvidiaSmiAsksForNameAndMemoryWithoutUnits()
    {
        HostProcessRequest? asked = null;
        var gpus = NvidiaSmi.Query(request =>
        {
            asked = request;
            return new HostProcessResult(0, "RTX 3060, 12288\n", string.Empty);
        });

        Assert.Equal([new NvidiaGpu("RTX 3060", 12288 * MiB)], gpus);
        Assert.Equal("nvidia-smi", asked!.FileName);
        Assert.Equal(["--query-gpu=name,memory.total", "--format=csv,noheader,nounits"], asked.Arguments);
        Assert.Equal(TimeSpan.FromSeconds(2), asked.Timeout);
    }

    [Fact]
    public void NvidiaSmiThatFailsOrIsMissingReadsNoGpu()
    {
        Assert.Empty(NvidiaSmi.Query(static _ => new HostProcessResult(9, "RTX 3060, 12288", "driver mismatch")));
        Assert.Empty(NvidiaSmi.Query(static _ => throw new Win32Exception(2, "not found")));
        Assert.Empty(NvidiaSmi.Query(static _ => throw new TimeoutException("hung")));
    }

    [Fact]
    public void CpuIsAlwaysListed()
    {
        var hw = new HardwareProbe(global::Microsoft.Extensions.Logging.Abstractions.NullLogger<HardwareProbe>.Instance).Read();
        Assert.Contains(Accelerator.Cpu, hw.Accelerators);
        Assert.True(hw.RamBytes > 0);
    }
}
