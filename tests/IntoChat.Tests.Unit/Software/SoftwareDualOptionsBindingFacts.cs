using IntoChat.Software;
using IntoChat.Sdk.Connectors;
using IntoChat.Sdk.Sandbox.Hosting;
using IntoChat.Sdk.Tools;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace IntoChat.Tests.Unit.Software;

public sealed class SoftwareDualOptionsBindingFacts
{
    public sealed class SampleOptions
    {
        public string Model { get; set; } = "default-model";

        public int MaxTokens { get; set; } = 1024;
    }

    public sealed class SampleOptionsValidator : IValidateOptions<SampleOptions>
    {
        public ValidateOptionsResult Validate(string? name, SampleOptions options)
            => options.MaxTokens > 0
                ? ValidateOptionsResult.Success
                : ValidateOptionsResult.Fail("MaxTokens must be positive.");
    }

    public sealed class SampleSoftware : ISoftware<SampleOptions, SampleOptionsValidator>
    {
        public static SoftwareDescriptor Descriptor { get; } = new(new SoftwareId("intochat", "assistant"), "1.0.0")
        {
            Title = "Ino",
        };

        public static void BindOptions(SampleOptions options, IConfigurationSection section)
            => section.Bind(options);
    }

    public sealed class CustomSectionSoftware : ISoftware<SampleOptions, SampleOptionsValidator>
    {
        public static SoftwareDescriptor Descriptor { get; } = new(new SoftwareId("intochat", "custom"), "1.0.0")
        {
            Title = "Custom",
        };

        public static string? OptionsSection => "IntoChatOS:Software:intochat:custom-override";

        public static void BindOptions(SampleOptions options, IConfigurationSection section)
            => section.Bind(options);
    }

    [Fact]
    public void CanonicalSoftwareSectionBindsOptions()
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["IntoChatOS:Software:intochat:assistant:Model"] = "canonical-model",
                ["IntoChatOS:Software:intochat:assistant:MaxTokens"] = "2048",
            })
            .Build();

        var services = new ServiceCollection();
        services.AddSoftware<SampleSoftware, SampleOptions, SampleOptionsValidator>(config);
        using var sp = services.BuildServiceProvider();

        var opts = sp.GetRequiredService<IOptions<SampleOptions>>().Value;
        Assert.Equal("canonical-model", opts.Model);
        Assert.Equal(2048, opts.MaxTokens);
    }

    [Fact]
    public void ExplicitOptionsSectionOverridesDefaultPath()
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["IntoChatOS:Software:intochat:custom-override:Model"] = "override-model",
                ["IntoChatOS:Software:intochat:custom-override:MaxTokens"] = "4096",
            })
            .Build();

        var services = new ServiceCollection();
        services.AddSoftware<CustomSectionSoftware, SampleOptions, SampleOptionsValidator>(config);
        using var sp = services.BuildServiceProvider();

        var opts = sp.GetRequiredService<IOptions<SampleOptions>>().Value;
        Assert.Equal("override-model", opts.Model);
        Assert.Equal(4096, opts.MaxTokens);
    }
}
