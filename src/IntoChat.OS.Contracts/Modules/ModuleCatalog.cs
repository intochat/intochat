using System.Reflection;
using IntoChat.OS.Capabilities;
using IntoChat.OS.Modules.Options;

namespace IntoChat.OS.Modules;

public static class ModuleCatalog
{
    public static ModuleDescriptor Resolve<TModule>() where TModule : IModule => TModule.Descriptor;

    [System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("Trimming", "IL2070", Justification = "IModule types are preserved via IntoChatModuleAttribute and GeneratedModuleRegistry.")]
    public static ModuleDescriptor Resolve(Type moduleType)
    {
        ArgumentNullException.ThrowIfNull(moduleType);
        var property = moduleType.GetProperty(nameof(IModule.Descriptor), BindingFlags.Public | BindingFlags.Static)
            ?? throw new InvalidOperationException($"{moduleType.FullName} does not declare a public static ModuleDescriptor Descriptor property.");
        if (property.GetValue(null) is not ModuleDescriptor descriptor)
        {
            throw new InvalidOperationException($"{moduleType.FullName}.Descriptor returned null.");
        }

        ValidateUniqueCapabilities(descriptor.Provides, $"Module '{descriptor.Id}' ({moduleType.FullName}) Provides");
        ValidateUniqueCapabilities(descriptor.Requires, $"Module '{descriptor.Id}' ({moduleType.FullName}) Requires");
        return descriptor;
    }

    public static ModuleId IdOf(Type moduleType) => Resolve(moduleType).Id;

    private static void ValidateUniqueCapabilities(IReadOnlyList<CapabilityId> ids, string where)
    {
        var seen = new HashSet<CapabilityId>();
        foreach (var id in ids)
        {
            if (!seen.Add(id))
            {
                throw new InvalidDataException($"{where} lists capability {id} more than once.");
            }
        }
    }
}
