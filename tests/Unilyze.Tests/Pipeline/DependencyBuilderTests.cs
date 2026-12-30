namespace Unilyze.Tests.Pipeline;

public class DependencyBuilderTests
{
    static TypeNodeInfo MakeType(string name, string? baseType = null,
        IReadOnlyList<string>? interfaces = null, IReadOnlyList<MemberInfo>? members = null,
        IReadOnlyList<string>? ctorParams = null, IReadOnlyList<GenericConstraintInfo>? constraints = null,
        string ns = "", string assembly = "TestAsm", string? qualifiedName = null, string? typeId = null)
        => new(name, ns, "class", [], baseType, interfaces ?? [], members ?? [],
            ctorParams ?? [], [], constraints ?? [], null, assembly, "test.cs", false,
            QualifiedName: qualifiedName ?? (string.IsNullOrEmpty(ns) ? name : $"{ns}.{name}"),
            TypeId: typeId ?? (string.IsNullOrEmpty(ns) ? $"{assembly}::{name}" : $"{assembly}::{ns}.{name}"));

    static void AssertSingleEdge(
        IReadOnlyList<TypeDependency> result, string from, string to, DependencyKind kind)
    {
        var dep = Assert.Single(result);
        Assert.Equal((from, to, kind), (dep.FromType, dep.ToType, dep.Kind));
    }

    [Fact]
    public void EmptyInput_ReturnsEmpty()
    {
        var result = DependencyBuilder.Build([]);

        Assert.Empty(result);
    }

    [Fact]
    public void SingleTypeNoDependencies_ReturnsEmpty()
    {
        var types = new[] { MakeType("Foo") };

        var result = DependencyBuilder.Build(types);

        Assert.Empty(result);
    }

    [Fact]
    public void Inheritance_DetectsBaseType()
    {
        var types = new[]
        {
            MakeType("Base"),
            MakeType("Derived", baseType: "Base"),
        };

        var result = DependencyBuilder.Build(types);

        AssertSingleEdge(result, "Derived", "Base", DependencyKind.Inheritance);
    }

    [Fact]
    public void InterfaceImpl_DetectsInterfaces()
    {
        var types = new[]
        {
            MakeType("IFoo"),
            MakeType("Bar", interfaces: ["IFoo"]),
        };

        var result = DependencyBuilder.Build(types);

        AssertSingleEdge(result, "Bar", "IFoo", DependencyKind.InterfaceImpl);
    }

    [Fact]
    public void FieldType_DetectsMemberField()
    {
        var field = new MemberInfo("_svc", "Service", "Field", [], [], []);
        var types = new[]
        {
            MakeType("Service"),
            MakeType("Consumer", members: [field]),
        };

        var result = DependencyBuilder.Build(types);

        AssertSingleEdge(result, "Consumer", "Service", DependencyKind.FieldType);
    }

    [Fact]
    public void PropertyType_DetectsMemberProperty()
    {
        var prop = new MemberInfo("Svc", "Service", "Property", [], [], []);
        var types = new[]
        {
            MakeType("Service"),
            MakeType("Consumer", members: [prop]),
        };

        var result = DependencyBuilder.Build(types);

        AssertSingleEdge(result, "Consumer", "Service", DependencyKind.PropertyType);
    }

    [Fact]
    public void ConstructorParam_DetectsCtorDependency()
    {
        var types = new[]
        {
            MakeType("Dep"),
            MakeType("Host", ctorParams: ["Dep"]),
        };

        var result = DependencyBuilder.Build(types);

        AssertSingleEdge(result, "Host", "Dep", DependencyKind.ConstructorParam);
    }

    [Fact]
    public void MethodParam_DetectsParameterDependency()
    {
        var method = new MemberInfo("DoWork", "void", "Method", [],
            [new ParameterInfo("arg", "Helper")], []);
        var types = new[]
        {
            MakeType("Helper"),
            MakeType("Worker", members: [method]),
        };

        var result = DependencyBuilder.Build(types);

        Assert.Contains(result,
            d => d.FromType == "Worker" && d.ToType == "Helper" && d.Kind == DependencyKind.MethodParam);
    }

    [Fact]
    public void ReturnType_DetectsMethodReturn()
    {
        var method = new MemberInfo("Create", "Product", "Method", [], [], []);
        var types = new[]
        {
            MakeType("Product"),
            MakeType("Factory", members: [method]),
        };

        var result = DependencyBuilder.Build(types);

        Assert.Contains(result,
            d => d.FromType == "Factory" && d.ToType == "Product" && d.Kind == DependencyKind.ReturnType);
    }

    [Fact]
    public void GenericConstraint_DetectsConstraintDependency()
    {
        var constraint = new GenericConstraintInfo("T", ["Base"]);
        var types = new[]
        {
            MakeType("Base"),
            MakeType("Generic", constraints: [constraint]),
        };

        var result = DependencyBuilder.Build(types);

        AssertSingleEdge(result, "Generic", "Base", DependencyKind.GenericConstraint);
    }

    [Fact]
    public void SelfReference_Excluded()
    {
        var field = new MemberInfo("_self", "Node", "Field", [], [], []);
        var types = new[] { MakeType("Node", members: [field]) };

        var result = DependencyBuilder.Build(types);

        Assert.Empty(result);
    }

    [Fact]
    public void UnknownType_Ignored()
    {
        var field = new MemberInfo("_ext", "ExternalLib", "Field", [], [], []);
        var types = new[] { MakeType("MyClass", members: [field]) };

        var result = DependencyBuilder.Build(types);

        Assert.Empty(result);
    }

    [Fact]
    public void GenericTypeName_ExtractsInnerTypeArgs()
    {
        // List<Foo> should extract "List" and "Foo". Only "Foo" is a known type.
        var field = new MemberInfo("_items", "List<Foo>", "Field", [], [], []);
        var types = new[]
        {
            MakeType("Foo"),
            MakeType("Container", members: [field]),
        };

        var result = DependencyBuilder.Build(types);

        // "List" is unknown, so only Foo should produce an edge
        AssertSingleEdge(result, "Container", "Foo", DependencyKind.FieldType);
    }

    [Fact]
    public void DuplicateSimpleNames_ResolveWithinSameNamespace()
    {
        var commonService = MakeType("Service", ns: "Common", qualifiedName: "Common.Service", typeId: "TestAsm::Common.Service");
        var otherService = MakeType("Service", ns: "Other", qualifiedName: "Other.Service", typeId: "TestAsm::Other.Service");
        var consumer = MakeType(
            "Consumer",
            members: [new MemberInfo("_service", "Service", "Field", [], [], [])],
            ns: "Common",
            qualifiedName: "Common.Consumer",
            typeId: "TestAsm::Common.Consumer");

        var result = DependencyBuilder.Build([commonService, otherService, consumer]);

        var dep = Assert.Single(result);
        Assert.Equal("Consumer", dep.FromType);
        Assert.Equal("Service", dep.ToType);
        Assert.Equal("TestAsm::Common.Consumer", dep.FromTypeId);
        Assert.Equal("TestAsm::Common.Service", dep.ToTypeId);
    }

    [Fact]
    public void QualifiedTypeReference_ResolvesAcrossNamespacesWithoutCollision()
    {
        var commonService = MakeType("Service", ns: "Common", qualifiedName: "Common.Service", typeId: "TestAsm::Common.Service");
        var otherService = MakeType("Service", ns: "Other", qualifiedName: "Other.Service", typeId: "TestAsm::Other.Service");
        var consumer = MakeType(
            "Consumer",
            members: [new MemberInfo("_service", "Other.Service", "Field", [], [], [])],
            ns: "Common",
            qualifiedName: "Common.Consumer",
            typeId: "TestAsm::Common.Consumer");

        var result = DependencyBuilder.Build([commonService, otherService, consumer]);

        var dep = Assert.Single(result);
        Assert.Equal("TestAsm::Other.Service", dep.ToTypeId);
    }
}
