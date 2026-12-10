using Vsd.Domain.Definition;
using Vsd.Domain.Services;

namespace Vsd.Api;

internal static class ServiceMapping
{
    public static ServiceRecord ToRecord(ServiceDefinition def) => new()
    {
        Key = def.Metadata.Id,
        Code = def.Metadata.Code,
        NameEn = def.Metadata.Name.En,
        NameAr = def.Metadata.Name.Ar,
    };

    public static object ToSummary(ServiceRecord s) => new
    {
        key = s.Key,
        code = s.Code,
        name = new { en = s.NameEn, ar = s.NameAr },
        updatedAt = s.UpdatedAt,
        versions = s.Versions.Select(v => new { version = v.Version, status = v.Status.ToString(), updatedAt = v.UpdatedAt }).OrderBy(v => v.version),
    };
}
