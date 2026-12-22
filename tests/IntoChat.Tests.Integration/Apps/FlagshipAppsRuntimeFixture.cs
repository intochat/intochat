using IntoChat.Testing;
using IntoChat.Apps;
using IntoChat.Modules.Apps;

namespace IntoChat.Tests.Integration.Apps;

public sealed class FlagshipAppsRuntimeFixture : BothRuntimesFixture
{
    protected override IReadOnlyList<Type> Modules { get; } = [.. CatalogFamily.Modules, typeof(ShippedShellAppsModule), typeof(IntoChat.Modules.UI.UiModule)];
}
