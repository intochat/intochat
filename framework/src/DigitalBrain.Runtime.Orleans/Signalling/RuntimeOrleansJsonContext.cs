using System.Text.Json;
using System.Text.Json.Serialization;

namespace DigitalBrain.Runtime.Orleans.Signalling;

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(SessionBatch))]
[JsonSerializable(typeof(SessionSignal))]
[JsonSerializable(typeof(LocalFileGrainStorage.StoredGrainEnvelope))]
[JsonSerializable(typeof(FileReminderTable.StoredReminderRow[]))]
internal sealed partial class RuntimeOrleansJsonContext : JsonSerializerContext;
