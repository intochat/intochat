namespace IntoChat.OS.Modules.Google.Gmail;

[IntoChat.OS.Contracts.NeuronAlias("gmail.inbound"), IntoChat.OS.Contracts.DefaultNeuronType("gmail")]
internal interface IGmailInbound
{
    Task<GmailPushAcceptance> AcceptWatchPush(GmailWatchPush push);
    Task PublishMailboxWakeup(MailReceived wakeup);
}

internal enum GmailPushAcceptance { Accepted, Duplicate, Ignored, Invalid, Retryable }
