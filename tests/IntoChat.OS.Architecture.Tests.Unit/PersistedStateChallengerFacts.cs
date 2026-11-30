using System;
using System.Collections.Generic;
using System.Linq;

using Orleans;
using Xunit;

namespace IntoChat.OS.Architecture.Tests.Unit;

public sealed class PersistedStateChallengerFacts
{
    [Fact]
    public void PersistedStateRules_CatchesIllegalListInVerificationState_IfReintroduced()
    {
        var violations = PersistedStateRules.ShapeViolations(typeof(AdversarialListVerificationState)).ToArray();
        Assert.Single(violations);
        Assert.Contains("persisted collections must be arrays", violations[0]);
    }

    [Fact]
    public void PersistedStateFacts_PersistedStateHasUniqueIdsAndConcreteCollections_ExecutesWithoutError()
    {
        var facts = new PersistedStateFacts();
        facts.PersistedStateHasUniqueIdsAndConcreteCollections();
    }

    [GenerateSerializer]
    internal sealed class AdversarialListVerificationState
    {
        [Id(0)] public string SuiteId { get; set; } = string.Empty;
        [Id(1)] public List<string> Runs { get; set; } = [];
    }
}
