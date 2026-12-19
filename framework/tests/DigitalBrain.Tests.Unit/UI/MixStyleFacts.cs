using System.Text.Json;
using DigitalBrain.UI;

namespace DigitalBrain.Tests.Unit.UI;

public sealed class MixStyleFacts
{
    [Fact]
    public void FluentBuilderPopulatesAllPropertiesAndStateOverrides()
    {
        UiStyle style = Mix.Style()
            .Tone(UiTone.Accent).Typography(UiTypography.Title).Elevation(UiElevation.Raised)
            .Icon("sparkles").Motion(UiMotion.Snappy).Padding(x: 16, y: 10).Gap(8).Radius(12).Scale(1.0)
            .OnHover(s => s.Tone(UiTone.AccentStrong).Elevation(UiElevation.Floating).Scale(1.02))
            .OnPress(s => s.Tone(UiTone.Danger).Padding(14, 8).Scale(0.97))
            .OnFocus(s => s.Elevation(UiElevation.Raised).Radius(14).Gap(10));

        Assert.Equal(("accent", "title", "raised", "sparkles", "snappy"), (style.Tone, style.Typography, style.Elevation, style.Icon, style.Motion));
        Assert.Equal((16, 10, 8, 12, 1.0), (style.PaddingX, style.PaddingY, style.Gap, style.Radius, style.Scale));
        Assert.False(style.IsVariantOnly);
        Assert.True(style.HasStructuredProperties);
        Assert.Equal(("accentStrong", "floating", 1.02), (style.Hover!.Tone, style.Hover.Elevation, style.Hover.Scale));
        Assert.Equal(("danger", 14, 8, 0.97), (style.Press!.Tone, style.Press.PaddingX, style.Press.PaddingY, style.Press.Scale));
        Assert.Equal(("raised", 14, 10), (style.Focus!.Elevation, style.Focus.Radius, style.Focus.Gap));
    }

    [Fact]
    public void UniformPaddingSetsBothPaddingXAndPaddingY()
    {
        UiStyle style = Mix.Style().Padding(14).OnHover(s => s.Padding(18));

        Assert.Equal((14, 14), (style.PaddingX, style.PaddingY));
        Assert.Equal((18, 18), (style.Hover!.PaddingX, style.Hover.PaddingY));
    }

    [Fact]
    public void BuilderIsImmutableAcrossBranches()
    {
        var baseBuilder = Mix.Style().Tone(UiTone.Accent).Padding(12, 8);
        var rounded = baseBuilder.Radius(10).OnHover(s => s.Scale(1.03));
        var sharp = baseBuilder.Radius(2).OnPress(s => s.Scale(0.96));

        var (baseStyle, roundedStyle, sharpStyle) = (baseBuilder.Build(), rounded.Build(), sharp.Build());

        Assert.Null(baseStyle.Radius);
        Assert.Null(baseStyle.Hover);
        Assert.Null(baseStyle.Press);
        Assert.Equal((10, 1.03), (roundedStyle.Radius, roundedStyle.Hover!.Scale));
        Assert.Null(roundedStyle.Press);
        Assert.Equal((2, 0.96), (sharpStyle.Radius, sharpStyle.Press!.Scale));
        Assert.Null(sharpStyle.Hover);
    }

    [Fact]
    public void RepeatedStateOverridesMergeInsteadOfOverwriting()
    {
        UiStyle style = Mix.Style()
            .OnHover(s => s.Tone(UiTone.AccentStrong))
            .OnHover(s => s.Elevation(UiElevation.Raised).Scale(1.02))
            .OnPress(new UiStyleStateOverride { Scale = 0.97 })
            .OnPress(s => s.Motion(UiMotion.Snappy))
            .OnFocus(s => s.Radius(10))
            .OnFocus(new UiStyleStateOverride { Elevation = "subtle" });

        Assert.Equal(("accentStrong", "raised", 1.02), (style.Hover!.Tone, style.Hover.Elevation, style.Hover.Scale));
        Assert.Equal((0.97, "snappy"), (style.Press!.Scale, style.Press.Motion));
        Assert.Equal((10, "subtle"), (style.Focus!.Radius, style.Focus.Elevation));
    }

    [Fact]
    public void BuilderDirectSerializationMatchesBuiltStyle()
    {
        var builder = Mix.Style()
            .Tone("accent").Typography("label").Elevation("subtle").Icon("check")
            .Motion("spring").Padding(12, 6).Gap(6).Radius(999).Scale(1.0);

        Assert.Equal(JsonSerializer.Serialize(builder.Build()), JsonSerializer.Serialize(builder));
    }

    [Fact]
    public void BlankStringTokensThrowArgumentException()
    {
        Assert.Throws<ArgumentException>(() => Mix.Style().Tone(" "));
        Assert.Throws<ArgumentException>(() => Mix.Style().Typography(""));
        Assert.Throws<ArgumentException>(() => Mix.Style().Elevation("\t"));
        Assert.Throws<ArgumentException>(() => Mix.Style().Icon(" "));
        Assert.Throws<ArgumentException>(() => Mix.Style().Motion(""));
        Assert.Throws<ArgumentException>(() => Mix.Style().OnHover(s => s.Tone(" ")));
    }
}
