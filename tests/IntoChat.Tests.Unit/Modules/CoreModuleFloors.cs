using IntoChat.Testing;

namespace IntoChat.Tests.Unit.Modules;

public sealed class AIModuleOnTestHost : ModuleOnTestHostFacts<IntoChat.Modules.AI.InoSoftware>;

public sealed class AspireModuleOnTestHost : ModuleOnTestHostFacts<IntoChat.Aspire.AspireModule>;

public sealed class CiRunnersModuleOnTestHost : ModuleOnTestHostFacts<IntoChat.CiRunners.CiRunnersModule>;

public sealed class IdentityModuleOnTestHost : ModuleOnTestHostFacts<IntoChat.Modules.Identity.IdentityModule>;

public sealed class InfrastructureModuleOnTestHost : ModuleOnTestHostFacts<IntoChat.Modules.Infrastructure.InfrastructureModule>;

public sealed class MediaModuleOnTestHost : ModuleOnTestHostFacts<IntoChat.Modules.AI.Media.MediaModule>;

public sealed class MeshSoftwareOnTestHost : ModuleOnTestHostFacts<IntoChat.Mesh.MeshSoftware>;

public sealed class ShellModuleOnTestHost : ModuleOnTestHostFacts<IntoChat.Apps.ShellModule>;

public sealed class WorkspaceModuleOnTestHost : ModuleOnTestHostFacts<IntoChat.Modules.Apps.WorkspaceModule>;
