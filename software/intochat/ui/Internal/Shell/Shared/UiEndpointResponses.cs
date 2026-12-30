using System.Text.Json.Serialization.Metadata;
using IntoChat.Access;
using IntoChat.Sdk.AI.Agents;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Friends;
using IntoChat.Sdk.Orleans.Runtime;
using IntoChat.Sdk.Sandbox.Host;
using IntoChat.Sdk.Sandbox.Hosting;
using IntoChat.Sdk.Tools.Diagnostics;
using IntoChat.Sdk.UI;
using IntoChat.Sdk.UI.Screens;
using IntoChat.Software.UI.Internal;
using Microsoft.AspNetCore.Http;
using HostSafeRelativePath = IntoChat.Sdk.Storage.SafeRelativePath;

namespace IntoChat.Software.UI.Internal.Shell.Shared;

internal sealed record ActRequest(string? Neuron, string? Target, string? Signal, JsonElement? Args = null, string? Value = null);
internal sealed record RequestBody(string? Operation, string? Input);
internal sealed record UiRequestAcceptedResponse(string Id);

internal static class UiEndpointResponses
{
    internal static IResult OkJson<T>(T? value, JsonTypeInfo<T> typeInfo)
        => TypedResults.Json(value, typeInfo, statusCode: StatusCodes.Status200OK);

    internal static IResult ErrorJson(int statusCode, string error, string? reason = null)
        => TypedResults.Json(new UiErrorResponse(error, reason), UiShellJsonContext.Default.UiErrorResponse, statusCode: statusCode);

    internal static async Task<IResult> RespondUiAsync(Func<Task<IResult>> handler)
    {
        try { return await handler(); }
        catch (InvalidOperationException error) { return ErrorJson(StatusCodes.Status409Conflict, error.Message); }
        catch (UnauthorizedAccessException error) { return ErrorJson(StatusCodes.Status403Forbidden, error.Message); }
        catch (KeyNotFoundException error) { return ErrorJson(StatusCodes.Status404NotFound, error.Message); }
        catch (Exception error) when (error is ArgumentException or InvalidDataException) { return ErrorJson(StatusCodes.Status422UnprocessableEntity, error.Message); }
    }

    internal static bool TryParseForeignScreenAddress(
        string scope, string address, out BrainId targetBrain, out string screenType, out string screenKey)
    {
        targetBrain = default;
        screenType = string.Empty;
        screenKey = "default";
        if (string.IsNullOrWhiteSpace(address)) { return false; }

        var parts = address.Trim().Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 3 || parts.Length > 5 || !string.Equals(parts[1], "apps", StringComparison.Ordinal)) { return false; }

        var rawBrain = parts[0];
        if (!BrainId.IsValid(rawBrain) || string.Equals(rawBrain, scope, StringComparison.Ordinal) || !HostSafeRelativePath.TryParse(parts[2], out _))
        {
            return false;
        }

        var rawKey = ParseForeignScreenKey(parts);
        if (rawKey is null || !HostSafeRelativePath.TryParse(rawKey, out _)) { return false; }

        targetBrain = new BrainId(rawBrain);
        screenType = parts[2];
        screenKey = rawKey;
        return true;
    }

    internal static async Task<NeuronId> ResolveGuestShareableScreenAsync(
        Caller? caller, BrainId targetBrain, string screenType, string screenKey,
        bool requireEditor, IHostedNeuronTypes? hostedNeurons, CancellationToken ct,
        IResourceGrantStore? grants = null)
    {
        if (caller?.For?.Principal is not { Length: > 0 } || caller.For.Account is not { Length: > 0 } account)
        {
            throw new UnauthorizedAccessException("Only a signed-in person may access a shared mini-app.");
        }
        if (hostedNeurons is null)
        {
            throw new UnauthorizedAccessException("Hosted neuron type catalog is required to verify [Shareable] cross-brain mini-app access.");
        }

        var (resolvedType, screenClass) = ResolveForeignScreenClass(screenType.Trim(), hostedNeurons);
        SharedRoomAgentPolicy.ValidateShareableScreenClass(screenType.Trim(), screenClass, "cross-brain guest access");

        var screenId = new NeuronId(targetBrain, resolvedType, screenKey.Trim());
        var grantRole = grants is null
            ? null
            : await grants.GetRoleAsync(screenId, new AccountId(account), ct).WaitAsync(ct);
        if (grantRole is null) { throw new UnauthorizedAccessException($"Caller '{account}' has no active grant for shared mini-app '{screenId}'."); }
        if (requireEditor && grantRole != AccessRole.Editor) { throw new UnauthorizedAccessException($"Caller '{account}' does not have editor permission on shared mini-app '{screenId}'."); }
        return screenId;
    }

    internal static string? UnitError(PublishedView? view, TraceEntry? failing)
    {
        if (view is null) { return "This unit has not published a view."; }
        if (failing is null) { return null; }
        try
        {
            using var doc = JsonDocument.Parse(failing.Payload);
            if (doc.RootElement.ValueKind != JsonValueKind.Object) { return "The last reaction failed."; }
            var function = doc.RootElement.TryGetProperty("function", out var fn) && fn.ValueKind == JsonValueKind.String ? fn.GetString() ?? "" : "";
            var dot = function.LastIndexOf('.');
            var method = dot >= 0 ? function[(dot + 1)..] : function;
            var message = doc.RootElement.TryGetProperty("message", out var msg) && msg.ValueKind == JsonValueKind.String ? msg.GetString() ?? "" : "";
            return method.Length == 0 ? "The last reaction failed." : $"{method} failed: {message}";
        }
        catch (JsonException) { return "The last reaction failed."; }
    }

    internal static string SanitizeLogValue(string? value)
        => string.IsNullOrEmpty(value) ? string.Empty : value.Replace("\r", string.Empty, StringComparison.Ordinal).Replace("\n", string.Empty, StringComparison.Ordinal);

    private static string? ParseForeignScreenKey(string[] parts)
    {
        if (parts.Length == 3) { return "default"; }
        if (parts.Length == 4) { return string.Equals(parts[3], "view", StringComparison.Ordinal) ? "default" : parts[3]; }
        return string.Equals(parts[4], "view", StringComparison.Ordinal) ? parts[3] : null;
    }

    private static (string ResolvedType, Type? ScreenClass) ResolveForeignScreenClass(string normalizedType, IHostedNeuronTypes hostedNeurons)
    {
        var appPrefixedType = normalizedType.Contains('.', StringComparison.Ordinal) ? normalizedType : "app." + normalizedType;
        if (hostedNeurons.TryGetNeuronClass(normalizedType, out var directClass) && directClass is not null) { return (normalizedType, directClass); }
        if (hostedNeurons.TryGetNeuronClass(appPrefixedType, out var prefixedClass) && prefixedClass is not null) { return (appPrefixedType, prefixedClass); }
        return (normalizedType, null);
    }
}
