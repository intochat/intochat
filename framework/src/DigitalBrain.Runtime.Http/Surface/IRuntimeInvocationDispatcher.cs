using System.Text.Json;
using DigitalBrain.Invocation;

namespace DigitalBrain.Runtime.Http;

public interface IRuntimeInvocationDispatcher
{
    Task<JsonElement?> DispatchAsync(string brainId, RuntimeInvocation invocation, CancellationToken cancellationToken);
}
