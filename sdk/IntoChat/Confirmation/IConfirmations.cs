using IntoChat.Access;
using IntoChat.Contracts;

namespace IntoChat.Confirmation;

[NeuronAlias("confirmations", Formerly = ["runtime.confirmations"]), DefaultNeuronType("runtime.confirmations")]
public interface IConfirmations
{
    const string NeuronType = "runtime.confirmations";

    const string NeuronKey = "confirmations";

    static NeuronId Of(BrainId brain) => new(brain, NeuronType, NeuronKey);

    static string Key(string brain) => brain + "/confirmations";

    Task Request(ConfirmationRequest request);

    Task<ConfirmationAnswer?> Get(string id);

    Task Cancel(string id);

    [PersonOnly]
    Task<ConfirmationRequested[]> Pending();

    [PersonOnly]
    Task Answer(string id, bool approved, int? selectedOption = null);
}
