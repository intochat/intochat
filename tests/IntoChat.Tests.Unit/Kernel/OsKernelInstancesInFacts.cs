using IntoChat.Sdk.Storage;
using Orleans.Concurrency;
using Xunit;

namespace IntoChat.Tests.Unit.Kernel;

public sealed class OsKernelInstancesInFacts
{
    [Fact]
    public void IStorage_DecoratesAllSevenReadMethodsWithOrleansReadOnly()
    {
        var readMethods = new[] { "Describe", "Roots", "List", "Stat", "Read", "Search", "Ancestors" };
        foreach (var name in readMethods)
        {
            var method = typeof(IStorage).GetMethod(name);
            Assert.NotNull(method);
            Assert.True(
                method!.IsDefined(typeof(ReadOnlyAttribute), inherit: false),
                $"IStorage.{name} must be decorated with [Orleans.Concurrency.ReadOnly].");
        }

        foreach (var writeName in new[] { "Write", "OpenRead", "OpenWrite" })
        {
            var method = typeof(IStorage).GetMethod(writeName);
            Assert.NotNull(method);
            Assert.False(
                method!.IsDefined(typeof(ReadOnlyAttribute), inherit: false),
                $"IStorage.{writeName} must NOT be decorated with [ReadOnly].");
        }
    }
}
