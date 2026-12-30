using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Unilyze.Pipeline;

internal static class MemberBodyEnumerator
{
    internal readonly record struct ExecutableMember(SyntaxNode ScanRoot, string MemberName);

    internal static IEnumerable<ExecutableMember> Enumerate(TypeDeclarationSyntax typeDecl)
    {
        foreach (var member in typeDecl.Members)
        {
            foreach (var executable in EnumerateMember(member))
                yield return executable;
        }
    }

    static IEnumerable<ExecutableMember> EnumerateMember(MemberDeclarationSyntax member) => member switch
    {
        MethodDeclarationSyntax method => WithLocalFunctions(method, method.Identifier.Text),
        ConstructorDeclarationSyntax ctor => WithLocalFunctions(ctor, ctor.Identifier.Text + ".ctor"),
        PropertyDeclarationSyntax prop => EnumerateProperty(prop),
        IndexerDeclarationSyntax indexer => EnumerateIndexer(indexer),
        OperatorDeclarationSyntax op => WithLocalFunctions(op, GetOperatorMemberName(op)),
        ConversionOperatorDeclarationSyntax conv => WithLocalFunctions(conv, GetConversionOperatorName(conv)),
        FieldDeclarationSyntax field => field.Declaration.Variables
            .SelectMany(v => EnumerateInitializer(v.Initializer, v.Identifier.Text)),
        _ => []
    };

    static IEnumerable<ExecutableMember> WithLocalFunctions(SyntaxNode node, string name) =>
        EnumerateNestedLocalFunctions(node, name).Prepend(new(node, name));

    static IEnumerable<ExecutableMember> EnumerateInitializer(EqualsValueClauseSyntax? initializer, string name) =>
        initializer is null ? [] : WithLocalFunctions(initializer.Value, name + ".init");

    static IEnumerable<ExecutableMember> EnumerateProperty(PropertyDeclarationSyntax prop)
    {
        var name = prop.Identifier.Text;
        return EnumerateExpressionBody(prop.ExpressionBody, "get_" + name)
            .Concat(EnumerateInitializer(prop.Initializer, name))
            .Concat(EnumerateAccessors(prop.AccessorList, accessor => $"{GetAccessorSuffix(accessor)}_{name}"));
    }

    static IEnumerable<ExecutableMember> EnumerateIndexer(IndexerDeclarationSyntax indexer) =>
        EnumerateExpressionBody(indexer.ExpressionBody, "this_get")
            .Concat(EnumerateAccessors(indexer.AccessorList, accessor => "this_" + GetAccessorSuffix(accessor)));

    static IEnumerable<ExecutableMember> EnumerateExpressionBody(ArrowExpressionClauseSyntax? body, string name) =>
        body is null ? [] : WithLocalFunctions(body, name);

    static IEnumerable<ExecutableMember> EnumerateAccessors(
        AccessorListSyntax? accessorList, Func<AccessorDeclarationSyntax, string> getName) =>
        (accessorList?.Accessors ?? default)
            .Where(accessor => accessor.Body is not null || accessor.ExpressionBody is not null)
            .SelectMany(accessor => WithLocalFunctions(accessor, getName(accessor)));

    static string GetAccessorSuffix(AccessorDeclarationSyntax accessor) => accessor.Kind() switch
    {
        SyntaxKind.GetAccessorDeclaration => "get",
        SyntaxKind.SetAccessorDeclaration => "set",
        SyntaxKind.InitAccessorDeclaration => "init",
        _ => "accessor"
    };

    internal static string GetConversionOperatorName(ConversionOperatorDeclarationSyntax conv) =>
        conv.ImplicitOrExplicitKeyword.IsKind(SyntaxKind.ImplicitKeyword) ? "op_Implicit" : "op_Explicit";

    internal static string GetOperatorMemberName(OperatorDeclarationSyntax op)
    {
        var names = op.ParameterList.Parameters.Count == 1 ? UnaryOperatorNames : BinaryOperatorNames;
        return names.GetValueOrDefault(op.OperatorToken.Kind()) ?? "op_" + op.OperatorToken.Text;
    }

    static readonly Dictionary<SyntaxKind, string> UnaryOperatorNames = new()
    {
        [SyntaxKind.PlusToken] = "op_UnaryPlus",
        [SyntaxKind.MinusToken] = "op_UnaryNegation",
        [SyntaxKind.ExclamationToken] = "op_LogicalNot",
        [SyntaxKind.TildeToken] = "op_OnesComplement",
        [SyntaxKind.PlusPlusToken] = "op_Increment",
        [SyntaxKind.MinusMinusToken] = "op_Decrement",
        [SyntaxKind.TrueKeyword] = "op_True",
        [SyntaxKind.FalseKeyword] = "op_False",
    };

    static readonly Dictionary<SyntaxKind, string> BinaryOperatorNames = new()
    {
        [SyntaxKind.PlusToken] = "op_Addition",
        [SyntaxKind.MinusToken] = "op_Subtraction",
        [SyntaxKind.AsteriskToken] = "op_Multiply",
        [SyntaxKind.SlashToken] = "op_Division",
        [SyntaxKind.PercentToken] = "op_Modulus",
        [SyntaxKind.AmpersandToken] = "op_BitwiseAnd",
        [SyntaxKind.BarToken] = "op_BitwiseOr",
        [SyntaxKind.CaretToken] = "op_ExclusiveOr",
        [SyntaxKind.LessThanLessThanToken] = "op_LeftShift",
        [SyntaxKind.GreaterThanGreaterThanToken] = "op_RightShift",
        [SyntaxKind.ExclamationEqualsToken] = "op_Inequality",
        [SyntaxKind.EqualsEqualsToken] = "op_Equality",
        [SyntaxKind.GreaterThanToken] = "op_GreaterThan",
        [SyntaxKind.LessThanToken] = "op_LessThan",
        [SyntaxKind.GreaterThanEqualsToken] = "op_GreaterThanOrEqual",
        [SyntaxKind.LessThanEqualsToken] = "op_LessThanOrEqual",
    };

    internal static bool IsInsideNestedLocalFunction(SyntaxNode node, SyntaxNode scanRoot)
    {
        foreach (var ancestor in node.Ancestors())
        {
            if (ancestor == scanRoot)
                break;
            if (ancestor is LocalFunctionStatementSyntax)
                return true;
        }

        return false;
    }

    internal static IEnumerable<T> DescendantNodesExcludingLocalFunctions<T>(SyntaxNode scanRoot)
        where T : SyntaxNode
    {
        foreach (var node in scanRoot.DescendantNodesAndSelf())
        {
            if (node is T typed && !IsInsideNestedLocalFunction(node, scanRoot))
                yield return typed;
        }
    }

    static IEnumerable<ExecutableMember> EnumerateNestedLocalFunctions(SyntaxNode parent, string parentMemberName)
    {
        foreach (var node in parent.DescendantNodes())
        {
            if (node is not LocalFunctionStatementSyntax localFunc)
                continue;

            if (IsInsideNestedLocalFunction(localFunc, parent))
                continue;

            var name = parentMemberName + "." + localFunc.Identifier.Text;
            foreach (var nested in WithLocalFunctions(localFunc, name))
                yield return nested;
        }
    }
}
