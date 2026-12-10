using Vsd.Domain.Definition;

namespace Vsd.Tests;

public class DefinitionModelTests
{
    [Fact]
    public void Sample_deserializes_into_generated_models()
    {
        var def = DefinitionJson.Parse(TestPaths.TradeLicenseRenewal);

        Assert.Equal("tradeLicenseRenewal", def.Metadata.Id);
        Assert.Equal("تجديد الرخصة التجارية", def.Metadata.Name.Ar);
        Assert.Contains(EntryChannel.Portal, def.Metadata.EntryChannels);
        Assert.Equal("submit", def.Journey.StartStepId);
        Assert.Contains(def.Journey.Steps, s => s.Type == StepType.ParallelJoin && s.Join.Mode == JoinMode.All);
        Assert.Contains(def.ApprovalPolicies, a => a.Mode == ApprovalMode.Committee && a.Committee.QuorumValue == 2);
        Assert.Contains(def.Journey.Transitions, t => t.Condition?.Op == ConditionOp.Or && t.Condition.Conditions.Count == 2);
    }

    [Fact]
    public void Round_trip_preserves_structure()
    {
        var def = DefinitionJson.Parse(TestPaths.TradeLicenseRenewal);
        var again = DefinitionJson.Parse(DefinitionJson.Write(def));

        Assert.Equal(def.Journey.Steps.Count, again.Journey.Steps.Count);
        Assert.Equal(def.Journey.Transitions.Count, again.Journey.Transitions.Count);
        Assert.Equal(def.Forms.Sum(f => f.Sections.Sum(s => s.Fields.Count)), again.Forms.Sum(f => f.Sections.Sum(s => s.Fields.Count)));
        Assert.Equal(def.Versioning.Status, again.Versioning.Status);
    }
}
