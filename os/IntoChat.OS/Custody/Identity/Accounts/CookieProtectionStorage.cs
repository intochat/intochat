using System.Xml.Linq;
using IntoChat.Capabilities.Identity;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.AspNetCore.DataProtection.Repositories;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace IntoChat.Identity.Accounts;

public static partial class CookieProtectionStorage
{
    public const string KeysBlobName = "keys.xml";

    public static IServiceCollection AddCookieProtection(this IServiceCollection services)
    {
        services.AddOptions<DataProtectionOptions>().Configure<IOptions<IdentityHostOptions>>((protection, host) =>
            protection.ApplicationDiscriminator = host.Value.ProtectionApplicationName);
        services.AddDataProtection();
        services.AddOptions<KeyManagementOptions>().Configure<IServiceProvider>((keys, sp) =>
            keys.XmlRepository = sp.GetService<IXmlRepository>() ?? new EphemeralInMemoryXmlRepository());
        return services;
    }

    internal sealed class EphemeralInMemoryXmlRepository : IXmlRepository
    {
        private readonly Lock _gate = new();
        private readonly List<XElement> _elements = [];

        public IReadOnlyCollection<XElement> GetAllElements()
        {
            lock (_gate) { return [.. _elements.Select(static e => new XElement(e))]; }
        }

        public void StoreElement(XElement element, string friendlyName)
        {
            ArgumentNullException.ThrowIfNull(element);
            lock (_gate) { _elements.Add(new XElement(element)); }
        }
    }
}
