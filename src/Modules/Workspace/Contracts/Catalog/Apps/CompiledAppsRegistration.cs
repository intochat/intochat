using System.Reflection;

namespace IntoChat.OS.Modules.Apps;

public sealed record CompiledAppsRegistration(Assembly Assembly, Type[]? Boot = null);
