using System.ComponentModel.DataAnnotations;
using Microsoft.Extensions.Options;

namespace Google.Software.Drive.Contracts;

public sealed class GoogleDriveOptions
{
    public Uri ApiBaseUri { get; set; } = new("https://www.googleapis.com/drive/v3/");

    public Uri UploadBaseUri { get; set; } = new("https://www.googleapis.com/upload/drive/v3/");

    [Range(1, 1000)]
    public int DefaultPageSize { get; set; } = 100;
}

[OptionsValidator]
internal sealed partial class GoogleDriveOptionsValidator : IValidateOptions<GoogleDriveOptions>;
