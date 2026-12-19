using System.Text;
using System.Xml.Linq;
using DigitalBrain.State;
using Microsoft.AspNetCore.DataProtection.Repositories;

namespace IntoChat.OS.Host.Storage;

public sealed class BrainStateDataProtectionRepository(
    IBrainStateStore stateStore,
    string scope = "dataprotection") : IXmlRepository
{
    public IReadOnlyCollection<XElement> GetAllElements()
    {
        if (stateStore is not ISyncKeyRingStore syncStore)
        {
            throw new NotSupportedException(
                $"State store '{stateStore.GetType().Name}' must implement synchronous key-ring reads to back DataProtection without blocking.");
        }

        var rows = syncStore.ReadKeyRingSync(scope);
        var elements = new List<XElement>(rows.Count);
        foreach (var (_, payload) in rows)
        {
            elements.Add(XElement.Parse(Encoding.UTF8.GetString(payload)));
        }

        return elements;
    }

    public void StoreElement(XElement element, string friendlyName)
    {
        ArgumentNullException.ThrowIfNull(element);
        if (stateStore is not ISyncKeyRingStore syncStore)
        {
            throw new NotSupportedException(
                $"State store '{stateStore.GetType().Name}' must implement synchronous key-ring writes to back DataProtection without blocking.");
        }

        var xmlBytes = Encoding.UTF8.GetBytes(element.ToString(SaveOptions.DisableFormatting));
        syncStore.WriteKeyRingEntrySync(scope, friendlyName ?? string.Empty, xmlBytes);
    }
}
