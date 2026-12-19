using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using DigitalBrain.Capabilities.Http;
using IntoChat.OS.Modules.Mcp;
using IntoChat.OS.Modules.Plugins;

namespace IntoChat.OS.Modules.Salesforce;

internal sealed class SalesforceMcpProvider(Uri? endpoint, IEgress? egress = null) : ISalesforceProvider
{
    internal static readonly string[] AdmittedTools = ["getUserInfo", "getObjectSchema", "soqlQuery", "createRecord", "updateRecord"];
    private readonly McpClientSession _session = new(egress);

    public async Task<JsonElement> InvokeAsync(string tool, JsonElement arguments, string accessToken, CancellationToken cancellationToken)
    {
        var headers = ValidateRequest(tool, accessToken);
        var normalized = arguments.EnumerateObject().ToDictionary(p => p.Name, p => (object?)p.Value.Clone());
        return await ExecuteMcpCallAsync(async ct =>
        {
            return await _session.RunEphemeralAsync(endpoint!, headers, async (client, token) =>
            {
                var result = await client.CallToolAsync(tool, normalized, cancellationToken: token).ConfigureAwait(false);
                var envelope = McpClientSession.SerializeCallResult(result);
                if (Encoding.UTF8.GetByteCount(envelope.GetRawText()) > 128 * 1024)
                {
                    throw new SalesforceUnavailableException("Salesforce response exceeds the provider response budget.");
                }
                if (result.IsError == true)
                {
                    return tool is "createRecord" or "updateRecord" ? MarkUntrusted(envelope) : throw new SalesforceUnavailableException("Salesforce returned a provider error.");
                }
                return MarkUntrusted(ReadContent(envelope, tool == "getObjectSchema"));
            }, ct).ConfigureAwait(false);
        }, cancellationToken).ConfigureAwait(false);
    }

    public async Task<string> ReadToolSchemaHashAsync(string tool, string accessToken, CancellationToken cancellationToken)
    {
        var headers = ValidateRequest(tool, accessToken);
        return await ExecuteMcpCallAsync(async ct =>
        {
            var catalog = await _session.ReadCatalogAsync(endpoint!, headers, ct).ConfigureAwait(false);
            var selected = catalog.SingleOrDefault(item => item.Name == tool)
                ?? throw new SalesforceUnavailableException("The authenticated Salesforce catalog does not contain this tool.");
            return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(selected.JsonSchema.GetRawText() + "\n" + selected.ReturnJsonSchema?.GetRawText())));
        }, cancellationToken).ConfigureAwait(false);
    }

    private Dictionary<string, string>? ValidateRequest(string tool, string accessToken)
    {
        if (!AdmittedTools.Contains(tool, StringComparer.Ordinal)) { throw new SalesforceUnavailableException("This Salesforce operation is not allowed."); }
        ValidateToken(accessToken);
        if (endpoint is null) { throw new SalesforceUnavailableException("Salesforce MCP is not configured."); }
        return McpClientSession.BuildHeaders("Authorization", "Bearer ", accessToken);
    }

    private static async Task<T> ExecuteMcpCallAsync<T>(Func<CancellationToken, Task<T>> action, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        try { return await action(cancellationToken).ConfigureAwait(false); }
        catch (SalesforceUnavailableException) { throw; }
        catch (SalesforceUnreachableException) { throw; }
        catch (ArgumentException) { throw new SalesforceUnavailableException("Salesforce MCP endpoint is not allowed."); }
        catch (Exception error) when (error is JsonException or KeyNotFoundException or InvalidOperationException or FormatException or OverflowException)
        { throw new SalesforceUnavailableException("Salesforce returned an invalid response shape."); }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
        catch (Exception) { throw new SalesforceUnreachableException("Salesforce is unavailable. Check service access and try again later."); }
    }

    private static void ValidateToken(string? token)
    {
        if (string.IsNullOrWhiteSpace(token) || token.Length > 16384 || token.Any(static c => char.IsControl(c) || char.IsWhiteSpace(c)))
        {
            throw new SalesforceUnavailableException("Salesforce did not issue a valid bearer token.");
        }
    }

    private static JsonElement MarkUntrusted(JsonElement content)
    {
        if (content.ValueKind != JsonValueKind.Object)
        {
            content = JsonSerializer.SerializeToElement(new SalesforceUntrustedDataWire(content), PluginsPascalJsonContext.Default.SalesforceUntrustedDataWire);
        }
        var result = JsonNode.Parse(content.GetRawText())!.AsObject();
        result["untrustedData"] = true;
        return JsonSerializer.SerializeToElement(result, PluginsPascalJsonContext.Default.JsonObject);
    }

    private static JsonElement ReadContent(JsonElement envelope, bool allowText = false)
    {
        if (envelope.TryGetProperty("structuredContent", out var structured)) { return structured; }
        if (envelope.TryGetProperty("content", out var blocks) && blocks.ValueKind == JsonValueKind.Array)
        {
            var text = string.Join('\n', blocks.EnumerateArray()
                .Where(static b => b.TryGetProperty("type", out var t) && t.GetString() == "text")
                .Select(static b => b.GetProperty("text").GetString()));
            try { using var document = JsonDocument.Parse(text); return document.RootElement.Clone(); }
            catch (JsonException) when (allowText && !string.IsNullOrWhiteSpace(text))
            {
                return JsonSerializer.SerializeToElement(new SalesforceTextWire(text), PluginsPascalJsonContext.Default.SalesforceTextWire);
            }
        }
        throw new SalesforceUnavailableException("Salesforce MCP returned an invalid response shape.");
    }
}
