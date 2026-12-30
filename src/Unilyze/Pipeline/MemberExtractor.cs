using Unilyze.Metrics;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Unilyze.Pipeline;

internal static class MemberExtractor
{
    internal static void AddRecordParameters(TypeDeclarationSyntax typeDecl, List<MemberInfo> members, List<string> ctorParams, string typeId)
    {
        if (typeDecl is not RecordDeclarationSyntax { ParameterList: { } paramList })
            return;

        foreach (var param in paramList.Parameters)
        {
            var paramType = param.Type?.ToString() ?? "unknown";
            ctorParams.Add(paramType);
            var location = ComputeLocation(param);
            var memberId = MemberIdentity.CreatePropertyId(typeId, param.Identifier.Text);
            members.Add(new MemberInfo(param.Identifier.Text, paramType, "Property", [], [], [],
                Location: location, MemberId: memberId));
        }
    }

    internal static IEnumerable<MemberInfo> ExtractMembers(TypeDeclarationSyntax typeDecl, string typeId)
    {
        foreach (var member in typeDecl.Members)
        {
            foreach (var extracted in ExtractSingleMember(member, typeId))
                yield return extracted;
        }
    }

    static IEnumerable<MemberInfo> ExtractSingleMember(MemberDeclarationSyntax member, string typeId) => member switch
    {
        FieldDeclarationSyntax field => ExtractFieldMembers(field, typeId),
        PropertyDeclarationSyntax prop => [CreatePropertyMember(prop, typeId)],
        MethodDeclarationSyntax method => [CreateExecutableMember(method, method.Identifier.Text, method.ReturnType.ToString(), "Method", MemberIdentity.CreateMethodId(typeId, method))],
        ConstructorDeclarationSyntax ctor => [CreateExecutableMember(ctor, ctor.Identifier.Text + ".ctor", "void", "Constructor", MemberIdentity.CreateConstructorId(typeId, ctor))],
        DestructorDeclarationSyntax dtor => [CreateExecutableMember(dtor, "~" + dtor.Identifier.Text, "void", "Destructor", MemberIdentity.CreateDestructorId(typeId))],
        OperatorDeclarationSyntax op => [CreateExecutableMember(op, MemberBodyEnumerator.GetOperatorMemberName(op), op.ReturnType.ToString(), "Operator", MemberIdentity.CreateOperatorId(typeId, op))],
        ConversionOperatorDeclarationSyntax conv => [CreateExecutableMember(conv, MemberBodyEnumerator.GetConversionOperatorName(conv), conv.Type.ToString(), "ConversionOperator", MemberIdentity.CreateConversionOperatorId(typeId, conv))],
        EventFieldDeclarationSyntax eventField => ExtractEventFieldMembers(eventField, typeId),
        EventDeclarationSyntax eventDecl => [CreateEventMember(eventDecl, typeId)],
        IndexerDeclarationSyntax indexer => [CreateIndexerMember(indexer, typeId)],
        _ => []
    };

    static IEnumerable<MemberInfo> ExtractFieldMembers(FieldDeclarationSyntax field, string typeId)
    {
        var fieldType = field.Declaration.Type.ToString();
        var modifiers = GetModifiers(field.Modifiers);
        var attrs = GetAttributeInfos(field.AttributeLists);
        foreach (var variable in field.Declaration.Variables)
        {
            var location = ComputeLocation(variable);
            var memberId = MemberIdentity.CreateFieldId(typeId, variable.Identifier.Text);
            yield return new MemberInfo(variable.Identifier.Text, fieldType, "Field", modifiers, [], attrs, Location: location, MemberId: memberId);
        }
    }

    static MemberInfo CreatePropertyMember(PropertyDeclarationSyntax prop, string typeId) =>
        new(prop.Identifier.Text, prop.Type.ToString(), "Property",
            GetModifiers(prop.Modifiers), [], GetAttributeInfos(prop.AttributeLists),
            Location: ComputeLocation(prop),
            MemberId: MemberIdentity.CreatePropertyId(typeId, prop.Identifier.Text));

    static IEnumerable<MemberInfo> ExtractEventFieldMembers(EventFieldDeclarationSyntax eventField, string typeId)
    {
        var eventType = eventField.Declaration.Type.ToString();
        var modifiers = GetModifiers(eventField.Modifiers);
        var attrs = GetAttributeInfos(eventField.AttributeLists);
        foreach (var variable in eventField.Declaration.Variables)
        {
            var location = ComputeLocation(variable);
            var memberId = MemberIdentity.CreateEventId(typeId, variable.Identifier.Text);
            yield return new MemberInfo(variable.Identifier.Text, eventType, "Event", modifiers, [], attrs, Location: location, MemberId: memberId);
        }
    }

    static MemberInfo CreateEventMember(EventDeclarationSyntax eventDecl, string typeId) =>
        new(eventDecl.Identifier.Text, eventDecl.Type.ToString(), "Event",
            GetModifiers(eventDecl.Modifiers), [], GetAttributeInfos(eventDecl.AttributeLists),
            Location: ComputeLocation(eventDecl),
            MemberId: MemberIdentity.CreateEventId(typeId, eventDecl.Identifier.Text));

    static MemberInfo CreateIndexerMember(IndexerDeclarationSyntax indexer, string typeId)
    {
        return new MemberInfo("this[]", indexer.Type.ToString(), "Indexer",
            GetModifiers(indexer.Modifiers), ToParameterInfos(indexer.ParameterList), GetAttributeInfos(indexer.AttributeLists),
            Location: ComputeLocation(indexer),
            MemberId: MemberIdentity.CreateIndexerId(typeId, indexer));
    }

    static MemberInfo CreateExecutableMember(
        BaseMethodDeclarationSyntax node, string name, string returnType, string memberKind, string memberId)
    {
        var bodyNode = (SyntaxNode?)node.Body ?? node.ExpressionBody;
        var (cogCC, cycCC, nestDepth, halstead) = MethodMetricsCalculator.Calculate(bodyNode);
        var span = node.GetLocation().GetLineSpan();
        var lineCount = span.EndLinePosition.Line - span.StartLinePosition.Line + 1;
        var startLine = span.StartLinePosition.Line + 1;
        return new MemberInfo(name, returnType, memberKind,
            GetModifiers(node.Modifiers), ToParameterInfos(node.ParameterList), GetAttributeInfos(node.AttributeLists),
            cogCC, cycCC, nestDepth, lineCount, startLine,
            halstead.Volume, halstead.Difficulty, halstead.Effort, halstead.EstimatedBugs,
            ComputeLocation(node), memberId);
    }

    internal static IReadOnlyList<ParameterInfo> ToParameterInfos(BaseParameterListSyntax parameterList) =>
        parameterList.Parameters
            .Select(p => new ParameterInfo(p.Identifier.Text, p.Type?.ToString() ?? "unknown"))
            .ToList();

    internal static IEnumerable<string> ExtractConstructorParams(TypeDeclarationSyntax typeDecl)
    {
        foreach (var ctor in typeDecl.Members.OfType<ConstructorDeclarationSyntax>())
            foreach (var param in ctor.ParameterList.Parameters)
                yield return param.Type?.ToString() ?? "unknown";
    }

    internal static IReadOnlyList<GenericConstraintInfo> ExtractGenericConstraints(
        SyntaxList<TypeParameterConstraintClauseSyntax> constraintClauses) =>
        constraintClauses
            .Select(cc => new GenericConstraintInfo(
                cc.Name.ToString(), cc.Constraints.Select(c => c.ToString()).ToList()))
            .ToList();

    internal static SourceLocation ComputeLocation(SyntaxNode node)
    {
        var span = node.GetLocation().GetLineSpan();
        return new SourceLocation(FileRef: 0, StartLine: span.StartLinePosition.Line + 1, EndLine: span.EndLinePosition.Line + 1);
    }

    internal static IReadOnlyList<string> GetModifiers(SyntaxTokenList modifiers)
        => modifiers.Select(m => m.Text).ToList();

    internal static IReadOnlyList<AttributeInfo> GetAttributeInfos(SyntaxList<AttributeListSyntax> attributeLists)
    {
        return attributeLists.SelectMany(al => al.Attributes).Select(a =>
        {
            Dictionary<string, string>? args = null;
            if (a.ArgumentList is { Arguments.Count: > 0 })
            {
                args = new Dictionary<string, string>();
                foreach (var arg in a.ArgumentList.Arguments)
                {
                    var key = arg.NameEquals?.Name.ToString()
                           ?? arg.NameColon?.Name.ToString()
                           ?? $"arg{args.Count}";
                    args[key] = arg.Expression.ToString();
                }
            }
            return new AttributeInfo(a.Name.ToString(), args);
        }).ToList();
    }
}
