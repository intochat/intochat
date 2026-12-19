using System.Text.Json;
using DigitalBrain.Invocation;
using DigitalBrain.UI;

namespace DigitalBrain.Tests.Unit.UI;

public sealed class MixStyleWireFacts
{
    [Fact]
    public void SerializesCompactJsonWireBlockMatchingFlutterUiStyleData()
    {
        UiStyle style = Mix.Style()
            .Tone(UiTone.Accent).Padding(x: 16, y: 10).Radius(8)
            .Elevation(UiElevation.Raised).Motion(UiMotion.Snappy)
            .OnHover(s => s.Tone(UiTone.AccentStrong))
            .OnPress(s => s.Scale(0.97))
            .OnFocus(s => s.Elevation(UiElevation.Floating));

        var element = JsonSerializer.SerializeToElement(style);
        Assert.Equal(JsonValueKind.Object, element.ValueKind);
        Assert.Equal(("accent", 16d, 10d, 8d, "raised", "snappy"), (
            element.GetProperty("tone").GetString(), element.GetProperty("paddingX").GetDouble(),
            element.GetProperty("paddingY").GetDouble(), element.GetProperty("radius").GetDouble(),
            element.GetProperty("elevation").GetString(), element.GetProperty("motion").GetString()));
        Assert.False(element.TryGetProperty("typography", out _) || element.TryGetProperty("icon", out _) || element.TryGetProperty("gap", out _) || element.TryGetProperty("scale", out _));
        Assert.Equal("accentStrong", element.GetProperty("hover").GetProperty("tone").GetString());
        Assert.False(element.GetProperty("hover").TryGetProperty("scale", out _));
        Assert.Equal(0.97, element.GetProperty("press").GetProperty("scale").GetDouble());
        Assert.Equal("floating", element.GetProperty("focus").GetProperty("elevation").GetString());
        Assert.Equal(style, JsonSerializer.Deserialize<UiStyle>(element.GetRawText()));
    }

    [Fact]
    public void LegacyStringVariantSerializesAsPlainStringAndRoundTrips()
    {
        UiStyle variant = "secondary";

        Assert.True(variant.IsVariantOnly);
        Assert.Equal("secondary", variant.Variant);

        var json = JsonSerializer.Serialize(variant);
        Assert.Equal("\"secondary\"", json);
        Assert.Equal(variant, JsonSerializer.Deserialize<UiStyle>(json));
    }

    [Fact]
    public void ButtonRetainsPlainStringStyleBackwardCompatibility()
    {
        var options = RuntimeProtocol.OptionsFor(typeof(View));
        var defaultBtn = new Button("ok", "OK", new Command(".", "ok"));
        var ghostBtn = new Button("cancel", "Cancel", new Command(".", "cancel")) { Style = "ghost" };

        var defaultWire = JsonSerializer.SerializeToElement<Node>(defaultBtn, options);
        Assert.Equal((JsonValueKind.String, "secondary"), (defaultWire.GetProperty("style").ValueKind, defaultWire.GetProperty("style").GetString()));

        var ghostWire = JsonSerializer.SerializeToElement<Node>(ghostBtn, options);
        Assert.Equal((JsonValueKind.String, "ghost"), (ghostWire.GetProperty("style").ValueKind, ghostWire.GetProperty("style").GetString()));

        Assert.Equal(defaultBtn, JsonSerializer.Deserialize<Node>(defaultWire.GetRawText(), options));
        Assert.Equal(ghostBtn, JsonSerializer.Deserialize<Node>(ghostWire.GetRawText(), options));
    }

    [Fact]
    public void ButtonSerializesAndRoundTripsStructuredMixStyle()
    {
        var options = RuntimeProtocol.OptionsFor(typeof(View));
        var button = new Button("save", "Save Changes", new Command(".", "settings.save"))
        {
            Style = Mix.Style()
                .Tone(UiTone.Accent).Padding(x: 16, y: 10).Radius(8)
                .Elevation(UiElevation.Raised).Motion(UiMotion.Snappy)
                .OnHover(s => s.Tone(UiTone.AccentStrong)).OnPress(s => s.Scale(0.97))
                .OnFocus(s => s.Elevation(UiElevation.Floating)),
        };

        var wire = JsonSerializer.SerializeToElement<Node>(button, options);
        var styleWire = wire.GetProperty("style");
        Assert.Equal(JsonValueKind.Object, styleWire.ValueKind);
        Assert.Equal(("accent", 16d, 10d, 8d, "raised", "snappy"), (
            styleWire.GetProperty("tone").GetString(), styleWire.GetProperty("paddingX").GetDouble(),
            styleWire.GetProperty("paddingY").GetDouble(), styleWire.GetProperty("radius").GetDouble(),
            styleWire.GetProperty("elevation").GetString(), styleWire.GetProperty("motion").GetString()));
        Assert.Equal("accentStrong", styleWire.GetProperty("hover").GetProperty("tone").GetString());
        Assert.Equal(0.97, styleWire.GetProperty("press").GetProperty("scale").GetDouble());
        Assert.Equal("floating", styleWire.GetProperty("focus").GetProperty("elevation").GetString());
        Assert.Equal(button, Assert.IsType<Button>(JsonSerializer.Deserialize<Node>(wire.GetRawText(), options)));
    }

    [Fact]
    public void DeserializerAcceptsCompactPxPyAliases()
    {
        const string json = """{"tone":"accent","px":16,"py":10,"radius":8,"hover":{"px":20,"py":12}}""";

        var style = JsonSerializer.Deserialize<UiStyle>(json);

        Assert.NotNull(style);
        Assert.Equal(("accent", 16, 10, 8, 20, 12), (style.Tone, style.PaddingX, style.PaddingY, style.Radius, style.Hover!.PaddingX, style.Hover.PaddingY));
    }

    [Fact]
    public void SurfaceCardAndIconButtonOmitStyleWhenUnsetAndRoundTripMixStyle()
    {
        var options = RuntimeProtocol.OptionsFor(typeof(View));
        var plainSurface = new Surface([new Text("Body")]);
        var plainCard = new Card("Title", "Body", []);
        var plainIcon = new IconButton("refresh", "refresh-cw", "Refresh", new Command(".", "refresh"));
        Assert.False(JsonSerializer.SerializeToElement<Node>(plainSurface, options).TryGetProperty("style", out _));
        Assert.False(JsonSerializer.SerializeToElement<Node>(plainCard, options).TryGetProperty("style", out _));
        Assert.False(JsonSerializer.SerializeToElement<Node>(plainIcon, options).TryGetProperty("style", out _));

        var styledSurface = plainSurface with { Style = Mix.Style().Tone(UiTone.Elevated).Elevation(UiElevation.Raised).Padding(20, 16).Radius(18) };
        var styledCard = plainCard with { Style = Mix.Style().Tone(UiTone.Card).Elevation(UiElevation.Subtle).Padding(16).Radius(14) };
        var styledIcon = plainIcon with { Style = Mix.Style().Tone(UiTone.Ghost).Radius(10).Motion(UiMotion.Snappy).OnHover(s => s.Tone(UiTone.Subtle)).OnPress(s => s.Scale(0.94)) };

        AssertRoundTripsNode(styledSurface, "elevated", 18, options);
        AssertRoundTripsNode(styledCard, "card", 14, options);
        var iconWire = JsonSerializer.SerializeToElement<Node>(styledIcon, options);
        Assert.Equal(("ghost", "subtle"), (iconWire.GetProperty("style").GetProperty("tone").GetString(), iconWire.GetProperty("style").GetProperty("hover").GetProperty("tone").GetString()));
        Assert.Equal(styledIcon, JsonSerializer.Deserialize<Node>(iconWire.GetRawText(), options));
        Assert.NotEqual(plainSurface, styledSurface);
        Assert.NotEqual(plainCard, styledCard);
        Assert.NotEqual(plainIcon, styledIcon);
    }

    private static void AssertRoundTripsNode<TNode>(TNode node, string tone, double radius, JsonSerializerOptions options) where TNode : Node
    {
        var wire = JsonSerializer.SerializeToElement<Node>(node, options);
        Assert.Equal((tone, radius), (wire.GetProperty("style").GetProperty("tone").GetString(), wire.GetProperty("style").GetProperty("radius").GetDouble()));
        Assert.Equal(node, JsonSerializer.Deserialize<Node>(wire.GetRawText(), options));
    }
}
