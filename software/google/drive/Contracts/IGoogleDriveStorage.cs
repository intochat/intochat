using IntoChat.Capabilities.Storage;

namespace IntoChat.GoogleDrive;

[NeuronAlias(TypeName), DefaultNeuronType(TypeName), DefaultNeuronKey(DefaultKey)]
public interface IGoogleDriveStorage : IStorage, INeuron
{
    const string TypeName = "storage.gdrive";
    const string DefaultKey = "default";
}
