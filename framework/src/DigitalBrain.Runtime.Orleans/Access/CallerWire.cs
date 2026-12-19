using DigitalBrain.Modules;
using Orleans;

namespace DigitalBrain.Runtime.Orleans.Access;

[GenerateSerializer, Immutable, Alias("db.access.caller")]
internal sealed class CallerWire
{
    public const byte ActorPerson = 0;
    public const byte ActorAgent = 1;
    public const byte ActorApp = 2;
    public const byte ActorModule = 3;
    public const byte ActorScheduler = 4;
    public const byte ActorKernel = 5;

    [Id(0)] public byte Actor;
    [Id(1)] public string? Principal;
    [Id(2)] public string? Account;
    [Id(3)] public string? Name;
    [Id(4)] public string Brain = string.Empty;
    [Id(5)] public string? Conversation;
    [Id(6)] public string? Via;
    [Id(7)] public bool Inside;
    [Id(8)] public string? Component;

    public const byte AgencyDirect = 0;
    public const byte AgencyOwnerSurface = 1;
    public const byte AgencyDelegated = 2;
    public const byte AgencyApp = 3;
    public const byte AgencyPlatform = 4;

    [Id(9)] public byte Standing;
    [Id(10)] public byte? Agency;
    [Id(11)] public string? AgencyName;
    [Id(12)] public bool AgencyOwnerPresentOrigin;
    [Id(13)] public string[]? AgencyActs;
}
