namespace Unilyze.Tests.Pipeline;

public class AssemblyAggregationIndexTests
{
    static TypeNodeInfo MakeType(string name, string assembly, string kind = "class")
        => new(name, "", kind, [], null, [], [],
            [], [], [], null, assembly, "test.cs", false);

    static TypeDependency Dep(string fromId, string toId)
        => new("From", "To", DependencyKind.Inheritance, fromId, toId);

    [Fact]
    public void InternalRelationCounts_CountEachPairInsideAnAssemblyOnce()
    {
        var types = new[]
        {
            MakeType("A", "Asm1"),
            MakeType("B", "Asm1"),
            MakeType("C", "Asm2"),
        };
        var aId = TypeIdentity.GetTypeId(types[0]);
        var bId = TypeIdentity.GetTypeId(types[1]);
        var cId = TypeIdentity.GetTypeId(types[2]);

        var deps = new[]
        {
            Dep(aId, bId),
            Dep(aId, bId),
            Dep(aId, cId),
            Dep(bId, aId),
        };

        var index = AssemblyAggregationIndex.Build(types, deps);

        Assert.Equal(2, index.InternalRelationCounts["Asm1"]);
        Assert.False(index.InternalRelationCounts.ContainsKey("Asm2"));
    }

    [Fact]
    public void TypesByAssembly_GroupsAllTypes()
    {
        var types = new[]
        {
            MakeType("A", "Asm1"),
            MakeType("B", "Asm1"),
            MakeType("C", "Asm2"),
        };

        var index = AssemblyAggregationIndex.Build(types, []);

        Assert.Equal(2, index.TypesByAssembly["Asm1"].Count);
        Assert.Single(index.TypesByAssembly["Asm2"]);
    }
}
