namespace IntoChat.Errors;

public sealed class StaleActionException(string message) : InvalidOperationException(message);
