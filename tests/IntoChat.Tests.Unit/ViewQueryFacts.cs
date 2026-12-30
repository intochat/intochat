using System.Text.Json;
using IntoChat.Sdk.UI;
using IntoChat.Sdk.UI.Controls;
using IntoChat.Sdk.UI.Screens;
using IntoChat.Testing;
using Xunit;
using Xunit.Sdk;

namespace IntoChat.Tests.Unit;

public sealed class ViewQueryFacts
{
    [Fact]
    public void ViewQuery_Accepts_View_PublishedView_And_JsonElement_And_Decodes_Unicode_Text()
    {
        var view = new View(
            "Plan, Quota & Billing",
            Layout.VStack(
                Layout.Panel(
                    "panel:billing",
                    title: "Plan, Quota & Billing",
                    children:
                    [
                        new Text("Approaching Cap (82%)"),
                        new Button("btn:upgrade", "Upgrade plan"),
                    ]),
                Layout.Panel(
                    "panel:other",
                    title: "Other Panel",
                    children:
                    [
                        new Text("Unrelated text"),
                    ])));

        var fromView = ViewQuery.From(view);
        var panel = fromView.Find("panel:billing");
        panel.AssertKind("panel");
        panel.AssertContainsText("Plan, Quota & Billing");
        panel.AssertContainsText("Approaching Cap (82%)");
        panel.AssertDoesNotContainText("Unrelated text");
        panel.Find("btn:upgrade").AssertString("label", "Upgrade plan");
        fromView.AssertNoKey("panel:missing");

        var rawElement = ViewValidation.Parse(ViewValidation.Serialize(view));
        var fromElement = ViewQuery.From(rawElement, "billing-test");
        fromElement.Find("panel:billing").AssertContainsText("Plan, Quota & Billing");

        var published = new PublishedView("app.billing", 1, rawElement);
        var fromPublished = ViewQuery.From(published);
        fromPublished.Find("btn:upgrade").AssertKind("button");
    }

    [Fact]
    public void ViewQuery_Reads_And_Asserts_Decoded_String_Boolean_And_Numeric_Properties()
    {
        using var doc = JsonDocument.Parse("""
            {
              "kind": "stack",
              "children": [
                {
                  "kind": "mascotStage",
                  "key": "mascot:ino",
                  "dockedExternally": true,
                  "haloSize": 156.5,
                  "totalItems": 10,
                  "draftRevision": 2,
                  "caption": "Ino & Friends"
                },
                {
                  "kind": "fileEntryRow",
                  "key": "row:1",
                  "name": "design"
                },
                {
                  "kind": "fileEntryRow",
                  "key": "row:2",
                  "name": "IntoChat.figcraft"
                }
              ]
            }
            """);

        var root = ViewQuery.From(doc.RootElement.Clone());
        var mascot = root.Find("mascot:ino");
        mascot.AssertKind("mascotStage")
            .AssertBool("dockedExternally", true)
            .AssertDouble("haloSize", 156.5)
            .AssertInt32("totalItems", 10)
            .AssertInt64("draftRevision", 2L)
            .AssertDecimal("haloSize", 156.5m)
            .AssertString("caption", "Ino & Friends")
            .AssertStringContains("caption", "& Friends");

        var rows = root.FindByKind("fileEntryRow");
        Assert.Equal(2, rows.Count);
        Assert.Contains(rows, static r => r.GetString("name") == "design");
        Assert.Contains(rows, static r => r.GetString("name") == "IntoChat.figcraft");
    }

    [Fact]
    public void ViewQuery_Failures_Report_Concise_Node_And_Mismatch_Without_Dumping_Full_Json()
    {
        using var doc = JsonDocument.Parse("""
            {
              "kind": "stack",
              "children": [
                {
                  "kind": "mascotStage",
                  "key": "mascot:ino",
                  "dockedExternally": false,
                  "caption": "Ino is ready"
                }
              ]
            }
            """);

        var root = ViewQuery.From(doc.RootElement.Clone(), "screen 'onboarding'");

        var missingKeyEx = Assert.ThrowsAny<XunitException>(() => root.Find("btn:does-not-exist"));
        Assert.Contains("btn:does-not-exist", missingKeyEx.Message, StringComparison.Ordinal);
        Assert.Contains("mascot:ino", missingKeyEx.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("\"children\"", missingKeyEx.Message, StringComparison.Ordinal);

        var propMismatchEx = Assert.ThrowsAny<XunitException>(() => root.Find("mascot:ino").AssertBool("dockedExternally", true));
        Assert.Contains("dockedExternally", propMismatchEx.Message, StringComparison.Ordinal);
        Assert.Contains("mascotStage[key='mascot:ino']", propMismatchEx.Message, StringComparison.Ordinal);
        Assert.Contains("True", propMismatchEx.Message, StringComparison.Ordinal);
        Assert.Contains("False", propMismatchEx.Message, StringComparison.Ordinal);

        var nullPubEx = Assert.ThrowsAny<XunitException>(() => ViewQuery.From((PublishedView?)null));
        Assert.Contains("PublishedView", nullPubEx.Message, StringComparison.Ordinal);
    }
}
