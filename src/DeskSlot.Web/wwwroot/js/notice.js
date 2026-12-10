"use strict";
// The announcement banner, for the user pages and the preview in admin.
// The text is plain text: it is only ever set with textContent, never as HTML; a line break shows as a line break
// (white-space: pre-line in site.css). Not only colour: the level is written in front of the text.
const Notice = (() => {
  const LEVEL_TXT = { Info: "Info", Warning: "Waarschuwing", Outage: "Storing" };
  // Info is a status message; a warning or an outage interrupts a screen reader.
  const ROLE = { Info: "status", Warning: "alert", Outage: "alert" };
  // a = { level, text } or null. preview: no live role (it changes while the admin types).
  function fill(el, a, preview) {
    el.replaceChildren();
    el.className = "notice";
    el.removeAttribute("role");
    if (!a || !LEVEL_TXT[a.level] || !a.text) { el.hidden = true; return; }
    el.hidden = false;
    el.classList.add("notice-" + a.level.toLowerCase());
    if (!preview) el.setAttribute("role", ROLE[a.level]);
    const inner = document.createElement("div");
    inner.className = "notice-inner";
    const level = document.createElement("strong");
    level.className = "notice-level";
    level.textContent = LEVEL_TXT[a.level] + ":";
    const text = document.createElement("span");
    text.className = "notice-text";
    text.textContent = a.text;
    inner.append(level, " ", text);
    el.append(inner);
  }
  // Fetches the announcement (public) when the page loads and again every 5 minutes, so an open page gets
  // or loses it without reloading; the server decides whether it is active (its day, in the time zone of the app).
  // Filled only when it changed, so a screen reader does not hear the same announcement every 5 minutes; a network
  // error keeps what is shown.
  const REFRESH_MS = 5 * 60 * 1000;
  let shown = null;
  async function refresh(el) {
    let a = null;
    try {
      const r = await fetch("/api/announcement", { cache: "no-store" });
      if (r.status === 200) a = await r.json();
      else if (r.status !== 204) return;
    } catch { return; }
    const key = a ? a.level + "\n" + a.text : "";
    if (key === shown) return;
    shown = key;
    fill(el, a);
  }
  function start(id) {
    const el = document.getElementById(id || "notice");
    if (!el) return;
    refresh(el);
    setInterval(() => refresh(el), REFRESH_MS);
  }
  return { fill, start, levels: LEVEL_TXT, refreshMs: REFRESH_MS };
})();
