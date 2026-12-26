using IntoChat.Sdk.Storage;

namespace Google.Software.Drive.Contracts;

[NeuronAlias(TypeName), DefaultNeuronType(TypeName), DefaultNeuronKey(DefaultKey)]
public interface IGoogleDriveStorage : IStorage, INeuron
{
    const string TypeName = "storage.gdrive";
    const string DefaultKey = "default";
}
