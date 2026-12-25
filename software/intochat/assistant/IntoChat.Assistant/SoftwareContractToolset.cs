using System.ComponentModel;
using System.Text;
using IntoChat.Contracts;
using IntoChat.Software;
using Microsoft.Extensions.AI;
using Orleans;

namespace IntoChat.Assistant;

[GenerateSerializer, Immutable, Alias("assistant.turn-completed")]
public sealed record AssistantTurnCompleted(
    [property: Id(0)] string TurnId,
    [property: Id(1)] string BrainId,
    [property: Id(2)] string ReplyText,
    [property: Id(3)] string[] ToolsCalled) : Signal;

public sealed class SoftwareContractToolset(
    ISoftwareContractDispatcher? dispatcher,
    ISoftwareMcpToolProvider? mcpTools,
    string brainId)
{
    private readonly List<string> _toolsCalled = [];

    public string[] ToolsCalled => [.. _toolsCalled];

    public async Task<CapabilityBelt> BuildBeltAsync(
        IReadOnlyCollection<string>? activeSkillIds,
        IReadOnlyCollection<string>? requiredCapabilities,
        string prompt,
        CancellationToken cancellationToken = default)
    {
        var pinned = BuildPinnedMetaTools();
        var catalog = new List<BeltToolEntry>();
        AppendContractCatalog(catalog);
        await AppendMcpCatalogAsync(catalog, cancellationToken).ConfigureAwait(false);
        return new CapabilityBelt(pinned, catalog, activeSkillIds, requiredCapabilities, prompt, _toolsCalled);
    }

    private List<AITool> BuildPinnedMetaTools()
    {
        var tools = new List<AITool>(5);
        if (dispatcher is not null)
        {
            tools.Add(AIFunctionFactory.Create(ListContracts, "software_list_contracts", "List available IntoChat software contracts and their callable methods."));
            tools.Add(AIFunctionFactory.Create(CallContractAsync, "software_call", "Invoke a method on an IntoChat software contract (neuron/grain) by alias or full contract name."));
        }

        if (mcpTools is not null)
        {
            tools.Add(AIFunctionFactory.Create(ListMcpSoftware, "software_list_mcp", "List installed IntoChat software packages that expose MCP tool servers."));
            tools.Add(AIFunctionFactory.Create(ListMcpToolsAsync, "software_list_mcp_tools", "List the MCP tools exposed by a specific IntoChat software package (owner/name)."));
            tools.Add(AIFunctionFactory.Create(CallMcpToolAsync, "software_call_mcp", "Invoke an MCP tool exposed by an IntoChat software package (owner/name)."));
        }

        return tools;
    }

    private void AppendContractCatalog(List<BeltToolEntry> catalog)
    {
        if (dispatcher is null) { return; }

        foreach (var contract in dispatcher.ListContracts())
        {
            foreach (var method in contract.Methods)
            {
                var toolName = SanitizeToolName($"{contract.Alias}_{method.Name}");
                var description = $"Invoke {contract.Alias}.{method.Name} ({method.Signature})";
                var alias = contract.Alias;
                var methodName = method.Name;
                var tool = AIFunctionFactory.Create(
                    (string key, string argumentsJson, CancellationToken ct) =>
                        CallContractAsync(alias, methodName, key, argumentsJson, ct),
                    toolName,
                    description);
                catalog.Add(new BeltToolEntry(toolName, description, [contract.Alias, contract.ShortName, method.Name], tool));
            }
        }
    }

    private async Task AppendMcpCatalogAsync(List<BeltToolEntry> catalog, CancellationToken cancellationToken)
    {
        if (mcpTools is null) { return; }

        foreach (var software in mcpTools.ListMcpSoftware())
        {
            IReadOnlyList<SoftwareMcpToolInfo> tools;
            try
            {
                tools = await mcpTools.ListToolsAsync(software.Id, ct: cancellationToken).ConfigureAwait(false);
            }
            catch (Exception) when (!cancellationToken.IsCancellationRequested)
            {
                continue;
            }

            foreach (var info in tools)
            {
                var toolName = SanitizeToolName($"mcp_{software.Id.Owner}_{software.Id.Name}_{info.Name}");
                var owner = software.Id.Owner;
                var name = software.Id.Name;
                var mcpToolName = info.Name;
                var tool = AIFunctionFactory.Create(
                    (string argumentsJson, CancellationToken ct) =>
                        CallMcpToolAsync(owner, name, mcpToolName, argumentsJson, ct),
                    toolName,
                    info.Description);
                catalog.Add(new BeltToolEntry(toolName, info.Description, [owner, name, mcpToolName], tool));
            }
        }
    }

    private static string SanitizeToolName(string raw)
    {
        var sb = new StringBuilder(raw.Length);
        foreach (var ch in raw)
        {
            sb.Append(char.IsLetterOrDigit(ch) || ch == '_' ? ch : '_');
        }

        return sb.ToString();
    }

    [Description("List available IntoChat software contracts and their callable methods.")]
    private string ListContracts()
    {
        var contracts = dispatcher!.ListContracts();
        if (contracts.Count == 0) { return "No software contracts are currently registered."; }

        var sb = new StringBuilder();
        foreach (var contract in contracts)
        {
            sb.Append(contract.Alias).Append(" (").Append(contract.FullName).Append("): ");
            sb.AppendLine(string.Join(", ", contract.Methods.Select(static m => m.Signature)));
        }

        return sb.ToString();
    }

    [Description("Invoke a method on an IntoChat software contract by alias or full name.")]
    private async Task<string> CallContractAsync(
        [Description("Contract alias or full interface name.")] string contract,
        [Description("Method name on the contract to invoke.")] string method,
        [Description("Entity key (defaults to 'default').")] string key = "default",
        [Description("JSON object of named arguments (defaults to '{}').")] string argumentsJson = "{}",
        CancellationToken cancellationToken = default)
    {
        var result = await dispatcher!.InvokeAsync(
            new ContractInvocationRequest(brainId, contract, key, method, argumentsJson),
            cancellationToken).ConfigureAwait(false);

        _toolsCalled.Add($"{contract}.{method}");
        return result.Succeeded ? (result.ResultJson ?? "null") : $"ERROR: {result.Error}";
    }

    [Description("List installed IntoChat software packages that expose MCP servers.")]
    private string ListMcpSoftware()
    {
        var software = mcpTools!.ListMcpSoftware();
        if (software.Count == 0) { return "No MCP-enabled software packages are currently registered."; }

        var sb = new StringBuilder();
        foreach (var item in software)
        {
            sb.Append(item.Id.FullName).Append(" — ").Append(item.Title ?? item.Id.Name);
            if (!string.IsNullOrWhiteSpace(item.Description)) { sb.Append(": ").Append(item.Description); }
            sb.AppendLine();
        }

        return sb.ToString();
    }

    [Description("List MCP tools exposed by a specific IntoChat software package.")]
    private async Task<string> ListMcpToolsAsync(
        [Description("Software owner.")] string owner,
        [Description("Software name.")] string name,
        CancellationToken cancellationToken = default)
    {
        var tools = await mcpTools!.ListToolsAsync(new SoftwareId(owner, name), ct: cancellationToken).ConfigureAwait(false);
        if (tools.Count == 0) { return $"Software '{owner}/{name}' exposes no MCP tools."; }

        var sb = new StringBuilder();
        foreach (var tool in tools)
        {
            sb.Append(tool.Name).Append(": ").AppendLine(tool.Description);
        }

        return sb.ToString();
    }

    [Description("Invoke an MCP tool exposed by an IntoChat software package.")]
    private async Task<string> CallMcpToolAsync(
        [Description("Software owner.")] string owner,
        [Description("Software name.")] string name,
        [Description("MCP tool name to invoke.")] string toolName,
        [Description("JSON object of named arguments (defaults to '{}').")] string argumentsJson = "{}",
        CancellationToken cancellationToken = default)
    {
        var result = await mcpTools!.InvokeToolAsync(new SoftwareId(owner, name), toolName, argumentsJson, ct: cancellationToken).ConfigureAwait(false);
        _toolsCalled.Add($"mcp:{owner}/{name}:{toolName}");
        return result.Succeeded ? result.Content : $"ERROR: {result.Error}";
    }
}
