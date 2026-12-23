using IntoChat.Access;
using IntoChat.Contracts;

namespace IntoChat.Modules.Apps;

[GenerateSerializer, Alias("apps.skill-share-payload")]
public sealed record SkillSharePayload(
    [property: Id(0)] string SkillId,
    [property: Id(1)] string Publisher,
    [property: Id(2)] string Title,
    [property: Id(3)] string Summary,
    [property: Id(4)] string Version,
    [property: Id(5)] string Icon,
    [property: Id(6)] int CompiledHeadCount,
    [property: Id(7)] int ZettelCount,
    [property: Id(8)] int RuleCount,
    [property: Id(9)] double HeldOutPassAt1,
    [property: Id(10)] string[] RequiredEntityContracts,
    [property: Id(11)] string Sha256)
{
    public SkillSharePayload() : this("", "", "", "", "1.0.0", "sparkles", 0, 0, 0, 0d, [], "") { }
}

[GenerateSerializer, Alias("apps.skill-safety-scan")]
public sealed record SkillSafetyScanReport(
    [property: Id(0)] bool Passed,
    [property: Id(1)] string[] Findings,
    [property: Id(2)] long InspectedBytes,
    [property: Id(3)] string BundleSha256)
{
    public SkillSafetyScanReport() : this(false, [], 0L, "") { }
}

[GenerateSerializer, Alias("apps.skill-pack-result")]
public sealed record SkillPackResult(
    [property: Id(0)] bool Succeeded,
    [property: Id(1)] SkillBundle? Bundle,
    [property: Id(2)] SkillSafetyScanReport SafetyScan,
    [property: Id(3)] string? CasHash = null,
    [property: Id(4)] string? Error = null)
{
    public SkillPackResult() : this(false, null, new SkillSafetyScanReport(), null, null) { }
}

[GenerateSerializer, Alias("apps.skill-mastery-report")]
public sealed record SkillMasteryReport(
    [property: Id(0)] bool Succeeded,
    [property: Id(1)] string SkillId,
    [property: Id(2)] bool SignatureVerified,
    [property: Id(3)] bool EntitiesBound,
    [property: Id(4)] bool BddVerified,
    [property: Id(5)] string[] BoundEntities,
    [property: Id(6)] string[] MissingEntities,
    [property: Id(7)] int ActivatedHeads,
    [property: Id(8)] int ActivatedZettels,
    [property: Id(9)] int ActivatedRules,
    [property: Id(10)] string? OverlayAnchor = null,
    [property: Id(11)] string? Error = null)
{
    public SkillMasteryReport() : this(false, "", false, false, false, [], [], 0, 0, 0, null, null) { }
}

public sealed record ShippedSkillRegistration(SkillBundle Bundle);

[NeuronAlias("apps.skill-packager"), DefaultNeuronType("apps.skill-packager"), DefaultNeuronKey(DefaultKey)]
public interface ISkillPackager
{
    const string DefaultKey = "main";

    Task<SkillPackResult> PackAsync(
        string skillId,
        string version = "1.0.0",
        string? outputPath = null,
        CancellationToken ct = default);

    [Orleans.Concurrency.ReadOnly]
    Task<SkillSafetyScanReport> VerifyAsync(
        SkillBundle bundle,
        CancellationToken ct = default);
}

[NeuronAlias("apps.skill-mastery"), DefaultNeuronType("apps.skill-mastery"), DefaultNeuronKey(DefaultKey)]
public interface ISkillMastery
{
    const string DefaultKey = "main";

    [PersonOnly("Installing a skill overlay requires a signed-in person.")]
    Task<SkillMasteryReport> MasterAsync(
        SkillBundle bundle,
        string approvedSha256,
        CancellationToken ct = default);

    [PersonOnly("Inhibiting an installed skill overlay requires a signed-in person.")]
    Task<bool> InhibitAsync(
        string skillId,
        CancellationToken ct = default);
}
