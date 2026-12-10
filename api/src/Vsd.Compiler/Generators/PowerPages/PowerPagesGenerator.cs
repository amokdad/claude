using Vsd.Domain.Definition;

namespace Vsd.Compiler.Generators.PowerPages;

/// <summary>
/// STUB (owned by the Compiler/Power Pages workstream). Emits the portal side: web roles, table
/// permissions, one page per portal step with its form, and bilingual content snippets.
/// Next step: emit Power Pages site YAML (pac pages upload format).
/// </summary>
public sealed class PowerPagesGenerator : IArtifactGenerator
{
    public string Target => "powerpages";

    public IEnumerable<GeneratedArtifact> Generate(ServiceDefinition def)
    {
        var key = def.Metadata.Id;
        var external = (def.Org?.Roles ?? []).Where(r => r.Audience == RoleAudience.External || (r.WebRoles?.Count ?? 0) > 0).ToList();

        var security = new
        {
            webRoles = external.SelectMany(r => r.WebRoles ?? []).Distinct().Order(),
            tablePermissions = external.SelectMany(r => (r.TablePermissions ?? []).Select(tp => new
            {
                name = tp.Name ?? $"{key}-{tp.Table}-{tp.Scope}",
                tp.Table,
                scope = tp.Scope.ToString(),
                privileges = (tp.Privileges ?? []).Select(p => p.ToString()),
                tp.Relationship,
                tp.ParentPermission,
                webRoles = r.WebRoles ?? [],
            })),
        };

        var forms = (def.Forms ?? []).ToDictionary(f => f.Id);
        var pages = (def.Journey.Steps ?? [])
            .Where(s => s.Channel == Channel.Portal && s.FormId is not null && forms.ContainsKey(s.FormId))
            .Select(s =>
            {
                var f = forms[s.FormId];
                return new
                {
                    stepId = s.Id,
                    partialUrl = $"{key}-{s.Id}".ToLowerInvariant(),
                    title = new { en = s.Name.En, ar = s.Name.Ar },
                    form = new
                    {
                        f.Id,
                        f.Table,
                        mode = f.Mode?.ToString() ?? "Edit",
                        multiStep = f.Wizard ?? false,
                        fields = (f.Sections ?? []).SelectMany(sec => sec.Fields ?? []).Select(fl => new
                        {
                            fl.Id,
                            type = fl.Type.ToString(),
                            column = fl.Binding?.Column,
                            required = fl.FieldRequired ?? false,
                            conditional = fl.VisibleWhen is not null,
                        }),
                    },
                };
            });

        var snippets = (def.Forms ?? [])
            .SelectMany(f => (f.Sections ?? []).SelectMany(s => s.Fields ?? []).Select(fl => new { key = $"{key}/{f.Id}/{fl.Id}", en = fl.Label.En, ar = fl.Label.Ar }));

        yield return new GeneratedArtifact("powerpages", $"powerpages/{key}/security.json", GeneratorJson.Write(security));
        yield return new GeneratedArtifact("powerpages", $"powerpages/{key}/pages.json", GeneratorJson.Write(pages));
        yield return new GeneratedArtifact("powerpages", $"powerpages/{key}/content-snippets.json", GeneratorJson.Write(snippets));
    }
}
