using IntoChat.Provisioning;
using IntoChat.Sdk.AI;

namespace IntoChat.Tests.Unit.Host;

public sealed class HardwareProbeFacts
{
    [Fact]
    public void CpuIsAlwaysListed()
    {
        var hw = new HostHardwareProbe().Read();
        Assert.Contains(Accelerator.Cpu, hw.Accelerators);
        Assert.True(hw.RamBytes > 0);
    }
}
