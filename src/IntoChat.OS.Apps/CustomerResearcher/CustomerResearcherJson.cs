using System.Text.Json.Serialization;

namespace IntoChat.OS.Apps.CustomerResearcher;

// The customer table stores each cell as JSON: a string cell is a JSON string, the fit score a JSON number.
[JsonSerializable(typeof(string))]
[JsonSerializable(typeof(double))]
internal sealed partial class CustomerResearcherJson : JsonSerializerContext;
