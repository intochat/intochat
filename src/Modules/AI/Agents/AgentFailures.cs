using System.ClientModel;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.Devices;

namespace IntoChat.OS.Modules.AI.Agents;

public static class AgentFailures
{
    public static AgentFailure Classify(Exception error)
    {
        ArgumentNullException.ThrowIfNull(error);
        return ClassifyCore(error, depth: 0);
    }

    public static string CodeOf(AgentFailure failure) => failure switch
    {
        AgentFailure.NoProvider => "no-provider",
        AgentFailure.ProviderRejectedKey => "provider-rejected-key",
        AgentFailure.ProviderUnavailable => "provider-unavailable",
        AgentFailure.ToolFailed => "tool-failed",
        AgentFailure.TimedOut => "timed-out",
        _ => "unknown",
    };

    public static AgentFailure ParseCode(string? code) => code switch
    {
        "no-provider" => AgentFailure.NoProvider,
        "provider-rejected-key" => AgentFailure.ProviderRejectedKey,
        "provider-unavailable" => AgentFailure.ProviderUnavailable,
        "tool-failed" => AgentFailure.ToolFailed,
        "timed-out" => AgentFailure.TimedOut,
        _ => AgentFailure.Unknown,
    };

    private static AgentFailure ClassifyCore(Exception error, int depth)
    {
        if (depth > 8)
        {
            return AgentFailure.Unknown;
        }

        if (ClassifyKnownException(error, depth) is { } direct)
        {
            return direct;
        }

        if (error.InnerException is { } next)
        {
            var innerClassified = ClassifyCore(next, depth + 1);
            if (innerClassified != AgentFailure.Unknown)
            {
                return innerClassified;
            }
        }

        return error.Data.Contains("AgentToolFailed") ? AgentFailure.ToolFailed : AgentFailure.Unknown;
    }

    private static AgentFailure? ClassifyKnownException(Exception error, int depth) => error switch
    {
        NoProviderConfiguredException => AgentFailure.NoProvider,
        ProviderUnavailableException unavailable when IsMissingProvider(unavailable) => AgentFailure.NoProvider,
        ProviderUnavailableException or DeviceUnavailableException => AgentFailure.ProviderUnavailable,
        HttpRequestException { StatusCode: HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden } => AgentFailure.ProviderRejectedKey,
        ClientResultException { Status: 401 or 403 } => AgentFailure.ProviderRejectedKey,
        HttpRequestException or SocketException or ClientResultException { Status: >= 500 or 0 } => AgentFailure.ProviderUnavailable,
        TimeoutException => AgentFailure.TimedOut,
        TargetInvocationException target => ClassifyTargetInvocation(target, depth),
        AggregateException aggregate => ClassifyAggregate(aggregate, depth),
        _ => null,
    };

    private static bool IsMissingProvider(ProviderUnavailableException unavailable)
        => unavailable.Missing.Length > 0
            || string.Equals(unavailable.Status, "Unconfigured", StringComparison.OrdinalIgnoreCase)
            || string.Equals(unavailable.Status, "Missing", StringComparison.OrdinalIgnoreCase);

    private static AgentFailure ClassifyTargetInvocation(TargetInvocationException target, int depth)
    {
        if (target.InnerException is not { } inner)
        {
            return AgentFailure.ToolFailed;
        }

        var kind = ClassifyCore(inner, depth + 1);
        return kind == AgentFailure.Unknown ? AgentFailure.ToolFailed : kind;
    }

    private static AgentFailure ClassifyAggregate(AggregateException aggregate, int depth)
    {
        foreach (var inner in aggregate.Flatten().InnerExceptions)
        {
            var kind = ClassifyCore(inner, depth + 1);
            if (kind != AgentFailure.Unknown)
            {
                return kind;
            }
        }

        return AgentFailure.Unknown;
    }
}
