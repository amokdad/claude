using Vsd.Compiler;
using Vsd.Domain.Definition;

namespace Vsd.Tests.Compiler;

public class ImplicitDataModelTests
{
    // A service built from scratch in the designer: no data model, owned fields with the old "new_" default prefix.
    private const string ContactUs = """
    {
      "schemaVersion": "1.0",
      "metadata": { "id": "contactUs", "code": "CONTACT", "name": { "en": "Contact Us", "ar": "اتصل بنا" }, "entryChannels": ["portal"] },
      "versioning": { "version": "1.0.0", "status": "draft" },
      "journey": {
        "startStepId": "submit",
        "steps": [
          { "id": "submit", "type": "start", "name": { "en": "Submit" }, "channel": "portal", "formId": "submitForm",
            "outcomes": [{ "id": "submitted", "label": { "en": "Submit" } }] },
          { "id": "closed", "type": "end", "name": { "en": "Closed" }, "channel": "system", "end": { "result": "success" } }
        ],
        "transitions": [{ "id": "t1", "from": "submit", "to": "closed", "outcomeId": "submitted" }]
      },
      "forms": [
        { "id": "submitForm", "name": { "en": "Submit" }, "channel": "portal", "sections": [
          { "id": "main", "label": { "en": "Details" }, "fields": [
            { "id": "email", "type": "email", "label": { "en": "Email" }, "binding": { "mode": "owned", "column": "new_email" } },
            { "id": "message", "type": "multiline", "label": { "en": "Message" }, "binding": { "mode": "owned", "column": "new_message" } },
            { "id": "topic", "type": "choice", "label": { "en": "Topic" }, "binding": { "mode": "owned", "column": "new_topic" },
              "options": [{ "value": 1, "label": { "en": "General" } }, { "value": 2, "label": { "en": "Complaint" } }] },
            { "id": "note", "type": "readOnlyInfo", "label": { "en": "Note" } }
          ] }
        ] },
        { "id": "reviewForm", "name": { "en": "Review" }, "channel": "backoffice", "sections": [
          { "id": "main", "label": { "en": "Details" }, "fields": [
            { "id": "email", "type": "email", "label": { "en": "Email" }, "readOnly": true, "binding": { "mode": "owned", "column": "new_email" } }
          ] }
        ] }
      ]
    }
    """;

    [Fact]
    public void Adds_case_table_and_owned_columns_with_the_service_prefix()
    {
        var def = ImplicitDataModel.Complete(DefinitionJson.Parse(ContactUs));
        var table = Assert.Single(def.Data!.Tables!);
        Assert.Equal("vsd_contactuscase", table.LogicalName);
        Assert.True(table.IsCaseTable);
        Assert.Equal(["vsd_email", "vsd_message", "vsd_topic"], table.Columns!.Select(c => c.LogicalName));
        Assert.Equal(ColumnType.Memo, table.Columns!.Single(c => c.LogicalName == "vsd_message").Type);
        Assert.Equal("vsd_topic", table.Columns!.Single(c => c.LogicalName == "vsd_topic").ChoiceSetRef);
        Assert.Equal(2, def.Data.Choices!.Single().Options!.Count);
        // Bindings follow the rename, on both forms.
        Assert.All(def.Forms!.SelectMany(f => f.Sections!.SelectMany(s => s.Fields!)).Where(f => f.Binding is not null),
            f => Assert.StartsWith("vsd_", f.Binding.Column));
    }

    [Fact]
    public void Compiles_a_table_component_for_a_service_without_a_data_model()
    {
        var r = new ServiceCompiler(DependencyInjection.AllGenerators()).Compile(DefinitionJson.Parse(ContactUs));
        Assert.True(r.Success);
        Assert.Contains(r.Components!, c => c.Kind == "table" && c.Key == "vsd_contactuscase");
        Assert.Contains(r.Components!, c => c.Kind == "column" && c.Key == "vsd_contactuscase.vsd_email");
        Assert.DoesNotContain(r.Issues, i => i.Code == "caseTableMissing");
    }

    [Fact]
    public void Leaves_the_sample_definition_valid()
    {
        var def = ImplicitDataModel.Complete(DefinitionJson.Parse(TestPaths.TradeLicenseRenewal));
        Assert.Single(def.Data!.Tables!, t => t.IsCaseTable == true);
    }
}
