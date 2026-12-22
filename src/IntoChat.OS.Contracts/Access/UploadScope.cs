using System.Text.Json;

namespace IntoChat.OS.Access;

public static class UploadScope
{
    public static string Of(Caller? caller)
    {
        if (caller is null) { throw new UnauthorizedAccessException("An upload is started only by a stamped caller."); }
        return JsonSerializer.Serialize(new string?[]
        {
            caller.For?.Account, caller.Brain.Value, CallerRules.ActsFor(caller), caller.Actor.GetType().Name,
            CallerRules.IsApp(caller, out var app) ? app : null, caller.Conversation,
        }, IntoChat.OS.Invocation.RuntimeJsonContext.Default.StringArray);
    }
}
