using System.Text.Json;
using DigitalBrain.Brains;
using DigitalBrain.Contracts;

namespace DigitalBrain.Tests.Unit.Contracts;

public sealed class ToolSchemasFacts
{
    [Fact]
    public void DigitalBrain_contracts_register_schemas_via_module_initializer()
    {
        var screenTools = ToolSchemas.Of(typeof(IScreen));
        Assert.Contains(screenTools, static t => t.Name == "screen_open" && t.ReadOnly);
        Assert.DoesNotContain(screenTools, static t => t.Name == "screen_act");
        var dispatch = screenTools.Single(static t => t.Name == "screen_dispatch");
        Assert.False(dispatch.ReadOnly);
        using var json = JsonDocument.Parse(dispatch.ParametersJson);
        var command = json.RootElement.GetProperty("properties").GetProperty("command");
        Assert.Equal("object", command.GetProperty("type").GetString());
        Assert.Equal(["target", "signal", "args", "props"], command.GetProperty("properties").EnumerateObject().Select(static p => p.Name));

        var brainTools = ToolSchemas.Of(typeof(DigitalBrain.Brains.IBrain));
        Assert.Contains(brainTools, static t => t.Name == "brain_read" && t.ReadOnly);
        Assert.Empty(ToolSchemas.Of(typeof(string)));
    }

    [System.Text.Json.Serialization.JsonConverter(typeof(System.Text.Json.Serialization.JsonStringEnumConverter<SampleKebabKind>))]
    public enum SampleKebabKind
    {
        [System.Text.Json.Serialization.JsonStringEnumMemberName("replace-file-text")]
        ReplaceFileText = 0,

        [System.Text.Json.Serialization.JsonStringEnumMemberName("add-using")]
        AddUsing = 1,
    }

    [NeuronAlias("sample.enum.probe"), DefaultNeuronKey("main")]
    public interface ISampleEnumProbe
    {
        Task Apply(SampleKebabKind kind = SampleKebabKind.ReplaceFileText);
    }

    [Fact]
    public void Enum_parameters_export_JsonStringEnumMemberName_values_in_schema_and_defaults()
    {
        var tools = ToolSchemas.Of(typeof(ISampleEnumProbe));
        var apply = Assert.Single(tools);
        using var json = JsonDocument.Parse(apply.ParametersJson);
        var kindProp = json.RootElement.GetProperty("properties").GetProperty("kind");
        var enumValues = kindProp.GetProperty("enum").EnumerateArray().Select(static e => e.GetString()).ToArray();
        Assert.Equal(["replace-file-text", "add-using"], enumValues);
        Assert.Equal("replace-file-text", kindProp.GetProperty("default").GetString());
    }

    [System.ComponentModel.Description("Parameterized AOT probe record")]
    public sealed record SampleAotRecord(
        [property: System.ComponentModel.Description("Target layer name")] string LayerName,
        int? Opacity,
        SampleKebabKind Kind,
        string[] Tags);

    [Fact]
    public void Aot_reflector_matches_ToolSchemas_SchemaJsonOf_for_parameterized_record()
    {
        var expected = ToolSchemas.SchemaJsonOf(typeof(SampleAotRecord));
        var actual = ToolSchemaAotReflector.SchemaJsonOf(typeof(SampleAotRecord));
        Assert.Equal(expected, actual);
    }
}
