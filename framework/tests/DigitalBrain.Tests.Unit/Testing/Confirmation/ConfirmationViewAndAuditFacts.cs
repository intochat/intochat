using DigitalBrain.Confirmation;
using DigitalBrain.Kernel;
using DigitalBrain.UI;
using DigitalBrain.UI.Confirmation;
using OS = DigitalBrain.Testing.TestOS;

namespace DigitalBrain.Testing.Tests.Unit.Confirmation;

public sealed class ConfirmationViewAndAuditFacts
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task No_answer_within_five_minutes_expires_on_the_clock()
    {
        using var app = TestStamp.App("ada", "test.confirmer");
        await using var os = OS.Local(options => options.CallTimeout = TimeSpan.FromHours(1));
        os.Register<ConfirmerNeuron>();
        var confirmer = os.Get<IConfirmer>(new NeuronId(new BrainId("ada"), "test.confirmer", "c"));

        var asked = confirmer.Ask("p5", destructive: true);
        var request = await ConfirmationFacts.Waiting(os.Confirmations, "p5");
        Assert.Equal(os.Clock.GetUtcNow() + TimeSpan.FromMinutes(5), request.ExpiresAt);

        await os.Clock.AdvanceWhenScheduledAsync(TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(4) + TimeSpan.FromSeconds(59), Ct);
        for (var i = 0; i < 4; i++)
        {
            await Task.Yield();
        }
        Assert.False(asked.IsCompleted);
        os.Clock.Advance(TimeSpan.FromSeconds(1));

        Assert.Equal("Expired:Expired:False", await asked);
        await os.Idle();
        Assert.Null(Assert.Single(os.Confirmations.Audit).Approver);
        Assert.Empty(os.Confirmations.Waiting);
    }

    [Fact]
    public async Task The_first_answer_wins_and_a_second_answer_writes_nothing()
    {
        using var app = TestStamp.App("ada", "test.confirmer");
        await using var os = OS.Local(options => options.CallTimeout = TimeSpan.FromHours(1));
        os.Register<ConfirmerNeuron>();
        var confirmer = os.Get<IConfirmer>(new NeuronId(new BrainId("ada"), "test.confirmer", "c"));

        var asked = confirmer.Ask("p6", destructive: true);
        await ConfirmationFacts.Waiting(os.Confirmations, "p6");

        await os.Confirmations.Deny("p6");
        await os.Confirmations.Approve("p6");

        Assert.Equal("Denied:ByPerson:False", await asked);
        Assert.Single(os.Confirmations.Audit);
    }

    [Fact]
    public void Confirm_view_is_a_card_with_the_static_expiry_line_and_an_approval_node_resolving_the_plan()
    {
        var card = ConfirmView.For("p7", "Delete a.txt?", "This removes a.txt from Drive. You cannot undo this.", TimeSpan.FromMinutes(5), viewerIsHuman: true);

        Assert.Equal(("Delete a.txt?", "This removes a.txt from Drive. You cannot undo this."), (card.Title, card.Body));
        Assert.Equal("This request expires in 5 minutes.", Assert.IsType<Text>(card.Children[0]).Value);
        var approval = Assert.IsType<ApprovalCardNode>(card.Children[1]);
        Assert.Equal((ConfirmView.ApprovalKey, "p7", new Resolve("p7")), (approval.Key, approval.Id, approval.Resolve));
        Assert.DoesNotContain(card.Children, node => node is Button);
    }

    [Fact]
    public void Confirm_view_for_an_app_or_agent_viewer_cannot_resolve_and_says_it_waits()
    {
        var card = ConfirmView.For("p8", "t", "b", TimeSpan.FromMinutes(5), viewerIsHuman: false);

        Assert.Contains(card.Children, node => node is Text { Value: "Waiting for you to approve." });
        Assert.Null(Assert.IsType<ApprovalCardNode>(card.Children[2]).Resolve);
    }

    [Fact]
    public async Task A_person_clicking_the_rendered_approve_button_approves()
    {
        using var app = TestStamp.App("ada", "test.confirmer");
        await using var os = OS.Local();
        os.Register<ConfirmerNeuron>();
        var confirmer = os.Get<IConfirmer>(new NeuronId(new BrainId("ada"), "test.confirmer", "c"));

        var asked = confirmer.Ask("p9", destructive: true);
        var request = await ConfirmationFacts.Waiting(os.Confirmations, "p9");
        Assert.Equal(PrincipalKind.App, request.Requester.Kind);
        var card = ConfirmView.For(request.PlanId, request.Plan.Title, request.Plan.Body, request.Plan.Expiry, viewerIsHuman: true);

        os.Confirmations.Current = ConfirmationPrincipal.Person("ada");
        await os.Confirmations.Click(card.Children.OfType<ApprovalCardNode>().Single());

        Assert.Equal("Approved:None:False", await asked);
        Assert.Equal(ConfirmationPrincipal.Person("ada"), Assert.Single(os.Confirmations.Audit).Approver);
        var journal = await os.Journal(new BrainId("ada")).Read(IConfirmationRequests.Of(new BrainId("ada")), 0, SignalPage.MaxLimit, Ct);
        Assert.Contains(journal.Signals, item => item.Signal is ConfirmationRequested);
        Assert.Contains(journal.Signals, item => item.Signal is ConfirmationResolved);
    }
}
