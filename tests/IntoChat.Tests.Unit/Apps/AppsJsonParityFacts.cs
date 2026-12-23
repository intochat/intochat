using System.Text.Json;
using IntoChat.Apps.Gallery;
using IntoChat.Apps.Settings;

namespace IntoChat.Apps.Tests.Unit;

public sealed class AppsJsonParityFacts
{
    private const string Tricky = "Ana's \"plan\" <b>&</b> é — ✓\n";

    [Fact]
    public void Connection_payloads_keep_their_json()
    {
        var payload = new Dictionary<string, string>(StringComparer.Ordinal) { ["auth_kind"] = "pat", ["repository"] = "owner/repo", ["webhookSecret"] = Tricky };

        Assert.Equal(JsonSerializer.Serialize(payload), JsonSerializer.Serialize(payload, SettingsJson.Default.DictionaryStringString));
    }

    [Fact]
    public void Gallery_showcase_commands_keep_their_json()
    {
        var command = new GalleryShowcaseCommand("card", "Shipped", """{"id":"ship"}""");
        Assert.Equal(JsonSerializer.Serialize(command, JsonSerializerOptions.Web), JsonSerializer.Serialize(command, GalleryJson.Default.GalleryShowcaseCommand));
    }
}
