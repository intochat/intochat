using System.Text.Json;
using System.Text.RegularExpressions;

namespace Nvidia.Software.Spark.Bench;

/// <summary>
/// One of the 25 tasks in <c>quality/tasks.json</c>. A tool task names the function and argument values it expects. A question or
/// an edit has a pattern the answer must match, and an edit may have one it must not. The reference answer passes the task's own rule.
/// </summary>
internal sealed record BenchTask(
    string Id,
    string Kind,
    string Prompt,
    JsonElement Reference,
    JsonElement? Tools = null,
    string? Function = null,
    JsonElement? Arguments = null,
    string? Pattern = null,
    string? Forbidden = null)
{
    public const string ToolCall = "tool_call";
    public const string Question = "question";
    public const string Edit = "edit";
}

internal sealed record BenchToolCall(string Name, string Arguments);

internal static partial class BenchQuality
{
    private static readonly TimeSpan s_patternLimit = TimeSpan.FromSeconds(1);

    [GeneratedRegex("```[^\n]*\n(?<code>.*?)```", RegexOptions.Singleline | RegexOptions.CultureInvariant)]
    private static partial Regex Fence();

    public static BenchTask[] ReadTasks(string json) => JsonSerializer.Deserialize(json, BenchJsonContext.Default.BenchTaskArray)!;

    public static bool Passes(BenchTask task, string content, IReadOnlyList<BenchToolCall> calls) => task.Kind switch
    {
        BenchTask.ToolCall => calls.Count == 1 && calls[0].Name == task.Function && ArgumentsPass(task, calls[0].Arguments),
        BenchTask.Question => Matches(content.Trim(), task.Pattern!),
        BenchTask.Edit => Matches(Code(content), task.Pattern!) && (task.Forbidden is null || !Matches(Code(content), task.Forbidden)),
        _ => false,
    };

    /// <summary>Every call names a function and carries one JSON object. A reply without a call does not parse either.</summary>
    public static bool Parses(IReadOnlyList<BenchToolCall> calls)
        => calls.Count > 0 && calls.All(static call => call.Name.Length > 0 && ParseObject(call.Arguments) is not null);

    private static bool ArgumentsPass(BenchTask task, string json)
        => ParseObject(json) is { } arguments
            && FitsSchema(arguments, SchemaOf(task.Tools!.Value, task.Function!))
            && task.Arguments!.Value.EnumerateObject().All(expected =>
                arguments.TryGetProperty(expected.Name, out var actual) && Same(expected.Value, actual));

    private static JsonElement SchemaOf(JsonElement tools, string function)
        => tools.EnumerateArray()
            .Select(static tool => tool.GetProperty("function"))
            .Single(declared => declared.GetProperty("name").GetString() == function)
            .GetProperty("parameters");

    /// <summary>Covers what the task schemas use: required, type and enum of each property, and no undeclared property.</summary>
    private static bool FitsSchema(JsonElement arguments, JsonElement schema)
    {
        var properties = schema.GetProperty("properties");
        return schema.GetProperty("required").EnumerateArray().All(name => arguments.TryGetProperty(name.GetString()!, out _))
            && arguments.EnumerateObject().All(argument =>
                properties.TryGetProperty(argument.Name, out var declared)
                && HasType(argument.Value, declared.GetProperty("type").GetString()!)
                && (!declared.TryGetProperty("enum", out var allowed)
                    || allowed.EnumerateArray().Any(value => value.GetString() == argument.Value.GetString())));
    }

    private static bool HasType(JsonElement value, string type) => type switch
    {
        "string" => value.ValueKind == JsonValueKind.String,
        "boolean" => value.ValueKind is JsonValueKind.True or JsonValueKind.False,
        "integer" => value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out _),
        "number" => value.ValueKind == JsonValueKind.Number,
        _ => false,
    };

    private static bool Same(JsonElement expected, JsonElement actual) => expected.ValueKind switch
    {
        JsonValueKind.String => actual.ValueKind == JsonValueKind.String
            && string.Equals(expected.GetString(), actual.GetString()!.Trim(), StringComparison.OrdinalIgnoreCase),
        JsonValueKind.Number => actual.ValueKind == JsonValueKind.Number && expected.GetDouble().Equals(actual.GetDouble()),
        _ => expected.ValueKind == actual.ValueKind,
    };

    private static JsonElement? ParseObject(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            return doc.RootElement.ValueKind == JsonValueKind.Object ? doc.RootElement.Clone() : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static bool Matches(string text, string pattern) => Regex.IsMatch(text, pattern, RegexOptions.CultureInvariant, s_patternLimit);

    /// <summary>The last fenced block of an answer, or the whole answer when it has none.</summary>
    private static string Code(string content)
    {
        var text = content.Replace("\r\n", "\n", StringComparison.Ordinal);
        return Fence().Matches(text).LastOrDefault()?.Groups["code"].Value ?? text;
    }
}
