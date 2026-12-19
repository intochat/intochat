using DigitalBrain.Modules;

namespace DigitalBrain.Access;

public abstract record Actor
{
    private Actor() { }

    public sealed record Person(string Principal, string Account) : Actor;

    public sealed record Agent(Person For) : Actor;

    public sealed record App(string Key, Person For) : Actor;

    public sealed record Module(string Id) : Actor;

    public sealed record Scheduler : Actor;

    public sealed record Kernel : Actor;
}
