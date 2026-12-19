namespace IntoChat.OS.Sandbox.Compiler;

internal static class FractalRuleHarnessSource
{
    private const string HarnessPrefix = """
            using System;
            using System.Collections.Generic;
            using System.Globalization;
            using System.Linq;
            using System.Text.RegularExpressions;

            return;

            public static class FractalRuleHarness
            {
                public sealed class RuleOutcomeBox
                {
                    public bool Abstained { get; init; }
                    public object? Value { get; init; }
                    public string? ResponseText { get; init; }
                    public (string Tool, string ArgsJson)[] Calls { get; init; } = Array.Empty<(string, string)>();
                }

                public static RuleOutcomeBox Abstain(string? reason = null)
                    => new RuleOutcomeBox { Abstained = true, Value = reason };

                public static RuleOutcomeBox Reply(string responseText, object? value = null)
                    => new RuleOutcomeBox { Abstained = false, Value = value ?? responseText, ResponseText = responseText };

                public static RuleOutcomeBox Call(string toolName, string argumentsJson, string? responseText = null)
                    => new RuleOutcomeBox
                    {
                        Abstained = false,
                        Value = responseText ?? toolName,
                        ResponseText = responseText,
                        Calls = new[] { (toolName, argumentsJson) },
                    };

                public static RuleOutcomeBox CallMany((string Tool, string ArgsJson)[] calls, string? responseText = null)
                    => new RuleOutcomeBox
                    {
                        Abstained = false,
                        Value = responseText,
                        ResponseText = responseText,
                        Calls = calls ?? Array.Empty<(string, string)>(),
                    };

                public static string JsonEscape(string? raw)
                    => (raw ?? string.Empty).Replace("\\", "\\\\").Replace("\"", "\\\"");

                public static (bool Abstained, object? Value, string? ResponseText, (string Tool, string ArgsJson)[] Calls) Invoke(
                    IReadOnlyDictionary<string, string> ctx,
                    long seed,
                    string utterance,
                    IReadOnlyDictionary<string, float> frontier)
                {
                    var raw = EvaluateCore(ctx, seed, utterance, frontier);
                    if (raw is RuleOutcomeBox box)
                    {
                        return (box.Abstained, box.Value, box.ResponseText, box.Calls);
                    }

                    return (false, raw, raw?.ToString(), Array.Empty<(string, string)>());
                }

                private static object? EvaluateCore(
                    IReadOnlyDictionary<string, string> ctx,
                    long seed,
                    string utterance,
                    IReadOnlyDictionary<string, float> frontier)
                {
            """;

    private const string HarnessSuffix = """

                }
            }
            """;

    public static string Wrap(string userExpression) => string.Concat(HarnessPrefix, "\n        ", userExpression, HarnessSuffix);
}
