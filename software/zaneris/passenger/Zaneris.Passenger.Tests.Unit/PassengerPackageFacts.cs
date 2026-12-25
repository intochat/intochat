using System.Reflection;

namespace Zaneris.Passenger.Tests.Unit;

public sealed class PassengerPackageFacts
{
    [Fact]
    public void PackageAssemblyAndContractsHostAreValid()
    {
        var contractsAsm = Assembly.Load("Zaneris.Passenger.Contracts");
        var metadata = contractsAsm.GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(static m => m.Key == "IntoChat.ContractsHost");
        Assert.Equal("true", metadata?.Value);
        Assert.NotNull(Assembly.Load("Zaneris.Passenger"));
    }
}
