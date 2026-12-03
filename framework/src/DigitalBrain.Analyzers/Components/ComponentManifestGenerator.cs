using Microsoft.CodeAnalysis;

namespace DigitalBrain.Analyzers.Components;

/// <summary>
/// Generates compile-time <c>[ModuleInitializer]</c> registrations into <c>ComponentCatalog</c>
/// for modules, apps/screens, <c>[On]</c> signal handlers, and synapse units without reflection.
/// </summary>
[Generator(LanguageNames.CSharp)]
public sealed class ComponentManifestGenerator : IIncrementalGenerator
{
    /// <inheritdoc />
    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var catalogProvider = context.CompilationProvider.Select(static (compilation, ct) =>
            ComponentDiscovery.Collect(compilation, ct));

        context.RegisterSourceOutput(catalogProvider, static (spc, catalog) =>
        {
            if (catalog is null || catalog.IsEmpty)
            {
                return;
            }

            spc.AddSource("DigitalBrain.ComponentManifests.g.cs", ComponentCatalogEmitter.Emit(catalog));
        });
    }
}
