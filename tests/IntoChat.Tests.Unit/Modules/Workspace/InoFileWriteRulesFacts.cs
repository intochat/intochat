namespace IntoChat.Modules.Apps.Tests.Unit;

public sealed class InoFileWriteRulesFacts
{
    [Theory]
    [InlineData("hello.txt")]
    [InlineData("notes 2026-11-17.md")]
    public void AFileNameInTheRootIsAccepted(string name) => Assert.Null(InoFileWriteRules.Check(name, "hi"));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData("sub/hello.txt")]
    [InlineData(@"..\hello.txt")]
    [InlineData("C:hello.txt")]
    [InlineData("..")]
    [InlineData("a|b.txt")]
    public void AnythingButAPlainFileNameIsRefused(string? name) => Assert.NotNull(InoFileWriteRules.Check(name, "hi"));

    private static IntoChat.Capabilities.Storage.Item Root(string id, string name) =>
        new(new IntoChat.Capabilities.Storage.ItemId(id), name, IntoChat.Capabilities.Storage.ItemKind.Folder, null, null,
            IntoChat.Capabilities.Storage.ItemFlags.Read | IntoChat.Capabilities.Storage.ItemFlags.Write);

    [Fact]
    public void TheDocumentsRootWinsOverAnOlderFirstRoot()
    {
        var target = InoFileWriteRules.Target([Root("r1", "IntoChat.Kernel"), Root("r2", "Documents")], @"C:\Users\someone\Documents");
        Assert.Equal("r2", target!.Id.Value);
    }

    [Fact]
    public void WithoutADocumentsRootTheFirstWritableRootIsUsed()
        => Assert.Equal("r1", InoFileWriteRules.Target([Root("r1", "Work")], @"C:\Users\someone\Documents")!.Id.Value);

    [Fact]
    public void ContentOverTheLimitIsRefused()
        => Assert.NotNull(InoFileWriteRules.Check("big.txt", new string('x', InoFileWriteRules.MaxContentCharacters + 1)));
}
