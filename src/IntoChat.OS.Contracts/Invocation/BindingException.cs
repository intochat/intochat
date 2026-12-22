namespace IntoChat.OS.Invocation;

public sealed class BindingException : Exception
{
    public BindingException() { }

    public BindingException(string message) : base(message) { }

    public BindingException(string message, Exception innerException) : base(message, innerException) { }
}
