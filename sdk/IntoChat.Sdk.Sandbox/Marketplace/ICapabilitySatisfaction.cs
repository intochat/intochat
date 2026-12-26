using IntoChat.Sdk.Sandbox;
using IntoChat.Sdk.Sandbox.Apps;
using IntoChat.Sdk.Sandbox.Catalog;
using IntoChat.Sdk.Sandbox.Packages;
namespace IntoChat.Sdk.Sandbox.Marketplace;

public interface ICapabilitySatisfaction
{
    Task<bool> Satisfied(string brain, string capability, CancellationToken ct);
}
