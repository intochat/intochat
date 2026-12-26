using Reqnroll;
using Xunit;

namespace IntoChat.Software.Assistant.Specs.Steps;

[Binding]
public sealed class ToolSafetySteps(AssistantWorld world)
{
    [When("I grant always-allow for tool {string} on conversation {string}")]
    public Task WhenGrantAlwaysAllow(string toolName, string convId)
        => world.ToolPolicy(convId).GrantAlwaysAllowAsync(toolName);

    [When("I revoke always-allow for tool {string} on conversation {string}")]
    public Task WhenRevokeAlwaysAllow(string toolName, string convId)
        => world.ToolPolicy(convId).RevokeAlwaysAllowAsync(toolName);

    [Then("tool {string} is always allowed on conversation {string}")]
    public async Task ThenToolIsAlwaysAllowed(string toolName, string convId)
    {
        var status = await world.ToolPolicy(convId).GetStatusAsync(toolName);
        Assert.True(status.HasAlwaysAllow);
    }

    [Then("tool {string} is not always allowed on conversation {string}")]
    public async Task ThenToolIsNotAlwaysAllowed(string toolName, string convId)
    {
        var status = await world.ToolPolicy(convId).GetStatusAsync(toolName);
        Assert.False(status.HasAlwaysAllow);
    }

    [When("I grant {int} minutes of session trust on conversation {string}")]
    public Task WhenGrantSessionTrust(int minutes, string convId)
        => world.ToolPolicy(convId).GrantSessionTrustAsync(TimeSpan.FromMinutes(minutes));

    [When("I revoke session trust on conversation {string}")]
    public Task WhenRevokeSessionTrust(string convId)
        => world.ToolPolicy(convId).RevokeSessionTrustAsync();

    [Then("conversation {string} has active session trust")]
    public async Task ThenHasActiveSessionTrust(string convId)
    {
        var status = await world.ToolPolicy(convId).GetStatusAsync("any");
        Assert.True(status.HasSessionTrust);
    }

    [Then("conversation {string} has no active session trust")]
    public async Task ThenHasNoActiveSessionTrust(string convId)
    {
        var status = await world.ToolPolicy(convId).GetStatusAsync("any");
        Assert.False(status.HasSessionTrust);
    }
}
