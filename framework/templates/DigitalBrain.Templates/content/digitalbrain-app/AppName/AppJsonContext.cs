using System.Text.Json.Serialization;
using DigitalBrain.UI;

namespace APP_NAMESPACE;

[JsonSerializable(typeof(Opened))]
[JsonSerializable(typeof(CounterState))]
[JsonSerializable(typeof(Counted))]
[JsonSerializable(typeof(int))]
[JsonSerializable(typeof(View))]
[JsonSerializable(typeof(Toast))]
public partial class AppJsonContext : JsonSerializerContext;
