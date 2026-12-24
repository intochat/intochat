using IntoChat.Software;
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
        public static SoftwareDescriptor Descriptor { get; } = new(new SoftwareId("intochat", "ino"), "1.0.0")
        {
            Title = "Ino",
        };

        public static string? LegacyModuleKey => "ai";

        public static void BindOptions(SampleOptions options, IConfigurationSection section)
            => section.Bind(options);
    }

    [Fact]
    public void LegacyModuleSectionBindsWhenPrimaryIsAbsent()
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["IntoChatOS:Modules:ai:Options:Model"] = "cloud-legacy-model",
                ["IntoChatOS:Modules:ai:Options:MaxTokens"] = "2048",
            })
            .Build();

        var services = new ServiceCollection();
        services.AddSoftware<SampleSoftware, SampleOptions, SampleOptionsValidator>(config);
        using var sp = services.BuildServiceProvider();

        var opts = sp.GetRequiredService<IOptions<SampleOptions>>().Value;
        Assert.Equal("cloud-legacy-model", opts.Model);
        Assert.Equal(2048, opts.MaxTokens);
    }

    [Fact]
    public void PrimarySoftwareSectionOverridesLegacyModuleSection()
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["IntoChatOS:Modules:ai:Options:Model"] = "cloud-legacy-model",
                ["IntoChatOS:Modules:ai:Options:MaxTokens"] = "2048",
                ["IntoChatOS:Software:intochat:ino:Model"] = "primary-override-model",
            })
            .Build();

        var services = new ServiceCollection();
        services.AddSoftware<SampleSoftware, SampleOptions, SampleOptionsValidator>(config);
        using var sp = services.BuildServiceProvider();

        var opts = sp.GetRequiredService<IOptions<SampleOptions>>().Value;
        Assert.Equal("primary-override-model", opts.Model);
        Assert.Equal(2048, opts.MaxTokens);
    }
}
