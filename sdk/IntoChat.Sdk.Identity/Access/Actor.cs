using IntoChat.Access;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Friends;
namespace IntoChat.Sdk.Identity.Access;

public abstract record Actor
{
    private Actor() { }

    public bool IsPlatform => this is Kernel or Scheduler or Module;

    public Person? ResolvePerson() => this switch
    {
        Person person => person,
        Agent agent => agent.For,
        App app => app.For,
        _ => null,
    };

    public sealed record Person(string Principal, string Account) : Actor;

    public sealed record Agent(Person For) : Actor;

    public sealed record App(string Key, Person For) : Actor;

    public sealed record Module(string Id) : Actor;

    public sealed record Scheduler : Actor;

    public sealed record Kernel : Actor;
}
