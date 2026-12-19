using IntoChat.OS.Modules.AI.Memory;

namespace IntoChat.OS.Tests.Unit.Memory;

/// <summary>
/// Zero-mock facts for the pure <see cref="CypherIdentifierValidator"/> policy extracted from
/// <see cref="MemoryGraphOntology"/>. Exercises reserved words, injection vectors, empty/null,
/// unicode, control characters and lineage-tag membership with deterministic inputs only.
/// </summary>
public sealed class MemoryGraphOntologyCypherFacts
{
    [Theory]
    [InlineData("Topic")]
    [InlineData("Rule")]
    [InlineData("Preference")]
    [InlineData("_internal")]
    [InlineData("Node1")]
    [InlineData("a")]
    [InlineData("AbC_123")]
    public void Valid_identifiers_are_accepted_and_pass_through_sanitization_unchanged(string identifier)
    {
        Assert.True(CypherIdentifierValidator.IsValidIdentifier(identifier));

        Assert.True(CypherIdentifierValidator.TryValidateIdentifier(identifier, out var error));
        Assert.Null(error);

        Assert.Equal(identifier, CypherIdentifierValidator.SanitizeIdentifier(identifier));

        var ex = Record.Exception(() => CypherIdentifierValidator.ValidateIdentifier(identifier, nameof(identifier)));
        Assert.Null(ex);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("\t")]
    [InlineData("  \n ")]
    public void Empty_or_whitespace_identifiers_are_rejected_without_throwing(string? identifier)
    {
        Assert.False(CypherIdentifierValidator.IsValidIdentifier(identifier));
        Assert.False(CypherIdentifierValidator.TryValidateIdentifier(identifier, out var error));
        Assert.NotNull(error);
        Assert.Null(CypherIdentifierValidator.SanitizeIdentifier(identifier));
    }

    [Theory]
    [InlineData("1Node")]
    [InlineData("-drop")]
    [InlineData("node name")]
    [InlineData("a.b")]
    [InlineData("a-b")]
    [InlineData("a:b")]
    [InlineData("café")]
    [InlineData("naïve")]
    [InlineData("日本語")]
    public void Malformed_or_unicode_identifiers_are_rejected(string identifier)
    {
        Assert.False(CypherIdentifierValidator.IsValidIdentifier(identifier));
        Assert.False(CypherIdentifierValidator.TryValidateIdentifier(identifier, out var error));
        Assert.NotNull(error);
    }

    [Theory]
    [InlineData("Topic` MATCH (n)")]
    [InlineData("Topic\"")]
    [InlineData("Topic'")]
    [InlineData("Topic; DROP")]
    [InlineData("Topic//comment")]
    [InlineData("Topic/*comment*/")]
    [InlineData("Topic)--")]
    [InlineData("`Topic`")]
    public void Injection_vectors_are_rejected_as_identifiers(string identifier)
    {
        Assert.False(CypherIdentifierValidator.IsValidIdentifier(identifier));
        Assert.False(CypherIdentifierValidator.TryValidateIdentifier(identifier, out var error));
        Assert.NotNull(error);
    }

    [Theory]
    [InlineData("MATCH")]
    [InlineData("match")]
    [InlineData("RETURN")]
    [InlineData("MERGE")]
    [InlineData("UNWIND")]
    [InlineData("CREATE")]
    [InlineData("DELETE")]
    [InlineData("WHERE")]
    [InlineData("WITH")]
    [InlineData("SET")]
    [InlineData("DROP")]
    public void Reserved_cypher_keywords_are_rejected(string identifier)
    {
        Assert.False(CypherIdentifierValidator.IsValidIdentifier(identifier));
        Assert.False(CypherIdentifierValidator.TryValidateIdentifier(identifier, out var error));
        Assert.NotNull(error);
    }

    [Fact]
    public void ValidateIdentifier_throws_argument_exception_for_invalid_input()
    {
        var ex = Assert.Throws<ArgumentException>(
            () => CypherIdentifierValidator.ValidateIdentifier("bad name", "label"));

        Assert.Equal("label", ex.ParamName);
        Assert.Contains("bad name", ex.Message);
    }

    [Theory]
    [InlineData("node name", "`node name`")]
    [InlineData("café", "`café`")]
    [InlineData("a-b", "`a-b`")]
    [InlineData("DROP", "`DROP`")]
    public void Sanitize_quotes_unsafe_but_printable_values(string input, string expected)
    {
        Assert.Equal(expected, CypherIdentifierValidator.SanitizeIdentifier(input));
    }

    [Fact]
    public void Sanitize_doubles_embedded_backticks()
    {
        Assert.Equal("`a``b`", CypherIdentifierValidator.SanitizeIdentifier("a`b"));
    }

    [Fact]
    public void Sanitize_rejects_control_characters()
    {
        Assert.Null(CypherIdentifierValidator.SanitizeIdentifier("bad\u0000name"));
        Assert.Null(CypherIdentifierValidator.SanitizeIdentifier("bad\nname"));
    }

    [Theory]
    [InlineData("Topic")]
    [InlineData("node name")]
    [InlineData("café")]
    [InlineData("a`b")]
    [InlineData("`already`")]
    [InlineData("DROP; MATCH (n)")]
    public void Sanitization_is_idempotent(string input)
    {
        var once = CypherIdentifierValidator.SanitizeIdentifier(input);
        Assert.NotNull(once);

        var twice = CypherIdentifierValidator.SanitizeIdentifier(once);
        Assert.Equal(once, twice);
    }

    [Theory]
    [InlineData("SUPERSEDES")]
    [InlineData("ABOUT")]
    public void Allowed_lineage_tags_are_valid(string tag)
    {
        Assert.True(CypherIdentifierValidator.IsValidLineageTag(tag));

        Assert.True(CypherIdentifierValidator.TryValidateLineageTag(tag, out var error));
        Assert.Null(error);

        var ex = Record.Exception(() => CypherIdentifierValidator.ValidateLineageTag(tag, nameof(tag)));
        Assert.Null(ex);
    }

    [Theory]
    [InlineData("RELATES_TO")]
    [InlineData("MENTIONS")]
    [InlineData("supersedes")]
    [InlineData(null)]
    [InlineData("")]
    public void Disallowed_lineage_tags_are_rejected(string? tag)
    {
        Assert.False(CypherIdentifierValidator.IsValidLineageTag(tag));
        Assert.False(CypherIdentifierValidator.TryValidateLineageTag(tag, out var error));
        Assert.NotNull(error);
    }

    [Fact]
    public void ValidateLineageTag_throws_for_disallowed_tag()
    {
        var ex = Assert.Throws<ArgumentException>(
            () => CypherIdentifierValidator.ValidateLineageTag("RELATES_TO", "relationType"));

        Assert.Equal("relationType", ex.ParamName);
    }

    [Theory]
    [InlineData("'; DROP DATABASE; --")]
    [InlineData("````")]
    [InlineData("/* */")]
    [InlineData("\u0000")]
    [InlineData("𝕏")]
    public void Validation_never_throws_on_arbitrary_input(string input)
    {
        var ex = Record.Exception(() =>
        {
            _ = CypherIdentifierValidator.IsValidIdentifier(input);
            _ = CypherIdentifierValidator.TryValidateIdentifier(input, out _);
            _ = CypherIdentifierValidator.IsValidLineageTag(input);
            _ = CypherIdentifierValidator.SanitizeIdentifier(input);
        });

        Assert.Null(ex);
    }
}
