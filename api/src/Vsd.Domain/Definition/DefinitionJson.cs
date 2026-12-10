namespace Vsd.Domain.Definition;

/// <summary>Single entry point for (de)serializing service definitions. Uses the generated converters.</summary>
public static class DefinitionJson
{
    public static ServiceDefinition Parse(string json) =>
        ServiceDefinition.FromJson(json) ?? throw new FormatException("Service definition JSON was empty.");

    public static string Write(ServiceDefinition definition) => definition.ToJson();
}
