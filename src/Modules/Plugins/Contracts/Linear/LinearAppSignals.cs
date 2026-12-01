using DigitalBrain;

namespace IntoChat.OS.Modules.Linear.Screens;

[Signal("linear.open")]
public sealed record LinearOpen(string? Input = null) : Signal;

[Signal("linear.sync")]
public sealed record LinearSync : Signal;

[Signal("linear.sign-in")]
public sealed record LinearSignIn : Signal;
