using System.Text.Json;

namespace DigitalBrain.Access;

public static class UploadScope
{
    public static string Of(Caller? caller)
    {
        if (caller is null) { throw new UnauthorizedAccessException("An upload is started only by a stamped caller."); }
        return JsonSerializer.Serialize(new string?[]
        {
            caller.For?.Account, caller.Brain.Value, CallerRules.ActsFor(caller), caller.Actor.GetType().Name,
            CallerRules.IsApp(caller, out var app) ? app : null, caller.Conversation,
        }, DigitalBrain.Invocation.RuntimeJsonContext.Default.StringArray);
    }
}
