using DigitalBrain.Modules;
using DigitalBrain.Neurons;

namespace DigitalBrain.Kernel;

internal interface ISignalSink
{
    Task Deliver(JournaledSignal item);
}

internal interface IEphemeralSink
{
    Task Offer(JournaledSignal item);
}
