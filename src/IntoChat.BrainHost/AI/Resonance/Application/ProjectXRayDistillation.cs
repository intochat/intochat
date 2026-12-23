using IntoChat.Host.Strategies;
using IntoChat.Jobs;
using IntoChat.Modules.AI.Resonance.Domain;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;

namespace IntoChat.Modules.AI.Resonance.Application;

internal static partial class ProjectXRayDistillation
{
    public static void LaunchBackgroundDeepDistillation(
        IBrainMindHost mind, BrainId brain, string rootPath, string? projectGoal, int maxFiles,
        IChatClient? teacherClient, SovereignHome? home, IJobTracker? jobs, string? workId, ILogger logger)
    {
        _ = projectGoal;
        _ = Task.Run(async () =>
        {
            try
            {
                _ = await mind.IngestSourceAsync(
                    brain, rootPath, focusTopic: null, maxFiles: Math.Clamp(maxFiles, 16, 1024),
                    teacherClient: teacherClient, sovereignHome: home,
                    onProgress: jobs is not null && workId is not null
                        ? async done => _ = await jobs.Progress(workId, done, ct: CancellationToken.None).ConfigureAwait(false)
                        : null,
                    ct: CancellationToken.None).ConfigureAwait(false);
                if (jobs is not null && workId is not null) { _ = await jobs.Complete(workId, ct: CancellationToken.None).ConfigureAwait(false); }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                XRayDistillationFailed(logger, ex, rootPath);
                await TryReportWorkFailureAsync(jobs, workId, ex.Message, logger).ConfigureAwait(false);
            }
        });
    }

    public static async Task<GiExportedExpertisePack> ExportSanitizedExpertiseAsync(
        IBrainMindHost mind, BrainId brain, string? domainPrefix, float minQualityScore, TimeProvider clock)
    {
        var zettels = (await mind.GetRegisteredZettels(brain).ConfigureAwait(false))
            .Where(z => z.QualityScore >= minQualityScore)
            .Where(z => string.IsNullOrWhiteSpace(domainPrefix)
                || z.KnotId.Contains(domainPrefix, StringComparison.OrdinalIgnoreCase)
                || z.EnvironmentAnchor.Contains(domainPrefix, StringComparison.OrdinalIgnoreCase))
            .Where(static z => !ContainsPrivatePathOrConversationLeak(z.Summary))
            .Select(SanitizeZettel)
            .ToArray();

        var token = NormalizeDomainPrefix(domainPrefix);
        var bundle = await mind.ExportPromotedSkillBundle(brain).ConfigureAwait(false);
        var rules = bundle.Rules
            .Where(static r => r.Rule.VerificationScore >= BrainResonanceCoordinator.DefaultGateMinVerificationScore && !ContainsPrivatePathOrConversationLeak(r.Rule.CSharpExpressionSource))
            .Where(r => string.IsNullOrWhiteSpace(token) || r.Rule.RuleId.Contains(token, StringComparison.OrdinalIgnoreCase) || r.KnotAnchors.Any(a => a.Contains(token, StringComparison.OrdinalIgnoreCase)))
            .Select(ToExportedRule)
            .ToArray();

        return new GiExportedExpertisePack(string.IsNullOrWhiteSpace(domainPrefix) ? "general-expertise" : domainPrefix.Trim(), clock.GetUtcNow().ToUnixTimeMilliseconds(), zettels, rules);
    }

    private static async Task TryReportWorkFailureAsync(IJobTracker? jobs, string? workId, string message, ILogger logger)
    {
        if (jobs is null || workId is null) { return; }
        try { _ = await jobs.Fail(workId, message, CancellationToken.None).ConfigureAwait(false); }
        catch (Exception failEx) when (failEx is InvalidOperationException or TimeoutException or IOException or Orleans.Runtime.OrleansException) { XRayWorkFailSkipped(logger, failEx, workId); }
    }

    private static GiExportedZettel SanitizeZettel(ZettelKnotRecord z)
    {
        var summary = z.Summary.Trim();
        var extra = ConceptTokenizer.ExtractStructuralTokens($"{z.KnotId} {summary}").Take(10).Select(static t => $"knot:{t}");
        var cleanTies = z.TiedKnotIds.Where(static t => !t.StartsWith("ctx:", StringComparison.Ordinal) && !ContainsAbsoluteMachinePath(t)).Concat(extra).Distinct(StringComparer.Ordinal).ToArray();
        return new GiExportedZettel(z.KnotId, summary, z.Modality, SanitizeAnchor(z.EnvironmentAnchor), cleanTies, z.QualityScore);
    }

    private static GiExportedRule ToExportedRule(PortableRuleDescriptor r)
        => new(
            r.Rule.RuleId, r.Rule.CSharpExpressionSource, (int)Math.Max(1, Math.Round(r.Rule.Score)),
            r.Rule.ContextBindings is null ? [] : [.. r.Rule.ContextBindings.Select(static kv => new GiExportedRuleBinding(kv.Key, kv.Value))],
            r.Rule.VerificationScore, r.Rule.HierarchyLevel, r.KnotAnchors);

    private static string? NormalizeDomainPrefix(string? domainPrefix)
        => string.IsNullOrWhiteSpace(domainPrefix)
            ? null
            : (domainPrefix.StartsWith("zettel:", StringComparison.OrdinalIgnoreCase) ? domainPrefix["zettel:".Length..].Trim() : domainPrefix.Trim());

    private static bool ContainsPrivatePathOrConversationLeak(string? text)
        => !string.IsNullOrWhiteSpace(text)
           && (text.Contains("C:\\Users\\", StringComparison.OrdinalIgnoreCase)
               || text.Contains("/Users/", StringComparison.OrdinalIgnoreCase)
               || text.Contains("User: ", StringComparison.Ordinal)
               || text.Contains("Reply: ", StringComparison.Ordinal));

    private static bool ContainsAbsoluteMachinePath(string token)
        => token.Contains(":\\", StringComparison.Ordinal) || token.Contains(":/", StringComparison.Ordinal)
           || token.StartsWith("/Users/", StringComparison.OrdinalIgnoreCase) || token.StartsWith("/home/", StringComparison.OrdinalIgnoreCase);

    private static string SanitizeAnchor(string anchor)
        => string.IsNullOrWhiteSpace(anchor) || anchor.StartsWith("conversations/", StringComparison.OrdinalIgnoreCase) || ContainsAbsoluteMachinePath(anchor)
            ? "experience/shared"
            : anchor;

    [LoggerMessage(Level = LogLevel.Debug, Message = "Background Project X-Ray deep distillation failed for '{RootPath}'.")]
    private static partial void XRayDistillationFailed(ILogger logger, Exception ex, string rootPath);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Could not report failed X-Ray work {WorkId}.")]
    private static partial void XRayWorkFailSkipped(ILogger logger, Exception ex, string workId);
}
