#:project ../../sdk/IntoChat.Client/IntoChat.Client.csproj
#:project ../../sdk/IntoChat.Sdk.Settings/IntoChat.Sdk.Settings.csproj
#:project ../../sdk/IntoChat.Sdk.Tools/IntoChat.Sdk.Tools.csproj
#:property PublishAot=false
using DigitalBrain;
using IntoChat.Client;
using IntoChat.Sdk.Settings;
using IntoChat.Sdk.Tools.Confirmation;

// Governance policy script: whenever an Assistant/Agent requests a setting change,
// route it to IConfirmations for explicit user approval before UserSettings commits.
using var brain = new Brain("settings-confirmation-guard");
var cts = new CancellationTokenSource();

var requestLoop = Task.Run(async () =>
{
    await foreach (var e in brain.On<SettingsChangeRequested>(cts.Token))
    {
        var req = e.Signal;
        if (!string.Equals(req.ActorKind, "Person", StringComparison.OrdinalIgnoreCase))
        {
            await brain.Get<IConfirmations>().Request(new ConfirmationRequest(
                Id: req.ChangeId,
                Title: $"{req.ActorName} wants to change a setting",
                Summary: req.Summary,
                Options: ["Approve", "Decline"]));
        }
    }
});

var answerLoop = Task.Run(async () =>
{
    await foreach (var e in brain.On<ConfirmationAnswered>(cts.Token))
    {
        var settings = brain.Get<IUserSettings>();
        if (e.Signal.Approved)
        {
            await settings.ApplyPendingChange(e.Signal.ConfirmationId);
        }
        else
        {
            await settings.RejectPendingChange(e.Signal.ConfirmationId);
        }
    }
});

await Task.WhenAll(requestLoop, answerLoop);
