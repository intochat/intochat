using DigitalBrain;
using DigitalBrain.Components;
using IntoChat.OS.Modules.Apps;

namespace IntoChat.OS.Tests.Unit.Components;

public sealed class ManifestViewFacts
{
    [Fact]
    public void AppManifest_From_projects_face_and_operations()
    {
        var component = new ComponentManifest(
            Id: new ComponentId("app.notes"),
            Face: new ComponentFace("Notes", "Personal notes", Icon: "note", Category: "Workspace"),
            Operations:
            [
                new OperationSpec("create", "Creates a note"),
                new OperationSpec("delete", "Deletes a note"),
            ],
            Kind: ComponentKind.App);

        var manifest = AppManifest.From(component);

        Assert.Equal("Notes", manifest.Title);
        Assert.Equal("Personal notes", manifest.Description);
        Assert.Equal("note", manifest.Icon);
        Assert.Equal("Workspace", manifest.Category);
        Assert.Equal(
            [new AppOperation("create", "Creates a note"), new AppOperation("delete", "Deletes a note")],
            manifest.Operations);
        Assert.Empty(manifest.Slots);
        Assert.NotNull(manifest.Validated());
    }

    [Fact]
    public void AppManifest_From_falls_back_to_id_without_app_prefix_when_face_is_missing()
    {
        var component = new ComponentManifest(
            Id: new ComponentId("app.scratch"),
            Kind: ComponentKind.App);

        var manifest = AppManifest.From(component);

        Assert.Equal("scratch", manifest.Title);
        Assert.Equal(string.Empty, manifest.Description);
        Assert.Empty(manifest.Operations);
        Assert.Empty(manifest.Slots);
    }

    [Fact]
    public void AppPackageNeeds_From_projects_signals_and_commands()
    {
        var component = new ComponentManifest(
            Id: new ComponentId("app.inbox"),
            Operations:
            [
                new OperationSpec("refresh", "Refreshes the inbox"),
            ],
            Kind: ComponentKind.App,
            Emits: [typeof(TestNoteCreatedSignal)],
            Reacts: [typeof(TestMailReceivedSignal), typeof(TestNoteCreatedSignal), typeof(PlainSignal)]);

        var needs = AppPackageNeeds.From(component);

        Assert.Empty(needs.Slots);
        Assert.Equal(["notes.created", "mail.received", nameof(PlainSignal)], needs.Signals);
        Assert.Empty(needs.Schedules);
        var command = Assert.Single(needs.Commands);
        Assert.Equal("refresh", command.Name);
        Assert.Equal("Refreshes the inbox", command.Description);
    }

    [Signal("notes.created")]
    private sealed record TestNoteCreatedSignal;

    [Signal("mail.received")]
    private sealed record TestMailReceivedSignal;

    private sealed record PlainSignal;
}
