namespace IntoChat.Errors;

public class ServiceUnavailableException(string message) : Exception(message);

public sealed class StaleActionException(string message) : InvalidOperationException(message);
