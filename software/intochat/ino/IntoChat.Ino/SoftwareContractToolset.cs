using System.ComponentModel;
using System.Text;
using IntoChat.Contracts;
using Microsoft.Extensions.AI;
using Orleans;

namespace IntoChat.Ino;

[GenerateSerializer, Immutable, Alias("ino.turn-completed")]
public sealed record InoTurnCompletedSignal(
    [property: Id(0)] string TurnId,
    [property: Id(1)] string BrainId,
    [property: Id(2)] string ReplyText,
    [property: Id(3)] string[] ToolsCalled) : Signal;

internal sealed class SoftwareContractToolset(
    ISoftwareContractDispatcher dispatcher,
    string brainId)
{
    private readonly List<string> _toolsCalled = [];

    public string[] ToolsCalled => [.. _toolsCalled];

    public IList<AITool> BuildTools()
    {
        return
        [
            AIFunctionFactory.Create(ListContracts, "software_list_contracts", "List available IntoChat software contracts and their callable methods."),
            AIFunctionFactory.Create(CallContractAsync, "software_call", "Invoke a method on an IntoChat software contract (neuron/grain) by alias or full contract name."),
        ];
    }

    [Description("List available IntoChat software contracts and their callable methods.")]
    private string ListContracts()
    {
        var contracts = dispatcher.ListContracts();
        if (contracts.Count == 0)
        {
            return "No software contracts are currently registered.";
        }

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
        [Description("Contract alias or full interface name, e.g. 'chat.conversation' or 'ai.brain-memory'.")] string contract,
        [Description("Method name on the contract to invoke.")] string method,
        [Description("Entity key (defaults to 'default').")] string key = "default",
        [Description("JSON object of named arguments (defaults to '{}').")] string argumentsJson = "{}",
        CancellationToken cancellationToken = default)
    {
        var result = await dispatcher.InvokeAsync(
            new ContractInvocationRequest(brainId, contract, key, method, argumentsJson),
            cancellationToken).ConfigureAwait(false);

        _toolsCalled.Add($"{contract}.{method}");
        return result.Succeeded
            ? (result.ResultJson ?? "null")
            : $"ERROR: {result.Error}";
    }
}
