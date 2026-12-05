using System.Text.RegularExpressions;

namespace IntoChat.OS.Architecture.Tests.Unit;

// One conversation aggregate owns the transcript; no chat or legacy-agent projection sits beside it.
public sealed partial class ConversationOwnershipFacts
{
    [GeneratedRegex("^(IChat|ILegacyAgent|LegacyAgentNeuron|I?Chat(Neuron|Binding|AgentSource)|AgentChatSource)$", RegexOptions.CultureInvariant)]
    private static partial Regex LegacyChatType();

    [Fact]
    public void NothingButTheConversationWritesAConversation()
    {
        var offenders = ProductionArchitecture.Types
            .Where(type => LegacyChatType().IsMatch(type.Name))
            .Select(type => type.FullName ?? type.Name)
            .Order(StringComparer.Ordinal)
            .ToArray();
        Assert.Empty(offenders);
    }

    [Fact]
    public void InoNeverCallsTheAgentToTalk()
    {
        var chatDir = Path.Combine(Repository.ProjectNamed("IntoChat.OS.Modules.Workspace").Directory, "Chat");
        Assert.True(Directory.Exists(chatDir), $"Expected Chat workspace directory at {chatDir}.");
        foreach (var file in Directory.EnumerateFiles(chatDir, "*.cs"))
        {
            Assert.DoesNotContain("ILegacyAgent>(", File.ReadAllText(file), StringComparison.Ordinal);
        }
    }
}
