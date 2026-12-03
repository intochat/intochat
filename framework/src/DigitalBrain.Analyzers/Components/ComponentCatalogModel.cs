using System.Collections.Generic;

namespace DigitalBrain.Analyzers.Components;

internal enum HandlerReturnKind
{
    Void,
    Task,
    ValueTask,
}

internal sealed class AssemblyCatalog(
    string assemblyName,
    List<ModuleSpec> modules,
    List<AppSpec> apps,
    List<UnitSpec> units)
{
    public string AssemblyName { get; } = assemblyName;
    public List<ModuleSpec> Modules { get; } = modules;
    public List<AppSpec> Apps { get; } = apps;
    public List<UnitSpec> Units { get; } = units;

    public bool IsEmpty => Modules.Count == 0 && Apps.Count == 0 && Units.Count == 0;
}

internal sealed class ModuleSpec(string typeDisplay, string moduleId, List<string> provides)
{
    public string TypeDisplay { get; } = typeDisplay;
    public string ModuleId { get; } = moduleId;
    public List<string> Provides { get; } = provides;
}

internal sealed class AppSpec(
    string typeDisplay,
    string componentId,
    FaceSpec? face,
    List<string> reacts,
    List<ScreenHandlerSpec> handlers)
{
    public string TypeDisplay { get; } = typeDisplay;
    public string ComponentId { get; } = componentId;
    public FaceSpec? Face { get; } = face;
    public List<string> Reacts { get; } = reacts;
    public List<ScreenHandlerSpec> Handlers { get; } = handlers;
}

internal sealed class FaceSpec(string title, string? icon, string? category, int? dock, bool maximized)
{
    public string Title { get; } = title;
    public string? Icon { get; } = icon;
    public string? Category { get; } = category;
    public int? Dock { get; } = dock;
    public bool Maximized { get; } = maximized;
}

internal sealed class ScreenHandlerSpec(
    string alias,
    string signalTypeDisplay,
    string methodName,
    bool takesCancellationToken,
    HandlerReturnKind returnKind)
{
    public string Alias { get; } = alias;
    public string SignalTypeDisplay { get; } = signalTypeDisplay;
    public string MethodName { get; } = methodName;
    public bool TakesCancellationToken { get; } = takesCancellationToken;
    public HandlerReturnKind ReturnKind { get; } = returnKind;
}

internal sealed class UnitSpec(string alias, List<string> reacts)
{
    public string Alias { get; } = alias;
    public List<string> Reacts { get; } = reacts;
}
