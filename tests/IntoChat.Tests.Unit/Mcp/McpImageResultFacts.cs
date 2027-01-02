using IntoChat.Mcp;
using ModelContextProtocol.Protocol;

namespace IntoChat.Tests.Unit.Mcp;

public sealed class McpImageResultFacts
{
    [Fact]
    public void Result_KeepsAnImageAsTheBase64TheServerSent()
    {
        byte[] pixels = [0x89, 0x50, 0x4E, 0x47, 1, 2];

        var result = McpClientSession.Result(new CallToolResult { Content = [ImageContentBlock.FromBytes(pixels, "image/png")] });

        Assert.Equal(Convert.ToBase64String(pixels), Assert.Single(result.Blobs).Data);
    }
}
