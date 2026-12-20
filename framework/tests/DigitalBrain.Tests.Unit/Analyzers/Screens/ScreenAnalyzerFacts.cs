using DigitalBrain.Analyzers.Screens;
using Microsoft.CodeAnalysis.Testing;

namespace DigitalBrain.Analyzers.Tests.Unit.Screens;

public sealed class UntypedJsonAnalyzerFacts
{
    [Fact]
    public async Task Untyped_json_in_screen_reports_DB0025_while_typed_records_pass()
    {
        await Hand_written_json_in_screen_reports_DB0025();
        await Typed_records_in_screen_report_nothing();
    }

    private static Task Hand_written_json_in_screen_reports_DB0025() => Verify<UntypedJsonAnalyzer>.Diagnostics("""
        using System.Text.Json;
        using System.Text.Json.Nodes;
        using DigitalBrain;
        using DigitalBrain.UI;
        public sealed class SState { }
        public sealed class S : Screen<SState>
        {
            protected override View Render(SState state) => new("S", 1);
            public string Anonymous(int n) => {|DB0025:JsonSerializer.Serialize(new { Count = n })|};
            public string Boxed(object o) => {|DB0025:JsonSerializer.Serialize(o)|};
            public string? Node(string s) => {|DB0025:JsonNode.Parse(s)|}?["a"]?.ToString();
            public JsonObject Created() => {|DB0025:new JsonObject()|};
            public int Document(string s) { using var d = {|DB0025:JsonDocument.Parse(s)|}; return 1; }
            public string Built(string v) => {|DB0025:"{\"name\":\"" + v + "\"}"|};
            public string Interpolated(string v) => {|DB0025:$"{{\"name\":\"{v}\"}}"|};
        }
        """);

    private static Task Typed_records_in_screen_report_nothing() => Verify<UntypedJsonAnalyzer>.Diagnostics("""
        using System.Text.Json;
        using DigitalBrain;
        using DigitalBrain.UI;
        public sealed record Payload(int Count);
        public sealed class SState { }
        public sealed class S : Screen<SState>
        {
            protected override View Render(SState state) => new("S", 1);
            public string Typed(int n) => JsonSerializer.Serialize(new Payload(n));
            public Payload? Back(string s) => JsonSerializer.Deserialize<Payload>(s);
            public string Plain(string v) => "name: " + v;
        }
        public sealed class Helper { public string? Node(string s) => System.Text.Json.Nodes.JsonNode.Parse(s)?.ToString(); }
        """);
}
