using System.Reflection;
using DigitalBrain;
using DigitalBrain.UI;
using IntoChat.OS.Apps;
using IntoChat.OS.Apps.Settings;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.UI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Architecture.Tests.Unit;

public sealed class ShellAppsFacts
{
    [Fact]
    public void TheAppsModuleHasNoShellAppsFolder()
    {
        var shellAppsDir = Path.Combine(Repository.ProjectNamed("IntoChat.OS.Core").Directory, "ShellApps");

        Assert.False(
            Directory.Exists(shellAppsDir),
            $"The Apps module must not contain a ShellApps directory: {shellAppsDir}");
    }

    [Fact]
    public void EveryCompiledAppInIntoChatOsAppsHasAParameterlessConstructor()
    {
        var assembly = typeof(SettingsApp).Assembly;
        var appTypes = assembly.GetTypes()
            .Where(t => t is { IsClass: true, IsAbstract: false } && typeof(IScreen).IsAssignableFrom(t) && !IsControlNeuron(t))
            .OrderBy(t => t.FullName, StringComparer.Ordinal)
            .ToArray();

        Assert.NotEmpty(appTypes);

        foreach (var appType in appTypes)
        {
            var ctors = appType.GetConstructors(BindingFlags.Public | BindingFlags.Instance);
            Assert.NotEmpty(ctors);
            Assert.Contains(ctors, c => c.GetParameters().Length == 0);
            Assert.All(ctors, c => Assert.True(
                c.GetParameters().All(p => p.HasDefaultValue),
                $"{appType.FullName} constructors must remain zero-arg callable with optional DI parameters only."));
        }
    }

    [Fact]
    public void EveryCompiledAppInIntoChatOsAppsIsAnAggregateScreen()
    {
        var assembly = typeof(SettingsApp).Assembly;
        var appTypes = assembly.GetTypes()
            .Where(t => t is { IsClass: true, IsAbstract: false }
                && typeof(IScreen).IsAssignableFrom(t)
                && !IsControlNeuron(t)
                && t.FullName != "IntoChat.OS.Modules.Flutter.Views.ViewNeuron")
            .OrderBy(t => t.FullName, StringComparer.Ordinal)
            .ToArray();

        Assert.True(appTypes.Length >= 10, $"Expected at least 10 compiled shell apps, found {appTypes.Length}.");
        Assert.Contains(typeof(SettingsApp), appTypes);

        var nonAggregateApps = appTypes
            .Where(t => !DerivesFromGeneric(t, typeof(AggregateScreen<>)))
            .Select(t => t.FullName)
            .ToArray();

        Assert.True(
            nonAggregateApps.Length == 0,
            "Every compiled shell app in IntoChat.OS.Apps must derive from AggregateScreen<TState>:\n"
            + string.Join('\n', nonAggregateApps));
    }

    [Fact]
    public void ComposingOsModulesRegistersCoreCompiledAppsOnceAndIdempotentSkillsAndExperiences()
    {
        var services = new ServiceCollection();
        var config = new ConfigurationBuilder().Build();

        AppsModule.ConfigureServices(services, config);
        ShippedShellAppsModule.ConfigureServices(services, config);
        IntoChat.CreativeStudio.CreativeStudioModule.ConfigureServices(services, config);
        IntoChat.SoftwareEngineering.SoftwareEngineeringModule.ConfigureServices(services, config);
        IntoChat.Markdraw.MarkdrawModule.ConfigureServices(services, config);
        IntoChat.Aspire.AspireModule.ConfigureServices(services, config);
        IntoChat.SystemLifecycle.SystemLifecycleModule.ConfigureServices(services, config);
        IntoChat.OS.Modules.Linear.LinearModule.ConfigureServices(services, config);
        IntoChat.Muncly.MunclyModule.ConfigureServices(services, config);

        using var sp = services.BuildServiceProvider();

        var compiledRegs = sp.GetServices<CompiledAppsRegistration>()
            .Where(static r => r.Assembly == typeof(AppsModule).Assembly)
            .ToArray();
        Assert.Single(compiledRegs);

        var skillRegs = sp.GetServices<ShippedSkillRegistration>().ToArray();
        Assert.Equal(8, skillRegs.Length);
        Assert.Equal(5, skillRegs.Count(static s => s.Bundle.CompiledHeads.Length > 0));
        Assert.Equal(3, skillRegs.Count(static s => s.Bundle.CompiledHeads.Length == 0));
    }

    private static bool IsControlNeuron(Type type)
        => type.GetInterfaces().Any(static i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IControl<>));

    private static bool DerivesFromGeneric(Type type, Type openGenericBase)
    {
        for (var current = type.BaseType; current is not null; current = current.BaseType)
        {
            if (current.IsGenericType && current.GetGenericTypeDefinition() == openGenericBase)
            {
                return true;
            }
        }

        return false;
    }
}
