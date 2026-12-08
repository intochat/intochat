using IntoChat.OS.Modules.Apps;
using Xunit;

namespace IntoChat.OS.Modules.Apps.Tests.Unit;

public sealed class InoFileWriteRulesFacts
{
    private static DigitalBrain.Capabilities.Storage.Item Root(string id, string name) =>
        new(new DigitalBrain.Capabilities.Storage.ItemId(id), name, DigitalBrain.Capabilities.Storage.ItemKind.Folder, null, null,
            DigitalBrain.Capabilities.Storage.ItemFlags.Read | DigitalBrain.Capabilities.Storage.ItemFlags.Write);

    [Fact]
    public void FileNamesTargetsAndContentLimitsAreEnforced()
    {
        foreach (var valid in new[] { "hello.txt", "notes 2026-11-17.md" })
        {
            Assert.Null(InoFileWriteRules.Check(valid, "hi"));
        }

        foreach (var invalid in new string?[] { null, "", "  ", "sub/hello.txt", @"..\hello.txt", "C:hello.txt", "..", "a|b.txt" })
        {
            Assert.NotNull(InoFileWriteRules.Check(invalid, "hi"));
        }

        Assert.Equal("r2", InoFileWriteRules.Target([Root("r1", "IntoChat.OS.Kernel"), Root("r2", "Documents")], @"C:\Users\someone\Documents")!.Id.Value);
        Assert.Equal("r1", InoFileWriteRules.Target([Root("r1", "Work")], @"C:\Users\someone\Documents")!.Id.Value);
        Assert.NotNull(InoFileWriteRules.Check("big.txt", new string('x', InoFileWriteRules.MaxContentCharacters + 1)));
    }
}
