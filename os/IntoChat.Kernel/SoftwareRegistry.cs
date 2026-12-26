using IntoChat.Sdk.Settings;
using IntoChat.Sdk.Settings.Notifications;
using IntoChat.Software;
using IntoChat.Sdk.Connectors;
using IntoChat.Sdk.Sandbox.Hosting;
using IntoChat.Sdk.Tools;

namespace IntoChat.Kernel;

/// <summary>
/// Dynamic software registry for the IntoChat OS Kernel. Composes registered
/// <see cref="SoftwareDescriptor"/> instances and <see cref="ISettingsContributor"/> providers
/// without hardcoding bounded-context software lists in the Kernel.
/// </summary>
public sealed class KernelSoftwareRegistry(
    IEnumerable<SoftwareDescriptor> descriptors,
    IEnumerable<ISettingsContributor> settingsContributors)
{
    private readonly IReadOnlyList<SoftwareDescriptor> _all =
        [.. descriptors.GroupBy(static d => d.Id).Select(static g => g.Last()).OrderBy(static d => d.Id.FullName, StringComparer.Ordinal)];

    private readonly IReadOnlyList<ISettingsContributor> _settingsContributors =
        [.. settingsContributors.OrderBy(static c => c.DescribeSettings().SectionTitle, StringComparer.Ordinal)];

    public IReadOnlyList<SoftwareDescriptor> All => _all;

    public IReadOnlyList<ISettingsContributor> SettingsContributors => _settingsContributors;

    public SoftwareDescriptor? Find(SoftwareId id)
        => _all.FirstOrDefault(d => d.Id == id);
}
