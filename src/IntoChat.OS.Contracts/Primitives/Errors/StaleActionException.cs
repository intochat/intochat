namespace IntoChat.OS.Errors;

public sealed class StaleActionException(string message) : InvalidOperationException(message);
