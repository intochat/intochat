namespace IntoChat.Errors;

public class ServiceUnavailableException(string message) : Exception(message);
