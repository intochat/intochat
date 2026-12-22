using IntoChat.Testing;

namespace IntoChat.Tests.Unit.Modules;

// The module floor (ModuleOnTestOSFacts) for every Core module that had no subclass: the build and the
// ContextBoundaryAnalyzer own the module-reference rules the old ModuleBoundaryFacts scanned for, and the
// real-runtime floor proves each module still registers its [Neuron] classes and binds its contracts on TestOS.
public sealed class ComputeFabricModuleOnTestOS : ModuleOnTestHostFacts<IntoChat.ComputeFabric.ComputeFabricModule>;

public sealed class MeshModuleOnTestOS : ModuleOnTestHostFacts<IntoChat.Mesh.MeshModule>;

public sealed class AuthorityModuleOnTestOS : ModuleOnTestHostFacts<IntoChat.Modules.Identity.AuthorityPlainNeurons>;

public sealed class CloudModuleOnTestOS : ModuleOnTestHostFacts<IntoChat.Modules.LocalDisk.CloudModule>;

public sealed class DevBoxModuleOnTestOS : ModuleOnTestHostFacts<IntoChat.Modules.Workspace.DevBox.DevBoxModule>;

public sealed class CreativeStudioModuleOnTestOS : ModuleOnTestHostFacts<IntoChat.CreativeStudio.CreativeStudioModule>;

public sealed class MarkdrawModuleOnTestOS : ModuleOnTestHostFacts<IntoChat.Markdraw.MarkdrawModule>;

public sealed class ShippedShellAppsModuleOnTestOS : ModuleOnTestHostFacts<IntoChat.Apps.ShippedShellAppsModule>;

public sealed class QdrantModuleOnTestOS : ModuleOnTestHostFacts<IntoChat.Modules.Infrastructure.Qdrant.QdrantModule>;

public sealed class RelateDbModuleOnTestOS : ModuleOnTestHostFacts<IntoChat.Modules.RelateDb.RelateDbModule>;

public sealed class SqliteModuleOnTestOS : ModuleOnTestHostFacts<IntoChat.Modules.Sqlite.SqliteModule>;

public sealed class GoogleAuthModuleOnTestOS : ModuleOnTestHostFacts<IntoChat.Modules.Google.Auth.GoogleAuthModule>;

public sealed class MunclyModuleOnTestOS : ModuleOnTestHostFacts<IntoChat.Muncly.MunclyModule>;

public sealed class ToolsModuleOnTestOS : ModuleOnTestHostFacts<IntoChat.Modules.Tools.ToolsModule>;
