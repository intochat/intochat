using IntoChat.Sdk.UI.Screens;
using IntoChat.Sdk.UI.Signals;
using IntoChat.Sdk.UI.WebView;
using IntoChat.Sdk.UI.Kit;
using IntoChat.Sdk.UI.Models;
using IntoChat.Sdk.UI.Nodes;
using IntoChat.Sdk.UI.Synapses;
using System.Text.Json.Serialization;

namespace IntoChat.Sdk.UI.UIWirePrimitives;

public enum SenderKind
{
    Self,
    Human,
    Agent,
}

public sealed record SenderIdentity(
    string AccountId,
    string DisplayName,
    SenderKind Kind,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool RoomScoped = false);
