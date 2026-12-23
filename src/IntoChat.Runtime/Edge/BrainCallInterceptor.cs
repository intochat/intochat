using Grpc.Core;
using Grpc.Core.Interceptors;

namespace IntoChat.Kernel.Platform;

internal sealed class BrainCallInterceptor(ILogger<BrainCallInterceptor> logger) : Interceptor
{
    public override async Task<TResponse> UnaryServerHandler<TRequest, TResponse>(
        TRequest request,
        ServerCallContext context,
        UnaryServerMethod<TRequest, TResponse> continuation)
    {
        try
        {
            return await continuation(request, context);
        }
        catch (Exception error) when (error is not RpcException and not OperationCanceledException)
        {
            throw BrainCall.Translate(error, logger);
        }
    }

    public override async Task ServerStreamingServerHandler<TRequest, TResponse>(
        TRequest request,
        IServerStreamWriter<TResponse> responseStream,
        ServerCallContext context,
        ServerStreamingServerMethod<TRequest, TResponse> continuation)
    {
        try
        {
            await continuation(request, responseStream, context);
        }
        catch (Exception error) when (error is not RpcException and not OperationCanceledException)
        {
            throw BrainCall.Translate(error, logger);
        }
    }
}
