using IntoChat.Access;
using IntoChat.Modules;
using IntoChat.Neurons;
using IntoChat.UI;
using IntoChat.Chat;
using static IntoChat.UI.Kit;

namespace IntoChat.Tests.Integration.Social;

[IntoChat.Software.SoftwarePackage("test", "test-room-checklist", "1.0.0")]
internal sealed class TestRoomChecklistModule : IntoChat.Software.ISoftware
{
    public static IntoChat.Software.SoftwareDescriptor Descriptor { get; } = new(new("test", "test-room-checklist"), "1.0.0")
    {
        SoftwareType = typeof(TestRoomChecklistModule),
    };
}

public sealed record ChecklistItem(string Id, string Label, bool Checked, string UpdatedBy = "");

public sealed record RoomChecklistState(
    string Title,
    ChecklistItem[] Items,
    string LastUpdatedBy = "",
    int NextItemNumber = 1,
    string DraftLabel = "")
{
    public RoomChecklistState() : this("Shared Checklist", [], "", 1, "") { }
}

[Signal("room-checklist.edit-draft")]
public sealed record EditChecklistDraft(string Value = "") : Signal;

[RoomSafe]
[Signal("room-checklist.add")]
public sealed record AddChecklistItem(string Label = "") : Signal;

[RoomSafe]
[Signal("room-checklist.toggle")]
public sealed record ToggleChecklistItem(string ItemId = "", bool? Checked = null) : Signal;

[RoomSafe]
[Signal("room-checklist.clear-completed")]
public sealed record ClearCompletedChecklistItems : Signal;

/// <summary>
/// Test-only <c>[Shareable]</c> screen used by room security &amp; collaboration integration tests
/// after the legacy production <c>RoomChecklistApp</c> was retired.
/// </summary>
[Shareable]
[Neuron("room.checklist"), Screen("room.checklist", Title = "Shared Checklist", Icon = "check-square", Category = "Social")]
public sealed class RoomChecklistApp : Screen<RoomChecklistState>
{
    public RoomChecklistApp() : this(null) { }

    [Microsoft.Extensions.DependencyInjection.ActivatorUtilitiesConstructor]
    public RoomChecklistApp(IServiceProvider? services = null)
    {
        _ = services;
    }

    protected override Task OnActivate(CancellationToken cancellationToken)
        => base.OnActivate(cancellationToken);

    public static string CheckKey(string itemId) => $"chk-{itemId}";

    private string CallerAccount() => Context.Caller?.For?.Account ?? Id.Brain.Value;

    [On]
    public Task EditDraft(EditChecklistDraft request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return Store(State with { DraftLabel = request.Value ?? "" });
    }

    [On]
    public async Task Add(AddChecklistItem request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var label = !string.IsNullOrWhiteSpace(request.Label) ? request.Label.Trim() : State.DraftLabel.Trim();
        if (string.IsNullOrWhiteSpace(label))
        {
            return;
        }

        var nextNumber = Math.Max(State.NextItemNumber, State.Items.Length + 1);
        var id = $"i{nextNumber}";
        var actor = CallerAccount();
        var item = new ChecklistItem(id, label, Checked: false, UpdatedBy: actor);
        await Show(State with
        {
            Items = [.. State.Items, item],
            LastUpdatedBy = actor,
            NextItemNumber = nextNumber + 1,
            DraftLabel = "",
        });
    }

    [On]
    public Task Toggle(ToggleChecklistItem request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var actor = CallerAccount();
        var updated = State.Items
            .Select(item => string.Equals(item.Id, request.ItemId, StringComparison.Ordinal)
                ? item with { Checked = request.Checked ?? !item.Checked, UpdatedBy = actor }
                : item)
            .ToArray();
        return Show(State with { Items = updated, LastUpdatedBy = actor });
    }

    [On]
    public async Task ClearCompleted(ClearCompletedChecklistItems request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var actor = CallerAccount();
        var remaining = State.Items.Where(static item => !item.Checked).ToArray();
        await Show(State with { Items = remaining, LastUpdatedBy = actor });
    }

    protected override View Render(RoomChecklistState state)
    {
        var completed = state.Items.Count(static i => i.Checked);
        var subtitle = string.IsNullOrWhiteSpace(state.LastUpdatedBy)
            ? $"{completed}/{state.Items.Length} done"
            : $"{completed}/{state.Items.Length} done · last updated by {state.LastUpdatedBy}";

        var rows = state.Items.Select(item => (Node)HStack(
            Space.Sm,
            new CheckBox(CheckKey(item.Id), item.Label, item.Checked, Sends(new ToggleChecklistItem(item.Id))),
            !string.IsNullOrWhiteSpace(item.UpdatedBy) ? new Text(item.UpdatedBy) { Tone = "muted" } : null)).ToArray();

        return new View("Shared Checklist", new Card(
            state.Title,
            subtitle,
            [
                VStack(
                    Space.Sm,
                    [
                        HStack(
                            Space.Sm,
                            (Field("New item", FieldKind.Text, "Add checklist item", "input:checklist-item") with { Value = state.DraftLabel })
                                .SendsOnChange(new EditChecklistDraft()),
                            Kit.Button("Add", new AddChecklistItem(state.DraftLabel), ButtonVariant.Primary, Icons.Plus, "btn:add-item", small: true)),
                        .. rows.Length == 0
                            ? [new EmptyStateNode("No items yet", "Add an item to collaborate in this room.")]
                            : rows,
                        HStack(
                            Space.Sm,
                            Kit.Button("Clear done", new ClearCompletedChecklistItems(), ButtonVariant.Secondary, Icons.Trash2, "btn:clear-done", small: true)),
                    ]),
            ]));
    }
}
