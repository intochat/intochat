using IntoChat.Apps.MediaGallery;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.Gallery.Tests.Unit;

public sealed class GalleryPackageFacts
{
    [Fact]
    public void MediaGalleryRendersDefaultViewAndExposesPackageId()
    {
        var app = new MediaGalleryApp(NullLogger<MediaGalleryApp>.Instance);

        Assert.NotNull(app.Render());
        Assert.Equal("gallery", GalleryPackage.SoftwareId.Name);
        Assert.Equal("intochat", GalleryPackage.SoftwareId.Owner);
    }
}
