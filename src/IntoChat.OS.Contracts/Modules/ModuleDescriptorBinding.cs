using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Runtime.CompilerServices;
using IntoChat.OS.Modules.Configuration;
using IntoChat.OS.Modules.Options;
using IntoChat.OS.Modules.Validation;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace IntoChat.OS.Modules;

public static class ModuleDescriptorBinding
{
    public static void InitializeConfigurationRoot()
    {
        ModuleConfigurationOptions.Current = new() { Root = "IntoChatOS" };
    }

    [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "Module options types are preserved via Setting.Of<TOptions>() at compile time.")]
    [UnconditionalSuppressMessage("Trimming", "IL2060", Justification = "Module options types are preserved via Setting.Of<TOptions>() at compile time.")]
    [UnconditionalSuppressMessage("Trimming", "IL2076", Justification = "Module options types are preserved via Setting.Of<TOptions>() at compile time.")]
    [UnconditionalSuppressMessage("AOT", "IL3050", Justification = "Module options validation and binding run over compile-time Setting.Of<TOptions>() types.")]
    public static void BindOptions(this ModuleDescriptor descriptor, IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(descriptor);
        ArgumentNullException.ThrowIfNull(services);
        foreach (var setting in descriptor.Settings)
        {
            var moduleId = ResolveSectionModuleId(setting.Section, descriptor.Id.Value);
            _ = services.AddOptions<ValidateOptionsResult>();
            _ = typeof(ModuleDescriptorBinding).GetMethod(nameof(Bind), BindingFlags.NonPublic | BindingFlags.Static)!
                .MakeGenericMethod(setting.OptionsType).Invoke(null, [services, setting.Section, moduleId]);
        }
    }

    private static string ResolveSectionModuleId(string section, string fallbackId)
    {
        var prefix = ModuleConfiguration.ModulesSectionName + ":";
        if (section.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            var rest = section[prefix.Length..];
            var colon = rest.IndexOf(':', StringComparison.Ordinal);
            return colon > 0 ? rest[..colon] : rest;
        }

        return fallbackId;
    }

    [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "OptionsType is preserved via Setting.Of<TOptions>().")]
    [UnconditionalSuppressMessage("AOT", "IL3050", Justification = "OptionsType is preserved via Setting.Of<TOptions>().")]
    private static void Bind<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] TOptions>(
        IServiceCollection services,
        string section,
        string moduleId)
        where TOptions : class
    {
        Action<IConfiguration, object?> bind = ConfigurationBinder.Bind;
        var builder = services.AddOptions<TOptions>().Configure<IConfiguration>((options, config) => bind(config.GetSection(section), options));
        if (!typeof(IModuleOptions).IsAssignableFrom(typeof(TOptions))) { return; }
        _ = builder.Validate(options =>
        {
            ValidateOptions(options, moduleId);
            return true;
        }).ValidateOnStart();
    }

    [UnconditionalSuppressMessage("Trimming", "IL2072", Justification = "Value-type setting default check allocates zero-initialized struct without invoking constructors.")]
    private static void ValidateOptions<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] TOptions>(
        TOptions options,
        string moduleId)
        where TOptions : class
    {
        List<ValidationIssue> issues = [];
        foreach (var property in typeof(TOptions).GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (property.GetCustomAttribute<SettingAttribute>() is not { Required: true }) { continue; }
            var value = property.GetValue(options);
            var missing = value is null
                || value is string text && string.IsNullOrWhiteSpace(text)
                || property.PropertyType.IsValueType && value.Equals(RuntimeHelpers.GetUninitializedObject(property.PropertyType));
            if (missing)
            {
                issues.Add(new($"{ModuleOptionsSerialization.OptionsKey(moduleId)}:{property.Name}", "required", "A value is required."));
            }
        }

        if (issues.Count != 0) { throw new ModuleValidationException([.. issues]); }
        try { ((IModuleOptions)options).Validate(); }
        catch (ModuleValidationException failure)
        {
            var prefix = ModuleOptionsSerialization.OptionsKey(moduleId);
            throw new ModuleValidationException([.. failure.Issues.Select(issue => issue with
            {
                Path = issue.Path.Length == 0 ? prefix
                    : issue.Path.Equals(prefix, StringComparison.Ordinal) || issue.Path.StartsWith(prefix + ":", StringComparison.Ordinal)
                        ? issue.Path : prefix + ":" + issue.Path,
            })]);
        }
    }
}
