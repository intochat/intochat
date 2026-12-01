using System.Text.Json;
using System.Text.Json.Serialization;
using DigitalBrain.Contracts;

namespace IntoChat.OS.Modules.Apps.Scripts;

/// <summary>A saved C# script archived on a brain for export to standalone <c>dotnet run</c> scripts.</summary>
public sealed record SavedScript(
    string Name,
    string Title,
    string Summary,
    string Source);

/// <summary>
/// Read-only archive of saved C# scripts previously stored on a brain.
/// </summary>
[NeuronAlias("workspace.scripts"), DefaultNeuronType("workspace.scripts"), DefaultNeuronKey(DefaultKey)]
public interface IScriptHost
{
    const string DefaultKey = "scripts/main";

    [ReadOnlyCall] Task<SavedScript[]> ListAsync(CancellationToken cancellationToken = default);
}

/// <summary>Alias for <see cref="IScriptHost"/> as a read-only saved-script archive.</summary>
[NeuronAlias("workspace.saved-scripts"), DefaultNeuronType("workspace.scripts"), DefaultNeuronKey(IScriptHost.DefaultKey)]
public interface ISavedScripts : IScriptHost;

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web, UseStringEnumConverter = true)]
[JsonSerializable(typeof(SavedScript))]
[JsonSerializable(typeof(SavedScript[]))]
public sealed partial class ScriptHostJsonContext : JsonSerializerContext;
