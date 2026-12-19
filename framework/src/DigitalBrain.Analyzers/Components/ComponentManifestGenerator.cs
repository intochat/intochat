using Microsoft.CodeAnalysis;

namespace DigitalBrain.Analyzers.Components;

[Generator(LanguageNames.CSharp)]
public sealed class ComponentManifestGenerator : IIncrementalGenerator
{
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
