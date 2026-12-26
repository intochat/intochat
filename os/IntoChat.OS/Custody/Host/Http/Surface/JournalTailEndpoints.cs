using System.Diagnostics.CodeAnalysis;
using System.Net.ServerSentEvents;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Threading.Channels;
using IntoChat.Kernel;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Http;
using IntoChat.Sdk.Sandbox;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.Host.Http.Surface;

public static class JournalTailEndpoints
{
    public const string EventType = "journaled-signal";
    public static readonly TimeSpan Window = TimeSpan.FromMilliseconds(100);
    private const int MaxBatch = SignalPage.MaxLimit;

    private static readonly Action<ILogger, Exception?> LogTailFailed =
        LoggerMessage.Define(LogLevel.Warning, new EventId(2, "JournalTailFailed"), "The brain journal tail failed; the stream ends.");

    public static void Map(IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        BrainRoutes.Group(endpoints, "/journal")
            .WithMetadata(BrainRouteGroups.GuestClosed.Instance)
            .MapGet("/tail", Tail);
    }

    private static IResult Tail(HttpContext http, string brainId, long? since, ILoggerFactory? loggerFactory = null)
    {
        if (since is < 0) { return Results.BadRequest(); }
        if (http.RequestServices.GetService<Func<BrainId, ISignalHistory>>() is not { } journals)
        {
            return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
        }
        var history = journals(new BrainId(brainId));
        var time = http.RequestServices.GetKeyedService<TimeProvider>(typeof(JournalTailEndpoints)) ?? TimeProvider.System;
        var logger = loggerFactory?.CreateLogger(typeof(JournalTailEndpoints).FullName!) ?? NullLogger.Instance;
        return TypedResults.ServerSentEvents(Batches(ct => history.Watch(since ?? 0, ct), logger, http.RequestAborted, time));
    }

    internal static async IAsyncEnumerable<SseItem<string>> Batches(
        Func<CancellationToken, IAsyncEnumerable<JournaledSignal>> tail, ILogger logger, [EnumeratorCancellation] CancellationToken ct, TimeProvider? time = null)
    {
        var clock = time ?? TimeProvider.System;
        var channel = Channel.CreateUnbounded<JournaledSignal>(new UnboundedChannelOptions { SingleReader = true, SingleWriter = true });
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var pump = Pump(tail(stop.Token), channel.Writer, logger, stop.Token);
        try
        {
            var reader = channel.Reader;
            while (await reader.WaitToReadAsync(ct).ConfigureAwait(false))
            {
                var batch = new List<TailedSignal>();
                Drain(reader, batch);
                if (batch.Count < MaxBatch) { await Task.Delay(Window, clock, ct).ConfigureAwait(false); Drain(reader, batch); }
                yield return new SseItem<string>(JsonSerializer.Serialize(new TailBatch(batch), JournalTailJsonContext.Default.TailBatch), EventType);
            }
        }
        finally { await stop.CancelAsync().ConfigureAwait(false); await pump.ConfigureAwait(false); }
    }

    private static void Drain(ChannelReader<JournaledSignal> reader, List<TailedSignal> batch)
    {
        while (batch.Count < MaxBatch && reader.TryRead(out var item))
        {
            batch.Add(new TailedSignal(item.Sequence, item.Publisher.ToString(), SignalAliases.Of(item.Signal), item.TraceId, item.CausationId, item.At));
        }
    }

    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "A failing tail ends the stream; the reader sees it as the channel's completion.")]
    private static async Task Pump(IAsyncEnumerable<JournaledSignal> tail, ChannelWriter<JournaledSignal> writer, ILogger logger, CancellationToken ct)
    {
        Exception? failure = null;
        try
        {
            await foreach (var item in tail.WithCancellation(ct).ConfigureAwait(false)) { await writer.WriteAsync(item, ct).ConfigureAwait(false); }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            writer.TryComplete();
            return;
        }
        catch (Exception error)
        {
            failure = error;
            LogTailFailed(logger, error);
        }
        writer.TryComplete(failure);
    }

    internal sealed record TailBatch(IReadOnlyList<TailedSignal> Signals);
    internal sealed record TailedSignal(long Seq, string Publisher, string Alias, string? TraceId, string? CausationId, DateTimeOffset At);
}

[System.Text.Json.Serialization.JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[System.Text.Json.Serialization.JsonSerializable(typeof(JournalTailEndpoints.TailBatch))]
[System.Text.Json.Serialization.JsonSerializable(typeof(JournalTailEndpoints.TailedSignal))]
internal sealed partial class JournalTailJsonContext : System.Text.Json.Serialization.JsonSerializerContext;
