namespace Unilyze.Detectors;

using Unilyze.Pipeline;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

internal static class AsyncFlowBlockingWaitCollector
{
    sealed record BlockingWaitReportContext(
        ExpressionSyntax Receiver,
        SyntaxNode LocationNode,
        string Pattern,
        List<BlockingWaitOccurrence> Results,
        SemanticModel? Model,
        bool AllowSyntaxOnly = false);

    public static List<BlockingWaitOccurrence> Collect(TypeDeclarationSyntax typeDecl, SemanticModel? model)
    {
        var blockingWaits = new List<BlockingWaitOccurrence>();
        CollectResultPropertyAccesses(typeDecl, model, blockingWaits);
        CollectInvocations(typeDecl, model, blockingWaits);
        return blockingWaits;
    }

    static void CollectResultPropertyAccesses(
        TypeDeclarationSyntax typeDecl,
        SemanticModel? model,
        List<BlockingWaitOccurrence> results)
    {
        foreach (var memberAccess in typeDecl.DescendantsOutsideNestedTypes<MemberAccessExpressionSyntax>())
        {
            if (!IsStandaloneResultAccess(memberAccess))
                continue;

            TryReportBlockingWait(new BlockingWaitReportContext(
                memberAccess.Expression,
                memberAccess,
                "Result",
                results,
                model));
        }
    }

    static bool IsStandaloneResultAccess(MemberAccessExpressionSyntax memberAccess)
    {
        if (memberAccess.Name.Identifier.Text != "Result")
            return false;

        return memberAccess.Parent is not InvocationExpressionSyntax inv || inv.Expression != memberAccess;
    }

    static void CollectInvocations(
        TypeDeclarationSyntax typeDecl,
        SemanticModel? model,
        List<BlockingWaitOccurrence> results)
    {
        foreach (var invocation in typeDecl.DescendantsOutsideNestedTypes<InvocationExpressionSyntax>())
        {
            if (TryCollectWaitInvocation(invocation, model, results))
                continue;

            CollectGetAwaiterGetResultInvocation(invocation, model, results);
        }
    }

    static bool TryCollectWaitInvocation(
        InvocationExpressionSyntax invocation,
        SemanticModel? model,
        List<BlockingWaitOccurrence> results)
    {
        if (invocation.Expression is not MemberAccessExpressionSyntax { Name.Identifier.Text: "Wait" } waitAccess)
            return false;

        TryReportBlockingWait(new BlockingWaitReportContext(
            waitAccess.Expression,
            invocation,
            "Wait",
            results,
            model));
        return true;
    }

    static void CollectGetAwaiterGetResultInvocation(
        InvocationExpressionSyntax invocation,
        SemanticModel? model,
        List<BlockingWaitOccurrence> results)
    {
        if (invocation.Expression is not MemberAccessExpressionSyntax
            {
                Name.Identifier.Text: "GetResult",
                Expression: InvocationExpressionSyntax
                {
                    Expression: MemberAccessExpressionSyntax { Name.Identifier.Text: "GetAwaiter" } getAwaiterAccess
                }
            })
            return;

        TryReportBlockingWait(new BlockingWaitReportContext(
            getAwaiterAccess.Expression,
            invocation,
            "GetAwaiter().GetResult()",
            results,
            model,
            AllowSyntaxOnly: true));
    }

    static void TryReportBlockingWait(BlockingWaitReportContext ctx)
    {
        if (!ShouldReportBlockingWait(ctx))
            return;

        var methodName = AsyncFlowEnclosingMemberName.Get(ctx.LocationNode);
        var line = ctx.LocationNode.GetLocation().GetLineSpan().StartLinePosition.Line + 1;
        ctx.Results.Add(new BlockingWaitOccurrence(methodName, line, ctx.Pattern));
    }

    static bool ShouldReportBlockingWait(BlockingWaitReportContext ctx) =>
        ctx.Model?.GetTypeInfo(ctx.Receiver).Type is { } type
            ? AsyncFlowTaskLikeTypes.IsTaskLike(type)
            : ctx.AllowSyntaxOnly;
}
