using System.Text;

namespace IntoChat.SystemLifecycle.Domain;

public enum SlotSwitchAction
{
    StageTrialBoot,
    CommitHealthySlot,
    RollbackToActiveSlot,
}

public sealed record EfiVariableWrite(
    string VendorGuid,
    string VariableName,
    byte[] Utf16NullTerminatedValue,
    bool ClearVariable);

public sealed record LoaderConfMutation(
    bool ShouldWrite,
    string RelativePath,
    string? Content);

public sealed record SlotSwitchPlan(
    SlotSwitchAction Action,
    OsSlot ActiveSlot,
    OsSlot TargetSlot,
    string EntryId,
    EfiVariableWrite EfiVariable,
    LoaderConfMutation LoaderConf,
    bool AutoRollbackOnUnhealthyBoot);

public sealed class LoaderEntryOneShotPlanner
{
    public const string SystemdBootVendorGuid = "4a67b082-0a4c-41cf-b6c7-440b29bb8c4f";
    public const string LoaderEntryOneShotVariableName = "LoaderEntryOneShot";
    public const string SlotAEntryId = "intochat-a.conf";
    public const string SlotBEntryId = "intochat-b.conf";
    public const string LoaderConfRelativePath = "loader/loader.conf";

    public static string ResolveEntryId(OsSlot slot) => slot switch
    {
        OsSlot.SlotA => SlotAEntryId,
        OsSlot.SlotB => SlotBEntryId,
        _ => throw new InvalidOperationException($"Cannot resolve systemd-boot entry for OS slot '{slot}'."),
    };

    public static OsSlot ResolveStandbySlot(OsSlot activeSlot) => activeSlot switch
    {
        OsSlot.SlotA => OsSlot.SlotB,
        OsSlot.SlotB => OsSlot.SlotA,
        _ => throw new InvalidOperationException($"Cannot resolve standby slot from active slot '{activeSlot}'."),
    };

    public SlotSwitchPlan PlanTrialBoot(OsSlot activeSlot, OsSlot? explicitTargetSlot = null)
    {
        ValidateKnownSlot(activeSlot, nameof(activeSlot));
        var targetSlot = explicitTargetSlot ?? ResolveStandbySlot(activeSlot);
        ValidateKnownSlot(targetSlot, nameof(explicitTargetSlot));
        if (targetSlot == activeSlot)
        {
            throw new InvalidOperationException($"Trial boot target slot '{targetSlot}' must differ from active slot '{activeSlot}'.");
        }

        var entryId = ResolveEntryId(targetSlot);
        var efiWrite = new EfiVariableWrite(
            SystemdBootVendorGuid,
            LoaderEntryOneShotVariableName,
            EncodeEfiNullTerminatedString(entryId),
            ClearVariable: false);
        var loaderConf = new LoaderConfMutation(ShouldWrite: false, LoaderConfRelativePath, Content: null);
        return new SlotSwitchPlan(
            SlotSwitchAction.StageTrialBoot,
            activeSlot,
            targetSlot,
            entryId,
            efiWrite,
            loaderConf,
            AutoRollbackOnUnhealthyBoot: true);
    }

    public SlotSwitchPlan CommitHealthySlot(OsSlot bootedHealthySlot, int timeoutSeconds = 0)
    {
        ValidateKnownSlot(bootedHealthySlot, nameof(bootedHealthySlot));
        ArgumentOutOfRangeException.ThrowIfNegative(timeoutSeconds);

        var entryId = ResolveEntryId(bootedHealthySlot);
        var clearOneShot = new EfiVariableWrite(
            SystemdBootVendorGuid,
            LoaderEntryOneShotVariableName,
            [],
            ClearVariable: true);
        var loaderConf = new LoaderConfMutation(
            ShouldWrite: true,
            LoaderConfRelativePath,
            BuildLoaderConf(entryId, timeoutSeconds));
        return new SlotSwitchPlan(
            SlotSwitchAction.CommitHealthySlot,
            bootedHealthySlot,
            bootedHealthySlot,
            entryId,
            clearOneShot,
            loaderConf,
            AutoRollbackOnUnhealthyBoot: false);
    }

    public SlotSwitchPlan RollbackToActiveSlot(OsSlot healthyActiveSlot)
    {
        ValidateKnownSlot(healthyActiveSlot, nameof(healthyActiveSlot));

        var entryId = ResolveEntryId(healthyActiveSlot);
        var clearOneShot = new EfiVariableWrite(
            SystemdBootVendorGuid,
            LoaderEntryOneShotVariableName,
            [],
            ClearVariable: true);
        var loaderConf = new LoaderConfMutation(ShouldWrite: false, LoaderConfRelativePath, Content: null);
        return new SlotSwitchPlan(
            SlotSwitchAction.RollbackToActiveSlot,
            healthyActiveSlot,
            healthyActiveSlot,
            entryId,
            clearOneShot,
            loaderConf,
            AutoRollbackOnUnhealthyBoot: true);
    }

    private static void ValidateKnownSlot(OsSlot slot, string paramName)
    {
        if (slot is not (OsSlot.SlotA or OsSlot.SlotB))
        {
            throw new ArgumentException($"OS slot '{slot}' must be SlotA or SlotB.", paramName);
        }
    }

    private static byte[] EncodeEfiNullTerminatedString(string value)
        => Encoding.Unicode.GetBytes(value + "\0");

    private static string BuildLoaderConf(string defaultEntryId, int timeoutSeconds)
        => $"default {defaultEntryId}\ntimeout {timeoutSeconds}\neditor no\n";
}
