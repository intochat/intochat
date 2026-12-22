using System.Globalization;
using System.Text;
using DigitalBrain.Testing;
using DigitalBrain.Testing.Bdd;
using IntoChat.OS.Modules.Microsoft.GitHub;
using IntoChat.OS.Modules.Microsoft.Roslyn;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.SkillVerifier;

internal static partial class CreatorTwinSeeding
{
    private const string ScenarioTwinStateKey = "creator-scenario-twin-state";

    internal static async Task SeedPrAsync(
        TestOsBddContext ctx,
        string scriptId,
        string csharpSource,
        string prKey,
        string title,
        string relPath,
        string code,
        ILogger logger,
        CancellationToken ct)
    {
        EnsureTwinNeuronsRegistered(ctx);
        if (!GitHubPullRequestKey.TryParse(prKey, out var owner, out var repo, out var number))
        {
            throw new BddAssertionException($"Invalid GitHub PR key '{prKey}'. Expected 'owner/repo#number'.");
        }

        var slug = $"{owner}/{repo}";
        var tempDir = await WriteTempRepoFileAsync(ctx, relPath, code, logger, ct).ConfigureAwait(false);
        using (SkillScenarioSteps.EnterOwner(ctx))
        {
            _ = await ctx.Brain.Get<IRoslyn>(slug).Open(new OpenWorkspace(tempDir)).ConfigureAwait(false);
        }

        RecordScenarioPullRequest(GetOrInitTwinScenarioState(ctx), ctx.Clock.GetUtcNow(), prKey, slug, number, title, relPath, code);
        await SkillScenarioSteps.EnsureBehaviorsMountedAsync(ctx, scriptId, csharpSource, includeCompanionDefaults: false, ct).ConfigureAwait(false);
    }

    internal static async Task SeedGmailMailboxAsync(
        TestOsBddContext ctx,
        string scriptId,
        string csharpSource,
        string mailbox,
        CancellationToken ct)
    {
        EnsureTwinNeuronsRegistered(ctx);
        _ = GetOrInitTwinScenarioState(ctx).ConnectedMailboxes.Add(mailbox.ToLowerInvariant());
        await SkillScenarioSteps.EnsureBehaviorsMountedAsync(ctx, scriptId, csharpSource, includeCompanionDefaults: false, ct).ConfigureAwait(false);
    }

    internal static ScenarioTwinState GetOrInitTwinScenarioState(TestOsBddContext ctx)
    {
        if (ctx.Items.TryGetValue(ScenarioTwinStateKey, out var existing) && existing is ScenarioTwinState typed)
        {
            return typed;
        }

        var resolved = ctx.Os.Services.GetService<ScenarioTwinState>() ?? new ScenarioTwinState();
        ctx.Items[ScenarioTwinStateKey] = resolved;
        return resolved;
    }

    private static async Task<string> WriteTempRepoFileAsync(TestOsBddContext ctx, string relPath, string code, ILogger logger, CancellationToken ct)
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "intochat-skill-verify-" + Guid.NewGuid().ToString("N")[..10]);
        _ = Directory.CreateDirectory(tempDir);
        ctx.TrackDisposable(new TempDirectoryCleaner(tempDir, logger));
        var fullFilePath = Path.Combine(tempDir, relPath.Replace('/', Path.DirectorySeparatorChar));
        _ = Directory.CreateDirectory(Path.GetDirectoryName(fullFilePath)!);
        await File.WriteAllTextAsync(fullFilePath, code, Encoding.UTF8, ct).ConfigureAwait(false);
        return tempDir;
    }

    private static void RecordScenarioPullRequest(
        ScenarioTwinState twinState,
        DateTimeOffset now,
        string prKey,
        string slug,
        int number,
        string title,
        string relPath,
        string code)
    {
        twinState.Diffs[prKey] =
            $"Repository: {slug} (id 1001)\nPull request: #{number}\nHead: 1111111111111111111111111111111111111111\nBase: 0000000000000000000000000000000000000000\n--- File: {relPath}\n{BuildUnifiedAddPatch(code)}";
        twinState.PullRequests[prKey] = BuildScenarioPrState(now, slug, number, title, relPath);
    }

    private static GitHubPrState BuildScenarioPrState(
        DateTimeOffset now,
        string slug,
        int number,
        string title,
        string relPath)
        => new()
        {
            RepositoryId = 1001,
            Repository = slug,
            Number = number,
            Title = title,
            Body = $"Changes in {relPath}",
            FencedBody = $"Changes in {relPath}",
            Url = $"https://github.com/{slug}/pull/{number}",
            IsOpen = true,
            Author = "contributor",
            HeadBranch = $"feature/pr-{number}",
            BaseBranch = "main",
            HeadSha = "1111111111111111111111111111111111111111",
            BaseSha = "0000000000000000000000000000000000000000",
            CiSha = "1111111111111111111111111111111111111111",
            CreatedAt = now,
            UpdatedAt = now,
            ObservedAt = now,
            Revision = $"rev-{number}",
        };

    private static void EnsureTwinNeuronsRegistered(TestOsBddContext ctx)
    {
        _ = GetOrInitTwinScenarioState(ctx);
        ctx.EnsureInitialized("creator-domain-twins", static os =>
        {
            os.Register(typeof(RoslynModule).Assembly, [typeof(RoslynModule)]);
            os.Register<ScenarioGitHubRepoTwinNeuron>("github.repo");
            os.Register<ScenarioGitHubPrTwinNeuron>("github.pr");
            os.Register<ScenarioGmailTwinNeuron>("gmail");
        });
    }

    private static string BuildUnifiedAddPatch(string code)
    {
        var lines = code.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        var sb = new StringBuilder();
        _ = sb.AppendLine(CultureInfo.InvariantCulture, $"@@ -0,0 +1,{lines.Length} @@");
        foreach (var line in lines)
        {
            _ = sb.Append('+').AppendLine(line);
        }

        return sb.ToString();
    }

    private sealed partial class TempDirectoryCleaner(string path, ILogger logger) : IDisposable
    {
        public void Dispose()
        {
            try
            {
                if (Directory.Exists(path))
                {
                    Directory.Delete(path, recursive: true);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Warn_cleaning_temporary_Roslyn_verificati(logger, ex);
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "cleaning temporary Roslyn verification directory")]
    private static partial void Warn_cleaning_temporary_Roslyn_verificati(ILogger logger, Exception exception);
}
