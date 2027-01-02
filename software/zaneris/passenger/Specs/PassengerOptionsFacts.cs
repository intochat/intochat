using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Xunit;
using Zaneris.Software.Passenger.Contracts;

namespace Zaneris.Software.Passenger.Specs;

public sealed class PassengerOptionsFacts
{
    [Fact]
    public void WorkspaceSetting_IsReadFromPassengersOwnSection()
    {
        var folder = Path.GetFullPath(AppContext.BaseDirectory);

        Assert.Equal(folder, Configured(folder).DefaultWorkspaceRoot);
    }

    [Fact]
    public void WorkspaceSetting_MustBeAFullPath()
        => Assert.Throws<OptionsValidationException>(() => Configured("some/folder"));

    private static PassengerOptions Configured(string workspace)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["IntoChatOS:Software:zaneris:passenger:DefaultWorkspaceRoot"] = workspace })
            .Build();
        var services = new ServiceCollection();
        PassengerSoftware.ConfigureServices(services, configuration);
        using var provider = services.BuildServiceProvider();
        return provider.GetRequiredService<IOptions<PassengerOptions>>().Value;
    }
}
