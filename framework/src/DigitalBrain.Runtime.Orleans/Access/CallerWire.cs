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

    [Id(0)] public byte Actor;              // 0: Person, 1: Agent, 2: App, 3: Module, 4: Scheduler, 5: Kernel
    [Id(1)] public string? Principal;
    [Id(2)] public string? Account;
    [Id(3)] public string? Name;            // App key or Module ID
    [Id(4)] public string Brain = string.Empty;
    [Id(5)] public string? Conversation;
    [Id(6)] public string? Via;
    [Id(7)] public bool Inside;
    [Id(8)] public string? Component;

    // Cluster-internal only: the standing and agency the edge proved, carried between grains like Actor. CallerEdgeFilter resets
    // them on a call no edge of this process verified, so a cluster client can never supply them.
    public const byte AgencyDirect = 0;
    public const byte AgencyOwnerSurface = 1;
    public const byte AgencyDelegated = 2;
    public const byte AgencyApp = 3;
    public const byte AgencyPlatform = 4;

    [Id(9)] public byte Standing;           // DigitalBrain.Access.Standing
    [Id(10)] public byte? Agency;           // null: derive from the actor (a wire written before agency was carried)
    [Id(11)] public string? AgencyName;     // owner surface, delegate or app key
    [Id(12)] public bool AgencyOwnerPresentOrigin;
    [Id(13)] public string[]? AgencyActs;
}
