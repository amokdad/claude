using System.Text.Json.Nodes;
using Vsd.Ai;

namespace Vsd.Tests.Ai;

public class DefinitionPatchTests
{
    private static JsonNode Doc() => JsonNode.Parse("""
        {"journey":{"steps":[{"id":"a","name":{"en":"A"}},{"id":"b","name":{"en":"B"}}]},
         "data":{"tables":[{"logicalName":"vsd_case","columns":[{"logicalName":"vsd_name"}]}]}}
        """)!;

    [Fact]
    public void Replace_by_id_selector()
    {
        var r = DefinitionPatch.Apply(Doc(), [new("replace", "/journey/steps/@b/name/en", null, JsonValue.Create("Bee"))]);
        Assert.Equal("Bee", r["journey"]!["steps"]![1]!["name"]!["en"]!.GetValue<string>());
    }

    [Fact]
    public void Add_appends_and_inserts()
    {
        var r = DefinitionPatch.Apply(Doc(), [
            new("add", "/journey/steps/-", null, JsonNode.Parse("""{"id":"c"}""")),
            new("add", "/journey/steps/0", null, JsonNode.Parse("""{"id":"z"}""")),
        ]);
        Assert.Equal(["z", "a", "b", "c"], r["journey"]!["steps"]!.AsArray().Select(s => s!["id"]!.GetValue<string>()));
    }

    [Fact]
    public void Remove_move_and_copy()
    {
        var r = DefinitionPatch.Apply(Doc(), [
            new("copy", "/journey/steps/-", "/journey/steps/@a", null),
            new("remove", "/journey/steps/@b", null, null),
            new("move", "/journey/first", "/journey/steps/0", null),
        ]);
        Assert.Equal("a", r["journey"]!["first"]!["id"]!.GetValue<string>());
        Assert.Single(r["journey"]!["steps"]!.AsArray());
    }

    [Fact]
    public void Logical_name_selector_for_tables_and_columns()
    {
        var r = DefinitionPatch.Apply(Doc(), [new("add", "/data/tables/@vsd_case/columns/-", null, JsonNode.Parse("""{"logicalName":"vsd_email"}"""))]);
        Assert.Equal(2, r["data"]!["tables"]![0]!["columns"]!.AsArray().Count);
    }

    [Fact]
    public void Original_is_not_modified()
    {
        var doc = Doc();
        DefinitionPatch.Apply(doc, [new("remove", "/journey/steps/@a", null, null)]);
        Assert.Equal(2, doc["journey"]!["steps"]!.AsArray().Count);
    }

    [Theory]
    [InlineData("remove", "/journey/steps/@missing")]
    [InlineData("replace", "/journey/nothing")]
    [InlineData("add", "/nope/deeper/x")]
    [InlineData("add", "journey")]
    public void Bad_operations_throw_with_the_operation_named(string op, string path)
    {
        var ex = Assert.Throws<PatchException>(() => DefinitionPatch.Apply(Doc(), [new(op, path, null, JsonValue.Create(1))]));
        Assert.Contains("Operation 1", ex.Message);
    }

    [Fact]
    public void Model_values_are_json_text()
    {
        var ops = DefinitionPatch.FromModel(JsonNode.Parse("""
            [{"op":"add","path":"/x","from":null,"value":"{\"en\":\"Hi\"}"},
             {"op":"add","path":"/y","from":null,"value":"plain words"},
             {"op":"remove","path":"/z","from":null,"value":null}]
            """));
        Assert.Equal("Hi", ops[0].Value!["en"]!.GetValue<string>());
        Assert.Equal("plain words", ops[1].Value!.GetValue<string>());
        Assert.Null(ops[2].Value);
    }
}
