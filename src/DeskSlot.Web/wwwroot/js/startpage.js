"use strict";
// Start page header (title, subtitle, body), shared by the user page and the admin preview so they match exactly.
// The body is HTML already cleaned on the server (RichText.cs); title and subtitle are plain text.
const StartPage = (() => {
  const esc = s => String(s ?? "").replace(/[&<>"']/g, c => ({ "&": "&amp;", "<": "&lt;", ">": "&gt;", '"': "&quot;", "'": "&#39;" }[c]));
  return {
    html: t => `<h1>${esc(t.title)}</h1>` +
      (t.subtitle ? `<p class="lead">${esc(t.subtitle)}</p>` : "") +
      (t.body ? `<div class="box rich">${/* html-safe: the body is cleaned on the server (RichText, HtmlSanitizer) */ t.body}</div>` : "")
  };
})();
