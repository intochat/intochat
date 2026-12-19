using DigitalBrain.Modules.Configuration;
using DigitalBrain.Modules.Options;

namespace DigitalBrain.Tests.Unit.Modules;

public sealed class ModuleConfigurationFacts
{
    [Fact]
    public void ModuleSectionUsesTheConfiguredRoot()
    {
        var previous = ModuleConfigurationOptions.Current;
        try
        {
            ModuleConfigurationOptions.Current = new();
            Assert.Equal("DigitalBrain:Modules:gmail", ModuleConfiguration.ModuleSection(new ModuleId("gmail")));
            Assert.Equal("DigitalBrain:Modules:gmail", ModuleConfiguration.ModuleSection("gmail"));
            Assert.Equal("DigitalBrain:Modules:gmail:Options", ModuleConfiguration.ModuleOptionsSection("gmail"));

            ModuleConfigurationOptions.Current = new() { Root = "CustomOS" };
            Assert.Equal("CustomOS:Modules:gmail", ModuleConfiguration.ModuleSection(new ModuleId("gmail")));
            Assert.Equal("CustomOS:Modules:gmail", ModuleConfiguration.ModuleSection("gmail"));
            Assert.Equal("CustomOS:Modules:gmail:Options", ModuleConfiguration.ModuleOptionsSection("gmail"));
        }
        finally
        {
            ModuleConfigurationOptions.Current = previous;
        }
    }
}
