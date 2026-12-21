using System;
using System.Collections.Generic;
using System.Globalization;

namespace IntoChat.OS.Modules.AI.Generators;

internal static class ModelCatalogJsonParser
{
    private static readonly string[] RequiredStrings = ["id", "member", "provider", "family", "name", "where", "tier"];
    private static readonly HashSet<string> ValidAbilities = new(StringComparer.Ordinal) { "None", "Text", "Tools", "Vision", "Reasoning", "StructuredOutput", "Hear", "Speak", "Talk", "Embed", "Image" };
    private static readonly HashSet<string> ValidRoles = new(StringComparer.Ordinal) { "Chat", "Think", "Fast", "Hear", "Speak", "Talk", "Embed", "Image" };
    private static readonly Dictionary<string, HashSet<string>> EnumSets = new(StringComparer.Ordinal)
    {
        ["provider"] = new(StringComparer.Ordinal) { "OpenAI", "Anthropic", "Google", "XAI", "Ollama", "FoundryLocal", "OpenRouter", "TypeSafe", "Host", "OpenAICompatible", "SherpaOnnx", "AzureFoundry", "LlamaCpp", "Antigravity", "ClaudeCli", "CodexCli" },
        ["where"] = new(StringComparer.Ordinal) { "Device", "Server", "Cloud" },
        ["tier"] = new(StringComparer.Ordinal) { "Fast", "Balanced", "Deep" },
    };

    public static bool TryParse(string text, string path, out ModelCatalogData catalog, out string? error)
    {
        catalog = default!;
        var cursor = new JsonCursor(text);
        var state = new ParseState();
        try
        {
            if (!ParseRoot(ref cursor, state, out error)) { return false; }
            if (cursor.HasMore()) { return Fail($"Malformed models.json ('{path}'): Unexpected trailing content.", out error); }
        }
        catch (FormatException ex) { return Fail($"Malformed models.json ('{path}'): {ex.Message}", out error); }
        if (state.Version != 1) { return Fail("models.json must specify \"version\": 1.", out error); }
        if (!state.HasModels) { return Fail("models.json must contain a \"models\" array.", out error); }
        if (!ModelCatalogData.ValidateDefaults(state.DeviceDefaults, "defaults.device", state.SeenIds, out error)
            || !ModelCatalogData.ValidateDefaults(state.CloudDefaults, "defaults.cloud", state.SeenIds, out error)) { return false; }
        catalog = new ModelCatalogData(state.Entries, state.DeviceDefaults, state.CloudDefaults);
        return true;
    }

    private static bool ParseRoot(ref JsonCursor cursor, ParseState state, out string? error)
    {
        error = null;
        if (!cursor.TryPeek(out var first) || first != '{') { cursor.SkipValue(); return Fail("models.json root must be a JSON object.", out error); }
        cursor.Expect('{');
        var isFirst = true;
        while (cursor.NextObjectMember(ref isFirst, out var key))
        {
            var ok = key switch
            {
                "version" => ReadVersion(ref cursor, state, out error),
                "defaults" => ParseDefaults(ref cursor, state, out error),
                "models" => ParseModels(ref cursor, state, out error),
                _ => Fail($"Unknown top-level member '{key}' in models.json.", out error),
            };
            if (!ok) { return false; }
        }
        return true;
    }

    private static bool ReadVersion(ref JsonCursor cursor, ParseState state, out string? error)
    {
        error = null;
        state.Version = cursor.TryReadNumber(out var raw) && int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : null;
        if (state.Version is null) { cursor.SkipValue(); }
        return true;
    }

    private static bool ParseDefaults(ref JsonCursor cursor, ParseState state, out string? error)
    {
        if (!TryOpenObject(ref cursor, "models.json \"defaults\" must be an object.", out var open, out error) || !open) { return error is null; }
        var isFirst = true;
        while (cursor.NextObjectMember(ref isFirst, out var key))
        {
            var ok = key switch
            {
                "device" => ParseDefaultMap(ref cursor, "defaults.device", state.DeviceDefaults, out error),
                "cloud" => ParseDefaultMap(ref cursor, "defaults.cloud", state.CloudDefaults, out error),
                _ => Fail($"Unknown member '{key}' in models.json defaults.", out error),
            };
            if (!ok) { return false; }
        }
        return true;
    }
    private static bool ParseDefaultMap(ref JsonCursor cursor, string section, List<KeyValuePair<string, string>> target, out string? error)
    {
        if (!TryOpenObject(ref cursor, $"models.json \"{section}\" must be an object.", out var open, out error) || !open) { return error is null; }
        var isFirst = true;
        while (cursor.NextObjectMember(ref isFirst, out var role))
        {
            if (!ValidRoles.Contains(role)) { return Fail($"Unknown role '{role}' in models.json {section}.", out error); }
            if (!cursor.TryReadString(out var id) || string.IsNullOrWhiteSpace(id)) { return Fail($"Role '{role}' in models.json {section} must name a model id string.", out error); }
            target.Add(new KeyValuePair<string, string>(role, id!));
        }
        return true;
    }
    private static bool ParseModels(ref JsonCursor cursor, ParseState state, out string? error)
    {
        error = null;
        if (!cursor.TryPeek(out var ch) || ch != '[') { return Fail("models.json must contain a \"models\" array.", out error); }
        state.HasModels = true;
        cursor.Expect('[');
        var (isFirst, index) = (true, 0);
        while (cursor.NextItem(ref isFirst, ']'))
        {
            if (!ParseModelEntry(ref cursor, index++, out var entry, out error) || !ModelCatalogData.Register(entry, state.SeenIds, state.SeenMembers, state.SeenKeys, out error)) { return false; }
            state.Entries.Add(entry);
        }
        return true;
    }
    private static bool ParseModelEntry(ref JsonCursor cursor, int index, out ModelEntry entry, out string? error)
    {
        entry = default!;
        if (!cursor.TryPeek(out var ch) || ch != '{') { return Fail($"models[{index}] must be a JSON object.", out error); }
        cursor.Expect('{');
        var (b, isFirst) = (new ModelBuilder($"models[{index}]"), true);
        while (cursor.NextObjectMember(ref isFirst, out var key)) { if (!ReadModelMember(ref cursor, key, b, out error)) { return false; } }
        return b.TryBuild(out entry, out error);
    }
    private static bool ReadModelMember(ref JsonCursor cursor, string key, ModelBuilder b, out string? error) => key switch
    {
        "id" or "member" or "provider" or "family" or "name" or "where" or "tier" => ReadStringField(ref cursor, b, key, out error),
        "can" => ReadStringArray(ref cursor, b.Label, "must define a non-empty \"can\" array.", true, ValidAbilities, out b.Can, out error),
        "bytes" => ReadBounds(ref cursor, b.Label, "bytes", 0, long.MaxValue, out b.Bytes, out error),
        "context" => ReadBounds(ref cursor, b.Label, "context", 1, int.MaxValue, out var ctx, out error) && SetContext(b, ctx),
        "aliases" => ReadStringArray(ref cursor, b.Label, "\"aliases\" must be an array of strings.", false, null, out b.Aliases, out error),
        "price" => ReadPrice(ref cursor, b.Label, out b.Price, out error),
        _ => Fail($"Unknown member '{key}' on model entry '{b.Label}'.", out error),
    };
    private static bool SetContext(ModelBuilder b, long? ctx) { b.Context = (int?)ctx; return true; }

    private static bool ReadStringField(ref JsonCursor cursor, ModelBuilder b, string key, out string? error)
    {
        error = null;
        if (!cursor.TryReadString(out var value) || string.IsNullOrWhiteSpace(value)) { return Fail($"Model entry '{b.Label}' is missing required string member '{key}'.", out error); }
        if (EnumSets.TryGetValue(key, out var allowed) && !allowed.Contains(value!)) { return Fail($"Model entry '{b.Label}' has invalid '{key}' value '{value}'.", out error); }
        b.Strings[key] = value!;
        return true;
    }

    private static bool ReadStringArray(ref JsonCursor cursor, string label, string notArrayMsg, bool required, HashSet<string>? allowed, out List<string>? items, out string? error)
    {
        (items, error) = (null, null);
        if (!required && cursor.TryReadNull()) { return true; }
        if (!cursor.TryPeek(out var ch) || ch != '[') { return Fail($"Model entry '{label}' {notArrayMsg}", out error); }
        cursor.Expect('[');
        var (isFirst, list) = (true, new List<string>());
        while (cursor.NextItem(ref isFirst, ']'))
        {
            if (!cursor.TryReadString(out var val) || (allowed is not null && !allowed.Contains(val!)) || (allowed is null && string.IsNullOrWhiteSpace(val)))
            {
                return Fail(allowed is not null ? $"Model entry '{label}' has invalid ability '{val ?? "non-string"}'." : $"Model entry '{label}' contains an invalid alias.", out error);
            }
            list.Add(val!);
        }
        if (required && list.Count == 0) { return Fail($"Model entry '{label}' {notArrayMsg}", out error); }
        items = list;
        return true;
    }

    private static bool ReadBounds(ref JsonCursor cursor, string label, string name, long min, long max, out long? value, out string? error)
    {
        (value, error) = (null, null);
        if (cursor.TryReadNull()) { return true; }
        if (!cursor.TryReadNumber(out var raw) || !long.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) || parsed < min || parsed > max)
        {
            return Fail($"Model entry '{label}' has invalid \"{name}\" value.", out error);
        }
        value = parsed;
        return true;
    }

    private static bool ReadPrice(ref JsonCursor cursor, string label, out PriceEntry? price, out string? error)
    {
        price = null;
        if (!TryOpenObject(ref cursor, $"Model entry '{label}' \"price\" must be an object.", out var open, out error) || !open) { return error is null; }
        var (isFirst, vals) = (true, new decimal?[4]);
        while (cursor.NextObjectMember(ref isFirst, out var key))
        {
            var idx = key switch { "input" => 0, "output" => 1, "cached" => 2, "reasoning" => 3, _ => -1 };
            if (idx < 0) { return Fail($"Unknown member '{key}' in \"price\" on model entry '{label}'.", out error); }
            if (!ReadPriceNum(ref cursor, label, key, idx >= 2, out vals[idx], out error)) { return false; }
        }
        if (!vals[0].HasValue || !vals[1].HasValue) { return Fail($"Model entry '{label}' has missing or invalid price.{(vals[0].HasValue ? "output" : "input")}.", out error); }
        price = new PriceEntry(vals[0]!.Value, vals[1]!.Value, vals[2], vals[3]);
        return true;
    }

    private static bool ReadPriceNum(ref JsonCursor cursor, string label, string field, bool optional, out decimal? value, out string? error)
    {
        (value, error) = (null, null);
        if (optional && cursor.TryReadNull()) { return true; }
        const NumberStyles style = NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint | NumberStyles.AllowExponent;
        if (!cursor.TryReadNumber(out var raw) || !decimal.TryParse(raw, style, CultureInfo.InvariantCulture, out var parsed) || parsed < 0m)
        {
            return Fail($"Model entry '{label}' has {(optional ? "invalid" : "missing or invalid")} price.{field}.", out error);
        }
        value = parsed;
        return true;
    }

    private static bool TryOpenObject(ref JsonCursor cursor, string notObjErr, out bool open, out string? error)
    {
        (open, error) = (false, null);
        if (cursor.TryReadNull()) { return true; }
        if (!cursor.TryPeek(out var ch) || ch != '{') { return Fail(notObjErr, out error); }
        cursor.Expect('{');
        open = true;
        return true;
    }

    private static bool Fail(string message, out string? error) { error = message; return false; }

    private sealed class ParseState
    {
        public int? Version;
        public bool HasModels;
        public readonly List<ModelEntry> Entries = [];
        public readonly HashSet<string> SeenIds = new(StringComparer.OrdinalIgnoreCase), SeenMembers = new(StringComparer.Ordinal);
        public readonly Dictionary<string, string> SeenKeys = new(StringComparer.OrdinalIgnoreCase);
        public readonly List<KeyValuePair<string, string>> DeviceDefaults = [], CloudDefaults = [];
    }
    private sealed class ModelBuilder(string fallbackLabel)
    {
        public readonly Dictionary<string, string> Strings = new(StringComparer.Ordinal);
        public List<string>? Can, Aliases;
        public long? Bytes;
        public int? Context;
        public PriceEntry? Price;
        public string Label => Strings.TryGetValue("id", out var id) ? id : Strings.TryGetValue("member", out var m) ? m : fallbackLabel;
        public bool TryBuild(out ModelEntry entry, out string? error)
        {
            (entry, error) = (default!, null);
            foreach (var req in RequiredStrings) { if (!Strings.ContainsKey(req)) { return Fail($"Model entry '{Label}' is missing required string member '{req}'.", out error); } }
            var member = Strings["member"];
            if (!ModelCatalogData.IsValidIdentifier(member)) { return Fail($"Model entry '{Label}' has invalid C# identifier member '{member}'.", out error); }
            if (Can is null || Can.Count == 0) { return Fail($"Model entry '{Label}' must define a non-empty \"can\" array.", out error); }
            entry = new ModelEntry(Strings["id"], member, Strings["provider"], Strings["family"], Strings["name"], Strings["where"], Can, Strings["tier"], Bytes, Context, Aliases ?? [], Price);
            return true;
        }
    }
}
