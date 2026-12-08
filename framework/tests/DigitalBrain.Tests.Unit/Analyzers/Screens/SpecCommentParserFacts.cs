extern alias DbCore;

using AppRole = DbCore::DigitalBrain.Screens.AppRole;
using SpecComment = DbCore::DigitalBrain.Screens.SpecComment;

namespace DigitalBrain.Analyzers.Tests.Unit.Screens;

public sealed class SpecCommentParserFacts
{
    private const string Calculator = """
        # Calculator

        Role: Example
        Shipped: true

        A keypad that evaluates arithmetic.

        ## Scenario: Opening shows the keypad

        Invoking "open" presents the keypad.

        ## Scenario: Clear from the dock

        The toolbar posts "clear"; the display becomes empty.

        ## Scenario: Add answers a sum

        Invoking "add" with "2+3" sets the sum to "5".
        """;

    [Fact]
    public void Parses_spec_headers_roles_operations_and_reports_invalid_headers()
    {
        var spec = SpecComment.Parse(Calculator);
        Assert.Empty(spec.Errors);
        Assert.Equal(("Calculator", AppRole.Example, (bool?)true, "A keypad that evaluates arithmetic."), (spec.Title, spec.Role, spec.Shipped, spec.Description));
        Assert.Equal(["Opening shows the keypad", "Clear from the dock", "Add answers a sum"], spec.Scenarios);
        Assert.Equal(["add", "clear", "open"], spec.Operations.Order(StringComparer.Ordinal));
        Assert.True(spec.Describes("Open") && !spec.Describes("Multiply"));

        foreach (var (text, role) in new[]
        {
            ("Shell", AppRole.Shell),
            ("Default", AppRole.Default),
            ("Optional", AppRole.Optional),
            ("Example", AppRole.Example),
        })
        {
            var parsedRole = SpecComment.Parse("# A\n\nRole: " + text + "\nShipped: false\n");
            Assert.Empty(parsedRole.Errors);
            Assert.Equal(role, parsedRole.Role);
        }

        foreach (var (headers, line, message) in new[]
        {
            ("Role: Admin\n", 2, "Role is not one of"),
            ("Role: example\n", 2, "Role is not one of"),
            ("Role: Shell\nRole: Default\n", 3, "Role is declared twice"),
            ("Shipped: yes\n", 2, "Shipped is not true or false"),
        })
        {
            var err = Assert.Single(SpecComment.Parse("# A\n" + headers).Errors);
            Assert.Equal(line, err.Line);
            Assert.StartsWith(message, err.Message, StringComparison.Ordinal);
        }

        var ops = SpecComment.Parse("# A\nOperations: open, Add-Item, `clear_all`\n\nInvoking \"other\" is prose here.");
        Assert.True(ops.OperationsDeclared && ops.Describes("AddItem") && !ops.Describes("other"));

        Assert.Empty(SpecComment.Parse("# A\n\n## Scenario: x\n\nRole: Admin\n").Errors);
        var truncated = SpecComment.Parse("# A\nRole: Shell\n" + new string('x', SpecComment.MaxLength + 10));
        Assert.Equal(SpecComment.MaxLength, truncated.Text.Length);

        Assert.Equal("# A\nRole: Shell", SpecComment.Extract("/*\n# A\nRole: Shell\n*/\nusing X;\n/* later */"));
        Assert.Equal("# A\nRole: Shell", SpecComment.Extract("\uFEFF// # A\n// Role: Shell\nusing X;"));
        Assert.Null(SpecComment.Extract("using X;\n/* not leading */"));
    }
}
