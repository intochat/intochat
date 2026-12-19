using System.Text;

namespace IntoChat.OS.Modules.AI.Conversations;

internal sealed class ConversationReplyBuffer(string agentHandle, IntoChat.OS.Modules.Flutter.Conversations.EntryId entryId)
{
    public string AgentHandle { get; } = agentHandle;
    public IntoChat.OS.Modules.Flutter.Conversations.EntryId EntryId { get; } = entryId;
    public StringBuilder Raw { get; } = new();
    public string Visible { get; private set; } = string.Empty;
    public int ConfirmedRawIndex { get; private set; }
    public int StreamedLength { get; set; }
    public int? Holdback { get; set; }

    public async Task<string> AppendAndMaskSafeDeltaAsync(string textDelta, int holdback, Func<string?, Task<string>> maskAsync)
    {
        Raw.Append(textDelta);
        var windowLen = Raw.Length - ConfirmedRawIndex;
        if (windowLen <= 0)
        {
            return string.Empty;
        }

        if (holdback <= 0)
        {
            var masked = await maskAsync(Raw.ToString(ConfirmedRawIndex, windowLen));
            ConfirmedRawIndex = Raw.Length;
            if (masked.Length == 0)
            {
                return string.Empty;
            }

            Visible += masked;
            StreamedLength = Visible.Length;
            return masked;
        }

        if (windowLen <= holdback)
        {
            return string.Empty;
        }

        var window = Raw.ToString(ConfirmedRawIndex, windowLen);
        var rawSuffix = window[(windowLen - holdback)..];
        var maskedWindow = await maskAsync(window);
        if (maskedWindow.Length < holdback || !maskedWindow.AsSpan().EndsWith(rawSuffix.AsSpan(), StringComparison.Ordinal))
        {
            return string.Empty;
        }

        var safeDelta = maskedWindow[..(maskedWindow.Length - holdback)];
        ConfirmedRawIndex += windowLen - holdback;
        if (safeDelta.Length == 0)
        {
            return string.Empty;
        }

        Visible += safeDelta;
        StreamedLength = Visible.Length;
        return safeDelta;
    }

    public async Task<(string FullMasked, string RemainingDelta)> FlushAsync(Func<string?, Task<string>> maskAsync)
    {
        var remainingLen = Raw.Length - ConfirmedRawIndex;
        var tailMasked = remainingLen > 0 ? await maskAsync(Raw.ToString(ConfirmedRawIndex, remainingLen)) : string.Empty;
        ConfirmedRawIndex = Raw.Length;
        if (tailMasked.Length > 0)
        {
            Visible += tailMasked;
        }

        var delta = Visible.Length > StreamedLength ? Visible[StreamedLength..] : string.Empty;
        StreamedLength = Visible.Length;
        return (Visible, delta);
    }
}
