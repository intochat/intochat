using System.Reflection;
using DigitalBrain;
using DigitalBrain.Neurons;
using IntoChat.CreativeStudio.Screens;
using IntoChat.OS.Apps.Creator;
using IntoChat.OS.Apps.Desktop;
using IntoChat.OS.Apps.Friends;
using IntoChat.OS.Apps.Gallery;
using IntoChat.OS.Apps.Ino;
using IntoChat.OS.Apps.Marketplace;
using IntoChat.OS.Modules.Apps;

namespace IntoChat.OS.Modules.Apps.Tests.Unit;

public sealed class AppDefinitionAndRuntimeChallengerFacts
{
    [Theory]
    [InlineData(typeof(CreativeStudioApp), "app.creative-studio")]
    [InlineData(typeof(MarketplaceApp), "app.marketplace")]
    [InlineData(typeof(FriendsApp), "app.friends")]
    [InlineData(typeof(CreatorApp), "app.creator")]
    [InlineData(typeof(DesktopApp), "app.desktop")]
    [InlineData(typeof(GalleryApp), "app.gallery")]
    [InlineData(typeof(InoApp), "app.ino")]
    public void ShellAppScreenNeuronsMatchNeuronAliasContract(Type screenType, string expectedNeuronType)
    {
        Assert.True(typeof(IScreen).IsAssignableFrom(screenType), $"{screenType.Name} must implement IScreen.");
        var attr = screenType.GetCustomAttribute<NeuronAttribute>(inherit: false);
        Assert.NotNull(attr);
        Assert.Equal(expectedNeuronType, attr!.Type);
    }
}
