"use strict";
// Organisation name (Settings tab) in header and page title: data-org="name" gets the name, data-org="mark"
// the first letter. Always set as text, never as HTML.
const Org = (() => {
  const base = document.title;
  async function refresh() {
    try {
      const r = await fetch("/api/organization");
      if (!r.ok) return;
      const name = (await r.json()).name || "";
      document.querySelectorAll("[data-org]").forEach(el => {
        el.textContent = el.dataset.org === "mark" ? name.charAt(0).toUpperCase() : name;
      });
      document.title = name ? `${name}: ${base}` : base;
    } catch { /* the name stays empty; the page still works */ }
  }
  refresh();
  return { refresh };
})();
