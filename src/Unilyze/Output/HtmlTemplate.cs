using Unilyze.Cli;
using System.Text;

namespace Unilyze.Output;

internal static class HtmlTemplate
{
    // Built from Templates/viewer/ by combine.py.
    internal static string Value { get; } = EmbeddedCliText.LoadEmbedded("Unilyze.Templates.viewer.html");

    internal static string VendorScripts { get; } = BuildVendorScripts();

    static string BuildVendorScripts()
    {
        var sb = new StringBuilder();
        AppendInlineScript(sb,
            "Unilyze.Templates.vendor.cytoscape.min.js",
            "<!-- Cytoscape.js 3.30.4 - Copyright (c) 2016-2024 The Cytoscape Consortium - MIT License -->");
        AppendInlineScript(sb,
            "Unilyze.Templates.vendor.dagre.min.js",
            "<!-- dagre 0.8.5 - Copyright (c) 2014 Chris Pettitt - MIT License -->");
        AppendInlineScript(sb,
            "Unilyze.Templates.vendor.cytoscape-dagre.js",
            "<!-- cytoscape-dagre 2.5.0 - Copyright (c) 2016-2021 Max Franz - MIT License -->");
        return sb.ToString();
    }

    static void AppendInlineScript(StringBuilder sb, string resourceName, string attributionComment)
    {
        var payload = EmbeddedCliText.LoadEmbedded(resourceName)
            .Replace("</script", "<\\/script", StringComparison.Ordinal);
        sb.AppendLine(attributionComment);
        sb.Append("<script>");
        sb.Append(payload);
        sb.AppendLine("</script>");
    }
}
