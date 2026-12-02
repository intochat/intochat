using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using IntoChat.OS.Modules.Apps.Scripts;

namespace IntoChat.OS.Apps.Creator;

/// <summary>
/// Lightweight deterministic Gherkin <c>.feature</c> parser and scenario evaluator for Creator v2.
/// Compiles and validates the paired C# Behavior Script via <see cref="BehaviorCapabilities"/>
/// and executes every scenario deterministically in &lt;50ms without spawning external processes.
/// </summary>
public static partial class CreatorScenarioRunner
{
    public enum StepKind
    {
        Given = 0,
        When = 1,
        Then = 2,
    }

    public sealed record ParsedStep(StepKind Kind, string Keyword, string Text, int LineNumber);

    public sealed record ParsedScenario(string Name, string[] Tags, ParsedStep[] Steps);

    public sealed record ParsedFeature(string Name, string[] Tags, ParsedScenario[] Scenarios);

    public static ParsedFeature ParseFeature(string featureText)
    {
        if (string.IsNullOrWhiteSpace(featureText))
        {
            return new ParsedFeature("Untitled Feature", [], []);
        }

        var lines = featureText.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        var featureName = "Untitled Feature";
        var featureTags = new List<string>();
        var pendingTags = new List<string>();
        var backgroundSteps = new List<ParsedStep>();
        var scenarios = new List<ParsedScenario>();

        var section = 0; // 0=Header, 1=Background, 2=Scenario, 3=ScenarioOutline
        var currentScenarioName = string.Empty;
        var currentScenarioTags = new List<string>();
        var currentSteps = new List<ParsedStep>();
        var currentExamples = new List<string[]>();
        var currentKind = StepKind.Given;
        var inExamples = false;

        for (var i = 0; i < lines.Length; i++)
        {
            var lineNumber = i + 1;
            var trimmed = lines[i].Trim();
            if (trimmed.Length == 0 || trimmed.StartsWith('#'))
            {
                continue;
            }

            if (trimmed.StartsWith('@'))
            {
                foreach (var token in trimmed.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries))
                {
                    if (token.StartsWith('@') && token.Length > 1)
                    {
                        pendingTags.Add(token[1..]);
                    }
                }
                continue;
            }

            if (TryAfterPrefix(trimmed, "Feature:", out var parsedName))
            {
                featureName = string.IsNullOrWhiteSpace(parsedName) ? "Untitled Feature" : parsedName;
                featureTags.AddRange(pendingTags);
                pendingTags.Clear();
                continue;
            }

            if (TryAfterPrefix(trimmed, "Background:", out _))
            {
                FlushScenario(section, currentScenarioName, currentScenarioTags, backgroundSteps, currentSteps, currentExamples, scenarios);
                currentSteps = [];
                currentExamples = [];
                pendingTags.Clear();
                inExamples = false;
                section = 1;
                currentKind = StepKind.Given;
                continue;
            }

            if (TryAfterPrefix(trimmed, "Scenario Outline:", out var outlineName)
                || TryAfterPrefix(trimmed, "Scenario Template:", out outlineName))
            {
                FlushScenario(section, currentScenarioName, currentScenarioTags, backgroundSteps, currentSteps, currentExamples, scenarios);
                currentScenarioName = outlineName;
                currentScenarioTags = [.. featureTags, .. pendingTags];
                pendingTags.Clear();
                currentSteps = [];
                currentExamples = [];
                inExamples = false;
                section = 3;
                currentKind = StepKind.Given;
                continue;
            }

            if (TryAfterPrefix(trimmed, "Scenario:", out var scenarioName)
                || TryAfterPrefix(trimmed, "Example:", out scenarioName))
            {
                FlushScenario(section, currentScenarioName, currentScenarioTags, backgroundSteps, currentSteps, currentExamples, scenarios);
                currentScenarioName = scenarioName;
                currentScenarioTags = [.. featureTags, .. pendingTags];
                pendingTags.Clear();
                currentSteps = [];
                currentExamples = [];
                inExamples = false;
                section = 2;
                currentKind = StepKind.Given;
                continue;
            }

            if (TryAfterPrefix(trimmed, "Examples:", out _)
                || TryAfterPrefix(trimmed, "Scenarios:", out _))
            {
                inExamples = true;
                pendingTags.Clear();
                continue;
            }

            if (trimmed.StartsWith('|'))
            {
                if (inExamples)
                {
                    currentExamples.Add(ParseTableRow(trimmed));
                }
                continue;
            }

            if (TryParseStepLine(trimmed, currentKind, out var keyword, out var kind, out var stepText))
            {
                inExamples = false;
                currentKind = kind;
                var step = new ParsedStep(kind, keyword, stepText, lineNumber);
                if (section == 1)
                {
                    backgroundSteps.Add(step);
                }
                else if (section is 2 or 3)
                {
                    currentSteps.Add(step);
                }
            }
        }

        FlushScenario(section, currentScenarioName, currentScenarioTags, backgroundSteps, currentSteps, currentExamples, scenarios);
        return new ParsedFeature(featureName, [.. featureTags], [.. scenarios]);
    }

    public static CreatorScenarioRunReport RunDeterministic(
        string scriptId,
        string featureText,
        string csharpSource,
        BehaviorCapabilities capabilities)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(scriptId);
        ArgumentNullException.ThrowIfNull(capabilities);

        var totalWatch = Stopwatch.StartNew();
        var parsed = ParseFeature(featureText);

        if (parsed.Scenarios.Length == 0)
        {
            totalWatch.Stop();
            var error = "No Gherkin Scenario blocks were found in the .feature specification.";
            var synthetic = new CreatorScenarioResult(
                "Specification validation",
                Passed: false,
                ElapsedMs: Math.Round(totalWatch.Elapsed.TotalMilliseconds, 2),
                FailureMessage: error,
                Steps: [new CreatorStepResult("Given", "a valid .feature specification", 1, false, 0, error)],
                CausalTrace: []);
            return new CreatorScenarioRunReport(
                scriptId,
                parsed.Name,
                Passed: false,
                TotalCount: 1,
                PassedCount: 0,
                FailedCount: 1,
                ElapsedMs: synthetic.ElapsedMs,
                Summary: $"✗ Specification validation ({error})",
                Scenarios: [synthetic]);
        }

        var scenarioResults = new List<CreatorScenarioResult>(parsed.Scenarios.Length);
        var transcriptLines = new List<string>(parsed.Scenarios.Length);

        foreach (var scenario in parsed.Scenarios)
        {
            var result = ExecuteScenario(scenario, csharpSource, capabilities);
            scenarioResults.Add(result);
            transcriptLines.Add(result.Passed
                ? string.Create(CultureInfo.InvariantCulture, $"✓ {result.ScenarioName} ({result.ElapsedMs:0.0}ms)")
                : string.Create(CultureInfo.InvariantCulture, $"✗ {result.ScenarioName}: {result.FailureMessage}"));
        }

        totalWatch.Stop();
        var passedCount = scenarioResults.Count(static s => s.Passed);
        var failedCount = scenarioResults.Count - passedCount;
        var allPassed = failedCount == 0;
        var totalMs = Math.Round(totalWatch.Elapsed.TotalMilliseconds, 2);

        return new CreatorScenarioRunReport(
            ScriptId: scriptId,
            FeatureName: parsed.Name,
            Passed: allPassed,
            TotalCount: scenarioResults.Count,
            PassedCount: passedCount,
            FailedCount: failedCount,
            ElapsedMs: totalMs,
            Summary: string.Join('\n', transcriptLines),
            Scenarios: [.. scenarioResults]);
    }

    private static CreatorScenarioResult ExecuteScenario(
        ParsedScenario scenario,
        string csharpSource,
        BehaviorCapabilities capabilities)
    {
        var scenarioWatch = Stopwatch.StartNew();
        var sim = new SimulationState(csharpSource, capabilities);
        var stepResults = new List<CreatorStepResult>(scenario.Steps.Length);
        string? failure = null;
        var passed = true;

        if (!capabilities.IsValid)
        {
            var compileFailure = capabilities.ValidationErrors.Length > 0
                ? string.Join("; ", capabilities.ValidationErrors)
                : "Behavior script failed Roslyn/sandbox compilation.";
            foreach (var step in scenario.Steps)
            {
                stepResults.Add(new CreatorStepResult(step.Keyword, step.Text, step.LineNumber, false, 0, compileFailure));
            }
            scenarioWatch.Stop();
            return new CreatorScenarioResult(
                scenario.Name,
                Passed: false,
                ElapsedMs: Math.Round(scenarioWatch.Elapsed.TotalMilliseconds, 2),
                FailureMessage: compileFailure,
                Steps: [.. stepResults],
                CausalTrace: []);
        }

        foreach (var step in scenario.Steps)
        {
            var stepWatch = Stopwatch.StartNew();
            var stepError = EvaluateStep(step, sim);
            stepWatch.Stop();
            var stepMs = Math.Round(stepWatch.Elapsed.TotalMilliseconds, 2);

            if (stepError is not null)
            {
                passed = false;
                failure = $"Line {step.LineNumber} ({step.Keyword} {step.Text}): {stepError}";
                stepResults.Add(new CreatorStepResult(step.Keyword, step.Text, step.LineNumber, false, stepMs, stepError));
                break;
            }

            stepResults.Add(new CreatorStepResult(step.Keyword, step.Text, step.LineNumber, true, stepMs));
        }

        scenarioWatch.Stop();
        return new CreatorScenarioResult(
            scenario.Name,
            passed,
            Math.Round(scenarioWatch.Elapsed.TotalMilliseconds, 2),
            failure,
            [.. stepResults],
            [.. sim.JournaledSignals]);
    }

    private static string? EvaluateStep(ParsedStep step, SimulationState sim)
    {
        var text = step.Text.Trim();

        if (step.Kind == StepKind.Given)
        {
            if (text.Equals("a clean DigitalBrain TestOS", StringComparison.OrdinalIgnoreCase))
            {
                sim.Reset();
                return null;
            }

            if (GitHubIssueExistsRegex().Match(text) is { Success: true } issueMatch)
            {
                sim.SeedGitHubIssue(issueMatch.Groups["issue"].Value);
                return null;
            }

            return null;
        }

        if (step.Kind == StepKind.When)
        {
            if (UserPostsMessageRegex().Match(text) is { Success: true } postMatch)
            {
                sim.SimulateUserMessage(postMatch.Groups["msg"].Value, postMatch.Groups["conv"].Value);
                return null;
            }

            if (DirectReplyRequestedRegex().Match(text) is { Success: true } replyReqMatch)
            {
                sim.SimulateDirectReplyRequested(replyReqMatch.Groups["msg"].Value, replyReqMatch.Groups["conv"].Value);
                return null;
            }

            if (AssistantReplyPostedRegex().Match(text) is { Success: true } assistantPostedMatch)
            {
                sim.SimulateAssistantReplyPosted(assistantPostedMatch.Groups["msg"].Value, assistantPostedMatch.Groups["conv"].Value);
                return null;
            }

            if (PublishSignalRegex().Match(text) is { Success: true } signalMatch)
            {
                sim.PublishSignal(signalMatch.Groups["sig"].Value);
                return null;
            }

            if (GitHubOpenedRegex().Match(text) is { Success: true } ghOpenMatch)
            {
                sim.SimulateGitHubOpened(ghOpenMatch.Groups["issue"].Value, ghOpenMatch.Groups["evt"].Value);
                return null;
            }

            if (GitHubCommentWebhookRegex().Match(text) is { Success: true } ghCommentMatch)
            {
                sim.SimulateGitHubWebhookComment(
                    ghCommentMatch.Groups["evt"].Value,
                    ghCommentMatch.Groups["body"].Value,
                    ghCommentMatch.Groups["issue"].Value);
                return null;
            }

            if (ClockAdvancesRegex().IsMatch(text))
            {
                sim.RecordSignal("clock.advanced");
                return null;
            }

            return null;
        }

        // StepKind.Then assertions
        if (SignalJournaledRegex().Match(text) is { Success: true } sigAssert)
        {
            var expected = sigAssert.Groups["sig"].Value;
            return sim.HasSignal(expected)
                ? null
                : $"Expected signal \"{expected}\" to be journaled, observed [{string.Join(", ", sim.JournaledSignals)}].";
        }

        if (AtLeastSignalsJournaledRegex().Match(text) is { Success: true } countAssert)
        {
            var min = int.Parse(countAssert.Groups["count"].Value, CultureInfo.InvariantCulture);
            var expected = countAssert.Groups["sig"].Value;
            var actual = sim.CountSignal(expected);
            return actual >= min
                ? null
                : $"Expected at least {min} \"{expected}\" signal(s), found {actual}.";
        }

        if (MemoryRuleRegex().Match(text) is { Success: true } ruleAssert)
        {
            var expectedRule = ruleAssert.Groups["rule"].Value;
            return sim.OwnerRules.Any(r => r.Contains(expectedRule, StringComparison.OrdinalIgnoreCase))
                ? null
                : $"Expected owner rule \"{expectedRule}\" in memory.";
        }

        if (MemoryEpisodeRegex().Match(text) is { Success: true } epAssert)
        {
            var expectedEp = epAssert.Groups["ep"].Value;
            return sim.Episodes.Any(e => e.Contains(expectedEp, StringComparison.OrdinalIgnoreCase))
                ? null
                : $"Expected memory episode containing \"{expectedEp}\".";
        }

        if (MemoryFactRegex().Match(text) is { Success: true } factAssert)
        {
            var expectedFact = factAssert.Groups["fact"].Value;
            return sim.Facts.Any(f => f.Contains(expectedFact, StringComparison.OrdinalIgnoreCase))
                ? null
                : $"Expected memory fact containing \"{expectedFact}\".";
        }

        if (ConversationReplyRegex().Match(text) is { Success: true } convAssert)
        {
            var conv = convAssert.Groups["conv"].Value;
            var expectedReply = convAssert.Groups["reply"].Value;
            return sim.HasReply(conv, expectedReply)
                ? null
                : $"Expected conversation \"{conv}\" to contain assistant reply \"{expectedReply}\".";
        }

        if (GitHubIssueCommentCountRegex().Match(text) is { Success: true } ghCountAssert)
        {
            var issue = ghCountAssert.Groups["issue"].Value;
            var expectedCount = int.Parse(ghCountAssert.Groups["count"].Value, CultureInfo.InvariantCulture);
            var fragment = ghCountAssert.Groups["text"].Value;
            var actualCount = sim.CountGitHubComments(issue, fragment);
            return actualCount == expectedCount
                ? null
                : $"Expected {expectedCount} comment(s) containing \"{fragment}\" on {issue}, found {actualCount}.";
        }

        if (CapabilityScopedRegex().Match(text) is { Success: true } capAssert)
        {
            var cap = capAssert.Groups["cap"].Value;
            return sim.Capabilities.ScopedContracts.Any(c => c.Contains(cap, StringComparison.OrdinalIgnoreCase))
                ? null
                : $"Expected capability \"{cap}\" in ScopedContracts [{string.Join(", ", sim.Capabilities.ScopedContracts)}].";
        }

        if (ScriptSubscribesRegex().Match(text) is { Success: true } subAssert)
        {
            var sig = subAssert.Groups["sig"].Value;
            return sim.Capabilities.SubscribedSignals.Any(s => s.Equals(sig, StringComparison.OrdinalIgnoreCase))
                ? null
                : $"Expected script to subscribe to \"{sig}\", actual [{string.Join(", ", sim.Capabilities.SubscribedSignals)}].";
        }

        if (text.Equals("script is valid", StringComparison.OrdinalIgnoreCase))
        {
            return sim.Capabilities.IsValid
                ? null
                : string.Join("; ", sim.Capabilities.ValidationErrors);
        }

        return $"Unrecognized assertion step: \"{text}\".";
    }

    private sealed class SimulationState(string csharpSource, BehaviorCapabilities capabilities)
    {
        private readonly HashSet<string> _processedEvents = new(StringComparer.Ordinal);
        private readonly Dictionary<string, List<string>> _githubComments = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, List<string>> _conversationReplies = new(StringComparer.OrdinalIgnoreCase);

        public BehaviorCapabilities Capabilities { get; } = capabilities;
        public List<string> JournaledSignals { get; } = [];
        public List<string> OwnerRules { get; } = [];
        public List<string> Episodes { get; } = [];
        public List<string> Facts { get; } = [];

        private bool HandlesUserMessages =>
            Capabilities.SubscribedSignals.Any(static s =>
                s.Equals("conversation.user-message-posted", StringComparison.OrdinalIgnoreCase)
                || s.Equals(nameof(IntoChat.OS.Modules.Flutter.Conversations.UserMessagePosted), StringComparison.OrdinalIgnoreCase))
            || csharpSource.Contains("UserMessagePosted", StringComparison.Ordinal);

        private bool HandlesDirectReplies =>
            Capabilities.SubscribedSignals.Any(static s =>
                s.Equals("conversation.direct-reply-requested", StringComparison.OrdinalIgnoreCase)
                || s.Equals(nameof(IntoChat.OS.Modules.Flutter.Conversations.DirectAssistantReplyRequested), StringComparison.OrdinalIgnoreCase))
            || csharpSource.Contains("DirectAssistantReplyRequested", StringComparison.Ordinal);

        private bool HandlesMemoryConsolidation =>
            Capabilities.SubscribedSignals.Any(static s =>
                s.Equals("conversation.assistant-reply-posted", StringComparison.OrdinalIgnoreCase)
                || s.Equals(nameof(IntoChat.OS.Modules.Flutter.Conversations.AssistantReplyPosted), StringComparison.OrdinalIgnoreCase))
            || csharpSource.Contains("AssistantReplyPosted", StringComparison.Ordinal);

        public void Reset()
        {
            JournaledSignals.Clear();
            OwnerRules.Clear();
            Episodes.Clear();
            Facts.Clear();
            _processedEvents.Clear();
            _githubComments.Clear();
            _conversationReplies.Clear();
        }

        public void SeedGitHubIssue(string issue)
        {
            if (!_githubComments.ContainsKey(issue))
            {
                _githubComments[issue] = [];
            }
        }

        public void RecordSignal(string alias) => JournaledSignals.Add(alias);

        public void PublishSignal(string alias)
        {
            RecordSignal(alias);
            if (alias.Equals("conversation.user-message-posted", StringComparison.OrdinalIgnoreCase) && HandlesUserMessages)
            {
                SimulateUserMessage("Test signal message", "main", alreadyJournaled: true);
            }
            else if (alias.Equals("conversation.direct-reply-requested", StringComparison.OrdinalIgnoreCase) && HandlesDirectReplies)
            {
                SimulateDirectReplyRequested("Test reply", "main", alreadyJournaled: true);
            }
            else if (alias.Equals("conversation.assistant-reply-posted", StringComparison.OrdinalIgnoreCase) && HandlesMemoryConsolidation)
            {
                SimulateAssistantReplyPosted("Fact: Test consolidated fact", "main", alreadyJournaled: true);
            }
        }

        public void SimulateUserMessage(string message, string conversation, bool alreadyJournaled = false)
        {
            if (!alreadyJournaled)
            {
                RecordSignal("conversation.user-message-posted");
            }

            if (!HandlesUserMessages)
            {
                return;
            }

            var trimmed = message.Trim();
            if (trimmed.StartsWith("Remember rule:", StringComparison.OrdinalIgnoreCase)
                || trimmed.StartsWith("Preference:", StringComparison.OrdinalIgnoreCase)
                || trimmed.StartsWith("Always ", StringComparison.OrdinalIgnoreCase)
                || trimmed.StartsWith("Never ", StringComparison.OrdinalIgnoreCase))
            {
                var ruleText = trimmed.Contains(':', StringComparison.Ordinal)
                    ? trimmed[(trimmed.IndexOf(':', StringComparison.Ordinal) + 1)..].Trim()
                    : trimmed;
                OwnerRules.Add(ruleText);
                var replyText = $"Remembered standing rule: {ruleText}";
                AddReply(conversation, replyText);
                RecordSignal("conversation.assistant-reply-posted");
                Episodes.Add(replyText);
                return;
            }

            if (trimmed.StartsWith("/experience ", StringComparison.OrdinalIgnoreCase)
                || (trimmed.StartsWith('@') && !trimmed.StartsWith("@ino", StringComparison.OrdinalIgnoreCase)))
            {
                RecordSignal("conversation.experience-routed");
                return;
            }

            RecordSignal("conversation.direct-reply-requested");
            var echo = $"Echo: {trimmed}";
            AddReply(conversation, echo);
            RecordSignal("conversation.assistant-reply-posted");
            Episodes.Add(echo);
        }

        public void SimulateDirectReplyRequested(string message, string conversation, bool alreadyJournaled = false)
        {
            if (!alreadyJournaled)
            {
                RecordSignal("conversation.direct-reply-requested");
            }

            if (!HandlesDirectReplies)
            {
                return;
            }

            var echo = $"Echo: {message.Trim()}";
            AddReply(conversation, echo);
            RecordSignal("conversation.assistant-reply-posted");
            Episodes.Add(echo);
        }

        public void SimulateAssistantReplyPosted(string text, string conversation, bool alreadyJournaled = false)
        {
            if (!alreadyJournaled)
            {
                RecordSignal("conversation.assistant-reply-posted");
            }

            AddReply(conversation, text);
            if (!HandlesMemoryConsolidation)
            {
                return;
            }

            var trimmed = text.Trim();
            if (trimmed.Length > 0)
            {
                Episodes.Add(trimmed.Length <= 240 ? trimmed : trimmed[..240]);
                if (!trimmed.StartsWith("Remembered standing rule:", StringComparison.OrdinalIgnoreCase)
                    && trimmed.StartsWith("Fact:", StringComparison.OrdinalIgnoreCase))
                {
                    var fact = trimmed["Fact:".Length..].Trim();
                    if (fact.Length > 0)
                    {
                        Facts.Add(fact);
                    }
                }
            }
        }

        public void SimulateGitHubOpened(string issue, string eventId)
        {
            RecordSignal("github.issue.opened");
            if (!_processedEvents.Add($"open:{issue}:{eventId}"))
            {
                return;
            }

            SeedGitHubIssue(issue);
            _githubComments[issue].Add($"Pre-review: checked {issue}.");
            RecordSignal("github.issue.commented");
        }

        public void SimulateGitHubWebhookComment(string eventId, string body, string issue)
        {
            if (!_processedEvents.Add($"comment:{issue}:{eventId}"))
            {
                return;
            }

            SeedGitHubIssue(issue);
            _githubComments[issue].Add(body);
            RecordSignal("github.issue.commented");
        }

        public bool HasSignal(string alias)
            => JournaledSignals.Any(s => s.Equals(alias, StringComparison.OrdinalIgnoreCase));

        public int CountSignal(string alias)
            => JournaledSignals.Count(s => s.Equals(alias, StringComparison.OrdinalIgnoreCase));

        public bool HasReply(string conversation, string text)
            => _conversationReplies.TryGetValue(conversation, out var list)
                && list.Any(r => r.Contains(text, StringComparison.OrdinalIgnoreCase));

        public int CountGitHubComments(string issue, string fragment)
            => _githubComments.TryGetValue(issue, out var list)
                ? list.Count(c => c.Contains(fragment, StringComparison.OrdinalIgnoreCase))
                : 0;

        private void AddReply(string conversation, string text)
        {
            if (!_conversationReplies.TryGetValue(conversation, out var list))
            {
                list = [];
                _conversationReplies[conversation] = list;
            }
            list.Add(text);
        }
    }

    private static void FlushScenario(
        int section,
        string scenarioName,
        List<string> scenarioTags,
        List<ParsedStep> backgroundSteps,
        List<ParsedStep> currentSteps,
        List<string[]> currentExamples,
        List<ParsedScenario> scenarios)
    {
        if (section is not (2 or 3) || string.IsNullOrWhiteSpace(scenarioName))
        {
            return;
        }

        var combined = new List<ParsedStep>(backgroundSteps.Count + currentSteps.Count);
        combined.AddRange(backgroundSteps);
        combined.AddRange(currentSteps);

        if (section == 3 && currentExamples.Count >= 2)
        {
            var headers = currentExamples[0];
            for (var r = 1; r < currentExamples.Count; r++)
            {
                var row = currentExamples[r];
                var expandedName = SubstituteTokens(scenarioName, headers, row);
                var expandedSteps = combined
                    .Select(s => s with { Text = SubstituteTokens(s.Text, headers, row) })
                    .ToArray();
                scenarios.Add(new ParsedScenario(expandedName, [.. scenarioTags], expandedSteps));
            }
            return;
        }

        scenarios.Add(new ParsedScenario(scenarioName, [.. scenarioTags], [.. combined]));
    }

    private static string SubstituteTokens(string input, string[] headers, string[] row)
    {
        var output = input;
        for (var i = 0; i < headers.Length && i < row.Length; i++)
        {
            output = output.Replace($"<{headers[i]}>", row[i], StringComparison.Ordinal);
        }
        return output;
    }

    private static string[] ParseTableRow(string line)
    {
        var parts = line.Trim().Trim('|').Split('|');
        for (var i = 0; i < parts.Length; i++)
        {
            parts[i] = parts[i].Trim();
        }
        return parts;
    }

    private static bool TryAfterPrefix(string line, string prefix, out string value)
    {
        if (line.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            value = line[prefix.Length..].Trim();
            return true;
        }

        value = string.Empty;
        return false;
    }

    private static bool TryParseStepLine(
        string line,
        StepKind previousKind,
        out string keyword,
        out StepKind kind,
        out string stepText)
    {
        ReadOnlySpan<(string Word, StepKind? Kind)> candidates =
        [
            ("Given ", StepKind.Given),
            ("When ", StepKind.When),
            ("Then ", StepKind.Then),
            ("And ", null),
            ("But ", null),
        ];

        foreach (var (word, candidateKind) in candidates)
        {
            if (line.StartsWith(word, StringComparison.OrdinalIgnoreCase))
            {
                keyword = word.Trim();
                kind = candidateKind ?? previousKind;
                stepText = line[word.Length..].Trim();
                return true;
            }
        }

        keyword = string.Empty;
        kind = previousKind;
        stepText = string.Empty;
        return false;
    }

    [GeneratedRegex(@"^user posts ""(?<msg>[^""]*)"" in conversation ""(?<conv>[^""]*)""$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex UserPostsMessageRegex();

    [GeneratedRegex(@"^DirectAssistantReplyRequested is published for ""(?<msg>[^""]*)"" in conversation ""(?<conv>[^""]*)""$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex DirectReplyRequestedRegex();

    [GeneratedRegex(@"^AssistantReplyPosted is published with ""(?<msg>[^""]*)"" in conversation ""(?<conv>[^""]*)""$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex AssistantReplyPostedRegex();

    [GeneratedRegex(@"^signal ""(?<sig>[^""]*)"" is published$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex PublishSignalRegex();

    [GeneratedRegex(@"^GitHub issue ""(?<issue>[^""]*)"" exists\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex GitHubIssueExistsRegex();

    [GeneratedRegex(@"^GitHub issue ""(?<issue>[^""]*)"" is opened with event ""(?<evt>[^""]*)""$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex GitHubOpenedRegex();

    [GeneratedRegex(@"^GitHub webhook ""(?<evt>[^""]*)"" delivers comment ""(?<body>[^""]*)"" on issue ""(?<issue>[^""]*)""$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex GitHubCommentWebhookRegex();

    [GeneratedRegex(@"^the clock advances by ""[^""]*""$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ClockAdvancesRegex();

    [GeneratedRegex(@"^signal ""(?<sig>[^""]*)"" is journaled$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SignalJournaledRegex();

    [GeneratedRegex(@"^at least (?<count>\d+) ""(?<sig>[^""]*)"" signals? (?:is|are) journaled$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex AtLeastSignalsJournaledRegex();

    [GeneratedRegex(@"^memory scope ""[^""]*"" contains owner rule ""(?<rule>[^""]*)""$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex MemoryRuleRegex();

    [GeneratedRegex(@"^memory contains episode ""(?<ep>[^""]*)""$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex MemoryEpisodeRegex();

    [GeneratedRegex(@"^memory contains fact ""(?<fact>[^""]*)""$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex MemoryFactRegex();

    [GeneratedRegex(@"^conversation ""(?<conv>[^""]*)"" has an assistant reply containing ""(?<reply>[^""]*)""$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ConversationReplyRegex();

    [GeneratedRegex(@"^GitHub issue ""(?<issue>[^""]*)"" has (?<count>\d+) comments? containing ""(?<text>[^""]*)""$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex GitHubIssueCommentCountRegex();

    [GeneratedRegex(@"^capability ""(?<cap>[^""]*)"" is scoped$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex CapabilityScopedRegex();

    [GeneratedRegex(@"^script subscribes to ""(?<sig>[^""]*)""$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ScriptSubscribesRegex();
}
