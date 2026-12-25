namespace IntoChat;

[Signal("synapse.view-changed")]
public sealed record ViewChanged(string Alias, long Generation) : Signal;
