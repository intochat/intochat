using System.Security.Cryptography;
using System.Text;
using System.Xml.Linq;
using Azure;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Azure.Storage.Blobs.Specialized;
using DigitalBrain.Identity.Local.Custody;
using IntoChat.OS;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.AspNetCore.DataProtection.Repositories;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using IntoChat.OS.Host.Configuration;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;

namespace IntoChat.OS.Modules.Identity.Accounts;

public static partial class CookieProtectionStorage
{
    public const string KeysBlobName = "keys.xml";
    private const string SealAccount = "kernel";
    private const string SealContext = "IntoChatOS.DataProtection.Keys.v1";

    // Keys persist in the grain-state blob store when the built host has one (the orleans integration's,
    // or a client's own reference), sealed at rest via IMasterKeyCustody when registered; a memory host keeps
    // them in process, as its grain state. The choice reads the built provider, so registration order does not matter.
    public static IServiceCollection AddCookieProtection(this IServiceCollection services)
    {
        services.AddOptions<DataProtectionOptions>().Configure<IOptions<IdentityHostOptions>>((protection, host) =>
            protection.ApplicationDiscriminator = host.Value.ProtectionApplicationName);
        services.AddDataProtection();
        services.TryAddSingleton<ProtectionContainer>();
        services.AddOptions<KeyManagementOptions>().Configure<ProtectionContainer, IServiceProvider, ILogger<BlobKeyRepository>>((keys, store, sp, logger) =>
        {
            keys.XmlRepository = store.Container is { } container
                ? new BlobKeyRepository(
                    container.GetBlobClient(KeysBlobName),
                    sp.GetService<IMasterKeyCustody>(),
                    logger)
                : sp.GetService<DigitalBrain.State.IBrainStateStore>() is { } stateStore
                    ? new IntoChat.OS.Host.Storage.BrainStateDataProtectionRepository(stateStore)
                    : new EphemeralInMemoryXmlRepository();
        });
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IHostedService, ContainerStartup>());
        return services;
    }

    internal sealed partial class EphemeralInMemoryXmlRepository : IXmlRepository
    {
        private readonly Lock _gate = new();
        private readonly List<XElement> _elements = [];

        public IReadOnlyCollection<XElement> GetAllElements()
        {
            lock (_gate)
            {
                return [.. _elements.Select(static e => new XElement(e))];
            }
        }

        public void StoreElement(XElement element, string friendlyName)
        {
            ArgumentNullException.ThrowIfNull(element);
            lock (_gate)
            {
                _elements.Add(new XElement(element));
            }
        }
    }

    internal sealed partial class ProtectionContainer(IServiceProvider provider, IOptions<IdentityHostOptions> host)
    {
        public BlobContainerClient? Container { get; } = provider.GetKeyedService<BlobServiceClient>(IntoChatOSNames.GrainState)
            ?.GetBlobContainerClient(host.Value.ProtectionContainerName);
    }

    // One XML document of <repository> children, written with an ETag condition so concurrent silos append
    // rather than overwrite. When IMasterKeyCustody is available, every key XML element is AEAD-sealed at rest
    // while transparently dual-reading legacy unsealed <key> elements during migration.
    internal sealed partial class BlobKeyRepository(
        BlobClient blob,
        IMasterKeyCustody? custody = null,
        ILogger<BlobKeyRepository>? logger = null) : IXmlRepository
    {
        private readonly ILogger _logger = (ILogger?)logger ?? NullLogger<BlobKeyRepository>.Instance;
        private const string SealedElementName = "sealedKey";

        public IReadOnlyCollection<XElement> GetAllElements()
        {
            var elements = new List<XElement>();
            foreach (var child in Read().Document.Root!.Elements())
            {
                if (child.Name == SealedElementName)
                {
                    if (custody is null)
                    {
                        continue;
                    }

                    try
                    {
                        var unwrapped = custody.Unwrap(SealAccount, SealContext, Convert.FromBase64String(child.Value));
                        elements.Add(XElement.Parse(Encoding.UTF8.GetString(unwrapped)));
                    }
                    catch (Exception ex) when (ex is CryptographicException or FormatException)
                    {
                        Warn_skipping_DataProtection_key_wrapped_(_logger, ex);
                    }
                }
                else
                {
                    elements.Add(new XElement(child));
                }
            }

            return elements;
        }

        public void StoreElement(XElement element, string friendlyName)
        {
            var storedNode = custody is not null
                ? new XElement(
                    SealedElementName,
                    new XAttribute("name", friendlyName ?? string.Empty),
                    Convert.ToBase64String(custody.Wrap(SealAccount, SealContext, Encoding.UTF8.GetBytes(element.ToString(SaveOptions.DisableFormatting)))))
                : new XElement(element);

            while (true)
            {
                var (document, etag) = Read();
                document.Root!.Add(new XElement(storedNode));
                var conditions = etag is { } match ? new BlobRequestConditions { IfMatch = match } : new BlobRequestConditions { IfNoneMatch = ETag.All };
                try
                {
                    using var stream = new MemoryStream();
                    document.Save(stream);
                    stream.Position = 0;
                    blob.Upload(stream, new BlobUploadOptions { Conditions = conditions });
                    return;
                }
                catch (RequestFailedException failure) when (failure.Status == 404 && failure.ErrorCode == BlobErrorCode.ContainerNotFound)
                {
                    blob.GetParentBlobContainerClient().CreateIfNotExists();
                    continue;
                }
                catch (RequestFailedException failure) when (failure.Status is 409 or 412) { continue; } // another silo appended first: re-read and retry
            }
        }

        private (XDocument Document, ETag? ETag) Read()
        {
            try
            {
                var content = blob.DownloadContent();
                using var stream = content.Value.Content.ToStream();
                return (XDocument.Load(stream), content.Value.Details.ETag);
            }
            catch (RequestFailedException failure) when (failure.Status == 404)
            { return (new XDocument(new XElement("repository")), null); }
        }
    }

    // A cloud deployment substitutes storage endpoints but does not run Aspire's container provisioning.
    private sealed partial class ContainerStartup(ProtectionContainer store) : IHostedService
    {
        public Task StartAsync(CancellationToken cancellationToken)
            => store.Container is { } container ? container.CreateIfNotExistsAsync(cancellationToken: cancellationToken) : Task.CompletedTask;
        public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "skipping DataProtection key wrapped under rotated master key")]
    private static partial void Warn_skipping_DataProtection_key_wrapped_(ILogger logger, Exception exception);
}
