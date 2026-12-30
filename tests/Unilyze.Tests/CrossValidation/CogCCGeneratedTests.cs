using System.Text;

namespace Unilyze.Tests.CrossValidation;

// Compares CogCC on generated code: every nesting of the control statements below, two levels
// deep, plus condition shapes. Real code rarely contains the combinations that go wrong.
public sealed class CogCCGeneratedTests
{
    // Left out: `a || o is 1 or 2`, where Unilyze counts `or` as part of the `||` sequence (docs/metrics.md)
    static readonly string[] Conditions =
    [
        "a", "a && b", "a && b || c", "(a && b) || c", "!(a && b)", "a && !(b && c)",
        "G(a && b, b && a)", "G(a ? b : c, a)", "G(a, G(a && b, c))", "a && G(b && c, a)",
        "a ? b && c : a", "G(n > 0 ? a : b ? c : a, a)", "(o ?? o) == o",
        "a && b || c && a", "a || b || c && a && b",
        "o is 1 or 2", "a && o is not null", "(a ? o : n) is 1",
        "a && (b || c) is true", "G(a && b, c) is true", "G(o is 1 or 2, o is 3 or 4)",
        "a && n switch { 1 => b, _ => c }", "G(a, new[] { 1 }.Length > (b ? 1 : 2))",
    ];

    static readonly string[] Inner = Nest("x", [("F();", "{ F(); }")]).Select(s => s.Bare).Prepend("F();").ToArray();

    // Each statement without braces around its children, and the same statement with braces
    static readonly (string Bare, string Braced)[] Statements =
        Nest("y", Inner.Select(s => (s, $"{{ {s} }}")).ToArray()).ToArray();

    static IEnumerable<(string Bare, string Braced)> Nest(string variable, (string Bare, string Braced)[] children)
    {
        foreach (var (bare, braced) in children)
        {
            foreach (var head in new[]
                     {
                         "if (a)", "while (a)", "for (; a;)", $"foreach (var {variable} in s)", "if (a) F(); else",
                         "if (a) F(); else if (b)", "lock (o)",
                     })
                yield return ($"{head} {bare}", $"{head} {braced}");
            yield return ($"do {bare} while (a);", $"do {braced} while (a);");
            yield return ($"switch (n) {{ case 1: {bare} break; }}", $"switch (n) {{ case 1: {braced} break; }}");
            yield return ($"try {{ {bare} }} catch {{ {bare} }}", $"try {braced} catch {braced}");
        }
    }

    [Fact]
    public void BracesDoNotChangeTheValue()
    {
        // `else { if }` is the exception: the braces turn an `else if` into a nested `if`
        var differences = Statements
            .Where(s => !s.Braced.Contains("else { if"))
            .Select(s => (s.Bare, Without: Calculate(s.Bare), With: Calculate(s.Braced)))
            .Where(r => r.Without != r.With)
            .Select(r => $"{r.Bare}: {r.Without} without braces, {r.With} with")
            .ToList();
        Assert.True(differences.Count == 0, string.Join("\n", differences));
    }

    [Fact]
    [Trait("Category", "CrossValidation")]
    public async Task GeneratedCode_MatchesSonarAnalyzer()
    {
        var bodies = Statements.Select(s => s.Bare)
            .Concat(Conditions.SelectMany(c => new[]
            {
                $"var v = {c};", $"if ({c}) F();", $"if (a) F(); else if ({c}) F();", $"while ({c}) F();",
                $"if (a) {{ if ({c}) F(); }}", $"F({c});",
            }))
            .ToList();
        var code = new StringBuilder("class C {\nstatic void F(params object[] p) { }\nstatic bool G(bool p, bool q) => p;\n");
        for (var i = 0; i < bodies.Count; i++)
            code.Append(Method($"M{i}", bodies[i])).Append('\n');
        code.Append('}');

        var sonar = await SonarCogCCHelper.GetCognitiveComplexities(code.ToString());

        Assert.NotEmpty(sonar);
        var differences = bodies
            .Select((body, i) => (body, Unilyze: Calculate(body), Sonar: sonar.GetValueOrDefault($"M{i}")))
            .Where(r => r.Unilyze != r.Sonar)
            .Select(r => $"{r.body}: Unilyze {r.Unilyze}, Sonar {r.Sonar}")
            .ToList();
        Assert.True(differences.Count == 0, $"{differences.Count}/{bodies.Count}\n{string.Join("\n", differences)}");
    }

    static string Method(string name, string body) =>
        $"static void {name}(bool a, bool b, bool c, int n, object o, int[] s) {{ {body} }}";

    static int Calculate(string body) =>
        CognitiveComplexity.Calculate(RoslynTestHelper.GetMethodBody($"class C {{ {Method("M", body)} }}", "M"));
}
