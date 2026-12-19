using System.Net;
using System.Net.Sockets;
using System.Text;
using IntoChat.OS.Modules.AI.Browser.Infrastructure;
using IntoChat.OS.Modules.AI.Calls.Application;
using Xunit;

namespace IntoChat.OS.Tests.Unit.Modules.AI.Browser;

public sealed class InoSkydiveOperatorFacts
{
    [Fact]
    public async Task InoOperator_ProposesAction_ReceivesApproval_AndExecutesOnLiveLoopbackPage()
    {
        var ct = TestContext.Current.CancellationToken;
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;

        var serverTask = Task.Run(async () =>
        {
            using var client = await listener.AcceptTcpClientAsync(ct);
            await using var stream = client.GetStream();
            var buf = new byte[1024];
            _ = await stream.ReadAsync(buf, ct);
            var body = "<html><head><title>Linear - Issues</title></head><body><a href=\"https://linear.app/issue/INT-1\">Fix Audio</a></body></html>";
            var response = $"HTTP/1.1 200 OK\r\nContent-Type: text/html; charset=utf-8\r\nContent-Length: {Encoding.UTF8.GetByteCount(body)}\r\nConnection: close\r\n\r\n{body}";
            await stream.WriteAsync(Encoding.UTF8.GetBytes(response), ct);
        }, ct);

        var proposalBytes = InoCursorProtocol.EncodeActionProposal("op-1", "Open Linear Issues", 0.5, 0.5);
        Assert.Contains("ino_action_proposal", Encoding.UTF8.GetString(proposalBytes));

        var decisionBytes = Encoding.UTF8.GetBytes("""{"type":"ino_action_decision","actionId":"op-1","approved":true}""");
        var decision = InoCursorProtocol.TryDecodeDecision(decisionBytes);
        Assert.NotNull(decision);
        Assert.True(decision!.Approved);

        await using var registry = new BrowserSessionRegistry();
        var session = registry.CreateSession("skydive-1");
        var openResult = await session.OpenAsync($"http://127.0.0.1:{port}/", ct);

        Assert.True(openResult.Succeeded);
        var tree = await session.SnapshotAccessibilityTreeAsync(ct);
        Assert.Equal("Linear - Issues", tree.Name);
        Assert.NotNull(tree.Children);
        var link = Assert.Single(tree.Children!);
        Assert.Equal("Fix Audio", link.Name);
        Assert.Equal("https://linear.app/issue/INT-1", link.Selector);

        var clickResult = await session.ClickSelectorAsync(link.Selector!, ct);
        Assert.True(clickResult.Succeeded);

        await serverTask;
    }
}
