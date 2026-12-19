using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using IntoChat.OS.Modules.Apps.Scripts;
using IntoChat.OS.Modules.Apps.Social;

namespace IntoChat.OS.Modules.Apps;

public sealed record PortableBrainSnapshot(
    string BrainId,
    DateTimeOffset ExportedAt,
    UserSettingsState Settings,
    ProfileState Profile,
    IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> Units,
    string FormatVersion = PortableBrainArchive.CurrentFormatVersion);

public static class PortableBrainArchive
{
    public const string CurrentFormatVersion = "1.0";

    public static async Task<PortableBrainSnapshot> ExportAsync(
        string brainId,
        IUserSettings settings,
        IProfile profile,
        IBehaviorHost? behaviorHost = null,
        IPosts? posts = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(brainId);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(profile);

        var settingsState = await settings.Read();
        var profileState = await profile.Read();
        if (posts is not null)
        {
            var stored = (await posts.Since(0)).Posts;
            profileState = profileState with
            {
                Posts = [.. stored.OrderByDescending(static post => post.Sequence).Select(post => ProfilePosts.ToProfile(post, brainId.Trim()))],
            };
        }

        var units = await ExportUnitsAsync(behaviorHost);
        return new PortableBrainSnapshot(brainId.Trim(), TimeProvider.System.GetUtcNow(), settingsState, profileState, units);
    }

    public static string ToJson(PortableBrainSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        return JsonSerializer.Serialize(snapshot, WorkspaceJsonContext.Default.PortableBrainSnapshot);
    }

    public static PortableBrainSnapshot FromJson(string json)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(json);
        return JsonSerializer.Deserialize(json, WorkspaceJsonContext.Default.PortableBrainSnapshot)
            ?? throw new InvalidOperationException("Portable brain snapshot JSON is empty or invalid.");
    }

    public static async Task ImportAsync(
        PortableBrainSnapshot snapshot,
        IUserSettings settings,
        IProfile profile,
        IBehaviorHost? behaviorHost = null,
        IPosts? posts = null)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(profile);

        await ImportSettingsAsync(snapshot.Settings, settings);
        await ImportProfileAndPostsAsync(snapshot.Profile, profile, posts);
        await ImportUnitsAsync(snapshot.Units, behaviorHost);
    }

    private static async Task<Dictionary<string, IReadOnlyDictionary<string, string>>> ExportUnitsAsync(IBehaviorHost? behaviorHost)
    {
        var units = new Dictionary<string, IReadOnlyDictionary<string, string>>(StringComparer.Ordinal);
        if (behaviorHost is null) { return units; }
        foreach (var mounted in await behaviorHost.ListMounted())
        {
            if (string.IsNullOrWhiteSpace(mounted.ScriptId)) { continue; }
            var files = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["manifest.json"] = JsonSerializer.Serialize(mounted, WorkspaceJsonContext.Default.BehaviorScriptManifest),
            };
            if (!string.IsNullOrWhiteSpace(mounted.CSharpSource)) { files[$"{mounted.ScriptId}.cs"] = mounted.CSharpSource; }
            units[mounted.ScriptId] = files;
        }
        return units;
    }

    private static async Task ImportSettingsAsync(UserSettingsState? s, IUserSettings settings)
    {
        if (s is null) { return; }
        await settings.SetProfile(s.DisplayName, s.ThemeMode is "auto" ? s.Theme : s.ThemeMode, s.DefaultModel);
        await settings.SetUiIdentity(s.StylePreset, s.BarLayout);
        await settings.SetPreferences(s.ThemeMode, s.DesktopTone, s.Language, s.TimeZone, s.DateFormat);
        foreach (var variable in s.Variables ?? [])
        {
            if (!string.IsNullOrWhiteSpace(variable.Key)) { await settings.SetVariable(variable.Key, variable.Value ?? ""); }
        }
    }

    private static async Task ImportProfileAndPostsAsync(ProfileState? p, IProfile profile, IPosts? posts)
    {
        if (p is null) { return; }
        await profile.UpdateProfile(p.Handle, p.DisplayName, p.Bio, p.PinnedApps ?? [], p.AvatarUrl);
        var kept = (p.Posts ?? []).Where(static post => !string.IsNullOrWhiteSpace(post.Id) && !string.IsNullOrWhiteSpace(post.Content)).ToArray();
        if (kept.Length > 0 && posts is null)
        {
            throw new InvalidOperationException($"The archive holds {kept.Length} post(s) and no post store was given to import them into; nothing of them was stored.");
        }
        foreach (var post in kept.Reverse()) { await posts!.Publish(ProfilePosts.ToDraft(post)); }
    }

    private static async Task ImportUnitsAsync(IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>>? units, IBehaviorHost? behaviorHost)
    {
        if (behaviorHost is null || units is not { Count: > 0 }) { return; }
        foreach (var (scriptId, files) in units)
        {
            if (string.IsNullOrWhiteSpace(scriptId) || files is not { Count: > 0 }) { continue; }
            var (experienceId, manifestSource) = ReadUnitManifest(files);
            var csParts = files.Where(kv => kv.Key.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
                .OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => kv.Value).ToArray();
            var csharpSource = csParts.Length > 0 ? string.Join("\n\n", csParts) : manifestSource;
            if (string.IsNullOrWhiteSpace(csharpSource)) { continue; }
            var sha256 = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(csharpSource)));
            await behaviorHost.Mount(scriptId, csharpSource, sha256, experienceId);
        }
    }

    private static (string? ExperienceId, string? ManifestSource) ReadUnitManifest(IReadOnlyDictionary<string, string> files)
    {
        if (!files.TryGetValue("manifest.json", out var manifestJson) || string.IsNullOrWhiteSpace(manifestJson)) { return (null, null); }
        var manifest = JsonSerializer.Deserialize(manifestJson, WorkspaceJsonContext.Default.BehaviorScriptManifest);
        return (manifest?.ExperienceId, manifest?.CSharpSource);
    }
}
