using Vsd.Compiler.Validation;
using Vsd.Domain.Definition;
using Vsd.Domain.Services;

namespace Vsd.Compiler.Versioning;

/// <summary>
/// Version lifecycle: Draft -> InReview -> Approved -> Published -> Retired (InReview/Approved can go back to Draft).
/// Published and retired versions are immutable; in-flight cases keep running on the version they started on.
/// </summary>
public static class VersionRules
{
    private static readonly Dictionary<VersionStatus, VersionStatus[]> Allowed = new()
    {
        [VersionStatus.Draft] = [VersionStatus.InReview],
        [VersionStatus.InReview] = [VersionStatus.Draft, VersionStatus.Approved],
        [VersionStatus.Approved] = [VersionStatus.Draft, VersionStatus.Published],
        [VersionStatus.Published] = [VersionStatus.Retired],
        [VersionStatus.Retired] = [],
    };

    public static IReadOnlyList<VersionStatus> NextStatuses(VersionStatus current) => Allowed.GetValueOrDefault(current) ?? [];

    public static bool CanTransition(VersionStatus from, VersionStatus to) => NextStatuses(from).Contains(to);

    public static bool IsEditable(VersionStatus status) => status is VersionStatus.Draft or VersionStatus.InReview;

    public static DefinitionStatus ToDefinitionStatus(VersionStatus s) => s switch
    {
        VersionStatus.InReview => DefinitionStatus.InReview,
        VersionStatus.Approved => DefinitionStatus.Approved,
        VersionStatus.Published => DefinitionStatus.Published,
        VersionStatus.Retired => DefinitionStatus.Retired,
        _ => DefinitionStatus.Draft,
    };

    /// <summary>
    /// Checks before a version may be approved or published: no validation errors, and when in-flight cases
    /// migrate (policy migrate*), every step removed since the base version must be mapped to a step that exists.
    /// </summary>
    public static IReadOnlyList<DefinitionIssue> PublishChecks(ServiceDefinition next, ServiceDefinition? basedOn)
    {
        var issues = DefinitionValidator.Validate(next).Where(i => i.Severity == IssueSeverity.Error).ToList();
        var policy = next.Versioning.InFlightPolicy ?? InFlightPolicy.FinishOnOriginal;
        if (basedOn is null || policy == InFlightPolicy.FinishOnOriginal) return issues;

        var newSteps = (next.Journey.Steps ?? []).Select(s => s.Id).ToHashSet(StringComparer.Ordinal);
        var mapping = (next.Versioning.StepMapping ?? []).Where(m => m.FromStepId is not null)
            .GroupBy(m => m.FromStepId).ToDictionary(g => g.Key, g => g.First().ToStepId, StringComparer.Ordinal);
        foreach (var old in (basedOn.Journey.Steps ?? []).Where(s => s.Type != StepType.End && !newSteps.Contains(s.Id)))
        {
            if (!mapping.TryGetValue(old.Id, out var target))
                issues.Add(new(IssueSeverity.Error, "stepMappingMissing", $"versioning.stepMapping[{old.Id}]",
                    $"Step '{old.Id}' was removed since {basedOn.Versioning.Version}; in-flight cases there need a step mapping because the policy is {policy}."));
            else if (target is null || !newSteps.Contains(target))
                issues.Add(new(IssueSeverity.Error, "stepMappingTarget", $"versioning.stepMapping[{old.Id}]",
                    $"Step mapping for '{old.Id}' points to '{target}', which does not exist in this version."));
        }
        return issues;
    }

    /// <summary>Next minor version: 1.2.0 -> 1.3.0. Non-semver strings get ".1" appended.</summary>
    public static string NextMinor(string version)
    {
        var parts = version.Split('-', '+')[0].Split('.');
        if (parts.Length >= 2 && int.TryParse(parts[0], out var major) && int.TryParse(parts[1], out var minor))
            return $"{major}.{minor + 1}.0";
        return version + ".1";
    }

    /// <summary>Semver-aware ordering key.</summary>
    public static Version SortKey(string version) =>
        System.Version.TryParse(version.Split('-', '+')[0], out var v) ? v : new Version(0, 0);
}
