namespace IntoChat.OS.Kernel;

internal interface ISignalSink
{
    Task Deliver(JournaledSignal item);
}

internal interface IEphemeralSink
{
    Task Offer(JournaledSignal item);
}
