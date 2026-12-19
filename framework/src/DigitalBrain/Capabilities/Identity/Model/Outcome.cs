namespace DigitalBrain.Capabilities.Identity.Model;

using System.Collections.Immutable;
using DigitalBrain;
using DigitalBrain.Access;

public enum Refusal
{
    None = 0,

    NotOwner = 1,

    OwnerStays = 2,
}

public readonly record struct Outcome<TState>(TState Next, ImmutableArray<Signal> Facts, Refusal Refused = Refusal.None) where TState : class
{
    public bool Changed => Refused == Refusal.None && Facts.Length > 0;

    public TState OrThrow(Caller by, string brainId)
    {
        ArgumentNullException.ThrowIfNull(by);
        if (Refused == Refusal.NotOwner)
        {
            throw new UnauthorizedAccessException($"{(by.For?.Principal ?? by.Actor.GetType().Name)} is not the owner of {brainId}.");
        }

        if (Refused == Refusal.OwnerStays)
        {
            throw new InvalidOperationException($"Owner of {brainId} cannot be removed.");
        }

        return Next;
    }
}
