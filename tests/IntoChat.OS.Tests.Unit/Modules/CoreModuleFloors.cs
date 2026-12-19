using DigitalBrain.Testing;

namespace IntoChat.OS.Tests.Unit.Modules;

// The module floor (ModuleOnTestOSFacts) for every Core module that had no subclass: the build and the
// ContextBoundaryAnalyzer own the module-reference rules the old ModuleBoundaryFacts scanned for, and the
// real-runtime floor proves each module still registers its [Neuron] classes and binds its contracts on TestOS.
public sealed class ComputeFabricModuleOnTestOS : ModuleOnTestOSFacts<IntoChat.ComputeFabric.ComputeFabricModule>;

public sealed class MeshModuleOnTestOS : ModuleOnTestOSFacts<IntoChat.Mesh.MeshModule>;

public sealed class AuthorityModuleOnTestOS : ModuleOnTestOSFacts<IntoChat.OS.Modules.Identity.AuthorityPlainNeurons>;

public sealed class CloudModuleOnTestOS : ModuleOnTestOSFacts<IntoChat.OS.Modules.LocalDisk.CloudModule>;

public sealed class DevBoxModuleOnTestOS : ModuleOnTestOSFacts<IntoChat.OS.Modules.Workspace.DevBox.DevBoxModule>;

public sealed class CreativeStudioModuleOnTestOS : ModuleOnTestOSFacts<IntoChat.CreativeStudio.CreativeStudioModule>;

public sealed class MarkdrawModuleOnTestOS : ModuleOnTestOSFacts<IntoChat.Markdraw.MarkdrawModule>;

public sealed class ShippedShellAppsModuleOnTestOS : ModuleOnTestOSFacts<IntoChat.OS.Apps.ShippedShellAppsModule>;

public sealed class QdrantModuleOnTestOS : ModuleOnTestOSFacts<IntoChat.OS.Modules.Infrastructure.Qdrant.QdrantModule>;

public sealed class RelateDbModuleOnTestOS : ModuleOnTestOSFacts<IntoChat.OS.Modules.RelateDb.RelateDbModule>;

public sealed class SqliteModuleOnTestOS : ModuleOnTestOSFacts<IntoChat.OS.Modules.Sqlite.SqliteModule>;

public sealed class GoogleAuthModuleOnTestOS : ModuleOnTestOSFacts<IntoChat.OS.Modules.Google.Auth.GoogleAuthModule>;

public sealed class MunclyModuleOnTestOS : ModuleOnTestOSFacts<IntoChat.Muncly.MunclyModule>;

public sealed class ToolsModuleOnTestOS : ModuleOnTestOSFacts<IntoChat.OS.Modules.Tools.ToolsModule>;
