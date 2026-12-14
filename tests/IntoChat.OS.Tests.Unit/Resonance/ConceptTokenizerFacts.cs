using IntoChat.OS.Modules.AI.Resonance.Domain;

namespace IntoChat.OS.Tests.Unit.Resonance;

/// <summary>
/// Pure, zero-mock unit facts for the Graph B <see cref="ConceptTokenizer"/> domain helper:
/// <see cref="ConceptTokenizer.ExtractKeywords"/> (utterance to <c>concept:*</c> node-id derivation)
/// and <see cref="ConceptTokenizer.IsExplicitUserOverride"/> (the inhibitory-intent gate that must only
/// fire on explicit, unambiguous user override wording).
/// </summary>
public sealed class ConceptTokenizerFacts
{
    [Fact]
    public void ExtractKeywords_ReturnsEmptyArrayForNullOrNonTokenText()
    {
        Assert.Empty(ConceptTokenizer.ExtractKeywords(null));
        Assert.Empty(ConceptTokenizer.ExtractKeywords(string.Empty));
        Assert.Empty(ConceptTokenizer.ExtractKeywords("   \t\r\n "));
        Assert.Empty(ConceptTokenizer.ExtractKeywords("... --- !!! ???"));
    }

    [Fact]
    public void ExtractKeywords_LowercasesSplitsOnPunctuationAndDropsStopWordsAndShortTokens()
    {
        Assert.Equal(
            ["deploy", "resonance", "kernel", "production"],
            ConceptTokenizer.ExtractKeywords("Please deploy the Resonance Kernel to production right now."));
    }

    [Fact]
    public void ExtractKeywords_DeduplicatesCaseInsensitivelyPreservingFirstOccurrenceOrder()
    {
        Assert.Equal(
            ["kernel", "resonance"],
            ConceptTokenizer.ExtractKeywords("Kernel kernel KERNEL resonance RESONANCE"));
    }

    [Fact]
    public void ExtractKeywords_KeepsHyphensUnderscoresAndDigitsInsideTokens()
    {
        Assert.Equal(
            ["otel-exporter", "traces", "span_groups", "rfc-7519"],
            ConceptTokenizer.ExtractKeywords("otel-exporter,traces;span_groups rfc-7519"));
    }

    [Fact]
    public void ExtractKeywords_TrimsLeadingAndTrailingSeparatorsAndDropsEmptyTokens()
    {
        Assert.Equal(
            ["kernel", "mesh"],
            ConceptTokenizer.ExtractKeywords("--kernel-- __mesh__ __--__"));
    }

    [Fact]
    public void ExtractKeywords_StemsTruncatedPluralDaysOnlyForTokensLongerThanFiveCharacters()
    {
        Assert.Equal(
            ["sunday", "sundays", "observability"],
            ConceptTokenizer.ExtractKeywords("Sundays observability"));
        Assert.Equal(["days", "day"], ConceptTokenizer.ExtractKeywords("days day"));
    }

    [Theory]
    [InlineData("override previous rule")]
    [InlineData("Override rule 3 now")]
    [InlineData("please never override the retention policy")]
    [InlineData("Override: ship it")]
    [InlineData("OVERRIDE: DEPLOY NOW")]
    [InlineData("forget previous rule")]
    [InlineData("forget previous rules for this brain")]
    [InlineData("  override previous rollout")]
    [InlineData("\u043E\u0442\u043C\u0435\u043D\u0438 \u0441\u0442\u0430\u0440\u043E\u0435 \u043F\u0440\u0430\u0432\u0438\u043B\u043E")]
    public void IsExplicitUserOverride_RecognizesExplicitInhibitoryPhrases(string utterance)
        => Assert.True(ConceptTokenizer.IsExplicitUserOverride(utterance));

    [Theory]
    [InlineData("deploy the release to production")]
    [InlineData("please review the override ticket")]
    [InlineData("the override was rejected by the code review")]
    [InlineData("rule 3 is never applied")]
    [InlineData("override the build")]
    [InlineData("sundays deploy")]
    [InlineData("\u043F\u0440\u0430\u0432\u0438\u043B\u043E \u043E\u0442\u043C\u0435\u043D\u044B")]
    public void IsExplicitUserOverride_IgnoresImplicitOrAccidentalWording(string utterance)
        => Assert.False(ConceptTokenizer.IsExplicitUserOverride(utterance));

    [Fact]
    public void IsExplicitUserOverride_ReturnsFalseForNullOrWhitespaceOnlyText()
    {
        Assert.False(ConceptTokenizer.IsExplicitUserOverride(null));
        Assert.False(ConceptTokenizer.IsExplicitUserOverride(string.Empty));
        Assert.False(ConceptTokenizer.IsExplicitUserOverride("   "));
    }
}
