using System.Text.Json;
using IntoChat.Sdk.UI;
using IntoChat.Sdk.UI.Controls;
using IntoChat.Sdk.UI.Screens;
using Xunit;

namespace IntoChat.Testing;

public static class ViewQuery
{
    public static ViewNode From(View? view)
    {
        if (view is null)
        {
            Assert.Fail("Expected a rendered View, but it was null.");
        }

        var json = ViewValidation.Serialize(view);
        var root = ViewValidation.Parse(json);
        return new ViewNode(root, "view");
    }

    public static ViewNode From(PublishedView? published)
    {
        if (published is null)
        {
            Assert.Fail("Expected a PublishedView, but it was null.");
        }

        var scope = string.IsNullOrWhiteSpace(published.Alias)
            ? "published view"
            : $"screen '{published.Alias}'";
        return new ViewNode(published.View, scope);
    }

    public static ViewNode From(JsonElement element, string? scope = null)
    {
        if (element.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null)
        {
            Assert.Fail($"Expected a JSON view element{(string.IsNullOrWhiteSpace(scope) ? string.Empty : $" for {scope}")}, but got {element.ValueKind}.");
        }

        return new ViewNode(element, string.IsNullOrWhiteSpace(scope) ? "view" : scope);
    }

    public static ViewNode Query(this View? view) => From(view);

    public static ViewNode Query(this PublishedView? published) => From(published);

    public static ViewNode Query(this JsonElement element, string? scope = null) => From(element, scope);
}
