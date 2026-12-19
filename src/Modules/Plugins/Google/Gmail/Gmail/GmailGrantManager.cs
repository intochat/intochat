using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Capabilities.Connections;
using DigitalBrain.Capabilities.Connections.Catalog;
using DigitalBrain.Capabilities.Connections.Requests;
using DigitalBrain.Neurons;

namespace IntoChat.OS.Modules.Google.Gmail;

internal static class GmailGrantManager
{
    public static async Task<IGmail?> TryResolveMailboxConnectionAsync(
        INeuronContext context, IBrain brain, BrainId brainId, string rawKey, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var mailbox = rawKey.Trim().ToLowerInvariant();
        if (context.ClassOf(GmailMailboxIndex.Type) is not null)
        {
            var indexedKeys = await brain.Get<IGmailMailboxIndex>(IGmailMailboxIndex.MailboxRelativeKey(mailbox)).Read().ConfigureAwait(true);
            if (indexedKeys.Length > 0) { return brain.Get<IGmail>(StripBrainPrefix(brainId, indexedKeys[0])); }
        }

        if (context.ClassOf(IConnectionCatalog.TypeName) is not null)
        {
            var connections = await brain.Get<IConnectionRequests>().ListConnections().ConfigureAwait(true);
            var matched = connections.FirstOrDefault(c => string.Equals(c.Kind, GmailModule.Gmail.Id, StringComparison.OrdinalIgnoreCase)
                && string.Equals(c.Account, mailbox, StringComparison.OrdinalIgnoreCase));
            if (matched is not null) { return brain.Get<IGmail>(StripBrainPrefix(brainId, matched.Neuron)); }
        }

        return null;
    }

    public static async Task UpdateMailboxIndexAsync(
        bool isMailboxTwinKey, INeuronContext context, IBrain brain, string neuronKey, string? previousMailbox, string? nextMailbox)
    {
        if (isMailboxTwinKey || context.ClassOf(GmailMailboxIndex.Type) is null) { return; }
        var prev = string.IsNullOrWhiteSpace(previousMailbox) ? null : previousMailbox.Trim().ToLowerInvariant();
        var next = string.IsNullOrWhiteSpace(nextMailbox) ? null : nextMailbox.Trim().ToLowerInvariant();
        if (prev is not null && !string.Equals(prev, next, StringComparison.Ordinal))
        { await brain.Get<IGmailMailboxIndex>(IGmailMailboxIndex.MailboxRelativeKey(prev)).Remove(neuronKey).ConfigureAwait(true); }
        if (next is not null)
        { await brain.Get<IGmailMailboxIndex>(IGmailMailboxIndex.MailboxRelativeKey(next)).Add(neuronKey).ConfigureAwait(true); }
    }

    private static string StripBrainPrefix(BrainId brainId, string fullOrRelativeKey)
    {
        var prefix = brainId.Value + "/";
        return fullOrRelativeKey.StartsWith(prefix, StringComparison.Ordinal) && fullOrRelativeKey.Length > prefix.Length
            ? fullOrRelativeKey[prefix.Length..]
            : fullOrRelativeKey;
    }
}
