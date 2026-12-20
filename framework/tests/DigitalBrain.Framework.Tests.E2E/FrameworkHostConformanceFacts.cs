using DigitalBrain.Testing.Conformance.Host;

namespace DigitalBrain.Framework.Tests.E2E;

public sealed class FrameworkHostConformanceFacts : HostConformanceFacts
{
    public static TheoryData<string> TargetNames => new(TestOSTarget.TargetName, LocalOrleansTarget.TargetName);

    protected override IEnumerable<FrameworkTarget> Targets => [new TestOSTarget(), new LocalOrleansTarget()];
}
