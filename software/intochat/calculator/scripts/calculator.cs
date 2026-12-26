using DigitalBrain;
using IntoChat.Software.Settings.Notifications;
using IntoChat.Sdk.AI;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Orleans;
using IntoChat.Sdk.UI.Rules;
using IntoChat.Sdk.UI.Synapses;

await foreach (var ev in Brain.On<CalcEvaluateRequested>(ct: ct))
{
    var req = ev.Signal;
    if (req.Operator == "/" && req.Right == 0d) { continue; }
    var value = req.Operator switch
    {
        "+" => req.Left + req.Right,
        "-" => req.Left - req.Right,
        "*" => req.Left * req.Right,
        "/" => req.Left / req.Right,
        _ => 0d,
    };
    await Brain.SendAsync(new CalcResultReady(value, value.ToString("G12")), ct);
}

public sealed record CalcEvaluateRequested(double Left, string Operator, double Right) : Signal;

public sealed record CalcResultReady(double Value, string Display) : Signal;
