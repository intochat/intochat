using System.Text.Json;

namespace IntoChat.Invocation;

public sealed record RuntimeInvocation(string Behavior, string Contract, string Key, string Method, JsonElement[] Arguments)
{
    public bool? DeclaredInterleaved { get; init; }
}

public interface IInvocationSink
{
    Task<JsonElement?> Invoke(NeuronId target, RuntimeInvocation call, CancellationToken cancellationToken);

    Task<JsonElement?> Invoke(NeuronId target, RuntimeInvocation call, TimeSpan? timeout, CancellationToken cancellationToken)
        => Invoke(target, call, cancellationToken);

    Task Post(NeuronId target, RuntimeInvocation call);

    IAsyncEnumerable<JsonElement> Stream(NeuronId target, RuntimeInvocation call, CancellationToken cancellationToken);
}

public sealed class BindingException : Exception
{
    public BindingException() { }

    public BindingException(string message) : base(message) { }

    public BindingException(string message, Exception innerException) : base(message, innerException) { }
}
