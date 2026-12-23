using System.Net;
using System.Text.Json;

namespace IntoChat.Tests.E2E.Kernel;

[Collection(KernelProcessCollection.Name)]
public sealed class MachineIdFacts(KernelProcessFixture host)
{
    [Fact]
    public async Task TheDeviceReportsOneStableMachineId()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "The device endpoint reports a machine only on Windows.");
        var ct = TestContext.Current.CancellationToken;

        var first = await DeviceMachineId(ct);
        var second = await DeviceMachineId(ct);

        Assert.True(Guid.TryParseExact(first, "N", out _), $"'{first}' is not a machine id.");
        Assert.Equal(first, second);
        Assert.Equal(first, File.ReadAllText(IntoChat.Kernel.Composition.Machine.MachineHosting.IdFile(null)).Trim());
    }

    private async Task<string> DeviceMachineId(CancellationToken ct)
    {
        using var response = await host.Client.GetAsync($"/brains/{host.Scope}/windows/device", ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
        return body.RootElement.GetProperty("machineId").GetString() ?? "";
    }
}
