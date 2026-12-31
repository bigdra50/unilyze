/* .reports reports.js: loads Mermaid when the page has a diagram */

(function () {
  "use strict";

  // ------------------------------------------------------------
  // Mermaid setup (loads on-demand via CDN ESM)
  // ------------------------------------------------------------
  async function initMermaid() {
    if (!document.querySelector(".mermaid")) return;
    try {
      const { default: mermaid } = await import(
        "https://cdn.jsdelivr.net/npm/mermaid@11/dist/mermaid.esm.min.mjs"
      );
      mermaid.initialize({
        startOnLoad: true,
        theme: "dark",
        themeVariables: {
          background: "#1a2129",
          primaryColor: "#1f2730",
          primaryTextColor: "#e6edf3",
          primaryBorderColor: "#2d3742",
          lineColor: "#8b949e",
          secondaryColor: "#161b22",
          tertiaryColor: "#0f1419",
        },
        flowchart: { curve: "basis" },
        sequence: { actorMargin: 50 },
      });
      mermaid.run();
      window.mermaid = mermaid;
    } catch (e) {
      console.warn("[reports.js] Mermaid load failed:", e);
    }
  }

  document.addEventListener("DOMContentLoaded", initMermaid);
})();
