using System.Text.RegularExpressions;
using IntoChat.OS.Modules.Apps;

namespace IntoChat.OS.Architecture.Tests.Unit;

// The Settings app and the Flutter shell must speak the same choice ids. One vocabulary lives in
// SettingChoices; this fact fails when ui_tokens.dart drifts from it (for example a new preset the
// shell cannot render, or a tone that only exists on one side).
public sealed class SettingsChoicesFacts
{
    private static readonly string Tokens = Path.Combine(Repository.Root, "ui", "lib", "src", "theme", "ui_tokens.dart");

    [Fact]
    public void TheShellChoiceIdsMatchTheServerVocabulary()
    {
        var text = File.ReadAllText(Tokens);
        Assert.Equal(SettingChoices.StylePresetIds.ToHashSet(StringComparer.Ordinal), QuotedEnumIds(text, "IcStylePreset"));
        Assert.Equal(SettingChoices.BarLayoutIds.ToHashSet(StringComparer.Ordinal), QuotedEnumIds(text, "BarLayout"));
        Assert.Equal(SettingChoices.DesktopToneIds.ToHashSet(StringComparer.Ordinal), BareEnumNames(text, "DesktopTone"));
    }

    // enum Name { member('id', 'Label'), ... } and enum Name { member('id', 'Label'), ...; }
    private static HashSet<string> QuotedEnumIds(string text, string name)
    {
        var block = EnumBlock(text, name);
        return [.. Regex.Matches(block, @"\w+\(\s*'([^']+)'", RegexOptions.CultureInvariant).Select(m => m.Groups[1].Value)];
    }

    // enum Name { cream, sand, peat, ink }
    private static HashSet<string> BareEnumNames(string text, string name)
    {
        var block = EnumBlock(text, name);
        return [.. block.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Select(static part => part.Split(' ', StringSplitOptions.RemoveEmptyEntries)[0])
            .Where(static part => part.Length > 0 && char.IsLetter(part[0]))];
    }

    private static string EnumBlock(string text, string name)
    {
        var start = text.IndexOf($"enum {name}", StringComparison.Ordinal);
        Assert.True(start >= 0, $"ui_tokens.dart has no enum {name}.");
        var open = text.IndexOf('{', start);
        var close = text.IndexOf('}', open);
        Assert.True(open >= 0 && close > open, $"ui_tokens.dart enum {name} is not closed.");
        return text[(open + 1)..close];
    }
}
