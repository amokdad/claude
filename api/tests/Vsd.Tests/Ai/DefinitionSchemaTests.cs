using System.Text.Json.Nodes;
using Vsd.Ai;

namespace Vsd.Tests.Ai;

public class DefinitionSchemaTests
{
    [Fact]
    public void Reference_sample_is_valid()
    {
        Assert.Empty(DefinitionSchema.Default.Validate(JsonNode.Parse(TestPaths.TradeLicenseRenewal)));
    }

    [Fact]
    public void Schema_uses_only_supported_keywords()
    {
        var unknown = new HashSet<string>();
        void Walk(JsonNode? n, bool namesAreKeywords)
        {
            if (n is JsonArray a) { foreach (var i in a) Walk(i, true); return; }
            if (n is not JsonObject o) return;
            foreach (var (k, v) in o)
            {
                if (namesAreKeywords && !DefinitionSchema.SupportedKeywords.Contains(k)) unknown.Add(k);
                // children of properties/definitions are named schemas; enum/const/default/examples hold data
                if (k is "enum" or "const" or "default" or "examples" or "required") continue;
                if (k is "properties" or "definitions")
                    foreach (var (_, child) in v!.AsObject()) Walk(child, true);
                else Walk(v, true);
            }
        }
        Walk(DefinitionSchema.Default.Root, true);
        Assert.Empty(unknown);
    }

    [Fact]
    public void Catches_type_enum_required_and_unknown_properties()
    {
        var doc = JsonNode.Parse(TestPaths.TradeLicenseRenewal)!;
        doc["journey"]!["steps"]![1]!["type"] = "teleport";
        doc["journey"]!["steps"]![1]!["bogus"] = 1;
        doc["metadata"]!.AsObject().Remove("name");
        doc["versioning"]!["version"] = "one";
        var errors = DefinitionSchema.Default.Validate(doc);
        Assert.Contains(errors, e => e.Path == "/journey/steps/1/type");
        Assert.Contains(errors, e => e.Path == "/journey/steps/1/bogus");
        Assert.Contains(errors, e => e.Path == "/metadata" && e.Message.Contains("'name'"));
        Assert.Contains(errors, e => e.Path == "/versioning/version");
    }
}
