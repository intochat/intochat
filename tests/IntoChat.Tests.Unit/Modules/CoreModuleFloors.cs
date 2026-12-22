using IntoChat.Testing;

namespace IntoChat.Tests.Unit.Modules;

public sealed class AIModuleOnTestHost : ModuleOnTestHostFacts<IntoChat.Modules.AI.AIModule>;

public sealed class AspireModuleOnTestHost : ModuleOnTestHostFacts<IntoChat.Aspire.AspireModule>;

public sealed class BrowserModuleOnTestHost : ModuleOnTestHostFacts<IntoChat.Browser.BrowserModule>;

public sealed class CiRunnersModuleOnTestHost : ModuleOnTestHostFacts<IntoChat.CiRunners.CiRunnersModule>;

public sealed class ComputeFabricModuleOnTestHost : ModuleOnTestHostFacts<IntoChat.ComputeFabric.ComputeFabricModule>;

public sealed class IdentityModuleOnTestHost : ModuleOnTestHostFacts<IntoChat.Modules.Identity.IdentityModule>;

public sealed class InfrastructureModuleOnTestHost : ModuleOnTestHostFacts<IntoChat.Modules.Infrastructure.InfrastructureModule>;

public sealed class MediaModuleOnTestHost : ModuleOnTestHostFacts<IntoChat.Modules.AI.Media.MediaModule>;

public sealed class MeshModuleOnTestHost : ModuleOnTestHostFacts<IntoChat.Mesh.MeshModule>;

public sealed class PluginsModuleOnTestHost : ModuleOnTestHostFacts<IntoChat.Modules.Plugins.PluginsModule>;

public sealed class ShellModuleOnTestHost : ModuleOnTestHostFacts<IntoChat.Apps.ShellModule>;

public sealed class StudiosModuleOnTestHost : ModuleOnTestHostFacts<IntoChat.Studios.StudiosModule>;

public sealed class SystemLifecycleModuleOnTestHost : ModuleOnTestHostFacts<IntoChat.SystemLifecycle.SystemLifecycleModule>;

public sealed class WorkspaceModuleOnTestHost : ModuleOnTestHostFacts<IntoChat.Modules.Apps.WorkspaceModule>;
