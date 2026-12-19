using IntoChat.OS.Apps.Skills;
using IntoChat.OS.Modules.AI;
using IntoChat.OS.Modules.AI.Agents;
using IntoChat.OS.Modules.AI.Prompts;
using IntoChat.OS.Modules.AI.Voice;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Apps.Agents;
using IntoChat.OS.Modules.Apps.Trace;
using Xunit;

namespace IntoChat.OS.Tests.Unit.Modules.AI.Voice;

public sealed class VoiceSpeechSanitizerAndPersonaFacts
{
    [Fact]
    public void InoAssistantDefinition_UsesConciseThreeLinePersona()
    {
        var definition = InoAssistantDefinition.For(new UserSettingsState { DisplayName = "Alex" });
        var lines = definition.Instructions.Split('\n', StringSplitOptions.RemoveEmptyEntries);

        Assert.Equal(3, lines.Length);
        Assert.Contains("Alex", definition.Instructions, StringComparison.Ordinal);
        Assert.DoesNotContain("Knot-GI Jarvis", definition.Instructions, StringComparison.Ordinal);
        Assert.DoesNotContain("ino_workbench_prepare_worktree", definition.Instructions, StringComparison.Ordinal);
        Assert.DoesNotContain("figcraft", definition.Instructions, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void TalkEndpoint_DefaultPersona_DoesNotDuplicateAsdSte100Directive()
    {
        Assert.DoesNotContain(VoiceSpeechSanitizer.AsdSte100VoiceDirective, TalkEndpoint.DefaultPersona, StringComparison.Ordinal);
    }

    [Fact]
    public void AgentTurnEngine_BuildInstructions_AppendsAsdSte100DirectiveOnlyForVoice()
    {
        var seated = InoAssistantDefinition.For(new UserSettingsState { DisplayName = "Alex" });

        var textInstructions = AgentTurnEngineNeuron.BuildInstructions("ino", seated, string.Empty, string.Empty, AiResponseModality.Text);
        var voiceInstructions = AgentTurnEngineNeuron.BuildInstructions("ino", seated, string.Empty, string.Empty, AiResponseModality.Voice);

        Assert.DoesNotContain(VoiceSpeechSanitizer.AsdSte100VoiceDirective, textInstructions, StringComparison.Ordinal);
        Assert.Contains(VoiceSpeechSanitizer.AsdSte100VoiceDirective, voiceInstructions, StringComparison.Ordinal);
    }

    [Fact]
    public void VoiceSpeechSanitizer_StripsCodeBlocksJsonMarkdownAndUrls()
    {
        const string raw = """
            ## Summary
            - **Hello** from [IntoChat](https://intochat.ai) and https://example.com/docs!
            ```json
            {"name": "screen_compose", "arguments": {"title": "Calc"}}
            ```
            Inline {"tool": "debug", "ok": true} should vanish. Use `plain` words.
            """;

        var sanitized = VoiceSpeechSanitizer.Sanitize(raw);

        Assert.DoesNotContain("```", sanitized, StringComparison.Ordinal);
        Assert.DoesNotContain("screen_compose", sanitized, StringComparison.Ordinal);
        Assert.DoesNotContain("\"tool\"", sanitized, StringComparison.Ordinal);
        Assert.DoesNotContain("https://", sanitized, StringComparison.Ordinal);
        Assert.DoesNotContain("**", sanitized, StringComparison.Ordinal);
        Assert.DoesNotContain("##", sanitized, StringComparison.Ordinal);
        Assert.DoesNotContain("`", sanitized, StringComparison.Ordinal);
        Assert.Contains("Hello from IntoChat", sanitized, StringComparison.Ordinal);
        Assert.Contains("Use plain words.", sanitized, StringComparison.Ordinal);
    }

    [Fact]
    public void VoiceSpeechSanitizer_EnforcesSentenceAndCharacterBudget()
    {
        const string longReply =
            "Sentence one is short. Sentence two is also short. Sentence three finishes the budget. "
            + "Sentence four must be dropped cleanly. Sentence five must never be spoken.";

        var sanitized = VoiceSpeechSanitizer.Sanitize(longReply, maxSentences: 3, maxChars: 450);

        Assert.Contains("Sentence three finishes the budget.", sanitized, StringComparison.Ordinal);
        Assert.DoesNotContain("Sentence four", sanitized, StringComparison.Ordinal);
        Assert.True(sanitized.Length <= 450);
    }

    [Fact]
    public void VoiceSpeechSanitizer_DetectsVoiceTurnByPrefixOrScope()
    {
        Assert.True(VoiceSpeechSanitizer.IsVoiceTurn("brain/conversations/main", "voice:abc123"));
        Assert.False(VoiceSpeechSanitizer.IsVoiceTurn("brain/conversations/main", "msg-123"));

        using (VoiceSpeechSanitizer.BeginVoiceTurnScope("conversations/call-1"))
        {
            Assert.True(VoiceSpeechSanitizer.IsVoiceTurn("owner/conversations/call-1", null));
        }

        Assert.False(VoiceSpeechSanitizer.IsVoiceTurn("owner/conversations/call-1", null));
    }

    [Fact]
    public void SeniorCSharpDddArchitectSkill_HasNotEngineeringClassAndHigherAbstentionThreshold()
    {
        var headRef = Assert.Single(SeniorCSharpDddArchitectSkill.Bundle.CompiledHeads);

        Assert.Equal(SeniorCSharpDddArchitectSkill.ArchitectureDomain, headRef.Domain);
        Assert.Equal(0.62f, headRef.AbstentionThreshold, precision: 2);
        Assert.Contains("not-engineering", headRef.Actions);
    }
}
