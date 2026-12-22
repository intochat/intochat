namespace IntoChat.Modules.Google.Gmail;

[IntoChat.Contracts.NeuronAlias("gmail.inbound"), IntoChat.Contracts.DefaultNeuronType("gmail")]
internal interface IGmailInbound
{
    Task<GmailPushAcceptance> AcceptWatchPush(GmailWatchPush push);
    Task PublishMailboxWakeup(MailReceived wakeup);
}

internal enum GmailPushAcceptance { Accepted, Duplicate, Ignored, Invalid, Retryable }
