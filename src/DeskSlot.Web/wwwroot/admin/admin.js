"use strict";
const app = document.getElementById("app");
const WD = ["", "maandag", "dinsdag", "woensdag", "donderdag", "vrijdag"];
const st = { me: null, rules: null, over: [], audit: [], services: [], edit: null, tab: "day", sub: {}, msg: "", ok: "",
             sp: null, spDraft: null, spPreview: null, settings: null, settingsDraft: null, settingsWarning: null,
             cal: null, calDraft: null, calTest: null, calTesting: false,
             signin: null, users: null, usersQuery: { q: "", organization: "", department: "", role: "" }, access: null, accessDraft: [],
             sso: null, ssoDraft: null, ssoTest: null, ssoTesting: false, ssoConfirm: null,
             accValues: null, accCheck: null, accTest: null, accUsers: null, accQuery: { q: "", org: "", dept: "" },
             day: null, dayFilter: [], dayBusy: false, bkp: null, bkpDraft: null, bkpRunning: false, bkpResult: null, bkpLoadError: null,
             ret: null, retDraft: null, retPreview: null, retBusy: false, retResult: null, retLoadError: null, rulesConfirm: null,
             bk: null, bkFilter: null, bkBusy: false, rep: null, repDraft: null, repBusy: "", logo: null, logoBusy: false };
const esc = s => String(s ?? "").replace(/[&<>"']/g, c => ({ "&": "&amp;", "<": "&lt;", ">": "&gt;", '"': "&quot;", "'": "&#39;" }[c]));
// An address of the app itself: only a path that starts with one "/" goes into an href or src;
// anything else (another scheme such as javascript:, or "//host") becomes "#". HtmlBuildTests checks every href and src.
const localUrl = u => { const s = String(u ?? ""); return /^\/(?![\/\\])/.test(s) ? s : "#"; };
const val = id => document.getElementById(id).value;
const checked = id => document.getElementById(id).checked;
const q = (row, sel) => row.querySelector(sel).value;

// asFile: the answer is a file (the PDF of the day overview); then { blob, name } with the name from the server.
// The limit of the server on a request (RequestSizeLimit.MaxBytes; a test keeps them equal). Under IIS a
// larger request is refused by IIS itself (413.1 on IIS 10 under Windows Server 2025; older IIS versions can give
// 404.13; no JSON), so the screen checks it first and shows the same sentence.
const MAX_REQUEST_BYTES = 2097152;
async function api(url, method, body, asFile) {
  const json = body ? JSON.stringify(body) : undefined;
  if (json && new Blob([json]).size > MAX_REQUEST_BYTES) { const e = new Error("api"); e.status = 413; e.data = { error: "TooLarge" }; throw e; }
  const r = await fetch(url, {
    method: method || "GET",
    headers: { "X-DeskSlot-Request": "1", ...(body ? { "Content-Type": "application/json" } : {}) },
    body: json
  });
  if (asFile && r.ok) {
    const m = /filename="?([^";]+)"?/i.exec(r.headers.get("Content-Disposition") || "");
    return { blob: await r.blob(), name: m ? m[1] : "rapport.pdf" };
  }
  let d = null;
  try { d = await r.json(); } catch { /* no JSON */ }
  if (!r.ok) { const e = new Error("api"); e.status = r.status; e.data = d; throw e; }
  return d;
}
// Role values are English in the code; the screen shows the Dutch names.
const ROLE_LABELS = { Admin: "Beheerder", Desk: "Baliemedewerker", User: "Gebruiker" };
// Same message for a wrong combination and a locked account, so it does not reveal whether a user name exists.
const MSG = {
  Invalid: "Inloggen is niet gelukt. Controleer je gebruikersnaam en wachtwoord. Na 5 foute pogingen is een account 15 minuten geblokkeerd.",
  LocalLoginDisabled: "Lokaal inloggen staat uit.",
  IpNotAllowed: "Lokaal inloggen is vanaf dit netwerk niet toegestaan.",
  TooLarge: "Wat je hebt ingevuld is te lang. Controleer de velden en probeer het opnieuw.",
  CsrfCheckFailed: "Dit verzoek is geweigerd, omdat het niet van deze pagina leek te komen. Vernieuw de pagina (F5) en probeer het opnieuw.",
  TooManyRequests: "Te veel pogingen in korte tijd. Wacht een minuut en probeer het dan opnieuw."
};
// Singular or plural: two whole sentences, one for exactly 1 and one for any other number (also 0). The same rule as
// Plural.Pick on the server.
const plural = (n, one, other) => n === 1 ? one : other;
// Texts of the overbooking warning. {0}: filled in by fmt().
const OVER_TXT = {
  title: "Let op: op {0} momenten zijn er meer afspraken dan plekken.", titleOne: "Let op: op 1 moment zijn er meer afspraken dan plekken.",
  confirm: "Let op: op {0} momenten zijn er dan meer afspraken dan plekken.", confirmOne: "Let op: op 1 moment zijn er dan meer afspraken dan plekken.",
  count: "{0} afspraken", countOne: "1 afspraak", places: "{0} plekken", placesOne: "1 plek",
  confirmFooter: "Bestaande afspraken blijven staan; nieuwe boekingen op die momenten worden geweigerd. Toch opslaan?"
};
const overLine = x => `${x.date} ${x.time}: ${fmt(plural(x.count, OVER_TXT.countOne, OVER_TXT.count), x.count)}, ${fmt(plural(x.places, OVER_TXT.placesOne, OVER_TXT.places), x.places)}`;
// The titles and buttons of the dialogs (BE3); the questions themselves stay with their part.
const DLG_TXT = {
  cancel: "Annuleren", keep: "Niet opslaan", save: "Toch opslaan", close: "Sluiten",
  inviteTitle: "Opnieuw uitnodigen", inviteOk: "Uitnodigen", inviteNo: "Niet uitnodigen",
  // Cancelling by the desk; the titles without a question mark, like the other dialogs.
  cancelTitle: "Afspraak annuleren", cancelOk: "Afspraak annuleren", cancelNo: "Niet annuleren",
  cancelAllTitle: "Alle afspraken van {0} annuleren", cancelAllOk: "{0} afspraken annuleren", cancelAllOkOne: "1 afspraak annuleren",
  allTitle: "Alles verschenen", allOk: "Op Verschenen zetten",
  logoTitle: "Logo verwijderen", logoOk: "Verwijderen",
  retTitle: "Nu opschonen", retOk: "Nu opschonen",
  closedTitle: "Gesloten dagen met afspraken",
  overTitle: "Meer afspraken dan plekken",
  deactivateTitle: "Dienst niet actief maken", deactivateOk: "Niet actief maken",
  restoreTitle: "Dienst terugzetten", restoreOk: "Terugzetten",
  pxTitle: "Uitzondering verwijderen", pxOk: "Verwijderen",
  calTitle: "Koppeling aanzetten",
  blockTitle: "Gebruiker blokkeren", blockOk: "Blokkeren",
  excludeTitle: "Gebruikers met een rol buitengesloten",
  secretTitle: "Clientgeheim wissen", secretOk: "Wissen",
  tdPasswordTitle: "Applicatiewachtwoord wissen",
  spDefaultTitle: "Standaardtekst herstellen", spDefaultOk: "Standaardtekst herstellen",
  spRestoreTitle: "Versie terugzetten", spRestoreOk: "Terugzetten",
  linkTitle: "Koppeling toevoegen", linkOk: "Toevoegen"
};
// One place for every question (BE3): the dialog of the app (js/dialog.js) instead of confirm().
// Resolves to true for the action. o: { title, text: [..], list, after, ok, danger, save }. save: a warning while saving,
// with Niet opslaan as the striking button (as the warnings in the page); otherwise the action is the striking button.
// The first focus is always on the safe button, and Escape means that button.
async function askConfirm(o) {
  const buttons = o.save ? [{ id: "no", text: DLG_TXT.keep, primary: true }, { id: "yes", text: o.ok || DLG_TXT.save }]
    : [{ id: "yes", text: o.ok, primary: !o.danger, danger: !!o.danger }, { id: "no", text: o.cancel || DLG_TXT.cancel }];
  const r = await Dialog.ask({ title: o.title, text: o.text, list: o.list, after: o.after, danger: o.danger, buttons, safe: "no" });
  // The page is usually drawn again after the answer: then the focus goes back to the button that was clicked.
  st.dialogBack = true;
  return r.button === "yes";
}
// A text of a question with an empty line in it: one paragraph per part.
const paras = s => s.split(/\n\n+/);
const errText = e => (e.data && e.data.errors) ? e.data.errors.join(" ")
  : (e.data && (MSG[e.data.error] || e.data.error)) || (e.status === 401 ? "Je bent niet ingelogd." : e.status === 403 ? "Geen toegang." : e.status === 413 ? MSG.TooLarge : "Er ging iets mis.");

// ---------- the message after an action ----------
// One place for every message after an action: a refusal is an alert and gets the focus, a success is a status and
// stays until the next action. errCls: the look of a refusal in a block that always had its own (warn).
function msgHtml(err, ok, id, errCls) {
  const idHtml = id ? ` id="${esc(id)}"` : "";
  return err ? `<div class="${esc(errCls || "msg")}" role="alert" tabindex="-1" data-msg${idHtml}>${esc(err)}</div>`
    : ok ? `<div class="note" role="status" data-msg${idHtml}>${esc(ok)}</div>` : "";
}
// The button that was clicked, to find it again after the page is drawn anew. A button in the menu opens another page:
// then the message stays at the top.
function originOf(a, v, el) {
  el = el || document.querySelector(`[data-a="${CSS.escape(a)}"]` + (v != null ? `[data-v="${CSS.escape(String(v))}"]` : ""));
  if (!el || el.closest(".admin-nav")) return null;
  return { id: el.id || null, a, v: el.dataset.v ?? null };
}
// A button that disappears with its answer: the message goes under the button that takes its place. Blokkeren becomes
// Deblokkeren (and back) for the same user.
const ORIGIN_ALIAS = { savesvc: "newsvc", rulessaveconfirm: "save", rulescancel: "save", ssosaveconfirm: "ssosave", ssocancel: "ssosave", settingscancelwarning: "settingssave",
  userblock: "userunblock", userunblock: "userblock" };
// The row of that button (a toolbar, a row of buttons or the table it is in); null without a visible button.
function originButton() {
  const o = st.origin;
  if (!o) return null;
  const find = (a, sel) => [...document.querySelectorAll(`[data-a="${CSS.escape(a)}"]${sel || ""}`)].find(b => !b.closest("[hidden]"));
  const withV = v => v != null ? `[data-v="${CSS.escape(v)}"]` : "";
  const b = (o.id && document.getElementById(o.id)) || find(o.a, withV(o.v))
    // The attendance buttons of an appointment change with its status (id|status): the same appointment.
    || (o.v && o.v.includes("|") && find(o.a, `[data-v^="${CSS.escape(o.v.split("|")[0] + "|")}"]`))
    || (ORIGIN_ALIAS[o.a] && find(ORIGIN_ALIAS[o.a], withV(o.v)));
  return !b || b.closest("[hidden]") ? null : b;
}
function originRow() {
  const b = originButton();
  return b && (b.closest(".toolbar") || b.closest(".row") || b.closest(".scroll") || b.closest("table") || b);
}
// The general message: directly under the row of the button, otherwise at the top of the page.
function placeMessage() {
  if (!st.msg && !st.ok) return;
  const row = originRow();
  if (row) row.insertAdjacentHTML("afterend", msgHtml(st.msg, st.ok, "page-msg"));
  else document.querySelector(".admin-content").insertAdjacentHTML("afterbegin", msgHtml(st.msg, st.ok, "page-msg"));
}

// Desk staff see only the tabs "Afspraken" and "Rapporten"; the server refuses everything else to them as well (policy Admin).
const isDesk = () => !!st.me && st.me.role === "Desk";

async function loadAll() {
  // Everyone starts on Afspraken, the first page of the menu.
  if (isDesk()) { if (st.tab === "reports") await loadReports(); else { st.tab = "day"; await loadDay(); } return; }
  if (st.tab === "day") await loadDay(st.day && st.day.date);
  st.rules = await api("/api/admin/rules");
  st.over = (await api("/api/admin/overbooked")).overbooked;
}

// ---------- screens ----------
// labelHtml and html are HTML (HtmlBuildTests checks every call); the id goes through esc().
function field(labelHtml, id, html) { return `<div><label for="${esc(id)}">${labelHtml}</label>${html}</div>`; }

// ---------- time field (always 24 hours) ----------
// The native time input of the browser follows the language of the browser (AM/PM in an English browser). Every time in
// the app is HH:mm in 24 hours, so a time is two selects: hour 00-23 and minute 00-59 (the old fields had no step,
// so every minute). The value stays "HH:mm" (or "" when empty), so the API and storage do not change.
const TIME_TXT = { hour: "uur", minute: "minuut", empty: "--" };
const pad2 = n => String(n).padStart(2, "0");

// Splits "HH:mm" (also "H:mm" or "HH:mm:ss"); anything else, or out of range, counts as empty.
function parseTime(v) {
  const m = /^(\d{1,2}):(\d{2})(?::\d{2})?$/.exec(String(v == null ? "" : v).trim());
  if (!m || +m[1] > 23 || +m[2] > 59) return null;
  return { h: pad2(m[1]), m: m[2] };
}

// opts: id (on the group; the hour select gets id + "-h", for a visible <label for>), cls (class of the group),
// label (name of the group for screen readers), value ("HH:mm", "" or null).
function timeField(opts) {
  const t = parseTime(opts.value);
  const options = (count, sel) => `<option value="">${TIME_TXT.empty}</option>` +
    Array.from({ length: count }, (_, i) => pad2(i)).map(v => `<option value="${esc(v)}" ${sel === v ? "selected" : ""}>${esc(v)}</option>`).join("");
  return `<span class="time-field${opts.cls ? " " + esc(opts.cls) : ""}" role="group" aria-label="${esc(opts.label)}" data-time${opts.id ? ` id="${esc(opts.id)}"` : ""}>` +
    `<select class="tf-h"${opts.id ? ` id="${esc(opts.id)}-h"` : ""} aria-label="${esc(TIME_TXT.hour)}">${options(24, t && t.h)}</select>` +
    `<span aria-hidden="true">:</span>` +
    `<select class="tf-m" aria-label="${esc(TIME_TXT.minute)}">${options(60, t && t.m)}</select></span>`;
}

// The value of a time field: "HH:mm", or "" when the hour is empty (a minute without an hour counts as empty).
function timeValue(group) {
  const hour = group.querySelector(".tf-h").value, m = group.querySelector(".tf-m").value;
  return hour ? `${hour}:${m || "00"}` : "";
}
const timeVal = id => timeValue(document.getElementById(id));
const tq = (row, sel) => timeValue(row.querySelector(sel));
// ---------- the frame: the menu on the left and tabs within a page ----------
// Texts of the frame. The pages are the same as before; the menu only shows what the server allows the role.
const NAV_TXT = {
  label: "Beheermenu", menu: "Menu", tabs: "Onderdelen van deze pagina",
  groups: { daily: "Dagelijks werk", setup: "Inrichting", links: "Koppelingen", admin: "Beheer" }
};
// The groups of the menu, in order; desk staff see only Afspraken and Rapporten (the server refuses the rest to them).
function menuGroups() {
  const all = [
    ["daily", [["day", DAY_TXT.title], ["reports", REP_TXT.title], ["bookings", BKG_TXT.title], ["campaigns", CMP_TXT.title]]],
    ["setup", [["services", "Diensten"], ["rules", "Regels en capaciteit"], ["startPage", "Startpagina"]]],
    ["links", [["sso", SSO_TXT.title], ["calendar", CAL_TXT.title], ["topdesk", TD_TXT.title]]],
    ["admin", [["users", USR_TXT.title], ["settings", "Instellingen"], ["audit", "Auditlog"], ["privacy", PRIV_TXT.tab]]]
  ];
  const desk = new Set(["day", "reports"]);
  return all.map(([id, items]) => [id, isDesk() ? items.filter(i => desk.has(i[0])) : items]).filter(g => g[1].length);
}
// The chosen page: marked with a background, bold text and a bar on the left (not only colour), and aria-current.
function navHtml() {
  return `<nav class="admin-nav" id="admin-nav" aria-label="${esc(NAV_TXT.label)}">` + menuGroups().map(([g, items]) =>
    `<div class="nav-group" role="group" aria-labelledby="nav-${esc(g)}"><p class="nav-group-label" id="nav-${esc(g)}">${esc(NAV_TXT.groups[g])}</p>` +
    items.map(([id, label]) => `<button type="button" class="nav-item" data-a="tab" data-v="${esc(id)}"${st.tab === id ? ` aria-current="page"` : ""}>${esc(label)}</button>`).join("") +
    `</div>`).join("") + `</nav>`;
}
// Tabs within a page. Every tab panel stays in the page (only hidden), so act() still reads all fields: input in
// another tab stays, as it did when the blocks stood under each other. Switching tabs changes no data and draws nothing.
const PAGE_TABS = {
  // The tabs of the service panel and of the page Gebruikers.
  svc: [["general", "Algemeen"], ["access", "Toegang"], ["text", "Afspraaktekst"], ["assets", "Middelen"]],
  users: [["list", "Gebruikers"], ["access", "Toegang"]],
  calendar: [["overview", "Overzicht"], ["connection", "Verbinding"], ["text", "Afspraaktekst"], ["reminders", "Herinneringen"], ["invitation", "Opnieuw uitnodigen"], ["cancellation", "Annuleren door de balie"], ["dayreport", "Dagrapport"], ["alerts", "Meldingen"]],
  settings: [["general", "Algemeen"], ["logo", "Logo"], ["backup", "Back-up"], ["retention", "Bewaartermijn"]],
  sso: [["connection", "Verbinding"], ["claims", "Claims"], ["sessions", "Sessies en aanmelden"]],
  // The filter gets its own tab in a later step.
  topdesk: [["connection", "Verbinding"], ["filter", "Filter"]],
  // A campaign, with its settings and its preview.
  campaign: [["settings", "Instellingen"], ["texts", "Teksten"], ["sending", "Verzending"], ["participants", "Deelnemers"], ["preview", "Voorbeeld"]],
  startPage: [["announcement", "Mededeling"], ["texts", "Teksten"], ["versions", "Vorige versies"]]
};
// The chosen tab of a page; the first one when the page was opened from the menu.
const subOf = page => PAGE_TABS[page].some(x => x[0] === st.sub[page]) ? st.sub[page] : PAGE_TABS[page][0][0];
function tabsHtml(page) {
  const cur = subOf(page);
  return `<div class="subtabs" role="tablist" aria-label="${esc(NAV_TXT.tabs)}">` + PAGE_TABS[page].map(([id, label]) =>
    `<button type="button" role="tab" class="subtab" id="tab-${esc(page)}-${esc(id)}" aria-controls="panel-${esc(page)}-${esc(id)}" aria-selected="${id === cur}" tabindex="${id === cur ? 0 : -1}" data-sub="${esc(page)}:${esc(id)}">${esc(label)}</button>`).join("") + `</div>`;
}
function panelHtml(page, id, html) {
  return `<div class="subpanel" role="tabpanel" id="panel-${esc(page)}-${esc(id)}" aria-labelledby="tab-${esc(page)}-${esc(id)}"${subOf(page) === id ? "" : " hidden"}>${html}</div>`;
}
// Shows another tab without drawing the page again (fields, editors and messages stay as they are).
function showSub(page, id, focus) {
  st.sub[page] = id;
  // Opening the tab Verzending of a campaign fetches its state again (the numbers change while the campaign runs).
  if (page === "campaign" && id === "sending" && st.cmpEdit && st.cmpEdit.id) {
    const cid = st.cmpEdit.id;
    refreshSending(cid).then(() => {
      if (st.tab !== "campaigns" || !st.cmpEdit || st.cmpEdit.id !== cid || st.sub.campaign !== "sending") return;
      collectCampaign(); st.focus = `[data-sub="campaign:sending"]`; render();
    }).catch(() => { /* the next action shows the error */ });
  }
  if (page === "campaign" && id === "participants" && st.cmpEdit && st.cmpEdit.id && st.cmpEdit.status !== "Concept") {
    const cid = st.cmpEdit.id;
    loadParts(cid).then(() => {
      if (st.tab !== "campaigns" || !st.cmpEdit || st.cmpEdit.id !== cid || st.sub.campaign !== "participants") return;
      collectCampaign(); st.focus = `[data-sub="campaign:participants"]`; render();
    }).catch(() => { /* the next action shows the error */ });
  }
  document.querySelectorAll(`[data-sub^="${page}:"]`).forEach(b => {
    const on = b.dataset.sub === page + ":" + id;
    b.setAttribute("aria-selected", on);
    b.tabIndex = on ? 0 : -1;
    if (on && focus) b.focus();
  });
  document.querySelectorAll(`[id^="panel-${page}-"]`).forEach(p => { p.hidden = p.id !== `panel-${page}-${id}`; });
}
// The toolbar above a list: flat buttons, role toolbar with a name; the arrow keys move between the
// buttons (one tab stop). A page without actions gets no toolbar.
const TOOL_TXT = { label: "Acties" };
const toolBtnHtml = (attrsHtml, label, primary) => `<button type="button" class="tool${primary ? " primary" : ""}" ${attrsHtml}>${esc(label)}</button>`;
function toolbarHtml(buttonsHtml) {
  const shownHtml = buttonsHtml.filter(Boolean);
  return shownHtml.length ? `<div class="toolbar noprint" role="toolbar" aria-label="${esc(TOOL_TXT.label)}">${shownHtml.join("")}</div>` : "";
}
// One tab stop per toolbar: the first button that is not disabled.
function initToolbars() {
  document.querySelectorAll("[role=toolbar]").forEach(bar => {
    const all = [...bar.querySelectorAll("button")], first = all.find(b => !b.disabled);
    all.forEach(b => { b.tabIndex = b === first ? 0 : -1; });
  });
}
// The detail panel: the panel heading gets the focus when it opens, the link in the row when it closes.
const PANEL_TXT = { back: "Terug naar de lijst" };

// The menu on a narrow screen: behind the button "Menu"; Escape closes it and puts the focus back on the button.
function setMenu(open, focusButton) {
  const nav = document.getElementById("admin-nav"), btn = document.getElementById("menu-toggle");
  if (!nav || !btn) return;
  nav.classList.toggle("open", open);
  btn.setAttribute("aria-expanded", open);
  if (open) { const first = nav.querySelector(".nav-item[aria-current]") || nav.querySelector(".nav-item"); if (first) first.focus(); }
  else if (focusButton) btn.focus();
}

// Texts of signing in to admin with SSO.
const LOGIN_TXT = {
  sso: "Aanmelden met SSO",
  ssoLead: "Baliemedewerkers en beheerders melden zich aan met SSO. De beheerder kent de rol toe op de pagina Gebruikers.",
  ssoNoRights: "Je bent met SSO aangemeld, maar hebt nu geen rechten voor het beheer. Misschien heb je (nog) geen rol gekregen, werk je niet vanaf een toegestaan netwerk, of is je aanmelding voor het beheer verlopen. Meld opnieuw aan met SSO of neem contact op met een beheerder.",
  local: "Lokaal account (noodtoegang).",
  // After signing out with SSO, when the provider could not end its own session.
  signedOut: {
    unsupported: "Je bent afgemeld bij deze app. De aanbieder ondersteunt geen afmelden: je blijft daar aangemeld tot je de browser sluit.",
    unavailable: "Je bent afgemeld bij deze app. Afmelden bij de aanbieder is niet gelukt, omdat die niet bereikbaar was. Sluit de browser om ook daar af te melden."
  }
};

function loginHtml() {
  const o = st.signin;
  const ssoHtml = o && o.sso ? `<div class="box"><p class="lead">${esc(LOGIN_TXT.ssoLead)}</p>` +
    (o.ssoSignedIn ? `<div class="note" role="status">${esc(LOGIN_TXT.ssoNoRights)}</div>` : "") +
    (o.signedOut && LOGIN_TXT.signedOut[o.signedOutNote] ? `<div class="warn" role="status">${esc(LOGIN_TXT.signedOut[o.signedOutNote])}</div>` : "") +
    `<div class="row"><a class="btn" href="${esc(localUrl(o.ssoAdminUrl))}">${esc(LOGIN_TXT.sso)}</a></div></div>` : "";
  return `<h1>Beheer: inloggen</h1>${st.msg ? `<div class="msg" role="alert">${esc(st.msg)}</div>` : ""}${ssoHtml}
<div class="box"><p class="lead">${esc(LOGIN_TXT.local)}</p>
<label for="u">Gebruikersnaam</label><input id="u" autocomplete="username">
<label for="p">Wachtwoord</label><input id="p" type="password" autocomplete="current-password">
<div class="row"><button class="btn" data-a="login">Inloggen</button></div></div>`;
}

// Texts of changing the password: after a reset (forced) and on its own from the header.
const PW_TXT = {
  open: "Wachtwoord wijzigen",
  forcedTitle: "Kies een nieuw wachtwoord",
  forcedLead: "Je moet je wachtwoord wijzigen voordat je verder kunt. Minimaal 14 tekens.",
  title: "Wachtwoord wijzigen",
  lead: "Minimaal 14 tekens.",
  current: "Huidig wachtwoord", next: "Nieuw wachtwoord", again: "Herhaal nieuw wachtwoord",
  change: "Wijzigen", save: "Opslaan", cancel: "Annuleren",
  differ: "De twee nieuwe wachtwoorden zijn niet gelijk.",
  forcedDone: "Het wachtwoord is gewijzigd.",
  done: "Je wachtwoord is gewijzigd. Je andere sessies zijn beëindigd."
};

// One form for both (the same fields, checks and messages). forced: the screen after a reset, without the menu, with
// its message above the form as before; otherwise a page in the frame, whose message goes under the button.
function pwFormHtml(forced) {
  const actionsHtml = forced
    ? `<button class="btn" data-a="changepw">${esc(PW_TXT.change)}</button><button class="btn sec" data-a="logout">Uitloggen</button>`
    : `<button class="btn" data-a="pwsave">${esc(PW_TXT.save)}</button><button class="btn sec" data-a="pwcancel">${esc(PW_TXT.cancel)}</button>`;
  return `<h1>${esc(forced ? PW_TXT.forcedTitle : PW_TXT.title)}</h1>${forced && st.msg ? `<div class="msg" role="alert">${esc(st.msg)}</div>` : ""}
<div class="box"><p>${esc(forced ? PW_TXT.forcedLead : PW_TXT.lead)}</p>
<label for="pw0">${esc(PW_TXT.current)}</label><input id="pw0" type="password" autocomplete="current-password">
<label for="pw1">${esc(PW_TXT.next)}</label><input id="pw1" type="password" autocomplete="new-password">
<label for="pw2">${esc(PW_TXT.again)}</label><input id="pw2" type="password" autocomplete="new-password">
<div class="row">${actionsHtml}</div></div>`;
}
function pwHtml() { return pwFormHtml(true); }

// The same check and call for both forms; the server gives the other refusals (wrong current password, too short, the same).
async function changePassword() {
  if (val("pw1") !== val("pw2")) throw { status: 0, data: { error: PW_TXT.differ } };
  await api("/api/auth/password", "POST", { old: val("pw0"), new: val("pw1") });
}

function overHtml() {
  if (!st.over.length) return "";
  return `<div class="warn" role="alert"><b>${esc(fmt(plural(st.over.length, OVER_TXT.titleOne, OVER_TXT.title), st.over.length))}</b>
<ul class="list-tight">${st.over.slice(0, 12).map(x => `<li>${esc(overLine(x))}</li>`).join("")}</ul>
Bestaande afspraken blijven staan; nieuwe boekingen op deze momenten worden geweigerd totdat de bezetting eronder zit.</div>`;
}

// Texts of the tab "Regels en capaciteit" for the booking window; the warnings come from the server.
const RULES_TXT = {
  keep: "Niet opslaan", go: "Toch opslaan",
  // The lead time.
  lead: "Minimale voorbereidingstijd (min.)",
  leadHint: "Minimale voorbereidingstijd: binnen zoveel minuten vóór het begin kan een tijd niet meer worden geboekt (0 tot 240). Bij 0 verdwijnen alleen tijden die al begonnen zijn. Dit geldt voor nieuwe boekingen en voor de nieuwe tijd bij verzetten, niet voor annuleren. Vooral van belang met Minimaal dagen vooruit op 0.",
  // The choices are the same as SchedulingOptions.StartSteps on the server.
  step: "Stap voor begintijden (min.)",
  steps: [5, 10, 15, 20, 30], stepDefault: 15,
  stepHint: "Stap voor begintijden: alle diensten beginnen op deze stap, vanaf de openingstijd. Kies de duur van een dienst plus de marge als veelvoud van de stap, dan blijft er geen tijd ongebruikt. Laat een pauze op de stap eindigen."
};

function rulesHtml() {
  if (!st.rules) return "";
  const o = st.rules.options;
  let h = `<h1>Regels en capaciteit</h1>` + overHtml() +
    (st.rules.windowWarning ? `<div class="warn" role="alert" id="r-window-warn">${esc(st.rules.windowWarning)}</div>` : "");
  h += `<div class="box"><div class="grid">` +
    field("Aantal plekken (1 tot 50)", "f-cap", `<input id="f-cap" type="number" min="1" max="50" value="${esc(o.capacity)}">`) +
    field("Marge tussen afspraken (min.)", "f-margin", `<input id="f-margin" type="number" min="0" max="60" value="${esc(o.marginMinutes)}">`) +
    field(esc(RULES_TXT.step), "f-step", `<select id="f-step" aria-describedby="f-step-hint">${RULES_TXT.steps.map(n =>
      `<option value="${esc(n)}"${n === (RULES_TXT.steps.includes(o.startStepMinutes) ? o.startStepMinutes : RULES_TXT.stepDefault) ? " selected" : ""}>${esc(n)}</option>`).join("")}</select>`) +
    field("Opening", "f-start-h", timeField({ id: "f-start", label: "Opening", value: o.openingStart })) +
    field("Sluiting", "f-end-h", timeField({ id: "f-end", label: "Sluiting", value: o.openingEnd })) +
    field("Minimaal dagen vooruit", "f-min", `<input id="f-min" type="number" min="0" max="14" value="${esc(o.minDaysAhead)}">`) +
    field(esc(RULES_TXT.lead), "f-lead", `<input id="f-lead" type="number" min="0" max="240" aria-describedby="f-lead-hint" value="${esc(o.leadTimeMinutes)}">`) +
    field("Maximaal weken vooruit", "f-max", `<input id="f-max" type="number" min="1" max="26" value="${esc(o.maxWeeksAhead)}">`) +
    field("Vasthoudtijd (min.)", "f-hold", `<input id="f-hold" type="number" min="1" max="60" value="${esc(o.holdMinutes)}">`) +
    `</div><p class="hint" id="f-step-hint">${esc(RULES_TXT.stepHint)}</p><p class="hint" id="f-lead-hint">${esc(RULES_TXT.leadHint)}</p></div>`;

  h += `<div class="box"><b>Pauzes</b>` + o.breaks.map((b, i) =>
    `<div class="row item-row" data-br>${timeField({ cls: "br-from", label: "Pauze van", value: b.from })} tot ${timeField({ cls: "br-to", label: "Pauze tot", value: b.to })}<button class="back" data-a="delbreak" data-v="${esc(i)}">Verwijderen</button></div>`).join("") +
    `<div class="row"><button class="btn sec" data-a="addbreak">Pauze toevoegen</button></div></div>`;

  h += `<div class="box"><b>Gesloten dagen</b> (feestdagen, studiedag, balie dicht)` + o.closedDates.map((d, i) =>
    `<div class="row item-row"><input class="cd" type="date" aria-label="Gesloten dag" value="${esc(d)}"><button class="back" data-a="delcd" data-v="${esc(i)}">Verwijderen</button></div>`).join("") +
    `<div class="row"><button class="btn sec" data-a="addcd">Dag toevoegen</button></div></div>`;

  const rowsHtml = st.rules.overrides.map((a, i) =>
    `<tr data-ov><td><input class="ov-date" type="date" aria-label="Datum" value="${esc(a.date)}"></td>
<td><select class="ov-wd" aria-label="Weekdag"><option value=""></option>${[1, 2, 3, 4, 5].map(n => `<option value="${esc(n)}" ${a.weekday === n ? "selected" : ""}>${WD[n]}</option>`).join("")}</select></td>
<td><input class="ov-vf" type="date" aria-label="Geldig van" value="${esc(a.validFrom)}"></td>
<td><input class="ov-vu" type="date" aria-label="Geldig tot" value="${esc(a.validUntil)}"></td>
<td>${timeField({ cls: "ov-from", label: "Van", value: a.from })}</td>
<td>${timeField({ cls: "ov-to", label: "Tot", value: a.to })}</td>
<td><input class="ov-places input-narrow" type="number" min="0" max="50" aria-label="Aantal plekken" value="${esc(a.places)}"></td>
<td><input class="ov-reason" aria-label="Reden" value="${esc(a.reason)}"></td>
<td><button class="back" data-a="delov" data-v="${esc(i)}" aria-label="Afwijking verwijderen">&#10005;</button></td></tr>`).join("");
  h += `<div class="box"><b>Afwijkend aantal plekken</b>
<p class="muted-small">Kies <b>een datum</b> (eenmalig) <b>of een weekdag</b> (terugkerend, eventueel binnen een periode). Laat Van/Tot leeg voor de hele dag; het eindtijdstip telt niet mee. Bijvoorbeeld: donderdag, 09:00 tot 12:30, 3 plekken. 0 plekken betekent dat de tafel dicht is. Bij overlap wint een afwijking voor een datum van een weekdag; daarna het laagste aantal.</p>
<div class="scroll"><table><thead><tr><th>Datum</th><th>Weekdag</th><th>Geldig van</th><th>Geldig tot</th><th>Van</th><th>Tot</th><th>Plekken</th><th>Reden</th><th></th></tr></thead><tbody>${rowsHtml}</tbody></table></div>
<div class="row"><button class="btn sec" data-a="addov">Afwijking toevoegen</button></div></div>`;
  // A short booking window (1 to 6 days): the server answered 409; "Niet opslaan" is the prominent button.
  h += st.rulesConfirm
    ? `<div class="warn" role="alert" id="r-confirm">${esc(st.rulesConfirm)}<div class="row"><button class="btn" data-a="rulescancel">${esc(RULES_TXT.keep)}</button><button class="btn sec" data-a="rulessaveconfirm">${esc(RULES_TXT.go)}</button></div></div>`
    : `<div class="row"><button class="btn" data-a="save">Opslaan</button></div>`;
  return h;
}

// ---------- data inventory ----------
// The content (also the headings) comes from the server (DataInventory in Core), the same source as the document
// docs/GEGEVENSOVERZICHT.md; only the name of the tab is here.
const PRIV_TXT = { tab: "Gegevensoverzicht" };

function privacyHtml() {
  const d = st.privacy;
  if (!d) return "";
  const hd = d.headings, cols = hd.settingColumns.split("|");
  const dlHtml = items => `<dl class="priv-dl">${items.map(x => `<dt>${esc(x.label)}</dt><dd>${esc(x.text)}</dd>`).join("")}</dl>`;
  const storage = p => p.storage.length ? p.storage.map(s => `${s.table} (${s.columns.join(", ")})`).join("; ") : hd.notInDatabase;
  const asOf = new Date().toLocaleString("nl-NL", { dateStyle: "long", timeStyle: "short", hourCycle: "h23" });
  return `<div class="privacy"><h1>${esc(d.title)}</h1><p class="lead">${esc(d.subtitle)}</p>${toolbarHtml([toolBtnHtml(`data-a="print"`, hd.print, true)])}<p class="muted">${esc(fmt(hd.asOf, asOf))} ${esc(hd.disclaimer)}</p>` +
    d.intro.map(x => `<p>${esc(x)}</p>`).join("") +
    `<section class="priv-block" aria-labelledby="priv-settings"><h2 id="priv-settings">${esc(hd.settingsPage)}</h2><p>${esc(d.retentionNote)}</p>
<div class="scroll"><table><thead><tr>${cols.map(c => `<th scope="col">${esc(c)}</th>`).join("")}</tr></thead><tbody>` +
    d.settings.map(r => `<tr><th scope="row">${esc(r.label)}</th><td>${esc(r.value)}</td><td>${esc(r.note)}</td></tr>`).join("") + `</tbody></table></div></section>
<h2>${esc(hd.processings)}</h2>` +
    d.processings.map((p, i) => `<section class="priv-proc" aria-labelledby="priv-${esc(p.id)}"><h3 id="priv-${esc(p.id)}">${esc(i + 1)}. ${esc(p.title)}</h3>` +
      dlHtml(p.items.concat([{ label: hd.storage, text: storage(p) }, { label: hd.basis, text: p.basis }])) + `</section>`).join("") +
    `<section class="priv-block" aria-labelledby="priv-nopd"><h2 id="priv-nopd">${esc(hd.noPersonalData)}</h2><ul>` +
    d.noPersonalData.map(x => `<li><b>${esc(x.storage.table)}</b> (${esc(x.storage.columns.join(", "))}): ${esc(x.reason)}</li>`).join("") + `</ul></section>
<section class="priv-block" aria-labelledby="priv-sec"><h2 id="priv-sec">${esc(hd.security)}</h2>${dlHtml(d.security.map(m => ({ label: m.name, text: m.text })))}</section>
<section class="priv-block" aria-labelledby="priv-org"><h2 id="priv-org">${esc(hd.organisation)}</h2><p>${esc(hd.organisationLead)}</p><ul>` +
    d.organisation.map(x => `<li>${esc(x)} <i>(${esc(hd.toFillIn)})</i></li>`).join("") + `</ul></section>
<section class="priv-block" aria-labelledby="priv-lim"><h2 id="priv-lim">${esc(hd.limitations)}</h2><p>${esc(hd.limitationsLead)}</p><ul>` +
    d.limitations.map(x => `<li>${esc(x)}</li>`).join("") + `</ul></section></div>`;
}

// ---------- the audit log ----------
// Admins only: all lines, newest first, 50 per page from the server, with filters on period, kind, who and a search
// text, and an export of exactly the same selection. Filters go in the body of a POST, never in the address.
const AUD_TXT = {
  title: "Auditlog",
  lead: "Wie deed wat en wanneer, nieuwste eerst. Standaard de laatste 30 dagen. Alleen lezen.",
  period: "Periode", modeDay: "Eén dag", modeRange: "Van – tot en met", modeAll: "Alles",
  date: "Datum", from: "Van", to: "Tot en met",
  kind: "Soort", kindAll: "Alle soorten", kindArea: "Alles in {0}",
  who: "Wie", whoAll: "Iedereen", whoText: "Naam bevat",
  search: "Zoeken in de tekst", searchHint: "Bevat de tekst (in wie, soort, details, gebruiker en afspraak), hoofdletters maken niet uit.",
  find: "Zoeken", exportCsv: "Exporteren naar CSV", exportXlsx: "Exporteren naar Excel", exportBusy: "Bestand wordt gemaakt…",
  exportHint: "De export bevat precies de regels van deze selectie (alle pagina's), met dezelfde kolommen, hooguit {0} regels. Het bestand bevat namen van beheerders en baliemedewerkers, gebruikersnamen en IP-adressen: bewaar het alleen zo lang als nodig. Elke export komt zelf in de auditlog.",
  appointmentHint: "De kolom Gebruiker noemt bij een regel over een gebruiker de gebruikersnaam (anders de naam) met het begin van de id, zolang de gebruiker bestaat. De kolom Afspraak noemt bij een regel over één afspraak de dienst, de datum en de tijd (zonder naam), en bij meer afspraken op één dag die dag met het aantal, zolang de afspraken bestaan.",
  exportDone: "Het bestand {0} is gemaakt.",
  count: "{0} regels", countOne: "1 regel", none: "Er zijn geen regels met deze filters.",
  pageOf: "Pagina {0} van {1}", previous: "Vorige", next: "Volgende"
};

function auDefault() { return { mode: "range", date: "", from: "", to: "", kind: "", who: "", whoText: "", search: "", page: 1 }; }

// The codes of the chosen kind: one kind, or every kind of an area ("area:<code>"), or none (all kinds).
function auKinds(code) {
  if (!code) return [];
  if (!code.startsWith("area:") || !st.au) return [code];
  const g = st.au.groups.find(x => x.code === code.slice(5));
  return g ? g.kinds.map(k => k.code) : [];
}

function auBody() {
  const f = st.auFilter;
  return { all: f.mode === "all", from: f.mode === "day" ? f.date : f.from, to: f.mode === "day" ? f.date : f.to,
    kinds: auKinds(f.kind), who: f.who, whoText: f.whoText, search: f.search, page: f.page };
}

async function loadAudit() {
  if (!st.auFilter) st.auFilter = auDefault();
  st.au = await api("/api/admin/auditlog/search", "POST", auBody());
  // The first time the server chose the period (the last 30 days): the fields show it.
  const f = st.auFilter;
  if (!f.from && st.au.from) { f.from = st.au.from; f.to = st.au.to; }
  if (!f.date) f.date = st.au.to || f.to;
}

function collectAudit() {
  if (!document.getElementById("au-search")) return;
  const f = st.auFilter;
  f.mode = (document.querySelector("input[name=au-mode]:checked") || {}).value || "range";
  f.date = val("au-date"); f.from = val("au-from"); f.to = val("au-to");
  f.kind = val("au-kind"); f.who = val("au-who"); f.whoText = val("au-whotext"); f.search = val("au-search");
}

function auditHtml() {
  const d = st.au, f = st.auFilter;
  if (!d || !f) return `<h1>${esc(AUD_TXT.title)}</h1>`;
  const radio = (v, label) => `<label class="check plain"><input type="radio" name="au-mode" value="${esc(v)}" ${f.mode === v ? "checked" : ""}> ${esc(label)}</label>`;
  const optHtml = (v, label) => `<option value="${esc(v)}"${f.kind === v ? " selected" : ""}>${esc(label)}</option>`;
  const kindsHtml = optHtml("", AUD_TXT.kindAll) + d.groups.map(g => `<optgroup label="${esc(g.label)}">` +
    (g.kinds.length > 1 ? optHtml("area:" + g.code, fmt(AUD_TXT.kindArea, g.label)) : "") + g.kinds.map(k => optHtml(k.code, k.label)).join("") + `</optgroup>`).join("");
  const whoHtml = `<option value="">${esc(AUD_TXT.whoAll)}</option>` + d.who.map(w => `<option value="${esc(w.code)}"${f.who === w.code ? " selected" : ""}>${esc(w.label)}</option>`).join("");
  // Only the date fields of the chosen period are on; the others keep their value.
  const off = on => on ? "" : " disabled";
  let h = `<h1>${esc(AUD_TXT.title)}</h1><p class="lead">${esc(AUD_TXT.lead)}</p>` + toolbarHtml([
    toolBtnHtml(`data-a="auexport" data-v="xlsx"${st.auBusy ? " disabled" : ""}`, st.auBusy ? AUD_TXT.exportBusy : AUD_TXT.exportXlsx, true),
    toolBtnHtml(`data-a="auexport" data-v="csv"${st.auBusy ? " disabled" : ""}`, st.auBusy ? AUD_TXT.exportBusy : AUD_TXT.exportCsv)]) + `
<div class="box"><fieldset class="day-filter"><legend>${esc(AUD_TXT.period)}</legend><div class="checks">${radio("day", AUD_TXT.modeDay)}${radio("range", AUD_TXT.modeRange)}${radio("all", AUD_TXT.modeAll)}</div>
<div class="grid">` + field(AUD_TXT.date, "au-date", `<input id="au-date" type="date" value="${esc(f.date)}"${off(f.mode === "day")}>`) +
    field(AUD_TXT.from, "au-from", `<input id="au-from" type="date" value="${esc(f.from)}"${off(f.mode === "range")}>`) +
    field(AUD_TXT.to, "au-to", `<input id="au-to" type="date" value="${esc(f.to)}"${off(f.mode === "range")}>`) + `</div></fieldset>
<div class="grid">` + field(AUD_TXT.kind, "au-kind", `<select id="au-kind">${kindsHtml}</select>`) +
    field(AUD_TXT.who, "au-who", `<select id="au-who">${whoHtml}</select>`) +
    field(AUD_TXT.whoText, "au-whotext", `<input id="au-whotext" maxlength="100" value="${esc(f.whoText)}">`) + `</div>
<div class="grid">` + field(AUD_TXT.search, "au-search", `<input id="au-search" maxlength="100" value="${esc(f.search)}" aria-describedby="au-search-help">`) + `</div>
<p id="au-search-help" class="hint">${esc(AUD_TXT.searchHint)}</p>
<div class="row"><button class="btn" data-a="ausearch">${esc(AUD_TXT.find)}</button></div>
<p class="hint">${esc(fmt(AUD_TXT.exportHint, d.maxExportRows.toLocaleString("nl-NL")))} ${esc(AUD_TXT.appointmentHint)}</p></div>`;
  h += `<h2 id="au-total">${esc(fmt(plural(d.total, AUD_TXT.countOne, AUD_TXT.count), d.total))}</h2>`;
  if (!d.rows.length) return h + `<div class="note" role="status">${esc(AUD_TXT.none)}</div>`;
  h += `<div class="scroll"><table id="au-table"><thead><tr>${d.columns.map(c => `<th>${esc(c)}</th>`).join("")}</tr></thead><tbody>` +
    d.rows.map(r => `<tr>${r.map((v, i) => `<td${i === 0 ? ` class="nowrap"` : ""}>${esc(v)}</td>`).join("")}</tr>`).join("") + `</tbody></table></div>`;
  h += `<div class="row"><button class="btn sec" data-a="aupage" data-v="-1" ${d.page <= 1 ? "disabled" : ""}>${esc(AUD_TXT.previous)}</button>
<span id="au-page">${esc(fmt(AUD_TXT.pageOf, d.page, d.pages))}</span>
<button class="btn sec" data-a="aupage" data-v="1" ${d.page >= d.pages ? "disabled" : ""}>${esc(AUD_TXT.next)}</button></div>`;
  return h;
}

async function exportAudit(format) {
  if (st.auBusy || !st.auFilter) return;
  st.auBusy = true; render();
  try {
    const f = await api("/api/admin/auditlog/export", "POST", { ...auBody(), format }, true);
    const url = URL.createObjectURL(f.blob), a = document.createElement("a");
    a.href = url; a.download = f.name; document.body.appendChild(a); a.click(); a.remove();
    setTimeout(() => URL.revokeObjectURL(url), 60000);
    st.ok = fmt(AUD_TXT.exportDone, f.name);
  } catch (e) {
    st.msg = e.data && e.data.message ? e.data.message : errText(e);
    if (e.status === 401) st.me = null;
  } finally { st.auBusy = false; }
}

function render() {
  document.getElementById("who").textContent = st.me ? `${st.me.name} (${ROLE_LABELS[st.me.role] || st.me.role})` : "";
  // Uitloggen stands in the header as soon as someone is signed in (not on the password screen, as before).
  document.getElementById("logout").hidden = !st.me || !!st.me.mustChangePassword;
  // Wachtwoord wijzigen only with a local session (an SSO user has no password in the app), whatever the role.
  document.getElementById("pw-open").hidden = !st.me || !!st.me.mustChangePassword || st.me.source === "sso";
  // The full width only with the menu; the screens without it (login, new password) keep the narrow page.
  app.classList.toggle("framed", !!st.me && !st.me.mustChangePassword);
  if (!st.me) { app.innerHTML = loginHtml(); return; }
  if (st.me.mustChangePassword) { app.innerHTML = pwHtml(); return; }
  const wide = st.tab === "services" || st.tab === "users" || st.tab === "campaigns";   // room for the list and the panel, and the table Deelnemers
  let h = `<div class="admin-layout"><div class="admin-side"><button type="button" class="btn sec menu-toggle" id="menu-toggle" aria-expanded="false" aria-controls="admin-nav">${esc(NAV_TXT.menu)}</button>${navHtml()}</div><div class="admin-content${wide ? " wide" : ""}">`;
  h += st.tab === "day" ? dayHtml() : st.tab === "reports" ? reportsHtml() : st.tab === "bookings" ? bookingsHtml() : st.tab === "rules" ? rulesHtml() : st.tab === "services" ? servicesHtml() : st.tab === "startPage" ? startPageHtml()
    : st.tab === "settings" ? settingsHtml() : st.tab === "calendar" ? calendarHtml() : st.tab === "users" ? usersHtml() : st.tab === "sso" ? ssoHtml() : st.tab === "topdesk" ? topdeskHtml() : st.tab === "campaigns" ? campaignsHtml() : st.tab === "privacy" ? privacyHtml()
    : st.tab === "password" ? pwFormHtml(false) : auditHtml();
  h += `</div></div>`;
  // html-safe: h is the frame above plus the *Html function of the page: data goes through esc(), the rest are ids, numbers or fixed texts.
  app.innerHTML = h;
  // On the page "Agenda en e-mail" the message stands in the chosen tab, near the buttons (calendarHtml); elsewhere
  // under the button that was clicked.
  if (st.tab !== "calendar") placeMessage();
  // Only the fields the screen checks itself are marked; a field code from the server is not built yet.
  for (const id of st.invalid || []) { const el = document.getElementById(id); if (el) { el.setAttribute("aria-invalid", "true"); if (document.getElementById("page-msg")) el.setAttribute("aria-describedby", ((el.getAttribute("aria-describedby") || "") + " page-msg").trim()); } }
  if (st.tab === "services" && st.edit) updatePreview();
  if (st.tab === "startPage") updateAnnouncementPreview();
  mountEditor();
  // A question that needs an answer (impact message): the safe button gets the focus.
  const ask = document.querySelector("[data-focus]");
  if (ask) ask.focus();
  const near = document.getElementById("c-msg") || document.getElementById("c-test-outcome");
  if (near && !near.closest("[hidden]")) near.scrollIntoView({ block: "center" });
  initToolbars();
  // The focus after opening or closing a panel, unless a question asks for it.
  if (st.focus) { const el = document.querySelector(st.focus); st.focus = null; if (el && !ask) el.focus(); }
  // A refusal after an action: the focus on the message, so it cannot be missed. Every message of a block is
  // emptied at the start of an action, so a message that is there now is the answer to this one.
  if (st.focusMsg) {
    st.focusMsg = false;
    const m = [...app.querySelectorAll("[data-msg][role=alert]")].find(x => !x.closest("[hidden]"));
    if (m && !ask) m.focus();
  }
  // After a dialog (BE3): the focus back to the button that was clicked, unless a message or a question has it.
  if (st.dialogBack) {
    st.dialogBack = false;
    if (!document.activeElement || document.activeElement === document.body) { const b = originButton(); if (b) b.focus(); }
  }
  // What the service panel looked like when it opened: Escape closes it only without changes.
  if (st.tab === "services" && st.edit && st.svcSnap == null) { collectSvc(); st.svcSnap = JSON.stringify(st.edit); }
}

// ---------- appointments of a day ----------
// For desk staff and admins: the appointments of one day, read fresh from the server every time, and a PDF of the
// same day and filter (made again from the current data at every click, never kept on the server).

// Texts of the tab "Afspraken". The server has its own list for the PDF (ReportTexts).
const DAY_TXT = {
  title: "Afspraken",
  lead: "Alle afspraken van één dag, van vroeg naar laat. Geannuleerde afspraken staan er niet in; wat de balie heeft geannuleerd, staat onderaan. Per gebruiker alleen naam en organisatie.",
  date: "Datum", today: "Vandaag", tomorrow: "Morgen", nextWorkday: "Volgende werkdag",
  services: "Diensten", servicesHint: "Geen vinkje: alle diensten.",
  pdf: "PDF maken", pdfBusy: "PDF wordt gemaakt…",
  pdfHint: "De PDF wordt bij elke klik opnieuw gemaakt uit de actuele afspraken en niet op de server bewaard.",
  pdfDone: "De PDF {0} is gemaakt.",
  // The PDF of this day by e-mail to one address, also for a closed day or a day without appointments.
  mailTitle: "Nu mailen", mailAddress: "E-mailadres", mail: "Nu mailen", mailBusy: "Bezig met versturen…",
  mailHint: "Stuurt de PDF van deze dag (alle diensten) als bijlage vanuit de balie-postbus naar één intern adres binnen de toegestane ontvangstdomeinen. Ook voor een gesloten dag of een dag zonder afspraken: de e-mail zegt dan dat er niets is.",
  cols: ["Tijd", "Naam", "Organisatie", "Dienst", "Status", "Aanwezigheid"],
  // The assets stored with the appointment; the column only when an appointment of the day has assets.
  colAssets: "Middelen",
  status: { Booked: "Geboekt", Attended: "Verschenen", NoShow: "Niet verschenen", Unregistered: "Niet geregistreerd" },
  // Attendance: the buttons of a row come from the server; Booked means "Terugzetten" (clear the registration).
  action: { Attended: "Verschenen", NoShow: "Niet verschenen", Booked: "Terugzetten" },
  actionLabel: "{0}: {1}, {2}",
  notStarted: "Vanaf het begin van de afspraak",
  saved: "{0} ({1}) staat nu op {2}.",
  all: "Alles verschenen",
  allConfirm: "{0} afspraken die zijn begonnen en nog op Geboekt staan, op Verschenen zetten?",
  allConfirmOne: "1 afspraak die is begonnen en nog op Geboekt staat, op Verschenen zetten?",
  allNone: "Er zijn op deze dag (nog) geen begonnen afspraken met de status Geboekt.",
  allDone: "{0} afspraken staan nu op Verschenen.", allDoneOne: "1 afspraak staat nu op Verschenen.",
  inviteAsk: "Opnieuw uitnodigen?\n\n{0} krijgt een e-mail vanuit de balie-postbus met een link om een nieuwe afspraak te maken. Dat kan per afspraak maar één keer.",
  invite: "Opnieuw uitnodigen", inviteRetry: "Opnieuw proberen", inviteLabel: "{0}: {1}, {2}",
  inviteState: { Pending: "Uitnodiging wacht op versturen", Sent: "Uitgenodigd op {0}", Failed: "Uitnodiging mislukt: {0}", Skipped: "Uitnodiging niet verstuurd: {0}" },
  // Cancelling by the desk: until the start, with a reason that the colleague reads in the mail.
  cancel: "Annuleren", cancelLabel: "Afspraak van {0} om {1} annuleren",
  cancelAll: "Alle afspraken van deze dag annuleren",
  cancelAllNone: "Er zijn op deze dag geen afspraken (meer) die nog niet zijn begonnen en op Geboekt staan.",
  cancelAsk: "Je annuleert de afspraak van {0} voor {1} op {2} om {3}.",
  cancelAllAsk: "Je annuleert {0} afspraken van {1} die nog niet zijn begonnen en op Geboekt staan:",
  cancelAllAskOne: "Je annuleert 1 afspraak van {1} die nog niet is begonnen en op Geboekt staat:",
  cancelAllFiltered: "Alleen de afspraken van de gekozen diensten; de andere blijven staan.",
  cancelMailOne: "De gebruiker krijgt een afzegging in de agenda en een e-mail met de reden.",
  cancelMailMany: "De gebruikers krijgen een afzegging in de agenda en een e-mail met de reden.",
  cancelFinal: "Dit kan niet worden teruggedraaid. De gebruiker kan daarna zelf een nieuwe afspraak maken.",
  // The field of the reason follows whether a mail goes: the reason stays required either way.
  reasonLabel: "Reden (de gebruiker leest deze in de e-mail)",
  reasonHint: "Geen namen of persoonsgegevens; hooguit {0} tekens.",
  reasonEmpty: "Vul een reden in; de gebruiker leest die in de e-mail.",
  reasonLabelOff: "Reden (alleen zichtbaar voor de balie; de e-mail staat uit)",
  reasonLabelNoMail: "Reden (alleen zichtbaar voor de balie; e-mail versturen is niet ingesteld)",
  reasonHintNoMail: "De reden staat bij de afspraak op deze pagina. Geen namen of persoonsgegevens; hooguit {0} tekens.",
  reasonEmptyNoMail: "Vul een reden in; die staat bij de afspraak op deze pagina.",
  reasonClosed: "De balie is op deze dag gesloten.",
  reasonLong: "De reden mag maximaal {0} tekens hebben.",
  cancelledTitle: "Geannuleerd door de balie ({0})",
  cancelledLead: "Deze afspraken van deze dag zijn door de balie geannuleerd; ze staan niet meer in de lijst hierboven en niet in de PDF.",
  cancelledCols: ["Tijd", "Naam", "Organisatie", "Dienst", "Reden", "E-mail aan de gebruiker"],
  cancelMail: { Pending: "E-mail wacht op versturen", Sent: "E-mail verstuurd op {0}", Failed: "E-mail mislukt: {0}", Skipped: "Geen e-mail. {0}" },
  cancelRetry: "Opnieuw proberen", cancelRetryLabel: "E-mail aan {0} opnieuw proberen",
  unrecorded: "Er staan {0} afspraken van eerdere dagen zonder registratie (Geboekt of Niet geregistreerd).",
  unrecordedOne: "Er staat 1 afspraak van een eerdere dag zonder registratie (Geboekt of Niet geregistreerd).",
  unrecordedHint: "Kies een dag om de aanwezigheid alsnog vast te leggen.",
  unrecordedDay: "{0}: {1}",
  mark: { Waiting: "nog niet in de agenda", Failed: "niet in de agenda: versturen mislukt" },
  empty: "Er zijn geen afspraken op deze dag.",
  closed: "De balie is gesloten: {0}.", closedNoReason: "De balie is gesloten.",
  count: "{0} afspraken", countOne: "1 afspraak",
  perService: "{0}: {1}"
};

async function loadDay(date) {
  const query = p => "/api/desk/day?" + new URLSearchParams(p);
  const p = {};
  if (date) p.date = date;
  if (st.dayFilter.length) p.services = st.dayFilter.join(",");
  try { st.day = await api(query(p)); }
  catch (e) {
    // A chosen service that does not exist on that day (no longer active, no appointments): start again with all.
    if (!(e.status === 400 && e.data && e.data.error === "BadServices")) throw e;
    st.dayFilter = []; delete p.services; st.day = await api(query(p));
  }
}

function dayHtml() {
  const d = st.day;
  if (!d) return `<h1>${esc(DAY_TXT.title)}</h1>`;
  const checksHtml = d.services.map(s => `<label class="check plain"><input type="checkbox" class="day-svc" value="${esc(s.id)}" ${st.dayFilter.includes(s.id) ? "checked" : ""}> ${esc(s.label)}</label>`).join("");
  // The toolbar: the quick dates, the PDF and Alles verschenen (only with appointments on the screen).
  let h = `<h1>${esc(DAY_TXT.title)}</h1><p class="lead">${esc(DAY_TXT.lead)}</p>` + toolbarHtml([
    toolBtnHtml(`data-a="dayquick" data-v="today"`, DAY_TXT.today), toolBtnHtml(`data-a="dayquick" data-v="tomorrow"`, DAY_TXT.tomorrow),
    toolBtnHtml(`data-a="dayquick" data-v="nextWorkday"`, DAY_TXT.nextWorkday),
    toolBtnHtml(`data-a="daypdf"${st.dayBusy ? " disabled" : ""}`, st.dayBusy ? DAY_TXT.pdfBusy : DAY_TXT.pdf, true),
    d.empty ? "" : toolBtnHtml(`data-a="attall" id="d-all"`, DAY_TXT.all),
    d.entries.some(e => e.canCancel) ? toolBtnHtml(`data-a="daycancelall" id="d-cancelall"`, DAY_TXT.cancelAll) : ""]) + `
<div class="box"><div class="grid">` +
    field(DAY_TXT.date, "d-date", `<input id="d-date" type="date" value="${esc(d.date)}">`) + `</div>
<fieldset class="day-filter"><legend>${esc(DAY_TXT.services)}</legend><p class="hint">${esc(DAY_TXT.servicesHint)}</p><div class="checks check-cols">${checksHtml}</div></fieldset>
<p class="hint">${esc(DAY_TXT.pdfHint)}</p>
<details class="day-mail"${st.dayMailOpen ? " open" : ""}><summary>${esc(DAY_TXT.mailTitle)}</summary><div class="grid">` +
    field(DAY_TXT.mailAddress, "d-mail", `<input id="d-mail" type="email" maxlength="254" value="${esc(st.dayMail || "")}" aria-describedby="d-mail-help">`) +
    `</div><p class="hint" id="d-mail-help">${esc(DAY_TXT.mailHint)}</p>
<div class="row"><button class="btn sec" data-a="daymail" ${st.dayMailBusy ? "disabled" : ""}>${esc(st.dayMailBusy ? DAY_TXT.mailBusy : DAY_TXT.mail)}</button></div></details></div>`;

  // FO 8.1: earlier days with appointments without a registration (no mail, only this line).
  const u = d.unrecorded;
  if (u && u.total > 0)
    h += `<div class="warn" role="status" id="d-unrecorded">${esc(fmt(plural(u.total, DAY_TXT.unrecordedOne, DAY_TXT.unrecorded), u.total))}
<p class="hint">${esc(DAY_TXT.unrecordedHint)}</p><div class="row">${u.days.map(x =>
      `<button class="btn sec" data-a="daygo" data-v="${esc(x.date)}">${esc(fmt(DAY_TXT.unrecordedDay, x.label, x.count))}</button>`).join("")}</div></div>`;

  const n = d.entries.length;
  h += `<h2>${esc(d.label)}: ${esc(fmt(plural(n, DAY_TXT.countOne, DAY_TXT.count), n))}</h2>`;
  // Older than a year (or nearly) the fixed note of the server; outside the year never "no appointments".
  if (d.retentionNote) h += `<div class="note" role="status" id="d-retention">${esc(d.retentionNote)}</div>`;
  if (!d.outsideRetention) {
    if (d.closed) h += `<div class="warn" role="status">${esc(d.closedReason ? fmt(DAY_TXT.closed, d.closedReason.replace(/\.$/, "")) : DAY_TXT.closedNoReason)}</div>`;
    else if (d.empty) h += `<div class="note" role="status">${esc(DAY_TXT.empty)}</div>`;
  }
  if (!d.empty) {
    h += `<p class="muted-small">${d.shown.map(s => esc(fmt(DAY_TXT.perService, s.label, fmt(plural(s.count, DAY_TXT.countOne, DAY_TXT.count), s.count)))).join(" · ")}</p>`;
    if (d.inviteNote) h += `<p class="hint" id="d-invite-note">${esc(d.inviteNote)}</p>`;
    if (d.cancelNote && d.entries.some(e => e.canCancel)) h += `<p class="hint" id="d-cancel-note">${esc(d.cancelNote)}</p>`;
    const withAssets = d.entries.some(x => x.assets);
    const cols = withAssets ? [...DAY_TXT.cols.slice(0, 4), DAY_TXT.colAssets, ...DAY_TXT.cols.slice(4)] : DAY_TXT.cols;
    h += `<div class="scroll"><table id="day-table"><thead><tr>${cols.map(c => `<th>${esc(c)}</th>`).join("")}</tr></thead><tbody>` +
      d.entries.map(x => `<tr data-id="${esc(x.id)}"><td class="nowrap">${esc(x.time)}</td><td class="day-name">${esc(x.name)}</td><td class="day-name">${esc(x.organization)}</td><td>${esc(x.service)}</td>` +
        (withAssets ? `<td class="day-name day-assets">${esc(x.assets || "")}</td>` : "") + `<td class="day-status">${esc(DAY_TXT.status[x.status] || x.status)}` +
        (DAY_TXT.mark[x.mark] ? `<br><span class="muted-small day-mark">${esc(DAY_TXT.mark[x.mark])}</span>` : "") + `</td><td>${attendanceCellHtml(x, d)}</td></tr>`).join("") +
      `</tbody></table></div>`;
  }
  return h + cancelledHtml(d);
}

// The appointments of this day that the desk cancelled, with the reason and the state of the mail.
function cancelledHtml(d) {
  const c = d.cancelled || [];
  if (!c.length) return "";
  const mailHtml = x => esc(fmt(DAY_TXT.cancelMail[x.mail.state] || x.mail.state, x.mail.state === "Sent" ? x.mail.sent || "" : x.mail.reason || ""))
    + (x.canRetry ? `<div class="row"><button class="btn sec" data-a="daycancelretry" data-v="${esc(x.id)}" aria-label="${esc(fmt(DAY_TXT.cancelRetryLabel, x.name))}">${esc(DAY_TXT.cancelRetry)}</button></div>` : "");
  return `<h2 id="d-cancelled-title">${esc(fmt(DAY_TXT.cancelledTitle, c.length))}</h2><p class="hint">${esc(DAY_TXT.cancelledLead)}</p>
<div class="scroll"><table id="day-cancelled" aria-labelledby="d-cancelled-title"><thead><tr>${DAY_TXT.cancelledCols.map(t => `<th>${esc(t)}</th>`).join("")}</tr></thead><tbody>` +
    c.map(x => `<tr data-id="${esc(x.id)}"><td class="nowrap">${esc(x.time)}</td><td class="day-name">${esc(x.name)}</td><td class="day-name">${esc(x.organization)}</td><td>${esc(x.service)}</td><td>${esc(x.reason)}</td><td class="day-cancel-mail">${mailHtml(x)}</td></tr>`).join("") +
    `</tbody></table></div>`;
}

// The cell with the attendance buttons of one row, and the state of an invitation.
function attendanceCellHtml(x, d) {
  const label = a => fmt(DAY_TXT.actionLabel, DAY_TXT.action[a], x.name, x.time);
  let h = x.actions.length
    ? `<div class="row day-att">${x.actions.map(a => `<button class="btn sec" data-a="att" data-v="${esc(x.id)}|${esc(a)}" aria-label="${esc(label(a))}">${esc(DAY_TXT.action[a])}</button>`).join("")}</div>`
    : x.status === "Booked" ? `<span class="muted-small">${esc(DAY_TXT.notStarted)}</span>` : "";
  if (x.canCancel)
    h += `<div class="row day-cancel"><button class="btn sec" data-a="daycancel" data-v="${esc(x.id)}" aria-label="${esc(fmt(DAY_TXT.cancelLabel, x.name, x.time.split(" ")[0]))}">${esc(DAY_TXT.cancel)}</button></div>`;
  if (x.invite) {
    const s = DAY_TXT.inviteState[x.invite.state] || x.invite.state;
    h += `<span class="muted-small day-invite">${esc(fmt(s, x.invite.state === "Sent" ? x.invite.sent || "" : x.invite.reason || ""))}</span>`;
    if (x.invite.canRetry && d.invitePossible)
      h += `<div class="row"><button class="btn sec" data-a="invite" data-v="${esc(x.id)}" aria-label="${esc(fmt(DAY_TXT.inviteLabel, DAY_TXT.inviteRetry, x.name, x.time))}">${esc(DAY_TXT.inviteRetry)}</button></div>`;
  } else if (x.canInvite && d.invitePossible)
    h += `<div class="row"><button class="btn sec" data-a="invite" data-v="${esc(x.id)}" aria-label="${esc(fmt(DAY_TXT.inviteLabel, DAY_TXT.invite, x.name, x.time))}">${esc(DAY_TXT.invite)}</button></div>`;
  return h;
}

// One row: the server checks the status and the transition; after Niet verschenen the question "Opnieuw uitnodigen?".
async function dayAttend(v) {
  const [id, status] = v.split("|");
  const x = st.day.entries.find(e => e.id === id);
  const r = await api("/api/desk/attendance", "POST", { id, status });
  st.ok = fmt(DAY_TXT.saved, x ? x.name : "", x ? x.time : "", DAY_TXT.status[r.status] || r.status);
  await loadDay(st.day.date);
  const now = st.day.entries.find(e => e.id === id);
  if (r.status === "NoShow" && now && now.canInvite && st.day.invitePossible && await askConfirm({ title: DLG_TXT.inviteTitle, text: paras(fmt(DAY_TXT.inviteAsk, now.name)), ok: DLG_TXT.inviteOk, cancel: DLG_TXT.inviteNo }))
    await dayInvite(id);
}

// "Alles verschenen": the rows of this screen that may still change; the server takes only the started Booked ones.
async function dayAll() {
  const ids = st.day.entries.filter(e => e.status === "Booked" && e.actions.includes("Attended")).map(e => e.id);
  if (!ids.length) { st.ok = DAY_TXT.allNone; return; }
  if (!await askConfirm({ title: DLG_TXT.allTitle, text: [fmt(plural(ids.length, DAY_TXT.allConfirmOne, DAY_TXT.allConfirm), ids.length)], ok: DLG_TXT.allOk })) return;
  const r = await api("/api/desk/attendance/all", "POST", { ids });
  st.ok = fmt(plural(r.changed, DAY_TXT.allDoneOne, DAY_TXT.allDone), r.changed);
  await loadDay(st.day.date);
}

// The question with the reason: the dialog of the app with a field; a missing or too long reason stays
// in the dialog. Resolves to the reason, or null for Niet annuleren (also Escape).
async function askCancelReason(o) {
  const d = st.day, max = d.maxReason || 200, mail = d.cancelMail !== false;
  const label = mail ? DAY_TXT.reasonLabel : d.cancelNoMail === "Off" ? DAY_TXT.reasonLabelOff : DAY_TXT.reasonLabelNoMail;
  const hint = fmt(mail ? DAY_TXT.reasonHint : DAY_TXT.reasonHintNoMail, max), empty = mail ? DAY_TXT.reasonEmpty : DAY_TXT.reasonEmptyNoMail;
  const r = await Dialog.ask({ title: o.title, text: o.text, list: o.list, after: o.after, danger: true,
    buttons: [{ id: "yes", text: o.ok, danger: true }, { id: "no", text: DLG_TXT.cancelNo }], safe: "no",
    input: { label, hint, value: o.value || "", maxLength: max,
      check: v => !v ? empty : v.length > max ? fmt(DAY_TXT.reasonLong, max) : "" } });
  st.dialogBack = true;
  return r.button === "yes" ? r.value : null;
}
const cancelMailText = (d, many) => d.cancelMail ? (many ? DAY_TXT.cancelMailMany : DAY_TXT.cancelMailOne) : d.cancelNote;
// A refusal of the server: its own Dutch message (the reason, the status), under the button.
async function cancelCall(path, body) {
  try { return await api(path, "POST", body); }
  catch (e) { if (e.data && e.data.message) { st.msg = e.data.message; return null; } throw e; }
}

async function dayCancel(id) {
  const d = st.day, x = d.entries.find(e => e.id === id);
  if (!x) return;
  const reason = await askCancelReason({ title: DLG_TXT.cancelTitle, ok: DLG_TXT.cancelOk, value: d.closed ? DAY_TXT.reasonClosed : "",
    text: [fmt(DAY_TXT.cancelAsk, x.name, x.service, d.label, x.time.split(" ")[0]), cancelMailText(d, false), DAY_TXT.cancelFinal] });
  if (reason == null) return;
  const r = await cancelCall("/api/desk/cancel", { id, reason });
  if (!r) return;
  st.ok = r.message;
  await loadDay(d.date);
}

// "Alle afspraken van deze dag annuleren": the rows of this screen that may be cancelled; one reason for all.
async function dayCancelAll() {
  const d = st.day, rows = d.entries.filter(e => e.canCancel);
  if (!rows.length) { st.ok = DAY_TXT.cancelAllNone; return; }
  const n = rows.length;
  const reason = await askCancelReason({ title: fmt(DLG_TXT.cancelAllTitle, d.label), ok: fmt(plural(n, DLG_TXT.cancelAllOkOne, DLG_TXT.cancelAllOk), n),
    value: d.closed ? DAY_TXT.reasonClosed : "",
    text: [fmt(plural(n, DAY_TXT.cancelAllAskOne, DAY_TXT.cancelAllAsk), n, d.label)],
    list: rows.map(e => `${e.time.split(" ")[0]} · ${e.service} · ${e.name}`),
    after: [...(d.filtered ? [DAY_TXT.cancelAllFiltered] : []), cancelMailText(d, n !== 1), DAY_TXT.cancelFinal] });
  if (reason == null) return;
  const r = await cancelCall("/api/desk/cancel/all", { ids: rows.map(e => e.id), reason });
  if (!r) return;
  st.ok = r.message;
  await loadDay(d.date);
}

async function dayCancelRetry(id) {
  const r = await cancelCall("/api/desk/cancel/retry", { id });
  if (r) st.ok = r.message;
  await loadDay(st.day.date);
}

async function dayInvite(id) {
  st.ok = (await api("/api/desk/invite", "POST", { id })).message;
  await loadDay(st.day.date);
}

function collectDayFilter() {
  const boxes = document.querySelectorAll(".day-svc");
  if (boxes.length) st.dayFilter = [...boxes].filter(b => b.checked).map(b => +b.value);
}

async function dayPdf() {
  if (st.dayBusy || !st.day) return;
  st.dayBusy = true; render();
  try {
    const f = await api("/api/desk/day/pdf", "POST", { date: st.day.date, services: st.dayFilter }, true);
    const url = URL.createObjectURL(f.blob), a = document.createElement("a");
    a.href = url; a.download = f.name; document.body.appendChild(a); a.click(); a.remove();
    setTimeout(() => URL.revokeObjectURL(url), 60000);
    st.ok = fmt(DAY_TXT.pdfDone, f.name);
    // The overview shows the same moment as the PDF.
    await loadDay(st.day.date);
  } catch (e) {
    st.msg = e.data && e.data.message ? e.data.message : errText(e);
    if (e.status === 401) st.me = null;
  } finally { st.dayBusy = false; }
}

// ---------- extra reports (FO 8.3) ----------
// For desk staff and admins: four PDF reports, made again from the current data at every click and never kept on the
// server. Only PDFs; the screen holds the choice of the period.

// Texts of the tab "Rapporten". The server has its own list for the PDFs (PeriodReportTexts).
const REP_TXT = {
  title: "Rapporten",
  lead: "Rapporten als PDF, bij elke klik opnieuw gemaakt uit de actuele afspraken en niet op de server bewaard. Per gebruiker alleen naam en organisatie. Elk rapport komt in de auditlog, zonder namen.",
  pdf: "PDF maken", busy: "PDF wordt gemaakt…", done: "De PDF {0} is gemaakt.",
  from: "Van", to: "Tot en met",
  // The week picker: no date field, but buttons and the chosen week written out.
  weekPick: "Week", weekPrev: "Vorige week", weekNext: "Volgende week", weekThis: "Deze week",
  weekPrevLabel: "Vorige week kiezen", weekNextLabel: "Volgende week kiezen", weekThisLabel: "De huidige week kiezen",
  // {0} = ISO week number, {1} = Monday, {2} = Friday; the same as PeriodReportTexts.WeekLabel on the server (a screen test compares them).
  weekLabel: "Week {0}: {1} t/m {2}",
  period: "Periode: {0} tot en met {1}", periodMissing: "Vul bij Van en bij Tot en met een datum in.",
  periodReversed: "De datum bij Tot en met ligt vóór de datum bij Van. Kies een einddatum op of na de begindatum.",
  // Only where the limit applies; the message about a reached limit comes from the server, with the real numbers.
  rowsHint: "Een rapport bevat ten hoogste {0} regels.",
  weekTitle: "Weekoverzicht", weekLead: "Maandag tot en met vrijdag: per dag het aantal afspraken per dienst en de bezetting in procenten. Een dag met een afwijkend aantal plekken noemt dat met de reden; een gesloten dag staat als gesloten.",
  progressTitle: "Bezetting en voortgang", progressLead: "Per dienst het aantal afspraken in de periode naar status: gereserveerd, voorbij maar nog niet geregistreerd, verschenen, niet verschenen, niet geregistreerd, geannuleerd door de gebruiker, geannuleerd door de balie en verzet (een verzette afspraak telt niet als annulering), met een totaal. Standaard van de eerste tot en met de laatste afspraak.",
  noShowTitle: "Niet verschenen", noShowLead: "De afspraken met de status Niet verschenen, met het aantal keer per persoon, of er al een uitnodiging is verstuurd en of de persoon sindsdien een nieuwe afspraak heeft. Alleen ter informatie, om opnieuw uit te nodigen.",
  conflictTitle: "Conflicten", conflictLead: "Geboekte afspraken die nog moeten komen en niet meer passen bij de regels: op een gesloten dag, in een pauze, buiten de openingstijden of met meer afspraken dan plekken. Blokkades in de agenda van de balie staan er (nog) niet in."
};

// ---- dates of the tab Rapporten: "yyyy-MM-dd" strings, counted in UTC so no time zone or summer time shifts a day ----
const repDate = s => { const [y, m, d] = String(s).split("-").map(Number); return new Date(Date.UTC(y, m - 1, d)); };
const repIso = dt => dt.toISOString().slice(0, 10);
const repFmt = (dt, o) => new Intl.DateTimeFormat("nl-NL", { timeZone: "UTC", ...o }).format(dt);
const repLong = dt => repFmt(dt, { weekday: "long", day: "numeric", month: "long", year: "numeric" });
function repValid(s) { if (!/^\d{4}-\d{2}-\d{2}$/.test(s || "")) return false; const dt = repDate(s); return !isNaN(dt) && repIso(dt) === s; }

// The Monday of the week of a date, and the ISO 8601 week number (the week with the first Thursday is week 1).
function repMonday(s) { const dt = repDate(s); dt.setUTCDate(dt.getUTCDate() - (dt.getUTCDay() + 6) % 7); return repIso(dt); }
function repIsoWeek(s) {
  const dt = repDate(s);
  dt.setUTCDate(dt.getUTCDate() + 3 - (dt.getUTCDay() + 6) % 7);   // the Thursday of that week decides the year
  const jan4 = new Date(Date.UTC(dt.getUTCFullYear(), 0, 4));
  return 1 + Math.round(((dt - jan4) / 86400000 - 3 + (jan4.getUTCDay() + 6) % 7) / 7);
}
function repShiftWeek(s, weeks) { const dt = repDate(repMonday(s)); dt.setUTCDate(dt.getUTCDate() + 7 * weeks); return repIso(dt); }

// "Week 46: maandag 9 t/m vrijdag 13 november 2026": the Monday short when month and year are the same as the Friday.
function repWeekLabel(monday) {
  const mo = repDate(monday), fr = repDate(monday); fr.setUTCDate(fr.getUTCDate() + 4);
  const first = mo.getUTCFullYear() !== fr.getUTCFullYear() ? repLong(mo)
    : mo.getUTCMonth() !== fr.getUTCMonth() ? repFmt(mo, { weekday: "long", day: "numeric", month: "long" })
    : repFmt(mo, { weekday: "long", day: "numeric" });
  return fmt(REP_TXT.weekLabel, repIsoWeek(monday), first, repLong(fr));
}

// The line under the dates of a period: the period written out, or what is wrong with it (nothing is sent then).
function repPeriod(from, to) {
  if (!repValid(from) || !repValid(to)) return { ok: false, text: REP_TXT.periodMissing };
  if (to < from) return { ok: false, text: REP_TXT.periodReversed };
  return { ok: true, text: fmt(REP_TXT.period, repLong(repDate(from)), repLong(repDate(to))) };
}

async function loadReports() {
  st.rep = await api("/api/desk/reports");
  if (!st.repDraft) st.repDraft = { week: st.rep.week, progressFrom: st.rep.progressFrom, progressTo: st.rep.progressTo, noShowFrom: st.rep.noShowFrom, noShowTo: st.rep.noShowTo };
}

function collectReports() {
  if (!st.repDraft || !document.getElementById("rep-week-label")) return;
  for (const k of Object.keys(st.repDraft)) { const el = document.getElementById("rep-" + k); if (el) st.repDraft[k] = el.value; }
}

function reportsHtml() {
  const d = st.repDraft;
  if (!st.rep || !d) return `<h1>${esc(REP_TXT.title)}</h1>`;
  const dateHtml = (k, labelHtml) => field(labelHtml, "rep-" + k, `<input id="rep-${esc(k)}" type="date" value="${esc(d[k])}">`);
  const btnHtml = kind => `<div class="row"><button class="btn" data-a="reppdf" data-v="${esc(kind)}" id="rep-btn-${esc(kind)}" ${st.repBusy ? "disabled" : ""}>${esc(st.repBusy === kind ? REP_TXT.busy : REP_TXT.pdf)}</button></div>`;
  const rowsHtml = `<p class="hint">${esc(fmt(REP_TXT.rowsHint, Number(st.rep.maxRows).toLocaleString("nl-NL")))}</p>`;
  const blockHtml = (id, title, lead, fieldsHtml, kind, extraHtml = "") => `<div class="box" id="rep-${esc(id)}-box"><h2>${esc(title)}</h2><p class="hint">${esc(lead)}</p>${fieldsHtml}${extraHtml}${btnHtml(kind)}</div>`;
  // The line with the period, read by a screen reader when it changes (aria-live).
  const periodHtml = (id, from, to) => {
    const p = repPeriod(d[from], d[to]);
    return `<div class="grid">${dateHtml(from, REP_TXT.from)}${dateHtml(to, REP_TXT.to)}</div><p class="${p.ok ? "hint" : "warn"} rep-period" id="rep-${esc(id)}-period" aria-live="polite">${esc(p.text)}</p>`;
  };
  // The week picker: Vorige week, Deze week, Volgende week, and the chosen week written out (aria-live).
  const weekHtml = `<div class="row rep-weeknav" role="group" aria-label="${esc(REP_TXT.weekPick)}">` +
    `<button class="btn sec" type="button" id="rep-week-prev" data-repweek="-1" aria-label="${esc(REP_TXT.weekPrevLabel)}">‹ ${esc(REP_TXT.weekPrev)}</button>` +
    `<button class="btn sec" type="button" id="rep-week-this" data-repweek="0" aria-label="${esc(REP_TXT.weekThisLabel)}">${esc(REP_TXT.weekThis)}</button>` +
    `<button class="btn sec" type="button" id="rep-week-next" data-repweek="1" aria-label="${esc(REP_TXT.weekNextLabel)}">${esc(REP_TXT.weekNext)} ›</button></div>` +
    `<p class="rep-week" id="rep-week-label" aria-live="polite"><b>${esc(repWeekLabel(d.week))}</b></p>`;
  return `<h1>${esc(REP_TXT.title)}</h1><p class="lead">${esc(REP_TXT.lead)}</p>` +
    blockHtml("week", REP_TXT.weekTitle, REP_TXT.weekLead, weekHtml, "week") +
    blockHtml("progress", REP_TXT.progressTitle, REP_TXT.progressLead, periodHtml("progress", "progressFrom", "progressTo"), "progress") +
    blockHtml("noshow", REP_TXT.noShowTitle, REP_TXT.noShowLead, periodHtml("noshow", "noShowFrom", "noShowTo"), "noshow", rowsHtml) +
    blockHtml("conflicts", REP_TXT.conflictTitle, REP_TXT.conflictLead, "", "conflicts", rowsHtml);
}

// The week picker changes only the week and its line, without drawing the page again, so the focus stays on the button.
document.addEventListener("click", e => {
  const b = e.target.closest && e.target.closest("[data-repweek]");
  if (!b || !st.repDraft || !st.rep) return;
  const n = +b.dataset.repweek;
  st.repDraft.week = n === 0 ? st.rep.week : repShiftWeek(st.repDraft.week, n);
  const label = document.getElementById("rep-week-label");
  if (label) label.innerHTML = `<b>${esc(repWeekLabel(st.repDraft.week))}</b>`;
});
// A date of a period: the line with the period follows at once (and says when "tot en met" is before "van").
document.addEventListener("input", e => {
  const m = /^rep-(progress|noShow)(From|To)$/.exec(e.target.id || "");
  if (!m || !st.repDraft) return;
  st.repDraft[m[1] + m[2]] = e.target.value;
  const id = m[1] === "progress" ? "progress" : "noshow", el = document.getElementById(`rep-${id}-period`);
  const p = repPeriod(st.repDraft[m[1] + "From"], st.repDraft[m[1] + "To"]);
  if (el) { el.textContent = p.text; el.className = (p.ok ? "hint" : "warn") + " rep-period"; }
});

// Downloads a file answer of the server (a PDF) under the name the server gave.
function downloadBlob(f) {
  const url = URL.createObjectURL(f.blob), a = document.createElement("a");
  a.href = url; a.download = f.name; document.body.appendChild(a); a.click(); a.remove();
  setTimeout(() => URL.revokeObjectURL(url), 60000);
}

async function reportPdf(kind) {
  if (st.repBusy || !st.repDraft) return;
  const d = st.repDraft;
  const body = kind === "week" ? { date: d.week } : kind === "progress" ? { from: d.progressFrom, to: d.progressTo }
    : kind === "noshow" ? { from: d.noShowFrom, to: d.noShowTo } : {};
  // A period that is not right: the same sentence as under the dates, and nothing is sent.
  if (kind === "progress" || kind === "noshow") {
    const p = repPeriod(body.from, body.to);
    if (!p.ok) { st.msg = p.text; st.invalid = kind === "progress" ? ["rep-progressFrom", "rep-progressTo"] : ["rep-noShowFrom", "rep-noShowTo"]; return; }
  }
  st.repBusy = kind; render();
  try {
    const f = await api("/api/desk/reports/" + kind, "POST", body, true);
    downloadBlob(f);
    st.ok = fmt(REP_TXT.done, f.name);
  } catch (e) {
    st.msg = e.data && e.data.message ? e.data.message : errText(e);
    if (e.status === 401) st.me = null;
  } finally { st.repBusy = ""; }
}

// "Nu mailen": the server makes the PDF of this day and sends it to the one address.
async function dayMail() {
  if (st.dayMailBusy || !st.day) return;
  st.dayMail = val("d-mail"); st.dayMailOpen = true;
  st.dayMailBusy = true; render();
  try { st.ok = (await api("/api/desk/day/mail", "POST", { date: st.day.date, address: st.dayMail })).message; }
  catch (e) {
    st.msg = e.data && e.data.message ? e.data.message : errText(e);
    if (e.status === 401) st.me = null;
  } finally { st.dayMailBusy = false; }
}

// ---------- bookings over any period (part) ----------
// Admins only: search and filter over all days, 50 rows per page from the server, and a CSV export of exactly the same
// selection (all pages). Search text and filters go in the body of a POST, never in the address. Read only.

// Texts of the tab "Overzicht en export". Column names and status texts come from the server (the same as the export).
const BKG_TXT = {
  title: "Overzicht en export",
  lead: "Alle afspraken over een dag, een periode of alles, met filters. Alleen lezen; voor de balie van één dag is er de pagina Afspraken.",
  period: "Periode", modeDay: "Eén dag", modeRange: "Van – tot en met", modeAll: "Alle afspraken",
  date: "Datum", from: "Van", to: "Tot en met",
  services: "Diensten", statuses: "Status", noneMeansAll: "Geen vinkje: alle.",
  search: "Zoeken op naam, e-mailadres of gebruikersnaam", searchHint: "Bevat de tekst, hoofdletters maken niet uit.",
  find: "Zoeken", exportCsv: "Exporteren naar CSV", exportXlsx: "Exporteren naar Excel", exportBusy: "Bestand wordt gemaakt…",
  exportHint: "De export bevat precies de afspraken van deze selectie (alle pagina's), met dezelfde kolommen. Het bestand bevat persoonsgegevens: bewaar het alleen zo lang als nodig en gooi het daarna weg. De gebruikersnaam is alleen gevuld als de claim voor de gebruikersnaam is ingesteld (pagina SSO, tabblad Claims), het e-mailadres alleen als het adres bekend is. De kolom 'Geannuleerd door' zegt bij een geannuleerde afspraak wie annuleerde: Gebruiker, Balie, of Verzet (de gebruiker koos een andere tijd). De kolom 'Keer niet verschenen' telt de afspraken van die persoon met de status Niet verschenen (alleen ter informatie, zonder gevolgen). Het Excel-bestand opent direct, met echte datums en tijden; de CSV opent in Excel met Gegevens, Uit tekst/CSV, scheidingsteken puntkomma.",
  exportDone: "Het bestand {0} is gemaakt.",
  count: "{0} afspraken", countOne: "1 afspraak", none: "Er zijn geen afspraken met deze filters.",
  pageOf: "Pagina {0} van {1}", previous: "Vorige", next: "Volgende"
};

function bkIso(d) { return d.getFullYear() + "-" + pad2(d.getMonth() + 1) + "-" + pad2(d.getDate()); }
function bkPlusDays(iso, days) { const p = iso.split("-"); return bkIso(new Date(+p[0], +p[1] - 1, +p[2] + days)); }

// The first time: from today for 9 weeks (the booking window), all services and statuses.
function bkDefault() { const t = bkIso(new Date()); return { mode: "range", date: t, from: t, to: bkPlusDays(t, 63), services: [], statuses: [], search: "", page: 1 }; }

function bkBody() {
  const f = st.bkFilter;
  return { all: f.mode === "all", from: f.mode === "day" ? f.date : f.from, to: f.mode === "day" ? f.date : f.to,
    services: f.services, statuses: f.statuses, search: f.search, page: f.page };
}

async function loadBookings() {
  if (!st.bkFilter) st.bkFilter = bkDefault();
  st.bk = await api("/api/admin/bookings/search", "POST", bkBody());
}

function collectBookings() {
  if (!document.getElementById("bk-search")) return;
  const f = st.bkFilter, checked = cls => [...document.querySelectorAll(cls)].filter(b => b.checked).map(b => b.value);
  f.mode = (document.querySelector("input[name=bk-mode]:checked") || {}).value || "range";
  f.date = val("bk-date"); f.from = val("bk-from"); f.to = val("bk-to");
  f.services = checked(".bk-svc").map(Number); f.statuses = checked(".bk-st"); f.search = val("bk-search");
}

function bookingsHtml() {
  const d = st.bk, f = st.bkFilter;
  if (!d || !f) return `<h1>${esc(BKG_TXT.title)}</h1>`;
  const radio = (v, label) => `<label class="check plain"><input type="radio" name="bk-mode" value="${esc(v)}" ${f.mode === v ? "checked" : ""}> ${esc(label)}</label>`;
  const svcHtml = d.services.map(s => `<label class="check plain"><input type="checkbox" class="bk-svc" value="${esc(s.id)}" ${f.services.includes(s.id) ? "checked" : ""}> ${esc(s.label)}</label>`).join("");
  const stsHtml = d.statuses.map(s => `<label class="check plain"><input type="checkbox" class="bk-st" value="${esc(s.code)}" ${f.statuses.includes(s.code) ? "checked" : ""}> ${esc(s.label)}</label>`).join("");
  // Only the date fields of the chosen period are on; the others keep their value.
  const off = (on) => on ? "" : " disabled";
  let h = `<h1>${esc(BKG_TXT.title)}</h1><p class="lead">${esc(BKG_TXT.lead)}</p>` + toolbarHtml([
    toolBtnHtml(`data-a="bkexport" data-v="xlsx"${st.bkBusy ? " disabled" : ""}`, st.bkBusy ? BKG_TXT.exportBusy : BKG_TXT.exportXlsx, true),
    toolBtnHtml(`data-a="bkexport" data-v="csv"${st.bkBusy ? " disabled" : ""}`, st.bkBusy ? BKG_TXT.exportBusy : BKG_TXT.exportCsv)]) + `
<div class="box"><fieldset class="day-filter"><legend>${esc(BKG_TXT.period)}</legend><div class="checks">${radio("day", BKG_TXT.modeDay)}${radio("range", BKG_TXT.modeRange)}${radio("all", BKG_TXT.modeAll)}</div>
<div class="grid">` + field(BKG_TXT.date, "bk-date", `<input id="bk-date" type="date" value="${esc(f.date)}"${off(f.mode === "day")}>`) +
    field(BKG_TXT.from, "bk-from", `<input id="bk-from" type="date" value="${esc(f.from)}"${off(f.mode === "range")}>`) +
    field(BKG_TXT.to, "bk-to", `<input id="bk-to" type="date" value="${esc(f.to)}"${off(f.mode === "range")}>`) + `</div></fieldset>
<fieldset class="day-filter"><legend>${esc(BKG_TXT.services)}</legend><p class="hint">${esc(BKG_TXT.noneMeansAll)}</p><div class="checks check-cols">${svcHtml}</div></fieldset>
<fieldset class="day-filter"><legend>${esc(BKG_TXT.statuses)}</legend><p class="hint">${esc(BKG_TXT.noneMeansAll)}</p><div class="checks check-cols">${stsHtml}</div></fieldset>
<div class="grid">` + field(BKG_TXT.search, "bk-search", `<input id="bk-search" maxlength="100" value="${esc(f.search)}" aria-describedby="bk-search-help">`) + `</div>
<p id="bk-search-help" class="hint">${esc(BKG_TXT.searchHint)}</p>
<div class="row"><button class="btn" data-a="bksearch">${esc(BKG_TXT.find)}</button></div>
<p class="hint">${esc(BKG_TXT.exportHint)}</p></div>`;
  h += `<h2 id="bk-total">${esc(fmt(plural(d.total, BKG_TXT.countOne, BKG_TXT.count), d.total))}</h2>`;
  if (!d.rows.length) return h + `<div class="note" role="status">${esc(BKG_TXT.none)}</div>`;
  h += `<div class="scroll"><table id="bk-table"><thead><tr>${d.columns.map(c => `<th>${esc(c)}</th>`).join("")}</tr></thead><tbody>` +
    d.rows.map(r => `<tr>${r.map((v, i) => `<td${i < 2 ? ` class="nowrap"` : ""}>${esc(v)}</td>`).join("")}</tr>`).join("") + `</tbody></table></div>`;
  h += `<div class="row"><button class="btn sec" data-a="bkpage" data-v="-1" ${d.page <= 1 ? "disabled" : ""}>${esc(BKG_TXT.previous)}</button>
<span id="bk-page">${esc(fmt(BKG_TXT.pageOf, d.page, d.pages))}</span>
<button class="btn sec" data-a="bkpage" data-v="1" ${d.page >= d.pages ? "disabled" : ""}>${esc(BKG_TXT.next)}</button></div>`;
  return h;
}

async function exportBookings(format) {
  if (st.bkBusy || !st.bkFilter) return;
  st.bkBusy = true; render();
  try {
    const f = await api("/api/admin/bookings/export", "POST", { ...bkBody(), format }, true);
    const url = URL.createObjectURL(f.blob), a = document.createElement("a");
    a.href = url; a.download = f.name; document.body.appendChild(a); a.click(); a.remove();
    setTimeout(() => URL.revokeObjectURL(url), 60000);
    st.ok = fmt(BKG_TXT.exportDone, f.name);
  } catch (e) {
    st.msg = e.data && e.data.message ? e.data.message : errText(e);
    if (e.status === 401) st.me = null;
  } finally { st.bkBusy = false; }
}


// ---------- settings ----------
// The server validates everything again. If new IP ranges exclude the admin's own address, it answers 409
// and this screen asks for explicit confirmation.

// Texts of the Settings tab (one place).
const SETTINGS_TXT = {
  // The ranges also limit the rights of SSO admins and desk staff (UserSession), not ordinary users.
  rangesLabel: "Toegestane IP-adressen en ranges voor lokaal inloggen en beheer (één per regel)",
  rangesScope: "Geldt voor lokaal inloggen en voor de beheerrechten van SSO-gebruikers (beheerder en baliemedewerker); gewone gebruikers die een afspraak maken worden niet beperkt.",
  noRestrictionWarning: "Let op: er is geen IP-beperking ingesteld. Lokaal inloggen is nu vanaf elk adres mogelijk. Stel de IP-range van het beheernetwerk in voordat de applicatie in gebruik wordt genomen.",
  noRestrictionNote: "Er is nu geen IP-beperking: lokaal inloggen kan vanaf elk adres. Stel bij voorkeur alleen de adressen van de beheerwerkplekken in.",
  versionTitle: "Versie",
  versionApp: "DeskSlot",
  versionCommit: "commit",
  versionRuntime: ".NET-runtime",
  versionUnknown: "onbekend",
  versionHint: "Uit de geïnstalleerde bestanden. Noem deze versie bij een melding of een update.",
  // The web address of the app, moved here from the page Agenda en e-mail.
  appUrl: "Webadres van de app",
  appUrlHelp: "Het adres achter de link in de afspraak en de e-mails, bijvoorbeeld {0}. Gebruik hetzelfde adres als in de redirect-URI bij de SSO-aanbieder (één vaste hostnaam). Leeg = de zin met de link valt weg."
};

// The version of this build and the running .NET runtime (only on this tab, so only for admins).
function versionHtml() {
  const v = (st.settings && st.settings.version) || {};
  const commitHtml = v.commit ? ` <span class="hint" title="${esc(v.commit)}">(${esc(SETTINGS_TXT.versionCommit)} ${esc(v.commit.slice(0, 7))})</span>` : "";
  return `<div class="box" id="i-version"><b>${esc(SETTINGS_TXT.versionTitle)}</b>
<dl class="priv-dl"><dt>${esc(SETTINGS_TXT.versionApp)}</dt><dd id="i-version-app">${esc(v.app || SETTINGS_TXT.versionUnknown)}${commitHtml}</dd>
<dt>${esc(SETTINGS_TXT.versionRuntime)}</dt><dd id="i-version-runtime">${esc(v.runtime || SETTINGS_TXT.versionUnknown)}</dd></dl>
<p class="hint">${esc(SETTINGS_TXT.versionHint)}</p></div>`;
}

async function loadSettings() {
  st.settings = await api("/api/admin/settings");
  st.settingsDraft = { localLogin: st.settings.localLogin, ipRanges: st.settings.ipRanges.join("\n"), organizationName: st.settings.organizationName, timeZone: st.settings.timeZone, appUrl: st.settings.appUrl || "" };
  st.settingsWarning = null;
  // The block loads apart: if it fails, the rest of the tab still works and the block says why.
  st.bkp = null; st.bkpDraft = null; st.bkpLoadError = null; st.bkpResult = null;
  try { setBackup(await api("/api/admin/backup")); }
  catch (e) { if (e.status === 401) throw e; st.bkpLoadError = bkpErr(e); }
  st.ret = null; st.retDraft = null; st.retPreview = null; st.retLoadError = null; st.retResult = null;
  try { st.logo = await api("/api/admin/logo"); } catch (e) { if (e.status === 401) throw e; st.logo = null; }
  try { setRetention(await api("/api/admin/retention")); }
  catch (e) { if (e.status === 401) throw e; st.retLoadError = bkpErr(e); }
}

function settingsHtml() {
  if (!st.settings) return "";
  const s = st.settings, d = st.settingsDraft;
  const zonesHtml = s.timeZones.map(z => `<option value="${esc(z.id)}" ${z.id === d.timeZone ? "selected" : ""}>${esc(z.name)}</option>`).join("");
  // Above the tabs: the warnings about the state of the installation, visible on every tab.
  const b = st.bkp;
  const topHtml = `<h1>Instellingen</h1><p class="lead">Wijzigingen gelden direct, zonder herstart, en komen in de auditlog.</p>` +
    (s.warnNoRestriction ? `<div class="warn" role="alert" id="i-ranges-warn">${esc(SETTINGS_TXT.noRestrictionWarning)}</div>` : "") +
    (b && b.warnOff ? `<div class="warn" role="alert" id="b-warn">${esc(BKP_TXT.warnOff)}</div>` : b && b.warnOld ? `<div class="warn" role="alert" id="b-warn">${esc(BKP_TXT.warnOld)}</div>` : "");
  let h = `<div id="settings-form">
<div class="box"><b>Inloggen</b>
<label class="check plain"><input id="i-local" type="checkbox" ${d.localLogin ? "checked" : ""} ${s.canDisableLocalLogin ? "" : "disabled"} aria-describedby="i-local-help"> Lokale login (noodtoegang): <b>${d.localLogin ? "staat aan" : "staat uit"}</b></label>
<p id="i-local-help" class="hint">${s.canDisableLocalLogin ? "" : "Uitzetten kan nu niet: er is nog geen andere manier waarop beheerders kunnen inloggen. Dat kan pas als inloggen met ADFS voor beheerders is ingesteld (latere stap)."}</p>
<label for="i-ranges">${esc(SETTINGS_TXT.rangesLabel)}</label>
<textarea id="i-ranges" rows="5" spellcheck="false" aria-describedby="i-ranges-help">${esc(d.ipRanges)}</textarea>
<p id="i-ranges-help" class="hint">${esc(SETTINGS_TXT.rangesScope)} Een los adres (bijv. 192.0.2.10) of een CIDR-range (bijv. 192.0.2.0/24). <b>0.0.0.0</b> of leeg betekent: geen beperking. Maximaal ${esc(s.maxRanges)} regels. De controle geldt bij het inloggen én bij elke actie in het beheer.</p>
<p>Je bent nu verbonden vanaf <b>${esc(s.clientIp || "onbekend")}</b>. Met de opgeslagen instellingen: <b>${s.clientIpAllowed ? "toegestaan" : "niet toegestaan"}</b>.</p>
${!s.warnNoRestriction && s.noRestriction ? `<div class="note">${esc(SETTINGS_TXT.noRestrictionNote)}</div>` : ""}
</div>
<div class="box"><b>Algemeen</b><div class="grid">` +
    field("Organisatienaam", "i-name", `<input id="i-name" maxlength="${esc(s.maxNameLength)}" value="${esc(d.organizationName)}" aria-describedby="i-name-help">`) +
    field("Tijdzone", "i-tz", `<select id="i-tz">${zonesHtml}</select>`) +
    `</div><p id="i-name-help" class="hint">De organisatienaam staat in de koptekst en de titel van de pagina's voor gebruikers en beheerders (platte tekst, maximaal ${esc(s.maxNameLength)} tekens).</p>
<div class="grid">` + field(SETTINGS_TXT.appUrl, "i-appurl", `<input id="i-appurl" class="input-wide" maxlength="${esc(s.appUrlMax)}" spellcheck="false" value="${esc(d.appUrl)}" aria-describedby="i-appurl-help">`) + `</div>
<p id="i-appurl-help" class="hint">${esc(fmt(SETTINGS_TXT.appUrlHelp, s.appUrlExample))}</p>
${s.appUrlEmpty ? `<div class="note" role="status" id="i-appurl-empty">${esc(s.appUrlEmpty)}</div>` : ""}
${s.appUrlWarning ? `<div class="warn" role="status" id="i-appurl-warn">${esc(s.appUrlWarning)}</div>` : ""}
<div class="warn" id="i-tz-warn" ${d.timeZone === s.timeZone ? "hidden" : ""}><b>Let op bij een andere tijdzone.</b> Bestaande afspraken staan in de database in UTC; hun moment verandert niet, maar ze worden in de nieuwe tijdzone getoond (dus mogelijk met een andere klokketijd). De tijdsloten worden voortaan in de nieuwe tijdzone berekend en verschuiven daardoor.</div>
</div></div>`;

  if (st.settingsWarning) {
    h += `<div class="warn" role="alert"><b>Let op: hiermee sluit je jezelf buiten.</b>
<p>Je bent verbonden vanaf <b>${esc(st.settingsWarning.clientIp || "onbekend")}</b>. Dat adres valt buiten de nieuwe IP-ranges. Na opslaan vervalt je sessie direct en kun je vanaf dit adres niet meer lokaal inloggen; ook met SSO heb je vanaf dit adres dan geen beheerrechten.</p>
<p>Herstellen kan dan alleen nog op de server met het noodcommando <code>--reset-ip-restriction</code> (zie de handleiding installatie, kopje Meest voorkomende fouten).</p>
<label class="check"><input id="i-confirm" type="checkbox"> Ik begrijp dit en wil toch opslaan</label>
<div class="row"><button class="btn" data-a="settingscancelwarning">Niet opslaan</button><button class="btn sec" data-a="settingssaveconfirm">Toch opslaan</button></div></div>`;
  } else {
    h += `<div class="row"><button class="btn" data-a="settingssave">Opslaan</button></div>`;
  }
  return topHtml + tabsHtml("settings") + panelHtml("settings", "general", h + versionHtml()) + panelHtml("settings", "logo", logoHtml())
    + panelHtml("settings", "backup", backupHtml()) + panelHtml("settings", "retention", retentionHtml());
}

// ---------- logo of the PDFs ----------
// The logo of the organisation in the PDFs (not in the mails). Stored in the database, so also in the
// back-ups. The server checks the type on the content and the size; the file goes as base64 in the JSON body.
const LOGO_TXT = {
  title: "Logo in de PDF's",
  lead: "Een logo van de organisatie, rechtsboven op elke pagina van de PDF-rapporten (Afspraken per dag en de rapporten op de pagina Rapporten). Niet in de e-mails. Zonder logo veranderen de PDF's niet.",
  fit: "Geschikt: een PNG of JPEG van hooguit {0} KB, liefst breder dan hoog (bijvoorbeeld 600 × 150 pixels), met een witte of doorzichtige achtergrond. SVG wordt niet ondersteund. Het logo wordt verkleind tot hooguit 4 × 1,1 cm, met dezelfde verhouding.",
  file: "Bestand", none: "Er is geen logo ingesteld.",
  current: "Huidig logo: {0}, {1} KB, {2} × {3} pixels.", alt: "Het huidige logo",
  save: "Logo opslaan", replace: "Logo vervangen", remove: "Logo verwijderen", busy: "Bezig…",
  chooseFile: "Kies eerst een bestand.",
  saved: "Het logo is opgeslagen. Het staat vanaf nu op elke nieuwe PDF.", removed: "Het logo is verwijderd.",
  removeConfirm: "Het logo verwijderen? De PDF's hebben daarna geen logo meer."
};

function logoHtml() {
  const l = st.logo;
  if (!l) return "";
  const kb = n => Math.max(1, Math.ceil(n / 1024));
  return `<div class="box" id="logo-form"><h2>${esc(LOGO_TXT.title)}</h2><p class="hint">${esc(LOGO_TXT.lead)}</p>
<p class="hint" id="lg-fit">${esc(fmt(LOGO_TXT.fit, l.maxKb))}</p>` +
    (l.present ? `<p id="lg-current">${esc(fmt(LOGO_TXT.current, l.type, kb(l.size), l.width, l.height))}</p><p><img class="logo-preview" src="/api/admin/logo/image?v=${esc(l.size)}-${esc(l.width)}" alt="${esc(LOGO_TXT.alt)}"></p>`
      : `<p id="lg-current">${esc(LOGO_TXT.none)}</p>`) +
    `<div class="grid">` + field(LOGO_TXT.file, "lg-file", `<input id="lg-file" type="file" accept="image/png,image/jpeg" aria-describedby="lg-fit">`) + `</div>
<div class="row"><button class="btn" data-a="logosave" ${st.logoBusy ? "disabled" : ""}>${esc(st.logoBusy ? LOGO_TXT.busy : l.present ? LOGO_TXT.replace : LOGO_TXT.save)}</button>` +
    (l.present ? `<button class="btn sec" data-a="logoremove" ${st.logoBusy ? "disabled" : ""}>${esc(LOGO_TXT.remove)}</button>` : "") + `</div></div>`;
}

// Reads the chosen file as base64 (without the "data:...;base64," part).
function readFileBase64(file) {
  return new Promise((resolve, reject) => {
    const r = new FileReader();
    r.onload = () => resolve(String(r.result).replace(/^data:[^,]*,/, ""));
    r.onerror = () => reject(r.error);
    r.readAsDataURL(file);
  });
}

async function saveLogo() {
  const input = document.getElementById("lg-file");
  const file = input && input.files && input.files[0];
  if (!file) { st.msg = LOGO_TXT.chooseFile; st.invalid = ["lg-file"]; return; }
  st.logoBusy = true;
  try {
    st.logo = await api("/api/admin/logo", "POST", { data: await readFileBase64(file) });
    st.ok = LOGO_TXT.saved;
  } catch (e) {
    st.msg = e.data && e.data.message ? e.data.message : errText(e);
    if (e.status === 401) st.me = null;
  } finally { st.logoBusy = false; }
}

async function removeLogo() {
  if (!await askConfirm({ title: DLG_TXT.logoTitle, text: [LOGO_TXT.removeConfirm], ok: DLG_TXT.logoOk })) return;
  st.logo = await api("/api/admin/logo/remove", "POST", {});
  st.ok = LOGO_TXT.removed;
}

function collectSettings() {
  if (!st.settingsDraft || !document.getElementById("settings-form")) return;
  st.settingsDraft.localLogin = document.getElementById("i-local").checked;
  st.settingsDraft.ipRanges = val("i-ranges");
  st.settingsDraft.organizationName = val("i-name");
  st.settingsDraft.timeZone = val("i-tz");
  st.settingsDraft.appUrl = val("i-appurl");
}

async function saveSettings(confirmExclusion) {
  const d = st.settingsDraft;
  const body = { localLogin: d.localLogin, ipRanges: d.ipRanges.split("\n"), organizationName: d.organizationName, timeZone: d.timeZone, appUrl: d.appUrl, confirmSelfExclusion: confirmExclusion };
  try {
    const r = await api("/api/admin/settings", "PUT", body);
    Org.refresh();
    if (confirmExclusion) {
      // the own address is now outside the ranges: the server ends the session on the next request
      st.me = null; st.settings = null; st.settingsWarning = null;
      st.msg = "De instellingen zijn opgeslagen. Je eigen adres valt nu buiten de IP-ranges, dus je bent uitgelogd. Herstellen kan op de server met het noodcommando --reset-ip-restriction (zie de handleiding installatie, kopje Meest voorkomende fouten).";
      return;
    }
    await loadSettings();
    st.ok = r.changes === "geen wijzigingen" ? "Er was niets gewijzigd." : "De instellingen zijn opgeslagen en gelden direct.";
  } catch (e) {
    if (e.status === 409 && e.data && e.data.error === "ExcludesSelf") { st.settingsWarning = { clientIp: e.data.clientIp }; return; }
    throw e;
  }
}

// ---------- backup ----------
// The daily backup of the database, with its own save button. The server validates again, makes the backup and
// cleans up; there is no download (a copy holds all personal data).

const BKP_TXT = {
  title: "Back-up",
  lead: "Elke dag een gecontroleerde kopie van de database in de map backup naast de database. Oude kopieën worden daarna automatisch opgeruimd. Wijzigingen gelden direct en komen in de auditlog.",
  enabled: "Dagelijkse back-up aan",
  time: "Tijdstip (tijdzone van de app)",
  daily: "Bewaartermijn dagelijkse back-ups (dagen, {0} tot {1})",
  copies: "Bewaartermijn kopieën vóór migratie en update (dagen, {0} tot {1})",
  help: "Opgeruimd worden alleen bestanden met precies de naam app-daily-…, app-before-migration-… of app-before-update-… (met de datum en tijd in de naam); de leeftijd volgt uit de datum in de naam. Andere bestanden in de map blijven altijd staan, en de nieuwste dagelijkse back-up wordt nooit verwijderd. De map keys en de serverback-up van de organisatie vallen erbuiten (zie de installatiehandleiding).",
  noDownload: "Een back-up is niet te downloaden via het beheer: een kopie bevat alle persoonsgegevens.",
  lastOk: "Laatste back-up: {0}, geslaagd ({1}).",
  lastFailed: "Laatste poging: {0}, mislukt. {1}",
  retry: "De app probeert het automatisch opnieuw om {0} (herhaalpoging {1} van {2}).",
  retryHelp: "Mislukt een geplande back-up, dan probeert de app het tot {0} keer opnieuw, met een uur ertussen, nooit tegelijk met een andere back-up. Pas als ook dat niet lukt, komt er een regel “back-up mislukt” in de auditlog (hooguit één per dag).",
  lastSuccess: "Laatste geslaagde back-up: {0}.",
  never: "Er is nog geen back-up gemaakt.",
  next: "Volgende geplande back-up: {0}.",
  off: "De dagelijkse back-up staat uit.",
  warnOld: "Let op: er is al meer dan 36 uur geen geslaagde back-up. Controleer de reden hieronder of maak er nu een.",
  warnOff: "Let op: de dagelijkse back-up staat uit. Zet hem aan, of zorg dat de database op een andere manier wordt gekopieerd.",
  save: "Opslaan",
  run: "Nu back-up maken",
  runBusy: "Bezig met de back-up…",
  saved: "De instellingen van de back-up zijn opgeslagen en gelden direct.",
  nothing: "Er was niets gewijzigd.",
  madeNone: "De back-up is gemaakt: {0}. Er waren geen oude kopieën om op te ruimen.",
  madeOne: "De back-up is gemaakt: {0}. 1 oude kopie is opgeruimd.",
  made: "De back-up is gemaakt: {0}. {1} oude kopieën zijn opgeruimd.",
  madeNote: "De back-up is gemaakt: {0}. {1}",
  failed: "De back-up is mislukt. {0}",
  serverError: "Er ging iets mis op de server. De oorzaak staat in het logboek van de server (Logboeken › Toepassing).",
  loadFailed: "Het tabblad Back-up kon niet worden geladen. {0}",
  listTitle: "Back-ups in de map (de nieuwste {0})",
  listEmpty: "Er staan nog geen back-ups in de map.",
  colName: "Bestand", colKind: "Soort", colDate: "Datum", colSize: "Grootte",
  kinds: { Daily: "Dagelijks", BeforeMigration: "Vóór een migratie", BeforeUpdate: "Vóór een update" },
  sizeKb: "{0} kB", sizeMb: "{0} MB"
};
const BKP_LIST_COUNT = 10;

function setBackup(b) {
  st.bkp = b;
  st.bkpDraft = { enabled: b.enabled, time: b.time, dailyRetentionDays: b.dailyRetentionDays, copyRetentionDays: b.copyRetentionDays };
}

// An error answer of the backup API: always the message of the server when there is one (400 errors, 409, 422, 500),
// otherwise the general text for the status (403, 429, or a 500 without a body).
function bkpErr(e) {
  const d = e.data;
  if (d && d.errors) return d.errors.join(" ");
  if (d && d.message) return d.message;
  if (e.status >= 500 && !(d && MSG[d.error])) return BKP_TXT.serverError;
  return errText(e);
}

// Sizes in the notation of the page language.
// The waiting retry of a failed automatic backup, as a sentence after the reason (empty when none is waiting).
function bkpRetry(b) {
  return b && b.retryAt ? " " + fmt(BKP_TXT.retry, b.retryAt, b.retriesDone + 1, b.maxRetries) : "";
}

function bkpSize(bytes) {
  const nf = new Intl.NumberFormat(document.documentElement.lang || undefined, { maximumFractionDigits: 1 });
  return bytes >= 1024 * 1024 ? fmt(BKP_TXT.sizeMb, nf.format(bytes / (1024 * 1024))) : fmt(BKP_TXT.sizeKb, nf.format(Math.max(1, Math.round(bytes / 1024))));
}

function backupHtml() {
  const b = st.bkp, d = st.bkpDraft;
  if (!b) return st.bkpLoadError ? `<div class="box"><h2>${esc(BKP_TXT.title)}</h2><div class="warn" role="alert">${esc(fmt(BKP_TXT.loadFailed, st.bkpLoadError))}</div></div>` : "";
  const last = !b.lastAttempt ? BKP_TXT.never
    : b.lastOk ? fmt(BKP_TXT.lastOk, b.lastAttempt, b.lastFile || "")
    : fmt(BKP_TXT.lastFailed, b.lastAttempt, b.lastReason || "") + bkpRetry(b) + (b.lastSuccess ? " " + fmt(BKP_TXT.lastSuccess, b.lastSuccess) : "");
  const rowsHtml = b.files.map(f => `<tr><td>${esc(f.name)}</td><td>${esc(BKP_TXT.kinds[f.kind] || f.kind)}</td><td>${esc(f.date)}</td><td>${esc(bkpSize(f.size))}</td></tr>`).join("");
  const r = st.bkpResult;
  return `<div class="box" id="backup-form"><h2>${esc(BKP_TXT.title)}</h2><p class="hint">${esc(BKP_TXT.lead)}</p>
<p>${esc(last)} ${esc(b.enabled ? fmt(BKP_TXT.next, b.next) : BKP_TXT.off)}</p>
<label class="check plain"><input id="b-enabled" type="checkbox" ${d.enabled ? "checked" : ""}> ${esc(BKP_TXT.enabled)}</label>
<div class="grid">` +
    field(esc(BKP_TXT.time), "b-time-h", timeField({ id: "b-time", label: BKP_TXT.time, value: d.time })) +
    field(esc(fmt(BKP_TXT.daily, b.limits.minDaily, b.limits.maxDaily)), "b-daily", `<input id="b-daily" type="number" min="${esc(b.limits.minDaily)}" max="${esc(b.limits.maxDaily)}" value="${esc(d.dailyRetentionDays)}">`) +
    field(esc(fmt(BKP_TXT.copies, b.limits.minCopies, b.limits.maxCopies)), "b-copies", `<input id="b-copies" type="number" min="${esc(b.limits.minCopies)}" max="${esc(b.limits.maxCopies)}" value="${esc(d.copyRetentionDays)}">`) +
    `</div><p class="hint">${esc(BKP_TXT.help)}</p><p class="hint">${esc(fmt(BKP_TXT.retryHelp, b.maxRetries))}</p><p class="hint">${esc(BKP_TXT.noDownload)}</p>
<div class="row"><button class="btn" data-a="backupsave">${esc(BKP_TXT.save)}</button><button class="btn sec" data-a="backuprun" ${st.bkpRunning ? "disabled" : ""}>${esc(st.bkpRunning ? BKP_TXT.runBusy : BKP_TXT.run)}</button></div>
${r ? msgHtml(r.ok ? "" : r.text, r.ok ? r.text : "", "", "warn") : ""}
<h3>${esc(fmt(BKP_TXT.listTitle, BKP_LIST_COUNT))}</h3>
${b.listProblem ? `<div class="warn" role="alert">${esc(b.listProblem)}</div>` : rowsHtml ? `<div class="scroll"><table><thead><tr><th>${esc(BKP_TXT.colName)}</th><th>${esc(BKP_TXT.colKind)}</th><th>${esc(BKP_TXT.colDate)}</th><th>${esc(BKP_TXT.colSize)}</th></tr></thead><tbody>${rowsHtml}</tbody></table></div>` : `<p>${esc(BKP_TXT.listEmpty)}</p>`}
</div>`;
}

function collectBackup() {
  if (!st.bkpDraft || !document.getElementById("backup-form")) return;
  st.bkpDraft.enabled = document.getElementById("b-enabled").checked;
  st.bkpDraft.time = timeVal("b-time");
  st.bkpDraft.dailyRetentionDays = parseInt(val("b-daily"), 10);
  st.bkpDraft.copyRetentionDays = parseInt(val("b-copies"), 10);
}

async function saveBackup() {
  const d = st.bkpDraft;
  try {
    const r = await api("/api/admin/backup", "PUT", { enabled: d.enabled, time: d.time, dailyRetentionDays: d.dailyRetentionDays || 0, copyRetentionDays: d.copyRetentionDays || 0 });
    setBackup(r.backup);
    st.bkpResult = { ok: true, text: r.changes === "geen wijzigingen" ? BKP_TXT.nothing : BKP_TXT.saved };
  } catch (e) {
    if (e.status === 401) throw e;
    st.bkpResult = { ok: false, text: bkpErr(e) };
  }
}

async function runBackup() {
  st.bkpRunning = true; st.bkpResult = null; render();
  try {
    const r = await api("/api/admin/backup/run", "POST", {});
    const draft = st.bkpDraft;
    setBackup(r.backup); st.bkpDraft = draft;
    st.bkpResult = { ok: true, text: r.note ? fmt(BKP_TXT.madeNote, r.file, r.note)
      : fmt(r.deleted === 0 ? BKP_TXT.madeNone : plural(r.deleted, BKP_TXT.madeOne, BKP_TXT.made), r.file, r.deleted) };
  } catch (e) {
    if (e.status === 401) throw e;
    // A failed backup (422, or 500 after a recorded attempt) brings the fresh status: show it with the message.
    if (e.data && e.data.backup) { const draft = st.bkpDraft; setBackup(e.data.backup); st.bkpDraft = draft; }
    st.bkpResult = { ok: false, text: e.data && e.data.backup ? fmt(BKP_TXT.failed, bkpErr(e)) + bkpRetry(e.data.backup) : bkpErr(e) };
  } finally { st.bkpRunning = false; }
}

// ---------- retention period ----------
// The clean-up task: first "Voorbeeld" (counts only, the same selection as a run), then "Nu uitvoeren" with a
// confirmation; only when the admin switches "Automatisch opruimen" on does it run every night. Numbers only, no names.

const RET_TXT = {
  title: "Bewaartermijn",
  lead: "Persoonsgegevens blijven niet langer bewaard dan de bewaartermijn: standaard 12 maanden, instelbaar van 3 tot en met 60 maanden; een andere termijn dan 12 maanden is een bewuste keuze van de organisatie. Afspraken worden dan geanonimiseerd (naam, e-mail, organisatie en gebruiker leeg; dienst, datum, tijd en status blijven voor de tellingen). Verlopen holds, afgehandelde rijen van de agenda-koppeling, opgeslagen e-mailadressen, oude gebruikers zonder rol en oude auditregels worden verwijderd. Wijzigingen gelden direct en komen in de auditlog.",
  enabled: "Automatisch opruimen (elke nacht)",
  time: "Tijdstip (tijdzone van de app)",
  months: "Bewaartermijn afspraken en gebruikers (maanden, {0} tot en met {1})",
  auditMonths: "Bewaartermijn auditlog (maanden, {0} tot en met {1})",
  campaignMonths: "Deelnemers van campagnes (maanden na Beëindigd, {0} tot en met {1})",
  campaignHelp: "De deelnemers van een campagne (naam, gebruikersnaam, adres, dienst, middelen en de stand van de mails) worden zo lang na het beëindigen van de campagne verwijderd; nooit later dan de bewaartermijn van de afspraken. De campagne zelf blijft staan, zonder personen.",
  help: "Nooit opgeruimd: persoonlijke uitzonderingen en hun opmerkingen, lokale accounts, gebruikers met de rol Baliemedewerker of Beheerder, geblokkeerde gebruikers, gebruikers met een persoonlijke uitzondering of een afspraak die nog niet voorbij is, en wachtende rijen van de agenda-koppeling. Een verwijderde gebruiker wordt bij de volgende aanmelding met SSO gewoon opnieuw aangemaakt.",
  backupNote: "De back-ups worden niet aangepast: daarin staan de gegevens nog tot ze zijn opgeruimd (14 of 30 dagen), en in de serverback-up van de organisatie mogelijk langer.",
  savedOnly: "Voorbeeld en Nu uitvoeren gebruiken de opgeslagen instellingen. Sla een wijziging eerst op.",
  never: "Het opschonen is nog nooit uitgevoerd.",
  lastOk: "Laatste run: {0} (door {1}), geslaagd.",
  lastFailed: "Laatste run: {0} (door {1}), mislukt. {2}",
  lastSuccess: "Laatste geslaagde run: {0}.",
  next: "Volgende automatische run: {0}.",
  off: "Automatisch opruimen staat uit: er wordt niets vanzelf opgeruimd.",
  save: "Opslaan",
  preview: "Voorbeeld",
  previewBusy: "Bezig met tellen…",
  run: "Nu uitvoeren",
  runBusy: "Bezig met opschonen…",
  runNeedsPreview: "Bekijk eerst het voorbeeld.",
  confirmRun: "Nu opschonen met de opgeslagen bewaartermijnen? Wat het voorbeeld toont, wordt uitgevoerd. Dit is niet terug te draaien (alleen met een back-up).",
  saved: "De instellingen van de bewaartermijn zijn opgeslagen en gelden direct.",
  nothing: "Er was niets gewijzigd.",
  previewTitle: "Voorbeeld: dit zou nu worden opgeruimd",
  previewNothing: "Er is nu niets op te ruimen.",
  lastTitle: "Uitkomst van de laatste run",
  done: "Het opschonen is klaar.",
  doneNothing: "Het opschonen is klaar; er was niets op te ruimen.",
  failed: "Het opschonen is mislukt. {0}",
  loadFailed: "Het tabblad Bewaartermijn kon niet worden geladen. {0}",
  colKind: "Soort", colCount: "Aantal",
  kinds: {
    reservations: "Afspraken anonimiseren",
    markedUnregistered: "waarvan eerst op ‘niet geregistreerd’ gezet (verstreken en nooit geregistreerd)",
    holds: "Verlopen holds verwijderen",
    calendarRows: "Afgehandelde rijen van de agenda-koppeling verwijderen",
    calendarPending: "Wachtende rijen van de agenda-koppeling (blijven staan)",
    people: "Opgeslagen e-mailadressen verwijderen",
    users: "Gebruikers zonder rol verwijderen",
    auditLines: "Auditregels verwijderen",
    campaignPeople: "Deelnemers van beëindigde campagnes verwijderen"
  }
};
const RET_KINDS = ["reservations", "markedUnregistered", "holds", "calendarRows", "calendarPending", "people", "users", "auditLines", "campaignPeople"];

function setRetention(r) {
  st.ret = r;
  st.retDraft = { enabled: r.enabled, time: r.time, months: r.months, auditMonths: r.auditMonths, campaignMonths: r.campaignMonths };
}

function retCountsHtml(c) {
  return `<div class="scroll"><table><thead><tr><th>${esc(RET_TXT.colKind)}</th><th>${esc(RET_TXT.colCount)}</th></tr></thead><tbody>` +
    RET_KINDS.map(k => `<tr><td>${esc(RET_TXT.kinds[k])}</td><td>${esc(String(c[k] || 0))}</td></tr>`).join("") + `</tbody></table></div>`;
}

function retNothing(c) { return RET_KINDS.filter(k => k !== "markedUnregistered" && k !== "calendarPending").every(k => !c[k]); }

function retentionHtml() {
  const r = st.ret, d = st.retDraft;
  if (!r) return st.retLoadError ? `<div class="box"><h2>${esc(RET_TXT.title)}</h2><div class="warn" role="alert">${esc(fmt(RET_TXT.loadFailed, st.retLoadError))}</div></div>` : "";
  const last = !r.lastRun ? RET_TXT.never
    : r.lastOk ? fmt(RET_TXT.lastOk, r.lastRun, r.lastWho || "")
    : fmt(RET_TXT.lastFailed, r.lastRun, r.lastWho || "", r.lastReason || "") + (r.lastSuccess ? " " + fmt(RET_TXT.lastSuccess, r.lastSuccess) : "");
  const res = st.retResult, p = st.retPreview;
  return `<div class="box" id="retention-form"><h2>${esc(RET_TXT.title)}</h2><p class="hint">${esc(RET_TXT.lead)}</p>
<p>${esc(last)} ${esc(r.enabled ? fmt(RET_TXT.next, r.next) : RET_TXT.off)}</p>
<label class="check plain"><input id="r-enabled" type="checkbox" ${d.enabled ? "checked" : ""}> ${esc(RET_TXT.enabled)}</label>
<div class="grid">` +
    field(esc(RET_TXT.time), "r-time-h", timeField({ id: "r-time", label: RET_TXT.time, value: d.time })) +
    field(esc(fmt(RET_TXT.months, r.limits.minMonths, r.limits.maxMonths)), "r-months", `<input id="r-months" type="number" min="${esc(r.limits.minMonths)}" max="${esc(r.limits.maxMonths)}" value="${esc(d.months)}">`) +
    field(esc(fmt(RET_TXT.auditMonths, r.limits.minMonths, r.limits.maxMonths)), "r-audit", `<input id="r-audit" type="number" min="${esc(r.limits.minMonths)}" max="${esc(r.limits.maxMonths)}" value="${esc(d.auditMonths)}">`) +
    field(esc(fmt(RET_TXT.campaignMonths, r.limits.minCampaignMonths, r.limits.maxCampaignMonths)), "r-campaign", `<input id="r-campaign" type="number" min="${esc(r.limits.minCampaignMonths)}" max="${esc(r.limits.maxCampaignMonths)}" value="${esc(d.campaignMonths)}" aria-describedby="r-campaign-help">`) +
    `</div><p class="hint" id="r-campaign-help">${esc(RET_TXT.campaignHelp)}</p><p class="hint">${esc(RET_TXT.help)}</p><p class="hint">${esc(RET_TXT.backupNote)}</p><p class="hint">${esc(RET_TXT.savedOnly)}</p>
<div class="row"><button class="btn" data-a="retsave">${esc(RET_TXT.save)}</button><button class="btn sec" data-a="retpreview" ${st.retBusy ? "disabled" : ""}>${esc(st.retBusy === "preview" ? RET_TXT.previewBusy : RET_TXT.preview)}</button><button class="btn sec" data-a="retrun" ${st.retBusy || !p ? "disabled" : ""}>${esc(st.retBusy === "run" ? RET_TXT.runBusy : RET_TXT.run)}</button></div>
${p ? "" : `<p class="hint">${esc(RET_TXT.runNeedsPreview)}</p>`}
${res ? msgHtml(res.ok ? "" : res.text, res.ok ? res.text : "", "", "warn") : ""}
${p ? `<h3>${esc(RET_TXT.previewTitle)}</h3>${retNothing(p) ? `<p>${esc(RET_TXT.previewNothing)}</p>` : ""}${retCountsHtml(p)}` : ""}
${r.lastCounts ? `<h3>${esc(RET_TXT.lastTitle)}</h3>${retCountsHtml(r.lastCounts)}` : ""}
</div>`;
}

function collectRetention() {
  if (!st.retDraft || !document.getElementById("retention-form")) return;
  st.retDraft.enabled = document.getElementById("r-enabled").checked;
  st.retDraft.time = timeVal("r-time");
  st.retDraft.months = parseInt(val("r-months"), 10);
  st.retDraft.auditMonths = parseInt(val("r-audit"), 10);
  st.retDraft.campaignMonths = parseInt(val("r-campaign"), 10);
}

async function saveRetention() {
  const d = st.retDraft;
  try {
    const r = await api("/api/admin/retention", "PUT", { enabled: d.enabled, time: d.time, months: d.months || 0, auditMonths: d.auditMonths || 0, campaignMonths: d.campaignMonths || 0 });
    setRetention(r.retention);
    // Other periods give another preview: look again before running.
    if (r.changes !== "geen wijzigingen") st.retPreview = null;
    st.retResult = { ok: true, text: r.changes === "geen wijzigingen" ? RET_TXT.nothing : RET_TXT.saved };
  } catch (e) {
    if (e.status === 401) throw e;
    st.retResult = { ok: false, text: bkpErr(e) };
  }
}

async function previewRetention() {
  st.retBusy = "preview"; st.retResult = null; render();
  try { st.retPreview = await api("/api/admin/retention/preview"); }
  catch (e) { if (e.status === 401) throw e; st.retResult = { ok: false, text: bkpErr(e) }; }
  finally { st.retBusy = false; }
}

async function runRetention() {
  if (!await askConfirm({ title: DLG_TXT.retTitle, text: [RET_TXT.confirmRun], ok: DLG_TXT.retOk, danger: true })) return;
  st.retBusy = "run"; st.retResult = null; render();
  try {
    const r = await api("/api/admin/retention/run", "POST", { confirm: true });
    const draft = st.retDraft;
    setRetention(r.retention); st.retDraft = draft; st.retPreview = null;
    st.retResult = { ok: true, text: retNothing(r.counts) ? RET_TXT.doneNothing : RET_TXT.done };
  } catch (e) {
    if (e.status === 401) throw e;
    // A run that failed halfway brings the fresh status: show it with the message.
    if (e.data && e.data.retention) { const draft = st.retDraft; setRetention(e.data.retention); st.retDraft = draft; st.retPreview = null; }
    st.retResult = { ok: false, text: e.data && e.data.retention ? fmt(RET_TXT.failed, bkpErr(e)) : bkpErr(e) };
  } finally { st.retBusy = false; }
}

// ---------- users ----------
// Users who signed in with SSO: search, role and block, and the allowed organisations. The server checks every rule
// again (last admin, not yourself) and writes the audit lines.

// Texts of the Users tab (one place). {0}, {1}: filled in by fmt().
const USR_TXT = {
  title: "Gebruikers",
  lead: "Gebruikers die zich met SSO hebben aangemeld. Naam, gebruikersnaam, e-mail, organisatie, afdeling en voornaam komen van de aanmelding (SSO) en zijn hier niet te wijzigen; ze worden bij elke aanmelding bijgewerkt. Een gebruiker is hier niet te verwijderen. De opschoontaak (pagina Instellingen, tabblad Bewaartermijn) verwijdert een gebruiker zonder rol die langer dan de bewaartermijn niet heeft aangemeld, niet geblokkeerd is en geen persoonlijke uitzondering of toekomstige afspraak heeft.",
  search: "Zoeken op naam, gebruikersnaam, e-mail, organisatie, afdeling of id",
  organization: "Organisatie", department: "Afdeling", all: "Alle", find: "Zoeken",
  role: "Rol", allRoles: "Alle rollen",
  localNote: "Lokale accounts (de noodtoegang) staan niet in deze lijst; deze pagina toont alleen gebruikers die zich met SSO hebben aangemeld.",
  count: "{0} van {1} gebruikers getoond.", countOne: "1 gebruiker gevonden.", countAll: "{0} gebruikers gevonden.",
  none: "Geen gebruikers gevonden.",
  cols: ["Naam", "Gebruikersnaam", "E-mail", "Organisatie", "Afdeling", "Rol", "Status", "Eerste aanmelding", "Laatste aanmelding", "Identiteiten", ""],
  active: "Actief", blocked: "Geblokkeerd",
  givenName: "Voornaam (voor de aanhef)",
  id: "Interne id", copyId: "Id kopiëren", idCopied: "De id is gekopieerd.", idCopyFailed: "Kopiëren lukte niet. Selecteer de id en kopieer hem met Ctrl+C.",
  saveRole: "Rol opslaan", block: "Blokkeren", unblock: "Deblokkeren",
  roleNote: "Een rol geeft rechten in het beheer alleen vanaf de toegestane IP-adressen (pagina Instellingen, tabblad Algemeen) en een beperkte tijd na het aanmelden. Een rol of blokkade geldt bij het volgende verzoek van die gebruiker, zonder opnieuw aanmelden. Er blijft altijd minstens één beheerder.",
  confirmBlock: "Deze gebruiker blokkeren? Aanmelden kan dan niet meer en een lopende sessie stopt bij het volgende verzoek. Bestaande afspraken blijven staan.",
  roleSaved: "De rol is gewijzigd. Hij geldt bij het volgende verzoek van deze gebruiker.",
  blockedOk: "De gebruiker is geblokkeerd.", unblockedOk: "De gebruiker is gedeblokkeerd.",
  accessTitle: "Toegestane organisaties",
  accessLead: "Alleen gebruikers van deze organisaties kunnen zich met SSO aanmelden; dat geldt ook voor wie al is aangemeld. Een lege lijst betekent: iedereen. De naam moet precies gelijk zijn; hoofdletters tellen niet. Bij een lijst kan iemand zonder organisatie zich niet aanmelden.",
  accessEmpty: "Geen lijst: iedereen mag zich aanmelden.",
  accessInput: "Organisatie (kies uit de bekende organisaties of typ zelf)",
  add: "Toevoegen", remove: "Verwijderen", accessSave: "Organisaties opslaan",
  accessSaved: "De lijst met toegestane organisaties is opgeslagen en geldt direct.",
  sepTitle: "Afdelingen",
  sepLead: "Het scheidingsteken tussen hoofdafdeling en afdeling, zoals de aanmelding het doorgeeft (bijvoorbeeld AB/CD). De toegangsregels per dienst gebruiken het bij \"begint met\": AB raakt dan AB en AB/CD, niet ABX. Ook de keuzelijst met afdelingen is erop gegroepeerd.",
  sepLabel: "Scheidingsteken (1 tot 3 tekens)",
  sepSave: "Scheidingsteken opslaan",
  sepSaved: "Het scheidingsteken is opgeslagen en geldt direct."
};

async function loadUsers() {
  const q = st.usersQuery;
  // The search text goes in the body, never in the address (no names in the logs of IIS).
  st.users = await api("/api/admin/users/search", "POST", { q: q.q, organization: q.organization, department: q.department, role: q.role });
}
async function loadAccess() {
  st.access = await api("/api/admin/access");
  st.accessDraft = st.access.allowedOrganizations.slice();
}

function usersHtml() {
  if (!st.users || !st.access) return "";
  const u = st.users, q = st.usersQuery;
  const optsHtml = (items, cur) => `<option value="">${esc(USR_TXT.all)}</option>` + items.map(x => `<option value="${esc(x)}" ${x === cur ? "selected" : ""}>${esc(x)}</option>`).join("");
  const sel = st.userSel && u.users.find(x => x.id === st.userSel);
  let listHtml = `<div class="box"><div class="grid">` +
    field(esc(USR_TXT.search), "u-q", `<input id="u-q" type="search" value="${esc(q.q)}">`) +
    field(esc(USR_TXT.organization), "u-o", `<select id="u-o">${optsHtml(u.organizations, q.organization)}</select>`) +
    field(esc(USR_TXT.department), "u-d", `<select id="u-d">${optsHtml(u.departments, q.department)}</select>`) +
    // The filter on role: the names come from ROLE_LABELS, the one list of role names.
    field(esc(USR_TXT.role), "u-r", `<select id="u-r"><option value="">${esc(USR_TXT.allRoles)}</option>${Object.keys(ROLE_LABELS).map(r => `<option value="${esc(r)}" ${r === q.role ? "selected" : ""}>${esc(ROLE_LABELS[r])}</option>`).join("")}</select>`) +
    `</div><p class="hint">${esc(USR_TXT.localNote)}</p><div class="row"><button class="btn sec" data-a="usersearch">${esc(USR_TXT.find)}</button></div>
<p class="hint">${esc(u.total > u.users.length ? fmt(USR_TXT.count, u.users.length, u.total) : fmt(plural(u.total, USR_TXT.countOne, USR_TXT.countAll), u.total))}</p>
<p class="hint">${esc(USR_TXT.roleNote)}</p>`;
  // All data columns stay; the role and the buttons are in the panel of the user.
  if (!u.users.length) listHtml += `<p>${esc(USR_TXT.none)}</p>`;
  // With the panel open only Naam, Gebruikersnaam, Rol and Status (below 1366 pixels without
  // Gebruikersnaam); the other columns are in the panel.
  const colOptHtml = i => [2, 3, 4, 7, 8, 9].includes(i) ? ` class="col-opt"` : i === 1 ? ` class="col-opt-narrow"` : "";
  if (u.users.length) listHtml += `<div class="scroll"><table><thead><tr>${USR_TXT.cols.slice(0, 10).map((c, i) => `<th${colOptHtml(i)}>${esc(c)}</th>`).join("")}</tr></thead><tbody>` +
    u.users.map(x => `<tr data-user-row="${esc(x.id)}"${sel && sel.id === x.id ? ` class="sel"` : ""}><td><button type="button" class="link-btn" data-a="useropen" data-v="${esc(x.id)}"${sel && sel.id === x.id ? ` aria-current="true"` : ""}>${esc(x.name)}</button></td><td${colOptHtml(1)}>${esc(x.username || "")}</td><td${colOptHtml(2)}>${esc(x.email)}</td><td${colOptHtml(3)}>${esc(x.organization)}</td><td${colOptHtml(4)}>${esc(x.department)}</td>
<td>${esc(ROLE_LABELS[x.role] || x.role)}</td><td>${esc(x.blocked ? USR_TXT.blocked : USR_TXT.active)}</td><td${colOptHtml(7)}>${esc(x.firstLogin)}</td><td${colOptHtml(8)}>${esc(x.lastLogin)}</td><td${colOptHtml(9)}>${esc(x.identities)}</td></tr>`).join("") +
    `</tbody></table></div>`;
  listHtml += `</div>`;
  const accessHtml = `<div class="box"><b>${esc(USR_TXT.accessTitle)}</b><p class="hint">${esc(USR_TXT.accessLead)}</p>` +
    (st.accessDraft.length ? `<ul class="list-tight">${st.accessDraft.map((o, i) => `<li>${esc(o)} <button class="back" data-a="orgremove" data-v="${esc(i)}">${esc(USR_TXT.remove)}</button></li>`).join("")}</ul>`
      : `<p>${esc(USR_TXT.accessEmpty)}</p>`) +
    `<label for="u-org-new">${esc(USR_TXT.accessInput)}</label><input id="u-org-new" list="u-known" maxlength="200">
<datalist id="u-known">${st.access.knownOrganizations.map(o => `<option value="${esc(o)}"></option>`).join("")}</datalist>
<div class="row"><button class="btn sec" data-a="orgadd">${esc(USR_TXT.add)}</button><button class="btn" data-a="orgsave">${esc(USR_TXT.accessSave)}</button></div></div>` +
    `<div class="box"><b>${esc(USR_TXT.sepTitle)}</b><p class="hint">${esc(USR_TXT.sepLead)}</p>` +
    field(esc(USR_TXT.sepLabel), "u-sep", `<input id="u-sep" maxlength="3" value="${esc(st.access.departmentSeparator)}">`) +
    `<div class="row"><button class="btn" data-a="sepsave">${esc(USR_TXT.sepSave)}</button></div></div>`;
  return `<h1>${esc(USR_TXT.title)}</h1><p class="lead">${esc(USR_TXT.lead)}</p>` + tabsHtml("users") +
    panelHtml("users", "list", `<div class="split${sel ? " has-panel" : ""}"><div class="split-list">${listHtml}</div>${sel ? userPanelHtml(sel) : ""}</div>`) +
    panelHtml("users", "access", accessHtml);
}

// The panel of one user: the data as text, the role with Rol opslaan, and Blokkeren or Deblokkeren.
function userPanelHtml(x) {
  const c = USR_TXT.cols, rowHtml = (label, value) => `<dt>${esc(label)}</dt><dd>${esc(value || "")}</dd>`;
  return `<aside class="side-panel" id="user-panel" aria-labelledby="user-panel-title" data-user="${esc(x.id)}">
<div class="panel-head"><button class="back" data-a="userclose">${esc(PANEL_TXT.back)}</button><h2 id="user-panel-title" tabindex="-1">${esc(x.name)}</h2></div>
<dl class="priv-dl">${rowHtml(c[1], x.username)}${rowHtml(c[2], x.email)}${rowHtml(c[3], x.organization)}${rowHtml(c[4], x.department)}${rowHtml(USR_TXT.givenName, x.givenName)}${rowHtml(c[6], x.blocked ? USR_TXT.blocked : USR_TXT.active)}${rowHtml(c[7], x.firstLogin)}${rowHtml(c[8], x.lastLogin)}${rowHtml(c[9], x.identities)}
<dt>${esc(USR_TXT.id)}</dt><dd><code id="user-id">${esc(x.id)}</code> <button type="button" class="back" data-a="usercopyid" data-v="${esc(x.id)}">${esc(USR_TXT.copyId)}</button></dd></dl>
<div class="grid">` + field(esc(c[5]), "u-role", `<select id="u-role" class="u-role">${Object.keys(ROLE_LABELS).reverse().map(r => `<option value="${esc(r)}" ${r === x.role ? "selected" : ""}>${esc(ROLE_LABELS[r])}</option>`).join("")}</select>`) + `</div>
<div class="row"><button class="btn" data-a="userrole" data-v="${esc(x.id)}">${esc(USR_TXT.saveRole)}</button>` +
    `<button class="btn sec" data-a="${x.blocked ? "userunblock" : "userblock"}" data-v="${esc(x.id)}">${esc(x.blocked ? USR_TXT.unblock : USR_TXT.block)}</button></div>
</aside>`;
}

// ---------- SSO settings ----------
// The client secret is write only: the field is always empty, the server says only whether one is set. Empty on
// saving means "keep it". Switching on needs a successful connection test with the same address of the provider.

// Texts of the SSO tab (one place).
const SSO_TXT = {
  title: "SSO",
  lead: "Aanmelden met SSO via OpenID Connect, bij elke aanbieder die dat ondersteunt (bijvoorbeeld ADFS of Entra ID). Wijzigingen gelden direct, zonder herstart, en komen in de auditlog (het clientgeheim nooit). Lokaal inloggen blijft altijd werken.",
  state: { On: "SSO staat aan.", Off: "SSO staat uit.", Incomplete: "SSO staat uit: er ontbreekt een instelling.", SecretUnreadable: "SSO staat uit: het clientgeheim moet opnieuw worden ingevoerd.", Invalid: "SSO staat uit: de instellingen zijn niet bruikbaar." },
  fromConfiguration: "Het beheerportaal is nog leeg: de waarden hieronder komen uit de configuratie (beginwaarden). Na de eerste keer opslaan is alleen het portaal leidend.",
  connection: "Verbinding", claims: "Claims (namen zoals de aanbieder ze stuurt)", sessions: "Sessies en aanmelden",
  enabled: "SSO aan",
  authority: "Adres van de aanbieder (uitgever)", authorityHelp: "Het adres begint met https:// en is de uitgever van de aanbieder: bij ADFS eindigt het op /adfs, bij Entra ID is het login.microsoftonline.com/<tenant-id>/v2.0. De app haalt daar /.well-known/openid-configuration op. Een ander adres wist het opgeslagen clientgeheim en zet SSO uit, zodat het geheim nooit naar een andere server gaat.",
  // Another address switched SSO off (after the message that the secret was wiped, if it was).
  turnedOffAddress: "SSO staat uit. Zet het weer aan na een geslaagde verbindingstest met het nieuwe adres.",
  clientId: "Client-ID", secret: "Clientgeheim",
  secretState: { set: "✓ Clientgeheim opgeslagen (versleuteld). Typ hier alleen iets als je het wilt vervangen.", notSet: "Nog geen clientgeheim ingevuld.", unreadable: "Het opgeslagen clientgeheim is niet meer te ontsleutelen. Voer het opnieuw in.", configuration: "Het clientgeheim komt nu uit de configuratie (alleen Development). Bij opslaan wordt het versleuteld in het portaal bewaard, tenzij je een nieuw invult." },
  // Placeholder, not a value: an empty field keeps the stored secret.
  secretPlaceholder: "•••••••••• (opgeslagen)",
  secretClear: "Geheim wissen",
  secretClearConfirm: "Het opgeslagen clientgeheim wissen? Zonder geheim kan SSO niet aan; staat SSO nu aan, dan gaat het uit. Lokaal inloggen blijft werken.",
  secretCleared: "Het clientgeheim is gewist.", secretClearedOff: "Het clientgeheim is gewist. SSO staat nu uit, want zonder geheim kan het niet aan.",
  scopes: "Scopes (gescheiden door spaties)", pkce: "PKCE gebruiken (aanbevolen; alleen uit als de aanbieder het weigert)",
  addresses: "Adressen om bij de aanbieder te registreren",
  callbackLabel: "Terugkeeradres na aanmelden (redirect URI)", postLogoutLabel: "Terugkeeradres na afmelden (post_logout_redirect_uri)",
  copyCallback: "Terugkeeradres na aanmelden kopiëren", copyPostLogout: "Terugkeeradres na afmelden kopiëren",
  copied: "Het adres is gekopieerd.", copyFailed: "Kopiëren lukte niet. Selecteer het adres en kopieer het met Ctrl+C.",
  providerSignOut: "Ook afmelden bij de aanbieder (Afmelden beëindigt dan ook de sessie bij de aanbieder, zodat opnieuw aanmelden om het wachtwoord vraagt, behalve bij aanmelden zonder wachtwoord (geïntegreerde Windows-aanmelding))",
  postLogoutHelp: "Het adres na afmelden is vast: de startpagina van de app. Bij ADFS staat het bij de redirect URI's van de toepassing, bij Entra ID bij de redirect URI's van het platform Web.",
  endSessionNo: "Let op: de aanbieder ondersteunt geen afmelden; gebruikers blijven bij de aanbieder aangemeld.",
  endSessionUnknown: "Nog niet bekend of de aanbieder afmelden ondersteunt. Klik op Verbinding testen (stap g).",
  claimKey: "Sleutel (vast en uniek per persoon)", claimEmail: "E-mail", claimName: "Naam", claimOrg: "Organisatie (optioneel)", claimDept: "Afdeling (optioneel)", claimUser: "Gebruikersnaam (optioneel, alleen weergave)", claimGiven: "Voornaam (optioneel, voor de aanhef in de e-mails)",
  linked: "{0} gebruikers zijn gekoppeld aan de huidige sleutelclaim en aanbieder.", linkedOne: "1 gebruiker is gekoppeld aan de huidige sleutelclaim en aanbieder.",
  requireEmail: "E-mailadres verplicht (zonder e-mailadres wordt niemand aangemeld)",
  sessionHours: "Sessieduur (uur)", privilegedHours: "Sessieduur voor rechten (uur)", idleMinutes: "Inactiviteit voor rechten (minuten)",
  sessionHelp: "Een rol (Baliemedewerker, Beheerder) geldt alleen binnen de sessieduur voor rechten en vervalt na de ingestelde tijd zonder gebruik, net als een lokale beheersessie. Daarna is iemand een gewone gebruiker tot de volgende aanmelding.",
  mode: "Aanmelden op de gebruikerspagina", modeChoice: "Keuzescherm", modeAuto: "Automatisch (direct naar de aanbieder)",
  test: "Verbinding testen", testBusy: "Bezig met testen…", testOk: "De verbinding met de aanbieder is in orde.", testFailed: "De verbinding met de aanbieder is niet in orde.",
  tested: "Laatste geslaagde test: {0}", notTested: "Nog geen geslaagde test. SSO kan pas aan na een geslaagde test met dit adres.",
  save: "Opslaan", saved: "De instellingen zijn opgeslagen en gelden direct.",
  confirmIdentity: "Toch opslaan", cancel: "Niet opslaan"
};

async function loadSso() {
  st.sso = await api("/api/admin/sso");
  st.ssoDraft = Object.assign({}, st.sso.options, { clientSecret: "" });
  st.ssoConfirm = null;
}

function ssoHtml() {
  if (!st.sso) return "";
  const s = st.sso, d = st.ssoDraft, inpHtml = (id, v, extraHtml) => `<input id="${esc(id)}" value="${esc(v)}" title="${esc(v)}" ${extraHtml || ""}>`;
  let h = `<h1>${esc(SSO_TXT.title)}</h1><p class="lead">${esc(SSO_TXT.lead)}</p>
<div class="${s.state === "On" ? "note" : "warn"}" role="status"><b>${esc(SSO_TXT.state[s.state] || s.state)}</b>${s.problem ? " " + esc(s.problem) : ""}</div>` +
    (s.fromConfiguration ? `<div class="note">${esc(SSO_TXT.fromConfiguration)}</div>` : "") +
    `<div id="sso-form">${tabsHtml("sso")}<div class="box"><b>${esc(SSO_TXT.connection)}</b>
<label class="check plain"><input id="o-enabled" type="checkbox" ${d.enabled ? "checked" : ""}> ${esc(SSO_TXT.enabled)}</label>` +
    field(esc(SSO_TXT.authority), "o-authority", inpHtml("o-authority", d.authority, `aria-describedby="o-authority-help" spellcheck="false"`)) +
    `<p id="o-authority-help" class="hint">${esc(SSO_TXT.authorityHelp)}</p><div class="grid">` +
    field(esc(SSO_TXT.clientId), "o-client", inpHtml("o-client", d.clientId, `spellcheck="false"`)) +
    field(esc(SSO_TXT.secret), "o-secret", `<input id="o-secret" type="password" autocomplete="new-password" aria-describedby="o-secret-help"${s.secret === "set" ? ` placeholder="${esc(SSO_TXT.secretPlaceholder)}"` : ""}>`) +
    field(esc(SSO_TXT.scopes), "o-scopes", inpHtml("o-scopes", d.scopes, `spellcheck="false"`)) +
    `</div><p id="o-secret-help" class="${s.secret === "set" || s.secret === "configuration" ? "note" : "warn"}">${esc(SSO_TXT.secretState[s.secret] || "")}</p>` +
    (s.secret === "set" ? `<div class="row"><button class="btn sec" data-a="ssosecretclear">${esc(SSO_TXT.secretClear)}</button></div>` : "") + `
<label class="check plain"><input id="o-pkce" type="checkbox" ${d.usePkce ? "checked" : ""}> ${esc(SSO_TXT.pkce)}</label>
<label class="check plain"><input id="o-signout" type="checkbox" ${d.providerSignOut ? "checked" : ""}> ${esc(SSO_TXT.providerSignOut)}</label>` +
    (s.endSession === false ? `<p class="warn">${esc(SSO_TXT.endSessionNo)}</p>` : s.endSession == null ? `<p class="hint">${esc(SSO_TXT.endSessionUnknown)}</p>` : "") +
    `<p><b>${esc(SSO_TXT.addresses)}</b></p><div class="grid">` +
    field(esc(SSO_TXT.callbackLabel), "o-callback", `<input id="o-callback" value="${esc(s.callbackUrl)}" title="${esc(s.callbackUrl)}" readonly spellcheck="false">`) +
    field(esc(SSO_TXT.postLogoutLabel), "o-postlogout", `<input id="o-postlogout" value="${esc(s.postLogoutUrl)}" title="${esc(s.postLogoutUrl)}" readonly spellcheck="false" aria-describedby="o-postlogout-help">`) +
    `</div><div class="row"><button class="btn sec" data-a="ssocopy" data-v="o-callback">${esc(SSO_TXT.copyCallback)}</button><button class="btn sec" data-a="ssocopy" data-v="o-postlogout">${esc(SSO_TXT.copyPostLogout)}</button></div>
<p id="o-postlogout-help" class="hint">${esc(SSO_TXT.postLogoutHelp)}</p>
<p class="hint">${esc(s.testedAuthority ? fmt(SSO_TXT.tested, s.testedAuthority) : SSO_TXT.notTested)}</p>
<div class="row"><button class="btn sec" data-a="ssotest"${st.ssoTesting ? ` disabled aria-busy="true"` : ""}>${esc(st.ssoTesting ? SSO_TXT.testBusy : SSO_TXT.test)}</button></div>`;
  if (st.ssoTest) {
    const t = st.ssoTest;
    h += `<div class="${t.ok ? "note" : "warn"}" role="alert" id="o-test-outcome">${esc(t.ok ? SSO_TXT.testOk : SSO_TXT.testFailed)} ${esc(t.note)}</div>
<div class="scroll"><table><thead><tr><th>${esc(CAL_TXT.colStep)}</th><th>${esc(CAL_TXT.colResult)}</th><th>${esc(CAL_TXT.colText)}</th></tr></thead><tbody>` +
      t.steps.map(x => `<tr><td>${esc(x.name)}</td><td><b>${esc(CAL_TXT.status[x.status] || x.status)}</b></td><td>${esc(x.text)}</td></tr>`).join("") + `</tbody></table></div>`;
  }
  h += `</div>${ssoSaveHtml("connection")}`;
  const connectionHtml = h.slice(h.indexOf(`<div class="box"><b>${esc(SSO_TXT.connection)}</b>`));
  h = h.slice(0, h.indexOf(`<div class="box"><b>${esc(SSO_TXT.connection)}</b>`));
  let claimsHtml = `<div class="box"><b>${esc(SSO_TXT.claims)}</b><p class="hint">${esc(s.linkedUsers ? fmt(plural(s.linkedUsers, SSO_TXT.linkedOne, SSO_TXT.linked), s.linkedUsers) : "")}</p><div class="grid">` +
    field(esc(SSO_TXT.claimKey), "o-ckey", inpHtml("o-ckey", d.claimKey, `spellcheck="false"`)) +
    field(esc(SSO_TXT.claimEmail), "o-cmail", inpHtml("o-cmail", d.claimEmail, `spellcheck="false"`)) +
    field(esc(SSO_TXT.claimName), "o-cname", inpHtml("o-cname", d.claimDisplayName, `spellcheck="false"`)) +
    field(esc(SSO_TXT.claimOrg), "o-corg", inpHtml("o-corg", d.claimOrganisation, `spellcheck="false"`)) +
    field(esc(SSO_TXT.claimDept), "o-cdept", inpHtml("o-cdept", d.claimDepartment, `spellcheck="false"`)) +
    field(esc(SSO_TXT.claimUser), "o-cuser", inpHtml("o-cuser", d.claimUsername, `spellcheck="false"`)) +
    field(esc(SSO_TXT.claimGiven), "o-cgiven", inpHtml("o-cgiven", d.claimGivenName, `spellcheck="false"`)) +
    `</div><label class="check plain"><input id="o-reqmail" type="checkbox" ${d.requireEmail ? "checked" : ""}> ${esc(SSO_TXT.requireEmail)}</label></div>${ssoSaveHtml("claims")}`;
  const sessionsHtml = `<div class="box"><b>${esc(SSO_TXT.sessions)}</b><div class="grid">` +
    field(esc(SSO_TXT.sessionHours), "o-hours", `<input id="o-hours" type="number" min="1" max="${esc(s.limits.maxHours)}" value="${esc(d.sessionHours)}">`) +
    field(esc(SSO_TXT.privilegedHours), "o-phours", `<input id="o-phours" type="number" min="1" max="${esc(s.limits.maxHours)}" value="${esc(d.privilegedSessionHours)}">`) +
    field(esc(SSO_TXT.idleMinutes), "o-idle", `<input id="o-idle" type="number" min="${esc(s.limits.minIdle)}" max="${esc(s.limits.maxIdle)}" value="${esc(d.idleMinutes)}">`) +
    field(esc(SSO_TXT.mode), "o-mode", `<select id="o-mode"><option value="Keuzescherm" ${d.signInMode === "Keuzescherm" ? "selected" : ""}>${esc(SSO_TXT.modeChoice)}</option><option value="Automatisch" ${d.signInMode === "Automatisch" ? "selected" : ""}>${esc(SSO_TXT.modeAuto)}</option></select>`) +
    `</div><p class="hint">${esc(SSO_TXT.sessionHelp)}</p></div>${ssoSaveHtml("sessions")}`;
  return h + panelHtml("sso", "connection", connectionHtml) + panelHtml("sso", "claims", claimsHtml) + panelHtml("sso", "sessions", sessionsHtml) + `</div>`;
}

// One save button per tab. The question after another key claim or provider (409) stands in the tab
// where it was asked: Claims for the key claim, Verbinding for the provider.
function ssoSaveHtml(tab) {
  return st.ssoConfirm && st.ssoConfirm.tab === tab
    ? `<div class="warn" role="alert">${esc(st.ssoConfirm.message)}<div class="row"><button class="btn" data-a="ssocancel">${esc(SSO_TXT.cancel)}</button><button class="btn sec" data-a="ssosaveconfirm" data-v="${esc(tab)}">${esc(SSO_TXT.confirmIdentity)}</button></div></div>`
    : `<div class="row"><button class="btn" data-a="ssosave" data-v="${esc(tab)}">${esc(SSO_TXT.save)}</button></div>`;
}

function collectSso() {
  if (!st.ssoDraft || !document.getElementById("sso-form")) return;
  const d = st.ssoDraft, chk = id => document.getElementById(id).checked;
  Object.assign(d, {
    enabled: chk("o-enabled"), authority: val("o-authority"), clientId: val("o-client"), scopes: val("o-scopes"), usePkce: chk("o-pkce"), providerSignOut: chk("o-signout"),
    claimKey: val("o-ckey"), claimEmail: val("o-cmail"), claimDisplayName: val("o-cname"), claimOrganisation: val("o-corg"),
    claimDepartment: val("o-cdept"), claimUsername: val("o-cuser"), claimGivenName: val("o-cgiven"), requireEmail: chk("o-reqmail"),
    sessionHours: +val("o-hours"), privilegedSessionHours: +val("o-phours"), idleMinutes: +val("o-idle"), signInMode: val("o-mode")
  });
  // The secret is kept only while saving; never put back on the screen.
  const secret = val("o-secret");
  if (secret) d.clientSecret = secret;
}

// The fields of each tab of the page SSO (a save button per tab).
const SSO_FIELDS = {
  connection: ["enabled", "authority", "clientId", "scopes", "usePkce", "providerSignOut"],
  claims: ["claimKey", "claimEmail", "claimDisplayName", "claimOrganisation", "claimDepartment", "claimUsername", "claimGivenName", "requireEmail"],
  sessions: ["sessionHours", "privilegedSessionHours", "idleMinutes", "signInMode"]
};
// Saves only the fields of one tab: the other fields go as last loaded from the server (the saved values), so the API
// and the server do not change. Unsaved input in the other tabs stays on the screen. The secret only from Verbinding.
async function saveSso(tab, confirm) {
  const d = st.ssoDraft, fields = SSO_FIELDS[tab] || [];
  const options = Object.assign({}, st.sso.options);
  for (const k of fields) options[k] = d[k];
  const clientSecret = tab === "connection" ? d.clientSecret : "";
  try {
    const r = await api("/api/admin/sso", "PUT", { options, clientSecret, confirmIdentityChange: confirm });
    // loadSso() makes a new draft: the typed secret is gone after a successful save (kept in memory while it fails).
    const others = Object.keys(SSO_FIELDS).filter(x => x !== tab).flatMap(x => SSO_FIELDS[x]).map(k => [k, d[k]]);
    await loadSso();
    for (const [k, v] of others) st.ssoDraft[k] = v;
    st.ok = [r && r.message, r && r.turnedOff ? SSO_TXT.turnedOffAddress : null].filter(Boolean).join(" ") || SSO_TXT.saved;
  } catch (e) {
    if (e.status === 409 && e.data && e.data.error === "ConfirmIdentityChange") { st.ssoConfirm = { tab, message: e.data.message }; return; }
    throw e;
  }
}

// ---------- page TOPdesk ----------
const TD_TXT = {
  title: "TOPdesk",
  lead: "De koppeling met de TOPdesk-API, om straks bij het aanmelden de middelen van een gebruiker op te zoeken en alleen de passende tegels te tonen. De app leest alleen; er wordt niets gewijzigd in TOPdesk. Wijzigingen komen in de auditlog (het applicatiewachtwoord nooit).",
  state: { notConfigured: "De koppeling is nog niet ingesteld.", configured: "De koppeling is ingesteld. Test de verbinding na elke wijziging." },
  waiting: "TOPdesk gaf eerder geen bruikbaar antwoord. De app vraagt TOPdesk pas weer na {0}; een geslaagde test beëindigt dat wachten.",
  connection: "Verbinding",
  // Another address switched the filter off (after the message that the password was wiped).
  filterOff: "Het TOPdesk-filter staat uit. Zet het weer aan op het tabblad Filter na een geslaagde verbindingstest.",
  address: "Adres van TOPdesk",
  addressHelp: "Alleen https:// en de naam van de server (bijvoorbeeld topdesk.voorbeeld.nl), zonder pad. De app voegt /tas/api zelf toe en gebruikt alleen poort 443. Een ander adres wist het opgeslagen applicatiewachtwoord, zodat het nooit naar een andere server gaat.",
  login: "Loginnaam van het API-account", password: "Applicatiewachtwoord",
  passwordState: { set: "✓ Applicatiewachtwoord opgeslagen (versleuteld). Typ hier alleen iets als je het wilt vervangen.", notSet: "Nog geen applicatiewachtwoord ingevuld. Maak het in TOPdesk bij het API-account (Applicatiewachtwoorden); het gewone wachtwoord van het account werkt niet.", unreadable: "Het opgeslagen applicatiewachtwoord is niet meer te ontsleutelen. Voer het opnieuw in." },
  // Placeholder, not a value: an empty field keeps the stored password.
  passwordPlaceholder: "•••••••••• (opgeslagen)",
  passwordClear: "Wachtwoord wissen",
  passwordClearConfirm: "Het opgeslagen applicatiewachtwoord wissen? Zonder wachtwoord kan de app TOPdesk niet vragen.",
  passwordCleared: "Het applicatiewachtwoord is gewist.",
  testHelp: "De test gebruikt de opgeslagen instellingen: sla een wijziging eerst op.",
  test: "Verbinding testen", testBusy: "Bezig met testen…", testOk: "De verbinding met TOPdesk is in orde.", testFailed: "De verbinding met TOPdesk is niet in orde.",
  tested: "Laatste geslaagde test: {0}.", notTested: "Nog geen geslaagde test met dit adres.",
  save: "Opslaan", saved: "De instellingen zijn opgeslagen.",
  // Whether TOPdesk answers, once at the top of the page. {0} = since, {1} = the next attempt.
  healthDown: "Storing sinds {0}: TOPdesk gaf twee keer op rij geen bruikbaar antwoord. Gebruikers zien zolang alle tegels. Volgende poging om {1}.",
  madeUp: "Er is nog geen TOPdesk ingesteld: in deze ontwikkelomgeving gebruikt de app een nagebootste TOPdesk met vaste sjablonen (Laptop, Smartphone, Tablet, Monitor) en de middelen van de testaanmelding.",
  // The tab Filter.
  filter: "Filter op de tegels",
  filterHelp: "Met het filter aan ziet een gebruiker alleen de diensten die bij zijn apparaten in TOPdesk passen. Een dienst zonder Soorten (pagina Diensten, tabblad Middelen) blijft altijd zichtbaar. Geeft TOPdesk geen antwoord, of kent TOPdesk de gebruiker niet, dan ziet die alle tegels. Bestaande afspraken blijven altijd staan.",
  enabled: "TOPdesk-filter aan",
  enabledHelp: "Kan pas aan na een geslaagde verbindingstest met het huidige adres (tabblad Verbinding).",
  showAllLink: "Link Mijn apparaat staat er niet bij tonen",
  showAllLinkHelp: "Onder de tegels een link waarmee de gebruiker alle diensten ziet. Alleen als het filter iets heeft weggelaten.",
  dateField: "Veld met de aanschafdatum",
  dateFieldHelp: "De naam van het veld in TOPdesk Asset Management (standaard purchase-date).",
  yearFallback: "Jaar uit de Middel-ID als terugval",
  yearFallbackHelp: "Heeft een middel geen aanschafdatum, dan telt 31 december van het jaar in de Middel-ID (de twee cijfers na de eerste letter, W22001 is 2022). Uit: zo'n middel telt niet.",
  usernameMissing: "Op de pagina SSO, tabblad Claims, is de claim Gebruikersnaam leeg. Zonder gebruikersnaam kan de app niemand in TOPdesk opzoeken; iedereen ziet dan alle tegels.",
  filterSave: "Filter opslaan", filterSaved: "Het filter is opgeslagen.",
  // Test een gebruiker
  userTest: "Test een gebruiker",
  userTestHelp: "Vul een gebruikersnaam in (het veld Inlognaam netwerk in TOPdesk). De app vraagt TOPdesk nu, ook met het filter uit, en toont welke middelen TOPdesk geeft en welke tegels die gebruiker dan ziet. De auditlog noemt wie testte en de gebruikersnaam.",
  userTestName: "Gebruikersnaam",
  userTestRun: "Testen", userTestBusy: "Bezig met testen…",
  outcome: { Found: "TOPdesk kent deze gebruiker.", PersonUnknown: "TOPdesk kent deze gebruikersnaam niet (of vond meer dan één persoon). Deze gebruiker ziet alle tegels.", NoAnswer: "TOPdesk gaf geen bruikbaar antwoord. Deze gebruiker ziet nu alle tegels.", NotConfigured: "De verbinding met TOPdesk is niet ingesteld. Iedereen ziet alle tegels." },
  notInApp: "Deze gebruikersnaam is (nog) niet bekend in de app: de toegangsregels en persoonlijke uitzonderingen zijn niet meegeteld.",
  filterOffNote: "Het filter staat uit: zo zou het worden als je het aanzet.",
  colAsset: "Middel-ID", colTemplate: "Soort", colPurchased: "Aangeschaft",
  noAssets: "Geen middelen van de Soorten van de diensten.",
  tilesTitle: "Tegels die deze gebruiker ziet",
  noTiles: "Geen enkele tegel: de gebruiker ziet de zin dat er nu geen afspraak te maken is.",
  // {0} = the service ("naam (ondertitel)"), {1} = the asset ids. Whole sentences, without a second pair of brackets.
  tileAssets: "{0}: past door {1}", tileNoAccess: "{0}: zonder toegang (met uitleg)", tileAssetsNoAccess: "{0}: past door {1}, maar zonder toegang (met uitleg)",
  yearOnly: "{0} (uit de Middel-ID)",
  // The fields for the campaign (only for persons who never signed in).
  fieldsTitle: "Organisatie en afdeling voor een campagne",
  fieldsHelp: "Een uitnodigingscampagne past de toegangsregels ook toe op wie zich nog nooit heeft aangemeld. Vul in welk veld van een persoon in TOPdesk de organisatie bevat en welk de afdeling (bijvoorbeeld department of optionalFields1.text1). Leeg: zo iemand krijgt alleen een uitnodiging voor een dienst zonder toegangsregels. Wie zich al eens heeft aangemeld, houdt de gegevens van de aanmelding.",
  orgField: "Veld voor de organisatie", deptField: "Veld voor de afdeling",
  fieldSuggestions: ["department", "branch", "budgetHolder", "personExtraFieldA", "personExtraFieldB"],
  fieldsTopdesk: "In TOPdesk: organisatie {0}, afdeling {1}.",
  fieldsApp: "In de app (laatste aanmelding): organisatie {0}, afdeling {1}.",
  fieldsNone: "TOPdesk gaf voor deze gebruikersnaam geen waarden voor de velden van de organisatie en de afdeling.",
  fieldEmpty: "(leeg)"
};

// ---------- the invitation campaign ----------
const CMP_TXT = {
  title: "Campagnes",
  lead: "Met een campagne nodig je iedereen uit die volgens TOPdesk een middel heeft dat bij een dienst past, met dezelfde regels als de tegels. Stel de campagne in, kijk met Voorbeeld wie een uitnodiging krijgt, en start haar op het tabblad Verzending: de mails gaan dan verspreid over de verzenddagen uit, met herinneringen zolang iemand nog geen afspraak heeft.",
  newCampaign: "Nieuwe campagne",
  none: "Er zijn nog geen campagnes.",
  // Ended campaigns in their own block, closed by default, like "Niet actief (n)".
  endedBlock: "Beëindigd ({0})", noneActive: "Er is geen campagne die loopt, gepauzeerd is of nog een concept is.",
  cols: ["Naam", "Status", "Periode", "Diensten"],
  status: { Concept: "Concept", Running: "Loopt", Paused: "Gepauzeerd", Ended: "Beëindigd" },
  period: "{0} t/m {1}",
  back: "Terug naar de campagnes",
  titleNew: "Nieuwe campagne", titleEdit: "Campagne: {0}",
  name: "Naam", services: "Diensten",
  servicesHelp: "Alleen een actieve dienst met Soorten (tabblad Middelen van de dienst) kan in een campagne. Iedereen krijgt een uitnodiging voor zijn eigen meest passende dienst, zoals op de tegels.",
  noServices: "Er is nog geen actieve dienst met Soorten. Geef een dienst eerst Soorten op het tabblad Middelen.",
  start: "Startdatum", deadline: "Uiterste datum",
  deadlineHelp: "Na de uiterste datum gaan er geen uitnodigingen en herinneringen meer uit; boeken blijft gewoon mogelijk.",
  perDay: "Maximaal aantal mails per verzenddag", perDayHelp: "Uitnodigingen en herinneringen samen.",
  days: "Verzenddagen", dayNames: ["maandag", "dinsdag", "woensdag", "donderdag", "vrijdag"],
  from: "Verzenden vanaf", until: "Verzenden tot",
  windowLabel: "Verzendvenster",
  every: "Dagen tussen herinneringen", max: "Maximaal aantal herinneringen", maxHelp: "0 = geen herinneringen.",
  save: "Opslaan", saveAnyway: "Toch opslaan", remove: "Verwijderen",
  removeTitle: "Campagne verwijderen", removeText: "De campagne {0} wordt verwijderd. Er is nog niets verstuurd.", removeOk: "Verwijderen",
  // An ended campaign deleted with its participants and mails, after typing the name (like a service).
  endedDelTitle: "Campagne {0} verwijderen",
  endedDelWhat: "Deelnemers die verdwijnen: {0}. Mails die verdwijnen: {1}.",
  endedDelExport: "Exporteer eerst de deelnemers (tabblad Deelnemers) als je de lijst wilt bewaren.",
  endedDelAppointments: "De afspraken zelf blijven staan, ook in de agenda van de balie.",
  endedDelFinal: "Dit kan niet ongedaan worden gemaakt.",
  // Only when the check says that mails of this campaign were made or sent today.
  endedDelToday: "Vandaag zijn nog mails van deze campagne verstuurd. Na het verwijderen weet de app niet meer wie vandaag al een mail kreeg: een andere campagne kan deze mensen vandaag dan nog een mail sturen.",
  endedDelType: "Typ ter bevestiging de naam van de campagne: {0}",
  endedDelOk: "Definitief verwijderen", endedDelCancel: "Niet verwijderen", endedDelClose: "Sluiten",
  saveFirst: "Sla de campagne eerst op; daarna kun je een voorbeeld maken.",
  previewHelp: "Het voorbeeld leest alle personen en de middelen van de Soorten uit TOPdesk en past dezelfde regels toe als de tegels. Er gaat niets uit en er wordt niets bewaard; het voorbeeld blijft 10 minuten staan.",
  previewRun: "Voorbeeld maken", previewNone: "Er is nog geen voorbeeld.",
  previewRunning: "Bezig met lezen uit TOPdesk: {0} pagina's gelezen.", previewRunningOne: "Bezig met lezen uit TOPdesk: 1 pagina gelezen.",
  // {0} persons read, {1} of them with an asset of the Soorten, {2} assets, {3} invited; singular and plural as whole sentences.
  previewDone: "{0} personen gelezen, waarvan {1} met een middel van de Soorten, en {2} middelen. {3} uitgenodigd.",
  previewDoneOnePerson: "1 persoon gelezen, waarvan {1} met een middel van de Soorten, en {2} middelen. {3} uitgenodigd.",
  previewDoneOneAsset: "{0} personen gelezen, waarvan {1} met een middel van de Soorten, en 1 middel. {3} uitgenodigd.",
  previewDoneOneEach: "1 persoon gelezen, waarvan {1} met een middel van de Soorten, en 1 middel. {3} uitgenodigd.",
  perServiceTitle: "Uitgenodigd per dienst", colService: "Dienst", colCount: "Aantal",
  reasonsTitle: "Niet uitgenodigd", colReason: "Reden", colInvited: "Uitgenodigd",
  assetsTitle: "Middelen",
  differencesTitle: "Afwijkingen tussen TOPdesk en de aanbieder",
  differencesHelp: "Gebruikers die zich al eens hebben aangemeld en bij wie TOPdesk een andere organisatie of afdeling geeft dan de aanbieder bij de laatste aanmelding. Voor hen gelden de gegevens van de aanmelding.",
  differencesNone: "Geen afwijkingen bij gebruikers die zich al eens hebben aangemeld.",
  colName: "Naam", colUsername: "Gebruikersnaam", colEmail: "E-mailadres", colAssets: "Middelen", colOutcome: "Uitkomst", colKnown: "Al gebruiker",
  colAppOrg: "Organisatie (app)", colTdOrg: "Organisatie (TOPdesk)", colAppDept: "Afdeling (app)", colTdDept: "Afdeling (TOPdesk)",
  yes: "ja", no: "nee",
  listTitle: "Alle gelezen personen",
  search: "Zoeken in de lijst", searchRun: "Zoeken", outcome: "Uitkomst", outcomeAll: "Alle",
  page: "Pagina {0} van {1}", prev: "Vorige", next: "Volgende",
  listEmpty: "Niemand gevonden.",
  // The tabs Teksten and Verzending.
  fixedWhileRunning: "Tijdens een lopende campagne liggen de diensten en de startdatum vast. De andere instellingen gelden meteen voor de volgende mail.",
  endedNoChanges: "Deze campagne is beëindigd; de instellingen kunnen niet meer worden gewijzigd.",
  textsLead: "Elke campagne heeft een eigen tekst voor de uitnodiging en de herinnering. Leeg is de tekst van de app. Een wijziging geldt voor de volgende mail.",
  prefix: "Voorvoegsel van het onderwerp", prefixHelp: "Standaard leeg. Zet hier een naam die gebruikers kennen, bijvoorbeeld [Servicedesk] met een spatie erachter; een handvat voor regels in Outlook en de mailgateway. Hooguit {0} tekens.",
  invitationSubject: "Onderwerp van de uitnodiging", reminderSubject: "Onderwerp van de herinnering",
  subjectHelp: "Leeg is het onderwerp van de app: {0}. Invulplaatsen: {naam}, {dienst}, {middelen}, {uiterlijk}.",
  invitationText: "Tekst van de uitnodiging", reminderText: "Tekst van de herinnering",
  placeholders: "Invulplaatsen: {aanhef}, {naam}, {dienst}, {middelen} (de opsomming, zoals “Laptop W22007 en Smartphone G20005”), {link} (de kalender van de dienst) en {uiterlijk} (de uiterste datum).",
  fillDefault: "Tekst van de app invullen", mailPreview: "Voorbeeld", mailPreviewTitle: "Voorbeeld van de mail", previewSubject: "Onderwerp: {0}",
  textsSave: "Teksten opslaan",
  sendingLead: "Starten leest TOPdesk opnieuw en bewaart alleen wie wordt uitgenodigd. Daarna gaan de mails uit op de verzenddagen, binnen het venster, gelijk verdeeld, met hooguit het aantal per verzenddag (uitnodigingen en herinneringen samen). Vlak vóór elke mail kijkt de app opnieuw in TOPdesk: wie niet meer past, valt af.",
  stateTitle: "Stand", stateLine: "Status: {0}.",
  colState: "Stand",
  states: { waiting: "Wacht op de uitnodiging", invited: "Uitgenodigd, nog geen afspraak", booked: "Geboekt", bookedLate: "Geboekt (na de uiterste datum)", dropped: "Afgevallen", failed: "Mislukt" },
  // Labels with a number, so singular and plural never matter.
  sentLine: "Verstuurde uitnodigingen: {0}. Verstuurde herinneringen: {1}. Vandaag verstuurd: {2}.",
  // The same rule as the filter Niet gereageerd on the tab Deelnemers.
  noResponseLine: "Niet gereageerd: {0}.",
  // {0} = the day, {1} = the time, {2} = the number; "now" when a mail may go at once (in the next round of a minute).
  nextLine: "Volgende verzending: {0} vanaf {1}, ongeveer {2} mails.",
  nextLineOne: "Volgende verzending: {0} vanaf {1}, ongeveer 1 mail.",
  nextNow: "Volgende verzending: nu (binnen een minuut), ongeveer {2} mails.",
  nextNowOne: "Volgende verzending: nu (binnen een minuut), ongeveer 1 mail.",
  windowLine: "Verzendvenster: {0}.",
  nextNone: "Er is geen volgende verzending gepland.",
  reasonsSending: "Afgevallen of mislukt, met de reden",
  start: "Starten", pause: "Pauzeren", resume: "Hervatten", end: "Beëindigen",
  startNeedsPreview: "Maak eerst een voorbeeld op het tabblad Voorbeeld; daarna kun je starten.",
  startTitle: "Campagne starten",
  startText: "Volgens het voorbeeld worden {0} mensen uitgenodigd. Starten leest TOPdesk nu opnieuw; het aantal kan daardoor iets anders zijn.",
  startTextOne: "Volgens het voorbeeld wordt 1 persoon uitgenodigd. Starten leest TOPdesk nu opnieuw; het aantal kan daardoor iets anders zijn.",
  startText2: "Controleer vooraf dat de toegestane ontvangstdomeinen kloppen. De mails gaan vanaf de startdatum uit, op de verzenddagen.",
  startOk: "Starten",
  previewAfterStart: "Het voorbeeld is gebruikt voor Starten; de stand staat op het tabblad Verzending. Maak zo nodig een nieuw voorbeeld.",
  starting: "Bezig met starten: {0} pagina's gelezen.", startingOne: "Bezig met starten: 1 pagina gelezen.",
  endTitle: "Campagne beëindigen", endText: "Na beëindigen gaan er voor {0} geen mails meer uit; dat is niet terug te draaien. Boeken blijft gewoon mogelijk.", endOk: "Beëindigen",
  testTitle: "Testmail versturen",
  testHelp: "Stuur de uitnodiging of de herinnering met de opgeslagen tekst en verzonnen gegevens (Jan Voorbeeld, Laptop W22001 en Smartphone G21001) naar een adres in de toegestane ontvangstdomeinen. Nooit met de gegevens van een echte deelnemer.",
  testKind: "Soort mail", kinds: { invitation: "Uitnodiging", reminder: "Herinnering" },
  testAddress: "E-mailadres", testSend: "Testmail versturen", testBusy: "Bezig met versturen…",
  // The tab Deelnemers, Nieuwe deelnemers zoeken and the outlook of the free places.
  partsConcept: "Deze campagne is nog een concept: er zijn pas deelnemers na Starten.",
  partsLead: "Iedereen die bij Starten of later met Nieuwe deelnemers zoeken in de campagne is gekomen, met de stand van de mails. Niet gereageerd: uitgenodigd en nog geen afspraak, terwijl alle herinneringen zijn verstuurd en daarna nog een herinneringstermijn voorbij is, of de uiterste datum voorbij is.",
  partsCleaned: "De deelnemers van deze campagne zijn na de bewaartermijn verwijderd; er is niets meer te tonen.",
  partsLoading: "Bezig met laden…",
  partState: "Stand", partStateAll: "Alle",
  partFilters: { Waiting: "Wacht op de uitnodiging", Invited: "Uitgenodigd, nog geen afspraak", NoResponse: "Niet gereageerd", Booked: "Geboekt",
    BookedLate: "Geboekt (na de uiterste datum)", Dropped: "Afgevallen", Failed: "Mislukt" },
  // In an ended campaign "waiting" means never invited (the same text as CampaignFollowUpTexts.WaitingEnded).
  waitingEnded: "Niet uitgenodigd (campagne beëindigd)",
  partSearch: "Zoeken in naam, gebruikersnaam, e-mailadres, dienst of middel", partSearchRun: "Zoeken",
  partsTotal: "{0} deelnemers gevonden.", partsTotalOne: "1 deelnemer gevonden.",
  partsNone: "Geen deelnemers met deze keuze.",
  exportCsv: "Exporteren naar CSV", exportXlsx: "Exporteren naar Excel", exportBusy: "Bestand wordt gemaakt…", exportDone: "Het bestand {0} is gemaakt.",
  exportHelp: "De export heeft dezelfde kolommen en dezelfde keuze als de lijst (hooguit 50.000 rijen) en wordt niet op de server bewaard.",
  newTitle: "Nieuwe deelnemers zoeken",
  newHelp: "Leest TOPdesk opnieuw met dezelfde regels als Starten en toont wie nu een uitnodiging zou krijgen en nog geen deelnemer is. Wie eerder is afgevallen, komt niet opnieuw in de campagne. Er komt pas iemand bij na Toevoegen; nooit vanzelf.",
  newRun: "Nieuwe deelnemers zoeken",
  newNotPossible: "Nieuwe deelnemers zoeken kan alleen bij een campagne die loopt of gepauzeerd is, vóór de uiterste datum.",
  newRunning: "Bezig met zoeken: {0} pagina's gelezen.", newRunningOne: "Bezig met zoeken: 1 pagina gelezen.",
  newFound: "{0} nieuwe deelnemers gevonden.", newFoundOne: "1 nieuwe deelnemer gevonden.", newFoundNone: "Er zijn geen nieuwe deelnemers.",
  // A label with a number, so singular and plural never matter.
  newDropped: "Eerder afgevallen en nu weer passend (komen niet opnieuw in de campagne): {0}.",
  newAdd: "Toevoegen", addTitle: "Nieuwe deelnemers toevoegen",
  addText: "Volgens het zoeken komen er {0} nieuwe deelnemers bij. Toevoegen leest TOPdesk nu opnieuw; het aantal kan daardoor iets anders zijn.",
  addTextOne: "Volgens het zoeken komt er 1 nieuwe deelnemer bij. Toevoegen leest TOPdesk nu opnieuw; het aantal kan daardoor iets anders zijn.",
  addText2: "Nieuwe deelnemers krijgen de stand Wacht op de uitnodiging en gaan mee in de gewone verzending, binnen het aantal per verzenddag.",
  addOk: "Toevoegen",
  adding: "Bezig met toevoegen: {0} pagina's gelezen.", addingOne: "Bezig met toevoegen: 1 pagina gelezen.",
  previewAfterSearch: "Het laatste voorbeeld was Nieuwe deelnemers zoeken; dat staat op het tabblad Verzending. Maak zo nodig een nieuw voorbeeld."
};
const CMP_PAGE = 50;
// The columns of the table Deelnemers (ParticipantTable.Columns on the server) with their own layout.
const PART_COL_CLASS = { "E-mailadres": "p-mail", "Reden": "p-reason", "Uitgenodigd op": "nowrap", "Laatste mail": "nowrap", "Herinneringen": "nowrap" };

async function loadCampaigns() {
  st.cmp = await api("/api/admin/campaigns");
  st.cmpEdit = null; st.cmpPreview = null; st.cmpSearch = ""; st.cmpOutcome = ""; st.cmpPage = 1; st.cmpSending = null; st.cmpMailPreview = null; st.cmpParts = null;
}

// The tab Deelnemers: a page of 50 from the server, with the state and the search text in the body.
async function loadParts(id) {
  const d = st.cmpParts && st.cmpParts.id === id ? st.cmpParts : { id, state: "", search: "", page: 1, data: null };
  d.data = await api(`/api/admin/campaigns/${id}/participants`, "POST", { state: d.state, search: d.search, page: d.page });
  d.page = d.data.page;
  st.cmpParts = d;
}

async function exportParts(format) {
  const d = st.cmpParts;
  if (!d || st.cmpPartsBusy) return;
  st.cmpPartsBusy = true; render();
  try {
    const f = await api(`/api/admin/campaigns/${d.id}/participants/export`, "POST", { state: d.state, search: d.search, format }, true);
    downloadBlob(f);
    st.ok = fmt(CMP_TXT.exportDone, f.name);
  } finally { st.cmpPartsBusy = false; }
}

function campaignParticipantsHtml() {
  const c = st.cmpEdit;
  if (!c.id || c.status === "Concept") return `<div class="box"><p class="note" id="cm-parts-state">${esc(CMP_TXT.partsConcept)}</p></div>`;
  let h = `<div class="box" id="cmp-parts"><p class="hint">${esc(CMP_TXT.partsLead)}</p>`;
  const d = st.cmpParts && st.cmpParts.id === c.id ? st.cmpParts : null;
  if (!d || !d.data) return h + `<p class="note" id="cm-parts-state">${esc(CMP_TXT.partsLoading)}</p></div>`;
  const r = d.data;
  if (r.cleaned) return h + `<p class="note" id="cm-parts-state">${esc(CMP_TXT.partsCleaned)}</p></div>`;
  h += `<div class="grid">` +
    field(esc(CMP_TXT.partState), "cm-pstate", `<select id="cm-pstate"><option value="">${esc(CMP_TXT.partStateAll)}</option>` +
      r.filters.map(x => `<option value="${esc(x)}"${x === d.state ? " selected" : ""}>${esc(x === "Waiting" && r.status === "Ended" ? CMP_TXT.waitingEnded : CMP_TXT.partFilters[x] || x)}</option>`).join("") + `</select>`) +
    field(esc(CMP_TXT.partSearch), "cm-psearch", `<input id="cm-psearch" value="${esc(d.search)}" maxlength="100">`) +
    `</div><div class="row"><button class="btn sec" data-a="cmppartsearch">${esc(CMP_TXT.partSearchRun)}</button></div>`;
  h += toolbarHtml([
    toolBtnHtml(`data-a="cmpexport" data-v="xlsx"${st.cmpPartsBusy ? " disabled" : ""}`, st.cmpPartsBusy ? CMP_TXT.exportBusy : CMP_TXT.exportXlsx, true),
    toolBtnHtml(`data-a="cmpexport" data-v="csv"${st.cmpPartsBusy ? " disabled" : ""}`, st.cmpPartsBusy ? CMP_TXT.exportBusy : CMP_TXT.exportCsv)]) +
    `<p class="hint">${esc(CMP_TXT.exportHelp)}</p>`;
  h += `<p id="cm-parts-total" role="status">${esc(fmt(plural(r.total, CMP_TXT.partsTotalOne, CMP_TXT.partsTotal), r.total))}</p>`;
  if (!r.rows.length) return h + `<p id="cm-parts-none">${esc(CMP_TXT.partsNone)}</p></div>`;
  // The table fits on 1366 pixels; dates and the number stay on one line, Reden keeps a width.
  const cls = r.columns.map(x => PART_COL_CLASS[x] || "");
  h += `<div class="scroll"><table id="cm-parts" class="parts-table"><thead><tr>${r.columns.map((x, i) => `<th${cls[i] === "p-reason" ? ` class="p-reason"` : ""}>${esc(x)}</th>`).join("")}</tr></thead><tbody>` +
    r.rows.map(row => `<tr>${row.map((x, i) => `<td${cls[i] ? ` class="${esc(cls[i])}"` : ""}>${esc(x)}</td>`).join("")}</tr>`).join("") + `</tbody></table></div>`;
  if (r.pages > 1) h += `<div class="row"><button class="btn sec" data-a="cmppartpage" data-v="${esc(r.page - 1)}"${r.page > 1 ? "" : " disabled"}>${esc(CMP_TXT.prev)}</button>` +
    `<span id="cm-parts-page">${esc(fmt(CMP_TXT.page, r.page, r.pages))}</span>` +
    `<button class="btn sec" data-a="cmppartpage" data-v="${esc(r.page + 1)}"${r.page < r.pages ? "" : " disabled"}>${esc(CMP_TXT.next)}</button></div>`;
  return h + `</div>`;
}

// Nieuwe deelnemers zoeken on the tab Verzending: the search in the background, then Toevoegen.
function newPeopleHtml(s) {
  const c = st.cmpEdit;
  if (!(c.status === "Running" || c.status === "Paused")) return "";
  let h = `<div class="box" id="cm-new"><b>${esc(CMP_TXT.newTitle)}</b><p class="hint">${esc(CMP_TXT.newHelp)}</p>`;
  const p = st.cmpPreview && (st.cmpPreview.mode === "search" || st.cmpPreview.mode === "add") ? st.cmpPreview : null;
  const busy = p && p.status === "running";
  if (s && !s.canSearchNew) return h + `<p class="note" id="cm-new-state">${esc(CMP_TXT.newNotPossible)}</p></div>`;
  h += `<div class="row"><button class="btn sec" data-a="cmpnewsearch"${busy ? ` disabled aria-busy="true"` : ""}>${esc(CMP_TXT.newRun)}</button></div>`;
  if (!p) return h + `</div>`;
  if (p.status === "running") return h + `<p class="note" role="status" id="cm-new-state">${esc(fmt(plural(p.pages || 0,
    p.mode === "add" ? CMP_TXT.addingOne : CMP_TXT.newRunningOne, p.mode === "add" ? CMP_TXT.adding : CMP_TXT.newRunning), p.pages || 0))}</p></div>`;
  if (p.status === "failed") return h + `<p class="warn" role="alert" id="cm-new-state">${esc(p.error || "")}</p></div>`;
  if (p.mode === "add") return h + `</div>`;
  h += `<p id="cm-new-state" role="status">${esc(p.found === 0 ? CMP_TXT.newFoundNone : fmt(plural(p.found, CMP_TXT.newFoundOne, CMP_TXT.newFound), p.found))}</p>`;
  if (p.previouslyDropped) h += `<p id="cm-new-dropped">${esc(fmt(CMP_TXT.newDropped, p.previouslyDropped))}</p>`;
  if (p.room) h += `<p id="cm-new-room">${esc(p.room)}</p>` + (p.roomWarning ? `<p class="warn" role="status" id="cm-new-room-warn">${esc(p.roomWarning)}</p>` : "");
  if (p.found > 0) {
    h += `<div class="scroll"><table id="cm-new-list"><thead><tr>${[CMP_TXT.colName, CMP_TXT.colUsername, CMP_TXT.colEmail, CMP_TXT.colService, CMP_TXT.colAssets].map(x => `<th>${esc(x)}</th>`).join("")}</tr></thead><tbody>` +
      p.list.map(x => `<tr>${[x.name, x.username, x.email, x.service, x.assets].map(v => `<td>${esc(v)}</td>`).join("")}</tr>`).join("") + `</tbody></table></div>` +
      `<div class="row"><button class="btn" data-a="cmpnewadd">${esc(CMP_TXT.newAdd)}</button></div>`;
  }
  return h + `</div>`;
}

// After starting or another change of the status: the campaign, the list and the state of the sending again.
async function reloadCampaign(id) {
  st.cmp = await api("/api/admin/campaigns");
  const fresh = st.cmp.campaigns.find(x => x.id === id);
  if (fresh) st.cmpEdit = JSON.parse(JSON.stringify(fresh));
  st.cmpSending = await api(`/api/admin/campaigns/${id}/sending`);
  if (st.cmpEdit && st.cmpEdit.id === id && st.cmpSending.status) st.cmpEdit.status = st.cmpSending.status;
}

// The state of the sending again, without the campaign itself (opening the tab Verzending, after saving the settings).
async function refreshSending(id) {
  st.cmpSending = await api(`/api/admin/campaigns/${id}/sending`);
  if (st.cmpEdit && st.cmpEdit.id === id && st.cmpSending.status) st.cmpEdit.status = st.cmpSending.status;
}

function campaignsHtml() {
  if (!st.cmp) return "";
  if (st.cmpEdit) return campaignHtml();
  const d = st.cmp;
  let h = `<h1>${esc(CMP_TXT.title)}</h1><p class="lead">${esc(CMP_TXT.lead)}</p>` + toolbarHtml([toolBtnHtml(`data-a="cmpnew"`, CMP_TXT.newCampaign, true)]);
  if (!d.campaigns.length) return h + `<p class="note">${esc(CMP_TXT.none)}</p>`;
  const order = { Running: 0, Paused: 1, Concept: 2 };
  const live = d.campaigns.filter(c => c.status !== "Ended").map((c, i) => ({ c, i }))
    .sort((a, b) => (order[a.c.status] ?? 3) - (order[b.c.status] ?? 3) || a.i - b.i).map(x => x.c);
  const ended = d.campaigns.filter(c => c.status === "Ended");
  const tableHtml = (list, id) => `<div class="scroll"><table id="${esc(id)}"><thead><tr>${CMP_TXT.cols.map(c => `<th>${esc(c)}</th>`).join("")}</tr></thead><tbody>` +
    list.map(c => `<tr><td><button type="button" class="link-btn" data-a="cmpopen" data-v="${esc(c.id)}">${esc(c.name)}</button></td>` +
      `<td>${esc(CMP_TXT.status[c.status] || c.status)}</td><td class="nowrap">${esc(fmt(CMP_TXT.period, c.startDate, c.deadline))}</td><td>${esc(c.services.join(", "))}</td></tr>`).join("") +
    `</tbody></table></div>`;
  h += live.length ? tableHtml(live, "cmp-list") : `<p class="note" id="cmp-none-live">${esc(CMP_TXT.noneActive)}</p>`;
  if (ended.length)
    h += `<details id="cmp-ended" class="box" ${st.cmpEndedOpen ? "open" : ""}><summary><b>${esc(fmt(CMP_TXT.endedBlock, ended.length))}</b></summary>${tableHtml(ended, "cmp-ended-list")}</details>`;
  return h;
}

function campaignHtml() {
  const c = st.cmpEdit, d = st.cmp;
  const title = c.id ? fmt(CMP_TXT.titleEdit, c.name) : CMP_TXT.titleNew;
  const servicesHtml = d.services.length
    ? `<div class="checks check-cols" role="group" aria-labelledby="cm-svc-label">` + d.services.map(x =>
        `<label class="check"><input type="checkbox" class="cm-svc" value="${esc(x.id)}" ${c.serviceIds.includes(x.id) ? "checked" : ""}${c.status !== "Concept" ? " disabled" : ""}> ${esc(x.name)}</label>`).join("") + `</div>`
    : `<p class="warn">${esc(CMP_TXT.noServices)}</p>`;
  const daysHtml = `<div class="checks" role="group" aria-labelledby="cm-days-label">` + CMP_TXT.dayNames.map((n, i) =>
    `<label class="check"><input type="checkbox" class="cm-day" value="${esc(i + 1)}" ${c.sendDays.includes(i + 1) ? "checked" : ""}> ${esc(n)}</label>`).join("") + `</div>`;
  // While running the services and the start are fixed; an ended campaign cannot change.
  const live = c.status === "Running" || c.status === "Paused", ended = c.status === "Ended";
  const settingsHtml = `<div class="box">` + (live ? `<p class="hint" id="cm-fixed">${esc(CMP_TXT.fixedWhileRunning)}</p>` : ended ? `<p class="hint" id="cm-fixed">${esc(CMP_TXT.endedNoChanges)}</p>` : "") + `<div class="grid">` +
    field(esc(CMP_TXT.name), "cm-name", `<input id="cm-name" maxlength="80" value="${esc(c.name)}">`) + `</div>
<p id="cm-svc-label"><b>${esc(CMP_TXT.services)}</b></p><p class="hint">${esc(CMP_TXT.servicesHelp)}</p>${servicesHtml}
<div class="grid">` +
    field(esc(CMP_TXT.start), "cm-start", `<input id="cm-start" type="date" value="${esc(c.startDate)}"${live || ended ? " disabled" : ""}>`) +
    field(esc(CMP_TXT.deadline), "cm-deadline", `<input id="cm-deadline" type="date" value="${esc(c.deadline)}" aria-describedby="cm-deadline-help">`) +
    `</div><p id="cm-deadline-help" class="hint">${esc(CMP_TXT.deadlineHelp)}</p><div class="grid">` +
    field(esc(CMP_TXT.perDay), "cm-per", `<input id="cm-per" type="number" min="1" max="2000" value="${esc(c.perSendDay)}" aria-describedby="cm-per-help">`) +
    `</div><p id="cm-per-help" class="hint">${esc(CMP_TXT.perDayHelp)}</p>
<p id="cm-days-label"><b>${esc(CMP_TXT.days)}</b></p>${daysHtml}<div class="grid">` +
    field(esc(CMP_TXT.from), "cm-from-h", timeField({ id: "cm-from", label: CMP_TXT.from, value: c.sendFrom })) +
    field(esc(CMP_TXT.until), "cm-until-h", timeField({ id: "cm-until", label: CMP_TXT.until, value: c.sendUntil })) +
    field(esc(CMP_TXT.every), "cm-every", `<input id="cm-every" type="number" min="1" max="30" value="${esc(c.reminderEveryDays)}">`) +
    field(esc(CMP_TXT.max), "cm-max", `<input id="cm-max" type="number" min="0" max="10" value="${esc(c.maxReminders)}" aria-describedby="cm-max-help">`) +
    `</div><p id="cm-max-help" class="hint">${esc(CMP_TXT.maxHelp)}</p><div class="row"><button class="btn" data-a="cmpsave"${ended ? " disabled" : ""}>${esc(CMP_TXT.save)}</button>` +
    (c.id && c.status === "Concept" ? `<button class="btn sec" data-a="cmpdelete">${esc(CMP_TXT.remove)}</button>` : "") +
    (c.id && ended ? `<button class="btn sec" data-a="cmpdeleteended">${esc(CMP_TXT.remove)}</button>` : "") + `</div></div>`;
  const previewHtml = `<div class="box"><p class="hint">${esc(CMP_TXT.previewHelp)}</p>` +
    (c.id ? `<div class="row"><button class="btn" data-a="cmppreview"${st.cmpPreview && st.cmpPreview.status === "running" ? ` disabled aria-busy="true"` : ""}>${esc(CMP_TXT.previewRun)}</button></div>` + previewBodyHtml()
      : `<p class="note">${esc(CMP_TXT.saveFirst)}</p>`) + `</div>`;
  return `<button class="back" data-a="cmpback">${esc(CMP_TXT.back)}</button><h1>${esc(title)}</h1>` +
    `<div id="cmp-form">${tabsHtml("campaign")}${panelHtml("campaign", "settings", settingsHtml)}${panelHtml("campaign", "texts", campaignTextsHtml())}` +
    `${panelHtml("campaign", "sending", campaignSendingHtml())}${panelHtml("campaign", "participants", campaignParticipantsHtml())}${panelHtml("campaign", "preview", previewHtml)}</div>`;
}

function campaignTextsHtml() {
  const c = st.cmpEdit, t = st.cmp.texts, p = st.cmpMailPreview;
  if (!c.id) return `<div class="box"><p class="note">${esc(CMP_TXT.saveFirst)}</p></div>`;
  const ended = c.status === "Ended";
  return `<div class="box" id="cmp-texts"><p class="hint">${esc(CMP_TXT.textsLead)}</p><div class="grid">` +
    field(esc(CMP_TXT.prefix), "cm-prefix", `<input id="cm-prefix" maxlength="${esc(t.maxPrefix)}" value="${esc(c.subjectPrefix)}" aria-describedby="cm-prefix-help">`) + `</div>
<p class="hint" id="cm-prefix-help">${esc(fmt(CMP_TXT.prefixHelp, t.maxPrefix))}</p><div class="grid">` +
    field(esc(CMP_TXT.invitationSubject), "cm-isub", `<input id="cm-isub" maxlength="${esc(t.maxSubject)}" value="${esc(c.invitationSubject)}" placeholder="${esc(t.invitationSubject)}" aria-describedby="cm-isub-help">`) + `</div>
<p class="hint" id="cm-isub-help">${esc(fmt(CMP_TXT.subjectHelp, t.invitationSubject))}</p>
<div class="box"><b id="cm-inv-label">${esc(CMP_TXT.invitationText)}</b>${editorBox("cm-inv", "cm-inv-label", CMP_TXT.invitationText)}
<div class="row"><button class="btn sec" data-a="cmpdefault" data-v="invitation">${esc(CMP_TXT.fillDefault)}</button><button class="btn sec" data-a="cmpmailpreview" data-v="invitation">${esc(CMP_TXT.mailPreview)}</button></div></div>
<div class="grid">` +
    field(esc(CMP_TXT.reminderSubject), "cm-rsub", `<input id="cm-rsub" maxlength="${esc(t.maxSubject)}" value="${esc(c.reminderSubject)}" placeholder="${esc(t.reminderSubject)}" aria-describedby="cm-rsub-help">`) + `</div>
<p class="hint" id="cm-rsub-help">${esc(fmt(CMP_TXT.subjectHelp, t.reminderSubject))}</p>
<div class="box"><b id="cm-rmd-label">${esc(CMP_TXT.reminderText)}</b>${editorBox("cm-rmd", "cm-rmd-label", CMP_TXT.reminderText)}
<div class="row"><button class="btn sec" data-a="cmpdefault" data-v="reminder">${esc(CMP_TXT.fillDefault)}</button><button class="btn sec" data-a="cmpmailpreview" data-v="reminder">${esc(CMP_TXT.mailPreview)}</button></div></div>
<p class="hint">${esc(CMP_TXT.placeholders)}</p>` +
    (p ? `<section class="box" aria-label="${esc(CMP_TXT.mailPreviewTitle)}"><b>${esc(CMP_TXT.mailPreviewTitle)}</b><p class="hint" id="cm-mail-subject">${esc(fmt(CMP_TXT.previewSubject, p.subject))}</p>
${p.note ? `<div class="warn" role="status">${esc(p.note)}</div>` : ""}
<iframe class="mail-preview" id="cm-mail-frame" sandbox="" referrerpolicy="no-referrer" title="${esc(CMP_TXT.mailPreviewTitle)}" src="${esc(localUrl(p.url))}"></iframe>
<p class="hint">${esc(APPT_TXT.previewLinks)}</p></section>` : "") +
    `<div class="row"><button class="btn" data-a="cmptextsave"${ended ? " disabled" : ""}>${esc(CMP_TXT.textsSave)}</button></div></div>`;
}

function campaignSendingHtml() {
  const c = st.cmpEdit, s = st.cmpSending;
  if (!c.id) return `<div class="box"><p class="note">${esc(CMP_TXT.saveFirst)}</p></div>`;
  let h = `<div class="box" id="cmp-sending"><p class="hint">${esc(CMP_TXT.sendingLead)}</p><h2>${esc(CMP_TXT.stateTitle)}</h2>` +
    `<p id="cm-state" role="status">${esc(fmt(CMP_TXT.stateLine, CMP_TXT.status[c.status] || c.status))}</p>`;
  if (s && s.notice) h += `<div class="warn" role="status" id="cm-notice">${esc(s.notice)}</div>`;
  const p = st.cmpPreview;
  if (p && p.start) h += p.status === "running" ? `<p class="note" role="status" id="cm-starting">${esc(fmt(plural(p.pages || 0, CMP_TXT.startingOne, CMP_TXT.starting), p.pages || 0))}</p>`
    : p.status === "failed" ? `<p class="warn" role="alert" id="cm-starting">${esc(p.error || "")}</p>` : "";
  if (s && c.status !== "Concept") {
    const rowsHtml = Object.keys(CMP_TXT.states).map(k => `<tr><td>${esc(k === "waiting" && c.status === "Ended" ? CMP_TXT.waitingEnded : CMP_TXT.states[k])}</td><td>${esc(String(s[k]))}</td></tr>`).join("");
    h += `<div class="scroll"><table id="cm-counts"><thead><tr><th>${esc(CMP_TXT.colState)}</th><th>${esc(CMP_TXT.colCount)}</th></tr></thead><tbody>${rowsHtml}</tbody></table></div>` +
      `<p id="cm-sent">${esc(fmt(CMP_TXT.sentLine, s.invitationsSent, s.remindersSent, s.sentToday))}</p>` +
      `<p id="cm-noresponse">${esc(fmt(CMP_TXT.noResponseLine, s.noResponse))}</p>` +
      `<p id="cm-next">${esc(!s.nextDay ? CMP_TXT.nextNone : s.nextNow ? fmt(plural(s.nextCount, CMP_TXT.nextNowOne, CMP_TXT.nextNow), s.nextDay, s.nextAt, s.nextCount)
        : fmt(plural(s.nextCount, CMP_TXT.nextLineOne, CMP_TXT.nextLine), s.nextDay, s.nextAt, s.nextCount))}</p><p class="hint" id="cm-window">${esc(fmt(CMP_TXT.windowLine, s.window))}</p>` +
      (s.room ? `<p id="cm-room">${esc(s.room)}</p>` + (s.roomWarning ? `<p class="warn" role="status" id="cm-room-warn">${esc(s.roomWarning)}</p>` : "") : "");
    if (s.reasons.length) h += `<p><b>${esc(CMP_TXT.reasonsSending)}</b></p><div class="scroll"><table id="cm-drop-reasons"><thead><tr><th>${esc(CMP_TXT.colReason)}</th><th>${esc(CMP_TXT.colCount)}</th></tr></thead><tbody>` +
      s.reasons.map(r => `<tr><td>${esc(r.text)}</td><td>${esc(String(r.count))}</td></tr>`).join("") + `</tbody></table></div>`;
  }
  const busy = p && p.start && p.status === "running";
  const buttonsHtml = c.status === "Concept" ? `<button class="btn" data-a="cmpstart"${busy ? ` disabled aria-busy="true"` : ""}>${esc(CMP_TXT.start)}</button>`
    : c.status === "Running" ? `<button class="btn sec" data-a="cmppause">${esc(CMP_TXT.pause)}</button><button class="btn sec" data-a="cmpend">${esc(CMP_TXT.end)}</button>`
    : c.status === "Paused" ? `<button class="btn" data-a="cmpresume">${esc(CMP_TXT.resume)}</button><button class="btn sec" data-a="cmpend">${esc(CMP_TXT.end)}</button>` : "";
  if (buttonsHtml) h += `<div class="row">${buttonsHtml}</div>`;
  h += newPeopleHtml(s);
  const d = st.cmpTest || { kind: "invitation", address: "" };
  h += `<div class="box"><b>${esc(CMP_TXT.testTitle)}</b><p class="hint" id="cm-test-help">${esc(CMP_TXT.testHelp)}</p><div class="grid">` +
    field(esc(CMP_TXT.testKind), "cm-testkind", `<select id="cm-testkind">` + Object.keys(CMP_TXT.kinds).map(k => `<option value="${esc(k)}" ${d.kind === k ? "selected" : ""}>${esc(CMP_TXT.kinds[k])}</option>`).join("") + `</select>`) +
    field(esc(CMP_TXT.testAddress), "cm-testaddress", `<input id="cm-testaddress" type="email" maxlength="254" spellcheck="false" value="${esc(d.address)}" aria-describedby="cm-test-help">`) +
    `</div><div class="row"><button class="btn sec" data-a="cmptest"${st.cmpTesting ? ' disabled aria-busy="true"' : ""}>${esc(st.cmpTesting ? CMP_TXT.testBusy : CMP_TXT.testSend)}</button></div></div></div>`;
  return h;
}

function previewBodyHtml() {
  const p = st.cmpPreview;
  if (!p || p.status === "none") return `<p class="note" id="cmp-preview-state">${esc(CMP_TXT.previewNone)}</p>`;
  // Starten used the preview (its state is on the tab Verzending); a new preview shows the counts again.
  if (p.start) return `<p class="note" id="cmp-preview-state">${esc(CMP_TXT.previewAfterStart)}</p>`;
  if (p.mode === "search" || p.mode === "add") return `<p class="note" id="cmp-preview-state">${esc(CMP_TXT.previewAfterSearch)}</p>`;
  if (p.status === "running") return `<p class="note" id="cmp-preview-state" role="status">${esc(fmt(plural(p.pages || 0, CMP_TXT.previewRunningOne, CMP_TXT.previewRunning), p.pages || 0))}</p>`;
  if (p.status === "failed") return `<p class="warn" id="cmp-preview-state" role="alert">${esc(p.error || "")}</p>`;
  const tableHtml = (heads, rows) => `<div class="scroll"><table><thead><tr>${heads.map(x => `<th>${esc(x)}</th>`).join("")}</tr></thead><tbody>` +
    rows.map(r => `<tr>${r.map(x => `<td>${esc(x)}</td>`).join("")}</tr>`).join("") + `</tbody></table></div>`;
  const done = p.personsRead === 1 ? plural(p.assetsRead, CMP_TXT.previewDoneOneEach, CMP_TXT.previewDoneOnePerson)
    : plural(p.assetsRead, CMP_TXT.previewDoneOneAsset, CMP_TXT.previewDone);
  let h = `<p id="cmp-preview-state" role="status">${esc(fmt(done, p.personsRead, p.personsWithAssets, p.assetsRead, p.invited))}</p><p id="cmp-forecast">${esc(p.forecast)}</p>` +
    (p.room ? `<p id="cmp-room">${esc(p.room)}</p>` + (p.roomWarning ? `<p class="warn" role="status" id="cmp-room-warn">${esc(p.roomWarning)}</p>` : "") : "");
  if (p.perService.length) h += `<p><b>${esc(CMP_TXT.perServiceTitle)}</b></p>` + tableHtml([CMP_TXT.colService, CMP_TXT.colCount], p.perService.map(x => [x.service, x.count]));
  if (p.reasons.length) h += `<p><b>${esc(CMP_TXT.reasonsTitle)}</b></p><div id="cmp-reasons">` + tableHtml([CMP_TXT.colReason, CMP_TXT.colCount], p.reasons.map(x => [x.text, x.count])) + `</div>`;
  if (p.onlyLocation || p.assetCounts.length) {
    h += `<p><b>${esc(CMP_TXT.assetsTitle)}</b></p>` + (p.onlyLocation ? `<p class="hint" id="cmp-only-location">${esc(p.onlyLocation)}</p>` : "");
    if (p.assetCounts.length) h += tableHtml([CMP_TXT.colReason, CMP_TXT.colCount], p.assetCounts.map(x => [x.text, x.count]));
  }
  h += `<p><b>${esc(CMP_TXT.differencesTitle)}</b></p><p class="hint">${esc(CMP_TXT.differencesHelp)}</p>` + (p.differences.length
    ? `<div id="cmp-differences">` + tableHtml([CMP_TXT.colName, CMP_TXT.colUsername, CMP_TXT.colAppOrg, CMP_TXT.colTdOrg, CMP_TXT.colAppDept, CMP_TXT.colTdDept],
        p.differences.map(x => [x.name, x.username, x.appOrganization, x.topdeskOrganization, x.appDepartment, x.topdeskDepartment])) + `</div>`
    : `<p id="cmp-differences">${esc(CMP_TXT.differencesNone)}</p>`);
  // The list: an outcome, search and pages of 50, in the browser (the preview is already here).
  const outcomes = [{ reason: "Invited", text: CMP_TXT.colInvited }].concat(p.reasons);
  const outcome = outcomes.some(x => x.reason === st.cmpOutcome) ? st.cmpOutcome : "";
  const q = (st.cmpSearch || "").trim().toLocaleLowerCase("nl-NL");
  const all = p.list.filter(x => (!outcome || x.reason === outcome) &&
    (!q || [x.name, x.username, x.email, x.service, x.assets, x.reasonText].some(v => (v || "").toLocaleLowerCase("nl-NL").includes(q))));
  const pages = Math.max(1, Math.ceil(all.length / CMP_PAGE)), page = Math.min(Math.max(1, st.cmpPage || 1), pages);
  h += `<p><b>${esc(CMP_TXT.listTitle)}</b></p><div class="grid">` +
    field(esc(CMP_TXT.outcome), "cm-outcome", `<select id="cm-outcome"><option value="">${esc(CMP_TXT.outcomeAll)}</option>` +
      outcomes.map(x => `<option value="${esc(x.reason)}"${x.reason === outcome ? " selected" : ""}>${esc(x.text)}</option>`).join("") + `</select>`) +
    field(esc(CMP_TXT.search), "cm-search", `<input id="cm-search" value="${esc(st.cmpSearch || "")}" maxlength="100">`) +
    `</div><div class="row"><button class="btn sec" data-a="cmpsearch">${esc(CMP_TXT.searchRun)}</button></div>`;
  h += all.length ? `<div id="cmp-people">` + tableHtml([CMP_TXT.colName, CMP_TXT.colUsername, CMP_TXT.colEmail, CMP_TXT.colService, CMP_TXT.colAssets, CMP_TXT.colOutcome, CMP_TXT.colKnown],
      all.slice((page - 1) * CMP_PAGE, page * CMP_PAGE).map(x => [x.name, x.username, x.email, x.service, x.assets, x.reasonText, x.known ? CMP_TXT.yes : CMP_TXT.no])) + `</div>` +
      (pages > 1 ? `<div class="row"><button class="btn sec" data-a="cmppage" data-v="${esc(page - 1)}"${page > 1 ? "" : " disabled"}>${esc(CMP_TXT.prev)}</button><span>${esc(fmt(CMP_TXT.page, page, pages))}</span>` +
        `<button class="btn sec" data-a="cmppage" data-v="${esc(page + 1)}"${page < pages ? "" : " disabled"}>${esc(CMP_TXT.next)}</button></div>` : "")
    : `<p>${esc(CMP_TXT.listEmpty)}</p>`;
  return h;
}

function collectCampaign() {
  if (!st.cmpEdit || !document.getElementById("cm-name")) { if (document.getElementById("cm-search")) st.cmpSearch = val("cm-search"); return; }
  const c = st.cmpEdit;
  if (document.getElementById("cm-prefix")) {
    c.subjectPrefix = document.getElementById("cm-prefix").value; c.invitationSubject = val("cm-isub"); c.reminderSubject = val("cm-rsub");
    const inv = editorHtml("cm-inv"), rmd = editorHtml("cm-rmd");
    if (inv !== null) c.invitationText = inv;
    if (rmd !== null) c.reminderText = rmd;
  }
  if (document.getElementById("cm-testaddress")) st.cmpTest = { kind: val("cm-testkind"), address: val("cm-testaddress") };
  if (document.getElementById("cm-psearch") && st.cmpParts) { st.cmpParts.search = val("cm-psearch"); st.cmpParts.state = val("cm-pstate"); }
  c.name = val("cm-name");
  c.serviceIds = [...document.querySelectorAll(".cm-svc")].filter(x => x.checked).map(x => +x.value);
  if (!document.getElementById("cm-start").disabled) c.startDate = val("cm-start");
  c.deadline = val("cm-deadline");
  c.perSendDay = +val("cm-per") || 0;
  c.sendDays = [...document.querySelectorAll(".cm-day")].filter(x => x.checked).map(x => +x.value);
  c.sendFrom = timeVal("cm-from"); c.sendUntil = timeVal("cm-until");
  c.reminderEveryDays = +val("cm-every") || 0; c.maxReminders = +(val("cm-max") || 0);
  if (document.getElementById("cm-search")) st.cmpSearch = val("cm-search");
}

async function saveCampaign(confirm) {
  const c = st.cmpEdit;
  const body = { name: c.name, serviceIds: c.serviceIds, startDate: c.startDate, deadline: c.deadline, perSendDay: c.perSendDay, sendDays: c.sendDays,
    sendFrom: c.sendFrom, sendUntil: c.sendUntil, reminderEveryDays: c.reminderEveryDays, maxReminders: c.maxReminders, confirmShortTerm: !!confirm };
  try {
    const r = await api(c.id ? `/api/admin/campaigns/${c.id}` : "/api/admin/campaigns", c.id ? "PUT" : "POST", body);
    st.cmpEdit = JSON.parse(JSON.stringify(r.campaign)); st.ok = r.message;
    const list = await api("/api/admin/campaigns"); st.cmp = list;
    // The tab Verzending follows the saved settings at once.
    if (st.cmpEdit.id) await refreshSending(st.cmpEdit.id);
  } catch (e) {
    if (e.status === 409 && e.data && e.data.error === "ConfirmShortTerm") {
      if (await askConfirm({ title: e.data.title, text: [e.data.text], ok: CMP_TXT.saveAnyway, save: true })) return saveCampaign(true);
      return;
    }
    throw e;
  }
}

// The preview runs in the background on the server; every 2 seconds its state, only while this campaign is open.
function pollPreview(id) {
  setTimeout(async () => {
    if (st.tab !== "campaigns" || !st.cmpEdit || st.cmpEdit.id !== id) return;
    try { st.cmpPreview = await api(`/api/admin/campaigns/${id}/preview`); } catch { st.cmpPreview = { status: "failed", error: errText({}) }; }
    collectCampaign();
    // Starten is done: the campaign runs now (or stayed a concept with the reason).
    if (st.cmpPreview.start && st.cmpPreview.status !== "running") {
      try { await reloadCampaign(id); } catch { /* the next action shows the error */ }
      if (st.cmpPreview.status === "started") st.ok = st.cmpPreview.message;
    }
    // Toevoegen is done: the numbers and the list of participants again.
    if (st.cmpPreview.mode === "add" && st.cmpPreview.status !== "running") {
      try { await reloadCampaign(id); if (st.cmpParts && st.cmpParts.id === id) await loadParts(id); } catch { /* the next action shows the error */ }
      if (st.cmpPreview.status === "added") { st.ok = st.cmpPreview.message; st.origin = null; }
    }
    render();
    if (st.cmpPreview.status === "running") pollPreview(id);
  }, 2000);
}

// The tab Middelen of a service: the Soorten from TOPdesk with the purchase dates that fit.
const AST_TXT = {
  title: "Middelen in TOPdesk",
  help: "Met het TOPdesk-filter aan ziet een gebruiker deze dienst alleen als hij een middel van elke Soort hieronder heeft, aangeschaft in de periode (beide dagen meegeteld; zonder Vanaf geen ondergrens). Van elke Soort telt het oudste middel. Zonder Soorten is de dienst altijd zichtbaar. Met twee of meer Soorten is het een gecombineerde dienst.",
  template: "Soort (sjabloon in TOPdesk)", from: "Aangeschaft vanaf", until: "Aangeschaft tot en met",
  add: "Soort toevoegen", remove: "Verwijderen", removeLabel: "Soort {0} verwijderen",
  none: "Geen Soorten: de dienst is altijd zichtbaar.",
  choose: "Kies een Soort",
  combined: "Ook tonen als een gecombineerde dienst past",
  combinedHelp: "Past ook een gecombineerde dienst met deze Soort (bijvoorbeeld laptop en telefoon samen), dan verdwijnt deze dienst normaal: de meest specifieke dienst wint. Met dit vinkje blijft deze dienst er ook staan.",
  templatesDown: "TOPdesk gaf nu geen lijst met sjablonen. De opgeslagen Soorten staan er met hun naam; een nieuwe Soort kiezen kan als TOPdesk weer antwoordt.",
  column: "Middelen", noColumn: "–"
};

async function loadTopdesk() {
  st.td = await api("/api/admin/topdesk");
  st.tdDraft = { address: st.td.address, loginName: st.td.loginName, password: "" };
  st.tdFilter = Object.assign({}, st.td.filter);
}

function topdeskHtml() {
  if (!st.td) return "";
  const s = st.td, d = st.tdDraft;
  let connectionHtml = `<div class="box"><b>${esc(TD_TXT.connection)}</b>` +
    field(esc(TD_TXT.address), "td-address", `<input id="td-address" value="${esc(d.address)}" title="${esc(d.address)}" aria-describedby="td-address-help" spellcheck="false" maxlength="200">`) +
    `<p id="td-address-help" class="hint">${esc(TD_TXT.addressHelp)}</p><div class="grid">` +
    field(esc(TD_TXT.login), "td-login", `<input id="td-login" value="${esc(d.loginName)}" spellcheck="false" maxlength="100" autocomplete="off">`) +
    field(esc(TD_TXT.password), "td-password", `<input id="td-password" type="password" autocomplete="new-password" maxlength="200" aria-describedby="td-password-help"${s.password === "set" ? ` placeholder="${esc(TD_TXT.passwordPlaceholder)}"` : ""}>`) +
    `</div><p id="td-password-help" class="${s.password === "set" ? "note" : "warn"}">${esc(TD_TXT.passwordState[s.password] || "")}</p>` +
    `<div class="row"><button class="btn" data-a="tdsave">${esc(TD_TXT.save)}</button>` +
    (s.password === "set" ? `<button class="btn sec" data-a="tdpasswordclear">${esc(TD_TXT.passwordClear)}</button>` : "") + `</div>
<p class="hint">${esc(s.tested ? fmt(TD_TXT.tested, s.tested) : TD_TXT.notTested)} ${esc(TD_TXT.testHelp)}</p>
<div class="row"><button class="btn sec" data-a="tdtest"${st.tdTesting ? ` disabled aria-busy="true"` : ""}>${esc(st.tdTesting ? TD_TXT.testBusy : TD_TXT.test)}</button></div>`;
  if (st.tdTest) {
    const t = st.tdTest;
    connectionHtml += `<div class="${t.ok ? "note" : "warn"}" role="alert" id="td-test-outcome">${esc(t.ok ? TD_TXT.testOk : TD_TXT.testFailed)} ${esc(t.note)}</div>
<div class="scroll"><table><thead><tr><th>${esc(CAL_TXT.colStep)}</th><th>${esc(CAL_TXT.colResult)}</th><th>${esc(CAL_TXT.colText)}</th></tr></thead><tbody>` +
      t.steps.map(x => `<tr><td>${esc(x.name)}</td><td><b>${esc(CAL_TXT.status[x.status] || x.status)}</b></td><td>${esc(x.text)}</td></tr>`).join("") + `</tbody></table></div>`;
  }
  connectionHtml += `</div>`;
  return `<h1>${esc(TD_TXT.title)}</h1><p class="lead">${esc(TD_TXT.lead)}</p>
<div class="${s.configured ? "note" : "warn"}" role="status">${esc(s.configured ? TD_TXT.state.configured : TD_TXT.state.notConfigured)}</div>` +
    (s.madeUp ? `<div class="note" role="note">${esc(TD_TXT.madeUp)}</div>` : "") +
    // One message about a fault: the fault after two failures (with since and the next attempt), otherwise the waiting time of one failure.
    (s.health ? `<div class="warn" role="status" id="td-health">${esc(fmt(TD_TXT.healthDown, s.health.since, s.health.next))}</div>`
      : s.waitUntil ? `<div class="warn" role="status" id="td-waiting">${esc(fmt(TD_TXT.waiting, s.waitUntil))}</div>` : "") +
    `<div id="td-form">${tabsHtml("topdesk")}${panelHtml("topdesk", "connection", connectionHtml)}${panelHtml("topdesk", "filter", topdeskFilterHtml())}</div>`;
}

// The tab Filter: the switches, the date field, and "Test een gebruiker".
function topdeskFilterHtml() {
  const f = st.tdFilter || {}, s = st.td;
  const checkHtml = (id, on, label, help) => `<label class="check"><input id="${esc(id)}" type="checkbox" ${on ? "checked" : ""} aria-describedby="${esc(id)}-help"> ${esc(label)}</label><p id="${esc(id)}-help" class="hint">${esc(help)}</p>`;
  let h = `<div class="box"><b>${esc(TD_TXT.filter)}</b><p class="hint">${esc(TD_TXT.filterHelp)}</p>` +
    (s.usernameClaimMissing ? `<p class="warn" role="status" id="td-username-missing">${esc(TD_TXT.usernameMissing)}</p>` : "") +
    checkHtml("tf-enabled", f.enabled, TD_TXT.enabled, TD_TXT.enabledHelp) +
    checkHtml("tf-link", f.showAllLink, TD_TXT.showAllLink, TD_TXT.showAllLinkHelp) +
    field(esc(TD_TXT.dateField), "tf-date", `<input id="tf-date" value="${esc(f.dateField)}" maxlength="64" spellcheck="false" aria-describedby="tf-date-help">`) +
    `<p id="tf-date-help" class="hint">${esc(TD_TXT.dateFieldHelp)}</p>` +
    checkHtml("tf-year", f.yearFallback, TD_TXT.yearFallback, TD_TXT.yearFallbackHelp) +
    `<p><b>${esc(TD_TXT.fieldsTitle)}</b></p><p class="hint">${esc(TD_TXT.fieldsHelp)}</p><div class="grid">` +
    field(esc(TD_TXT.orgField), "tf-org", `<input id="tf-org" value="${esc(f.organizationField || "")}" maxlength="60" spellcheck="false" list="tf-fields">`) +
    field(esc(TD_TXT.deptField), "tf-dept", `<input id="tf-dept" value="${esc(f.departmentField || "")}" maxlength="60" spellcheck="false" list="tf-fields">`) +
    `</div><datalist id="tf-fields">${TD_TXT.fieldSuggestions.map(x => `<option value="${esc(x)}"></option>`).join("")}</datalist>` +
    `<div class="row"><button class="btn" data-a="tdfiltersave">${esc(TD_TXT.filterSave)}</button></div></div>`;
  h += `<div class="box"><b>${esc(TD_TXT.userTest)}</b><p class="hint">${esc(TD_TXT.userTestHelp)}</p><div class="grid">` +
    field(esc(TD_TXT.userTestName), "tf-user", `<input id="tf-user" value="${esc(st.tdUserName || "")}" maxlength="20" spellcheck="false" autocomplete="off">`) +
    `</div><div class="row"><button class="btn sec" data-a="tdusertest"${st.tdUserTesting ? ` disabled aria-busy="true"` : ""}>${esc(st.tdUserTesting ? TD_TXT.userTestBusy : TD_TXT.userTestRun)}</button></div>`;
  const r = st.tdUserTest;
  if (r) {
    h += `<div id="td-usertest" role="status"><p class="${r.outcome === "Found" ? "note" : "warn"}">${esc(TD_TXT.outcome[r.outcome] || r.outcome)}</p>` +
      (r.knownInApp ? "" : `<p class="hint">${esc(TD_TXT.notInApp)}</p>`) +
      (r.filterEnabled ? "" : `<p class="hint">${esc(TD_TXT.filterOffNote)}</p>`);
    // The two fields of TOPdesk for the campaign, next to what the app knows from the provider.
    if (r.fieldsSet)
      h += `<p id="td-usertest-fields">${esc(r.topdeskFields ? fmt(TD_TXT.fieldsTopdesk, r.topdeskFields.organization || TD_TXT.fieldEmpty, r.topdeskFields.department || TD_TXT.fieldEmpty) : TD_TXT.fieldsNone)}</p>` +
        (r.appFields ? `<p>${esc(fmt(TD_TXT.fieldsApp, r.appFields.organization || TD_TXT.fieldEmpty, r.appFields.department || TD_TXT.fieldEmpty))}</p>` : "");
    if (r.outcome === "Found")
      h += r.assets.length
        ? `<div class="scroll"><table><thead><tr><th>${esc(TD_TXT.colAsset)}</th><th>${esc(TD_TXT.colTemplate)}</th><th>${esc(TD_TXT.colPurchased)}</th></tr></thead><tbody>` +
          r.assets.map(a => `<tr><td>${esc(a.id)}</td><td>${esc(a.template)}</td><td>${esc(a.purchased ? a.purchased : a.year ? fmt(TD_TXT.yearOnly, a.year) : "")}</td></tr>`).join("") + `</tbody></table></div>`
        : `<p>${esc(TD_TXT.noAssets)}</p>`;
    h += `<p><b>${esc(TD_TXT.tilesTitle)}</b></p>` + (r.tiles.length
      ? `<ul>` + r.tiles.map(t => `<li>${esc(t.assets.length
        ? fmt(t.noAccess ? TD_TXT.tileAssetsNoAccess : TD_TXT.tileAssets, t.name, t.assets.join(", "))
        : t.noAccess ? fmt(TD_TXT.tileNoAccess, t.name) : t.name)}</li>`).join("") + `</ul>`
      : `<p>${esc(TD_TXT.noTiles)}</p>`) + `</div>`;
  }
  return h + `</div>`;
}

function collectTopdeskFilter() {
  if (!st.tdFilter || !document.getElementById("tf-enabled")) return;
  st.tdFilter = { enabled: checked("tf-enabled"), showAllLink: checked("tf-link"), dateField: val("tf-date"), yearFallback: checked("tf-year"),
    organizationField: val("tf-org"), departmentField: val("tf-dept") };
  st.tdUserName = val("tf-user");
}

function collectTopdesk() {
  collectTopdeskFilter();
  if (!st.tdDraft || !document.getElementById("td-form")) return;
  st.tdDraft.address = val("td-address");
  st.tdDraft.loginName = val("td-login");
  // The password is kept only while saving; never put back on the screen.
  const p = val("td-password");
  if (p) st.tdDraft.password = p;
}

async function saveTopdesk() {
  const d = st.tdDraft;
  const r = await api("/api/admin/topdesk", "PUT", { address: d.address, loginName: d.loginName, password: d.password });
  await loadTopdesk();
  st.tdTest = null;
  st.ok = [r.message, r.filterOff ? TD_TXT.filterOff : null].filter(Boolean).join(" ") || TD_TXT.saved;
}

function collectUsers() {
  if (!document.getElementById("u-q")) return;
  st.usersQuery = { q: val("u-q"), organization: val("u-o"), department: val("u-d"), role: val("u-r") };
}

// ---------- start page ----------
// The editors (Quill, local in /lib/quill) are rebuilt after every render; the collect functions keep the input in
// the state before each action. The server cleans the text; the preview shows that cleaned result. One set-up for
// all edited texts: the start page, the instructions and the text of the appointment.

const editors = {};   // key -> Quill; the element ids are <key>-toolbar and <key>-editor
// Where each editor reads its text from when it is (re)built.
const EDITOR_SOURCES = {
  sp: () => st.spDraft && st.spDraft.body,
  "s-instr": () => st.edit && st.edit.instructions,
  "s-appt": () => st.edit && st.edit.appointmentText,
  "c-appt": () => st.calDraft && st.calDraft.appointmentText,
  "c-rem": () => st.remDraft && st.remDraft.text,
  "c-inv": () => st.invDraft && st.invDraft.text,
  "c-cxl": () => st.cxlDraft && st.cxlDraft.text,
  "c-dr": () => st.drDraft && st.drDraft.text,
  "cm-inv": () => st.cmpEdit && st.cmpEdit.invitationText,
  "cm-rmd": () => st.cmpEdit && st.cmpEdit.reminderText
};

// The editor with its toolbar. labelId: the element that names the editor (for screen readers).
function editorBox(key, labelId, toolbarLabel) {
  return `<div class="editor"><div class="toolbar" id="${esc(key)}-toolbar" role="toolbar" aria-label="${esc(toolbarLabel)}" data-label="${esc(labelId)}">
<button type="button" class="ql-bold" aria-label="Vet"><b>Vet</b></button>
<button type="button" class="ql-italic" aria-label="Cursief"><i>Cursief</i></button>
<button type="button" class="ql-underline" aria-label="Onderstrepen"><u>Onderstrepen</u></button>
<button type="button" class="ql-header" value="2">Kop</button>
<button type="button" class="ql-list" value="bullet">Opsomming</button>
<button type="button" class="ql-list" value="ordered">Genummerd</button>
<button type="button" class="ql-link">Koppeling</button>
<button type="button" class="ql-highlight">Uitgelicht blok</button>
<button type="button" class="ql-clean">Opmaak wissen</button>
</div><div id="${esc(key)}-editor" class="rich"></div><p class="note" id="${esc(key)}-linknote" role="status" hidden></p></div>`;
}

if (window.Quill) {
  // The highlighted block (FO 9.3) is an <aside>, styled as a box on the start page.
  const Block = Quill.import("blots/block");
  class Highlight extends Block {}
  Highlight.blotName = "highlight";
  Highlight.tagName = "ASIDE";
  Quill.register(Highlight);
}

// ---------- announcement banner ----------
// The block "Mededeling" on the tab Startpagina, with its own save button and messages (an-msg). The banner itself is
// drawn by Notice (js/notice.js), the same function as on the user pages; the text is plain text (textContent).
const AN_TXT = {
  title: "Mededeling",
  lead: "Een melding bovenaan de gebruikerspagina's (aanmeldscherm, startpagina, boeken, bevestiging en de pagina's waarop het aanmelden wordt geweigerd), bijvoorbeeld als de balie gesloten is of het aanmelden niet lukt. Iedereen die de site bereikt ziet hem, ook zonder aanmelding. Na opslaan direct zichtbaar; een open pagina haalt de mededeling elke 5 minuten opnieuw op. Gebruikers kunnen de banner niet wegklikken. Niet in het beheer.",
  enabled: "Mededeling tonen",
  level: "Niveau",
  text: "Tekst",
  textHint: "Geen namen of persoonsgegevens. Alleen platte tekst: geen opmaak en geen koppelingen; een nieuwe regel blijft een nieuwe regel.",
  placeholder: "Geen namen of persoonsgegevens",
  count: "{0} van {1} tekens",
  from: "Tonen vanaf (optioneel)",
  until: "Tonen tot en met (optioneel)",
  datesHint: "Zonder datums staat de mededeling aan zolang 'Mededeling tonen' aan staat. 'Tonen tot en met' geldt tot het einde van die dag. De dag is die van de server, in de tijdzone van de app.",
  preview: "Voorbeeld",
  previewEmpty: "Vul een tekst in om het voorbeeld te zien.",
  activeNow: "Nu zichtbaar voor gebruikers.",
  notActiveNow: "Nu niet zichtbaar voor gebruikers.",
  save: "Mededeling opslaan",
  saved: "De mededeling is opgeslagen.",
  nothing: "Er was niets gewijzigd.",
  levels: { Info: "Info (blauw)", Warning: "Waarschuwing (oranje)", Outage: "Storing (rood)" }
};

async function loadAnnouncement() {
  st.an = await api("/api/admin/announcement");
  const a = st.an;
  st.anDraft = { enabled: a.enabled, level: a.level, text: a.text, from: a.from || "", until: a.until || "" };
}

function announcementHtml() {
  const a = st.an, d = st.anDraft;
  if (!a || !d) return "";
  const levelsHtml = a.levels.map(l => `<option value="${esc(l)}" ${l === d.level ? "selected" : ""}>${esc(AN_TXT.levels[l] || l)}</option>`).join("");
  return `<section class="box" id="an-form" aria-labelledby="an-title"><h2 id="an-title">${esc(AN_TXT.title)}</h2><p class="hint">${esc(AN_TXT.lead)}</p>
<p id="an-state"><b>${esc(a.activeNow ? AN_TXT.activeNow : AN_TXT.notActiveNow)}</b></p>
<label class="check plain"><input id="an-enabled" type="checkbox" ${d.enabled ? "checked" : ""}> ${esc(AN_TXT.enabled)}</label>
<div class="grid">` +
    field(AN_TXT.level, "an-level", `<select id="an-level">${levelsHtml}</select>`) +
    field(AN_TXT.from, "an-from", `<input id="an-from" type="date" value="${esc(d.from)}" aria-describedby="an-dates-help">`) +
    field(AN_TXT.until, "an-until", `<input id="an-until" type="date" value="${esc(d.until)}" aria-describedby="an-dates-help">`) +
    `</div><p id="an-dates-help" class="hint">${esc(AN_TXT.datesHint)}</p>` +
    field(AN_TXT.text, "an-text", `<textarea id="an-text" rows="3" class="input-wide" maxlength="${esc(a.maxLength)}" placeholder="${esc(AN_TXT.placeholder)}" aria-describedby="an-text-help an-count">${esc(d.text)}</textarea>`) +
    `<p id="an-text-help" class="hint">${esc(AN_TXT.textHint)}</p><p id="an-count" class="hint">${esc(fmt(AN_TXT.count, d.text.length, a.maxLength))}</p>
<div class="box"><b>${esc(AN_TXT.preview)}</b><div class="notice-preview"><div id="an-banner" class="notice" hidden></div></div><p id="an-preview-empty" class="notice-empty" ${d.text.trim() ? "hidden" : ""}>${esc(AN_TXT.previewEmpty)}</p></div>
<div class="row"><button class="btn" data-a="ansave">${esc(AN_TXT.save)}</button></div>
${msgHtml(st.anMsg, st.anOk, "an-msg")}
</section>`;
}

function collectAnnouncement() {
  if (!st.anDraft || !document.getElementById("an-form")) return;
  const d = st.anDraft;
  d.enabled = document.getElementById("an-enabled").checked;
  d.level = val("an-level");
  d.text = val("an-text");
  d.from = val("an-from");
  d.until = val("an-until");
}

// The preview and the counter follow the fields at once, without drawing the whole tab again (the focus stays).
function updateAnnouncementPreview() {
  const el = document.getElementById("an-banner");
  if (!el || !st.anDraft || !st.an) return;
  collectAnnouncement();
  const d = st.anDraft;
  Notice.fill(el, d.text.trim() ? { level: d.level, text: d.text.trim() } : null, true);
  document.getElementById("an-preview-empty").hidden = !!d.text.trim();
  document.getElementById("an-count").textContent = fmt(AN_TXT.count, d.text.length, st.an.maxLength);
}

async function anSave() {
  const d = st.anDraft;
  try {
    const r = await api("/api/admin/announcement", "PUT", { enabled: d.enabled, level: d.level, text: d.text, from: d.from || null, until: d.until || null });
    await loadAnnouncement();
    st.anOk = r.changes === "geen wijzigingen" ? AN_TXT.nothing : AN_TXT.saved;
  } catch (e) {
    st.anMsg = errText(e);
    if (e.status === 401) st.me = null;
  }
}

async function loadStartPage() {
  st.sp = await api("/api/admin/start-page");
  st.spDraft = { ...st.sp.current };
  st.spPreview = null;
}

function startPageHtml() {
  if (!st.sp) return "";
  const d = st.spDraft, latest = st.sp.versions[0];
  // Three tabs, each with its own buttons as before.
  let h = `<h2 class="section-gap">Teksten van de startpagina</h2><p class="lead">De teksten boven de tegels op de startpagina. Na opslaan zijn ze direct zichtbaar voor gebruikers.</p>
<p>${latest ? `Laatst gewijzigd op ${esc(latest.time)} door <b>${esc(latest.who)}</b> (${esc(latest.action)}).` : "Nog niet gewijzigd: gebruikers zien de standaardtekst."}</p>
<div class="box" id="sp-form">` +
    field("Titel (verplicht)", "sp-title", `<input id="sp-title" maxlength="120" class="input-wide" value="${esc(d.title)}">`) +
    field("Ondertitel", "sp-sub", `<input id="sp-sub" maxlength="250" class="input-wide" value="${esc(d.subtitle)}">`) +
    `<label id="sp-body-label">Toelichting (in een kader onder de ondertitel; leeg = geen kader)</label>
${editorBox("sp", "sp-body-label", "Opmaak van de toelichting")}
<p class="muted-small">Koppelingen: selecteer eerst de tekst. Alleen adressen die beginnen met https:// of mailto: zijn toegestaan. Met Tab ga je naar het volgende veld.</p></div>
<div class="row"><button class="btn sec" data-a="sppreview">Voorbeeld bekijken</button><button class="btn" data-a="spsave">Opslaan</button><button class="btn sec" data-a="spdefault">Standaardtekst herstellen</button></div>`;

  // The preview stands in the tab where it was asked: Teksten for the changes, Vorige versies for a version.
  const previewHtml = st.spPreview ? `<section class="box" aria-label="Voorbeeld"><b>${esc(st.spPreview.label)}</b>
<div class="preview">${StartPage.html(st.spPreview.text)}<p class="preview-note">Hieronder staan voor gebruikers de tegels van de diensten.</p></div></section>` : "";
  if (!st.spPreview || !st.spPreview.version) h += previewHtml;
  const textsHtml = h;
  h = `<h2 class="section-gap">Vorige versies</h2><p class="muted">De huidige tekst en de laatste 10 vorige versies worden bewaard. Terugzetten maakt een nieuwe versie; er gaat niets verloren.</p>
<div class="scroll"><table><thead><tr><th>Versie</th><th>Tijd</th><th>Wie</th><th>Wat</th><th>Titel</th><th></th></tr></thead><tbody>` +
    st.sp.versions.map((v, i) => `<tr><td>${esc(v.number)}${i === 0 ? " (huidig)" : ""}</td><td>${esc(v.time)}</td><td>${esc(v.who)}</td><td>${esc(v.action)}</td><td>${esc(v.title)}</td>
<td class="nowrap"><button class="btn sec" data-a="spview" data-v="${esc(i)}">Bekijken</button>${i === 0 ? "" : ` <button class="btn sec" data-a="sprestore" data-v="${esc(i)}">Terugzetten</button>`}</td></tr>`).join("") +
    (st.sp.versions.length ? "" : `<tr><td colspan="6">Nog geen versies.</td></tr>`) + `</tbody></table></div>`;
  if (st.spPreview && st.spPreview.version) h += previewHtml;
  return `<h1>Startpagina</h1>` + tabsHtml("startPage") + panelHtml("startPage", "announcement", announcementHtml())
    + panelHtml("startPage", "texts", textsHtml) + panelHtml("startPage", "versions", h);
}

function mountEditor() {
  for (const key of Object.keys(EDITOR_SOURCES)) {
    const el = document.getElementById(key + "-editor");
    if (!el || !window.Quill) { delete editors[key]; continue; }
    const q = new Quill(el, {
      formats: ["bold", "italic", "underline", "header", "list", "link", "highlight"],
      modules: {
        toolbar: { container: "#" + key + "-toolbar", handlers: { link: linkHandler } },
        // Tab moves the focus (accessibility) instead of inserting a tab or indent.
        keyboard: { bindings: { tab: false, indent: false, outdent: false, "indent code-block": false, "outdent code-block": false } }
      }
    });
    q.clipboard.addMatcher(Node.ELEMENT_NODE, pastedStyleMatcher);
    q.clipboard.addMatcher(Node.ELEMENT_NODE, (node, delta) => pastedLinkMatcher(key, q, delta));
    q.clipboard.dangerouslyPasteHTML(EDITOR_SOURCES[key]() || "");
    q.history.clear();
    q.root.setAttribute("role", "textbox");
    q.root.setAttribute("aria-multiline", "true");
    q.root.setAttribute("aria-labelledby", document.getElementById(key + "-toolbar").dataset.label);
    const sync = () => document.querySelectorAll("#" + key + "-toolbar button").forEach(b => b.setAttribute("aria-pressed", b.classList.contains("ql-active")));
    q.on("editor-change", sync);
    sync();
    editors[key] = q;
  }
}

// With the CSP (style-src 'self'), Quill cannot read node.style of pasted HTML, so bold, italic and
// underline that a page or Google Docs only give as a style attribute were lost. This reads the text of the style
// attribute itself (nothing is applied, so the CSP is not involved) and keeps only what the server keeps (RichText:
// strong, em, u). Colours, fonts and sizes are dropped on purpose.
function pastedStyleFormats(style) {
  const f = {};
  for (const part of String(style).split(";")) {
    const i = part.indexOf(":");
    if (i < 0) continue;
    const prop = part.slice(0, i).trim().toLowerCase(), value = part.slice(i + 1).trim().toLowerCase();
    if (prop === "font-weight") {
      const n = parseInt(value, 10);
      if (value === "bold" || value === "bolder" || (!isNaN(n) && n >= 700)) f.bold = true;
    } else if (prop === "font-style") {
      if (/^(italic|oblique)\b/.test(value)) f.italic = true;
    } else if (prop === "text-decoration" || prop === "text-decoration-line") {
      if (/\bunderline\b/.test(value)) f.underline = true;
    }
  }
  return f;
}

function pastedStyleMatcher(node, delta) {
  const f = pastedStyleFormats(node.getAttribute("style") || "");
  // A pasted heading of another level (h1, h3 ... from Word or a website) becomes h2, the level of the
  // button Kop and the only one the server keeps; otherwise it would silently become normal text after saving.
  const otherHeader = delta.ops.some(op => op.attributes && op.attributes.header && op.attributes.header !== 2);
  if (!Object.keys(f).length && !otherHeader) return delta;
  const Delta = Quill.import("delta");
  return new Delta(delta.ops.map(op => {
    let attributes = op.attributes;
    if (attributes && attributes.header && attributes.header !== 2) attributes = { ...attributes, header: 2 };
    if (typeof op.insert === "string" && Object.keys(f).length) attributes = { ...f, ...attributes };
    return attributes ? { ...op, attributes } : op;
  }));
}

// Links in an editor: only https:// and mailto: (the rule of the server, RichText). One place for the sentence, used by
// the dialog of Koppeling and by the note after pasting.
const LINK_TXT = {
  allowed: "Alleen adressen die beginnen met https:// of mailto: zijn toegestaan.",
  removed: "Een of meer geplakte koppelingen zijn weggehaald; de tekst is gebleven. {0}"
};
const isAllowedLink = u => /^(https:\/\/|mailto:)\S+$/i.test(String(u || ""));

// A pasted link that is not https:// or mailto: (a plain http address, or what Quill made of a javascript address) would
// silently disappear at the server; it goes here at once, the text stays, and a note under the editor says so once.
function pastedLinkMatcher(key, q, delta) {
  if (!delta.ops.some(op => op.attributes && op.attributes.link && !isAllowedLink(op.attributes.link))) return delta;
  const Delta = Quill.import("delta");
  const out = new Delta(delta.ops.map(op => {
    if (!op.attributes || !op.attributes.link || isAllowedLink(op.attributes.link)) return op;
    const { link, ...rest } = op.attributes;
    return Object.keys(rest).length ? { ...op, attributes: rest } : { insert: op.insert };
  }));
  // Not while the saved text is put in at mount (the server keeps no such links anyway): only a paste of the user.
  if (editors[key] === q) {
    const note = document.getElementById(key + "-linknote");
    if (note) { note.textContent = fmt(LINK_TXT.removed, LINK_TXT.allowed); note.hidden = false; }
  }
  return out;
}

// Called by the toolbar of an editor; "this" is that toolbar, this.quill its editor.
function linkHandler(value) {
  const q = this.quill;
  if (!value) { q.format("link", false); return; }
  const range = q.getSelection();
  if (!range || range.length === 0) {
    Dialog.ask({ title: DLG_TXT.linkTitle, text: ["Selecteer eerst de tekst die een koppeling moet worden."], buttons: [{ id: "close", text: DLG_TXT.close, primary: true }], safe: "close" });
    return;
  }
  // BE3: a refused address stays in the dialog with the same sentence; the selection of the editor is put back after.
  Dialog.ask({
    title: DLG_TXT.linkTitle, safe: "no",
    input: { label: "Adres van de koppeling (begint met https:// of mailto:)", value: "https://",
      check: u => !u || u === "https://" || isAllowedLink(u) ? "" : LINK_TXT.allowed },
    buttons: [{ id: "ok", text: DLG_TXT.linkOk, primary: true }, { id: "no", text: DLG_TXT.cancel }]
  }).then(r => {
    q.setSelection(range);
    if (r.button !== "ok" || !r.value || r.value === "https://") return;
    q.format("link", r.value);
  });
}

// The text of an editor for the server; null when that editor is not on the screen.
// Quill keeps all lists in <ol> with data-list per item; convert them to plain <ul>/<ol> for the server.
function editorHtml(key) {
  const quill = editors[key];
  if (!quill || !document.body.contains(quill.root)) return null;
  if (quill.getLength() <= 1) return "";
  const root = quill.root.cloneNode(true);
  root.querySelectorAll(".ql-ui").forEach(n => n.remove());
  root.querySelectorAll("ol").forEach(ol => {
    const frag = document.createDocumentFragment();
    let list = null, type = null;
    [...ol.children].forEach(li => {
      const t = li.getAttribute("data-list") === "bullet" ? "ul" : "ol";
      if (t !== type) { list = document.createElement(t); frag.appendChild(list); type = t; }
      li.removeAttribute("data-list");
      list.appendChild(li);
    });
    ol.replaceWith(frag);
  });
  // The content of the editor goes to the server (which cleans it); it is never put into the page from here.
  return /* html-safe: what the admin typed in the editor; only sent to the server, which cleans it (RichText) */ root.innerHTML;
}

function collectStartPage() {
  if (!st.spDraft || !document.getElementById("sp-form")) return;
  st.spDraft.title = val("sp-title");
  st.spDraft.subtitle = val("sp-sub");
  const body = editorHtml("sp");
  if (body !== null) st.spDraft.body = body;
}

// ---------- access rules per service ----------
// The rules live in st.edit.access ({ allow: [rule], exclude: [rule] }, rule = { conditions: [{ attribute, operator, values }] }).
// After every change the server checks them and gives the summary in plain sentences (one place for that text, in
// DeskSlot.Core); "test this user" uses the same evaluation as booking, on the rules in the editor (not yet saved).

// Texts of the access block (one place). {0}: filled in by fmt().
const ACC_TXT = {
  title: "Toegang",
  lead: "Wie mag deze dienst boeken? Zonder regels: iedereen. Binnen een regel moeten alle voorwaarden kloppen; van de toelatingsregels is er één genoeg. Een uitsluitregel wint altijd. Ontbreekt bij een gebruiker een kenmerk dat de uitkomst bepaalt, dan krijgt die geen toegang en ziet de tegel met \"Je gegevens zijn niet compleet\". Bestaande afspraken blijven altijd staan.",
  hide: "Zonder toegang: tegel verbergen (standaard)",
  show: "Zonder toegang: tegel tonen, uitgeschakeld, met \"Geen toegang tot deze dienst\"",
  allowTitle: "Toelatingsregels",
  allowLead: "Toegang heeft wie door minstens één toelatingsregel wordt geraakt. Geen toelatingsregels: iedereen.",
  excludeTitle: "Uitsluitregels",
  excludeLead: "Wie door een uitsluitregel wordt geraakt, heeft geen toegang, ook als een toelatingsregel klopt.",
  allowRule: "Toelatingsregel {0}", excludeRule: "Uitsluitregel {0}",
  noAllow: "Geen toelatingsregels: iedereen, behalve wie wordt uitgesloten.", noExclude: "Geen uitsluitregels.",
  addAllow: "Toelatingsregel toevoegen", addExclude: "Uitsluitregel toevoegen",
  addCond: "Voorwaarde toevoegen", removeRule: "Regel verwijderen", removeCond: "Voorwaarde verwijderen",
  and: "en", attribute: "Kenmerk", operator: "Vergelijking", values: "Waarde(n)",
  noValues: "Nog geen waarde.", pick: "Kies uit de bekende waarden", pickNone: "(kies)", typeValue: "Of typ een waarde",
  addValue: "Toevoegen", removeValue: "{0} verwijderen", mainDept: "{0} (hoofdafdeling)",
  summary: "Samenvatting",
  limits: "Hooguit {0} regels, {1} voorwaarden per regel en {2} waarden per voorwaarde.",
  testTitle: "Test deze gebruiker",
  testLead: "Test de regels hierboven, ook voordat ze zijn opgeslagen: kies een bekende gebruiker (iemand die zich al eens met SSO heeft aangemeld), of vul zelf een organisatie en afdeling in. Actief en zichtbaar van/tot tellen hier niet mee.",
  testSearch: "Zoek een gebruiker op naam of e-mailadres", testFind: "Zoeken", testNone: "Geen gebruikers gevonden.", testThis: "Test",
  testOrg: "Organisatie", testDept: "Afdeling", testTyped: "Test met deze waarden",
  testFor: "Getest voor {0} (organisatie: {1}; afdeling: {2}).", testForTyped: "Getest met organisatie: {0}; afdeling: {1}.", empty: "leeg",
  everyone: "Iedereen"
};
const accNewCond = () => ({ attribute: "organization", operator: "is", values: [] });
const accList = op => st.accValues && (st.accValues.operators.find(o => o.key === op) || {}).list;

async function loadAccValues() {
  if (!st.accValues) st.accValues = await api("/api/admin/access/values");
}
// Ask the server for the summary and the errors of the rules in the editor.
async function accRefresh() {
  if (!st.edit) return;
  st.accCheck = await api("/api/admin/access/check", "POST", { access: st.edit.access });
}
// Where the focus goes back to when the service panel closes: the link of its row, else the button that opened it.
function closeSvcPanel() {
  const id = st.edit && st.edit.id;
  st.focus = id ? `[data-a=editsvc][data-v="${id}"]` : (st.focusBack || "[data-a=newsvc]");
  st.focusBack = null; st.svcSnap = null;
}

async function openSvcForm() {
  // A new panel starts on its first tab with the focus on its heading; Escape compares with this state.
  delete st.sub.svc; st.svcSnap = null; st.focus = "#svc-panel-title";
  st.apptPreview = null;
  st.edit.access = st.edit.access || { allow: [], exclude: [] };
  st.edit.assetTypes = st.edit.assetTypes || [];
  st.accTest = null; st.accUsers = null;
  // The web address of the app for the direct link (read once per opening; the settings may have changed).
  if (st.edit.id) { try { st.appUrl = (await api("/api/admin/settings")).appUrl || ""; } catch { st.appUrl = ""; } }
  await loadTemplates();
  st.pxForm = null; st.pxSuggest = null; st.pxMsg = ""; st.impact = null;
  await loadAccValues();
  await accRefresh();
  await loadPersonal();
}
// "kind:rule:condition" from data-v or data-acc.
function accAt(path) {
  const [kind, ri, ci, vi] = path.split(":");
  const rule = st.edit.access[kind][+ri];
  return { kind, ri: +ri, ci: +ci, vi: +vi, rule, cond: rule && rule.conditions[+ci] };
}
function accAddValue(c, value) {
  const v = (value || "").trim();
  if (!v || c.values.some(x => x.toLowerCase() === v.toLowerCase())) return;
  if (accList(c.operator)) c.values.push(v); else c.values = [v];
}

function accCondHtml(kind, ri, ci, c) {
  const v = st.accValues, id = `acc-${esc(kind)}-${esc(ri)}-${esc(ci)}`;
  const attrsHtml = v.attributes.map(a => `<option value="${esc(a.key)}" ${a.key === c.attribute ? "selected" : ""}>${esc(a.name)}</option>`).join("");
  const opsHtml = v.operators.map(o => `<option value="${esc(o.key)}" ${o.key === c.operator ? "selected" : ""}>${esc(o.name)}</option>`).join("");
  // Departments grouped by main department; the main department itself is a choice too (for "begint met").
  const knownHtml = c.attribute === "department"
    ? v.departments.map(g => `<optgroup label="${esc(g.main)}"><option value="${esc(g.main)}">${esc(fmt(ACC_TXT.mainDept, g.main))}</option>` +
        g.departments.filter(x => x.toLowerCase() !== g.main.toLowerCase()).map(x => `<option value="${esc(x)}">${esc(x)}</option>`).join("") + `</optgroup>`).join("")
    : v.organizations.map(x => `<option value="${esc(x)}">${esc(x)}</option>`).join("");
  const chipsHtml = c.values.length
    ? c.values.map((x, vi) => `<span class="chip">${esc(x)}<button class="back" data-a="accvaldel" data-v="${esc(kind)}:${esc(ri)}:${esc(ci)}:${esc(vi)}" aria-label="${esc(fmt(ACC_TXT.removeValue, x))}">&times;</button></span>`).join("")
    : `<span class="muted-small">${esc(ACC_TXT.noValues)}</span>`;
  return (ci > 0 ? `<p class="acc-word">${esc(ACC_TXT.and)}</p>` : "") + `<div class="acc-cond" data-acc="${esc(kind)}:${esc(ri)}:${esc(ci)}">` +
    field(esc(ACC_TXT.attribute), id + "-a", `<select id="${esc(id)}-a" class="acc-attr">${attrsHtml}</select>`) +
    field(esc(ACC_TXT.operator), id + "-o", `<select id="${esc(id)}-o" class="acc-op">${opsHtml}</select>`) +
    field(esc(ACC_TXT.pick), id + "-p", `<select id="${esc(id)}-p" class="acc-pick"><option value="">${esc(ACC_TXT.pickNone)}</option>${knownHtml}</select>`) +
    field(esc(ACC_TXT.typeValue), id + "-t", `<input id="${esc(id)}-t" class="acc-type" maxlength="${esc(v.limits.valueLength)}">`) +
    `<button class="btn sec" data-a="accvaladd" data-v="${esc(kind)}:${esc(ri)}:${esc(ci)}">${esc(ACC_TXT.addValue)}</button>` +
    `<button class="back" data-a="accdelcond" data-v="${esc(kind)}:${esc(ri)}:${esc(ci)}">${esc(ACC_TXT.removeCond)}</button></div>` +
    `<div><span class="acc-word">${esc(ACC_TXT.values)}:</span> ${chipsHtml}</div>`;
}

function accRulesHtml(kind) {
  const rules = st.edit.access[kind];
  const name = kind === "allow" ? ACC_TXT.allowRule : ACC_TXT.excludeRule;
  let h = `<h3>${esc(kind === "allow" ? ACC_TXT.allowTitle : ACC_TXT.excludeTitle)}</h3><p class="hint">${esc(kind === "allow" ? ACC_TXT.allowLead : ACC_TXT.excludeLead)}</p>`;
  if (!rules.length) h += `<p>${esc(kind === "allow" ? ACC_TXT.noAllow : ACC_TXT.noExclude)}</p>`;
  rules.forEach((r, ri) => {
    h += `<div class="acc-rule"><b>${esc(fmt(name, ri + 1))}</b>` + r.conditions.map((c, ci) => accCondHtml(kind, ri, ci, c)).join("") +
      `<div class="row"><button class="btn sec" data-a="accaddcond" data-v="${esc(kind)}:${esc(ri)}">${esc(ACC_TXT.addCond)}</button>` +
      `<button class="back" data-a="accdelrule" data-v="${esc(kind)}:${esc(ri)}">${esc(ACC_TXT.removeRule)}</button></div></div>`;
  });
  return h + `<div class="row"><button class="btn sec" data-a="accaddrule" data-v="${esc(kind)}">${esc(kind === "allow" ? ACC_TXT.addAllow : ACC_TXT.addExclude)}</button></div>`;
}

function accessHtml() {
  const s = st.edit, v = st.accValues, c = st.accCheck, q = st.accQuery;
  if (!v) return "";
  let h = `<div class="box" id="acc-editor"><b>${esc(ACC_TXT.title)}</b><p class="hint">${esc(ACC_TXT.lead)}</p>
<label class="check plain"><input type="radio" name="s-noaccess" id="s-hide" ${s.showWithoutAccess ? "" : "checked"}> ${esc(ACC_TXT.hide)}</label>
<label class="check plain"><input type="radio" name="s-noaccess" id="s-show" ${s.showWithoutAccess ? "checked" : ""}> ${esc(ACC_TXT.show)}</label>` +
    accRulesHtml("allow") + accRulesHtml("exclude") +
    `<p class="hint">${esc(fmt(ACC_TXT.limits, v.limits.rules, v.limits.conditions, v.limits.values))}</p>`;
  if (c && c.errors.length) h += `<div class="warn" role="alert">${c.errors.map(esc).join("<br>")}</div>`;
  else if (c) h += `<div class="note" role="status"><b>${esc(ACC_TXT.summary)}:</b> ${esc(c.summary)}</div>`;
  h += `<h3>${esc(ACC_TXT.testTitle)}</h3><p class="hint">${esc(ACC_TXT.testLead)}</p><div class="grid">` +
    field(esc(ACC_TXT.testSearch), "acc-q", `<input id="acc-q" type="search" value="${esc(q.q)}">`) +
    `</div><div class="row"><button class="btn sec" data-a="acctestfind">${esc(ACC_TXT.testFind)}</button></div>`;
  if (st.accUsers) h += st.accUsers.length
    ? `<ul class="list-tight">${st.accUsers.map(u => `<li>${esc(u.name)} (${esc(u.email)}; ${esc(u.organization || ACC_TXT.empty)}; ${esc(u.department || ACC_TXT.empty)}) <button class="btn sec" data-a="acctest" data-v="${esc(u.id)}">${esc(ACC_TXT.testThis)}</button></li>`).join("")}</ul>`
    : `<p>${esc(ACC_TXT.testNone)}</p>`;
  h += `<div class="grid">` + field(esc(ACC_TXT.testOrg), "acc-org", `<input id="acc-org" maxlength="${esc(v.limits.valueLength)}" value="${esc(q.org)}">`) +
    field(esc(ACC_TXT.testDept), "acc-dept", `<input id="acc-dept" maxlength="${esc(v.limits.valueLength)}" value="${esc(q.dept)}">`) +
    `</div><div class="row"><button class="btn sec" data-a="acctesttyped">${esc(ACC_TXT.testTyped)}</button></div>`;
  const t = st.accTest;
  if (t) {
    const u = t.user, who = u.name ? fmt(ACC_TXT.testFor, u.name, u.organization || ACC_TXT.empty, u.department || ACC_TXT.empty)
      : fmt(ACC_TXT.testForTyped, u.organization || ACC_TXT.empty, u.department || ACC_TXT.empty);
    h += `<div class="acc-result ${t.allowed ? "note" : "warn"}" role="status"><b>${esc(t.text)}</b><br>${esc(who)}</div>`;
  }
  return h + `</div>`;
}

function collectAccess() {
  if (!document.getElementById("acc-editor") || !st.edit) return;
  st.edit.showWithoutAccess = document.getElementById("s-show").checked;
  st.accQuery = { q: val("acc-q"), org: val("acc-org"), dept: val("acc-dept") };
}

async function accAct(a, v) {
  const s = st.edit;
  if (a === "accaddrule") s.access[v].push({ conditions: [accNewCond()] });
  else if (a === "accdelrule") { const p = accAt(v); s.access[p.kind].splice(p.ri, 1); }
  else if (a === "accaddcond") accAt(v).rule.conditions.push(accNewCond());
  else if (a === "accdelcond") { const p = accAt(v); p.rule.conditions.splice(p.ci, 1); }
  else if (a === "accvaldel") { const p = accAt(v); p.cond.values.splice(p.vi, 1); }
  else if (a === "accvaladd") { const p = accAt(v); accAddValue(p.cond, document.getElementById(`acc-${p.kind}-${p.ri}-${p.ci}-t`).value); }
  if (st.impact && st.impact.where === "svc") st.impact = null;   // the rules changed: the question no longer applies
  else if (a === "acctestfind") {
    st.accUsers = (await api("/api/admin/users/search", "POST", { q: st.accQuery.q })).users.slice(0, 10);
    return;
  } else if (a === "acctest" || a === "acctesttyped") {
    const body = a === "acctest" ? { access: s.access, userId: v, serviceId: s.id || null } : { access: s.access, typed: true, organization: st.accQuery.org, department: st.accQuery.dept };
    const r = await api("/api/admin/access/check", "POST", body);
    st.accCheck = { errors: r.errors, summary: r.summary };
    st.accTest = r.test;
    return;
  }
  st.accTest = null;
  await accRefresh();
}

// ---------- personal exceptions and the impact message ----------
// Each exception is saved at once (own buttons, own audit line). Before saving, the server works out how many future
// appointments would lose access; if any, it answers 409 and this screen asks "Toch opslaan" or "Niet opslaan".

// Texts of the personal exceptions (one place). {0}, {1}: filled in by fmt().
const PX_TXT = {
  title: "Persoonlijke uitzonderingen",
  lead: "Een uitzondering geldt voor één persoon en gaat vóór alle regels hierboven: altijd toelaten of altijd weigeren, ook als organisatie of afdeling ontbreekt. Elke uitzondering wordt met haar eigen knop opgeslagen, los van Opslaan onderaan. Een kopie van de dienst neemt de uitzonderingen niet mee.",
  saveFirst: "Sla de dienst eerst op; daarna kun je hier persoonlijke uitzonderingen toevoegen.",
  none: "Nog geen persoonlijke uitzonderingen.",
  person: "Persoon", kind: "Soort", remark: "Opmerking", endDate: "Einddatum", createdBy: "Gemaakt door",
  allow: "Altijd toelaten", deny: "Altijd weigeren",
  open: "nog niet gekoppeld: geldt vanaf de eerste aanmelding met dit e-mailadres",
  noEnd: "geen", expired: "verlopen", endExpired: "{0} (verlopen)",
  createdOn: "{0} op {1}",
  edit: "Wijzigen", remove: "Verwijderen", editLabel: "Uitzondering voor {0} wijzigen", removeLabel: "Uitzondering voor {0} verwijderen",
  confirmRemove: "De uitzondering voor {0} verwijderen?",
  add: "Uitzondering toevoegen", addTitle: "Nieuwe uitzondering", editTitle: "Uitzondering voor {0} wijzigen",
  search: "Zoek een bekende gebruiker op naam of e-mailadres, of typ een e-mailadres",
  searchHint: "Typ minstens {0} tekens.",
  noMatch: "Geen bekende gebruiker gevonden. Typ het volledige e-mailadres om een uitzondering te maken voor iemand die zich nog niet heeft aangemeld.",
  choose: "Kiezen", chooseLabel: "{0} kiezen", useEmail: "Dit e-mailadres gebruiken: {0}",
  chosen: "Gekozen: {0}", other: "Andere persoon",
  kindField: "Soort", remarkField: "Opmerking (verplicht: waarom?)", endField: "Einddatum (optioneel; geldt tot en met die dag)",
  save: "Opslaan", cancel: "Annuleren",
  saved: "De uitzondering is opgeslagen.", removed: "De uitzondering is verwijderd.",
  limits: "Hooguit {0} uitzonderingen per dienst; de opmerking hooguit {1} tekens. De opmerking komt niet in de auditlog.",
  // Only a text; "Altijd toelaten" still works the same.
  noRules: "Deze dienst heeft geen regels; iedereen heeft al toegang."
};
// Texts of the impact message. {0}: a number; item: {0} date, {1} time, {2} name.
const IMPACT_TXT = {
  one: "1 toekomstige afspraak hoort bij een gebruiker die na deze wijziging geen toegang meer heeft.",
  many: "{0} toekomstige afspraken horen bij gebruikers die na deze wijziging geen toegang meer hebben.",
  info: "Alleen ter informatie: de afspraken blijven staan en er wordt niets geannuleerd.",
  notOne: "1 afspraak kon niet worden beoordeeld.", notMany: "{0} afspraken konden niet worden beoordeeld.",
  list: "Bekijk de afspraken", item: "{0}, {1}: {2}", more: "en {0} meer",
  keep: "Niet opslaan", go: "Toch opslaan"
};
const pxWho = x => x.name ? `${x.name} (${x.email || ACC_TXT.empty}; ${x.organization || ACC_TXT.empty})` : x.email;
const looksLikeEmail = t => /^[^\s@]+@[^\s@]+\.[^\s@]+$/.test(t.trim());

async function loadPersonal() {
  st.px = st.edit && st.edit.id && !st.edit.copiedFromId ? await api(`/api/admin/services/${st.edit.id}/personal`) : null;
}

// The 409 from the server: remember what to send again on "Toch opslaan".
function impactFrom(e, where, retry) {
  if (!(e.status === 409 && e.data && e.data.error === "ConfirmAccessImpact")) return false;
  st.impact = { where, data: e.data.impact, retry };
  return true;
}

function impactHtml(where) {
  const i = st.impact;
  if (!i || i.where !== where) return "";
  const d = i.data;
  return `<div class="warn" role="alert" id="impact-${esc(where)}"><b>${esc(fmt(plural(d.count, IMPACT_TXT.one, IMPACT_TXT.many), d.count))}</b><p>${esc(IMPACT_TXT.info)}</p>` +
    (d.notAssessed > 0 ? `<p>${esc(fmt(plural(d.notAssessed, IMPACT_TXT.notOne, IMPACT_TXT.notMany), d.notAssessed))}</p>` : "") +
    `<details><summary>${esc(IMPACT_TXT.list)}</summary><ul class="list-tight">${d.items.map(x => `<li>${esc(fmt(IMPACT_TXT.item, x.date, x.time, x.name))}</li>`).join("")}</ul>` +
    (d.more > 0 ? `<p>${esc(fmt(IMPACT_TXT.more, d.more))}</p>` : "") + `</details>` +
    `<div class="row"><button class="btn" data-a="impactno" data-focus>${esc(IMPACT_TXT.keep)}</button><button class="btn sec" data-a="impactyes">${esc(IMPACT_TXT.go)}</button></div></div>`;
}

function pxSuggestHtml() {
  const f = st.pxForm, q = (f.query || "").trim(), lim = st.px.limits;
  let h = "";
  if (q.length < lim.search) h = `<p class="hint">${esc(fmt(PX_TXT.searchHint, lim.search))}</p>`;
  else if (st.pxSuggest && st.pxSuggest.length)
    h = `<ul class="list-tight">${st.pxSuggest.map(u => `<li><button class="btn sec" data-a="pxpick" data-v="${esc(u.id)}" aria-label="${esc(fmt(PX_TXT.chooseLabel, u.name))}">${esc(PX_TXT.choose)}</button> ${esc(pxWho(u))}</li>`).join("")}</ul>`;
  else if (st.pxSuggest) h = `<p class="hint">${esc(PX_TXT.noMatch)}</p>`;
  if (looksLikeEmail(q)) h += `<div class="row"><button class="btn sec" data-a="pxemail">${esc(fmt(PX_TXT.useEmail, q))}</button></div>`;
  return h;
}

function personalFormHtml() {
  const f = st.pxForm, lim = st.px.limits;
  let h = `<div class="acc-rule" id="px-form"><b>${esc(f.id ? fmt(PX_TXT.editTitle, f.label) : PX_TXT.addTitle)}</b>`;
  if (!f.id && !f.label)
    h += `<div class="grid">` + field(esc(PX_TXT.search), "px-q", `<input id="px-q" type="search" autocomplete="off" aria-describedby="px-suggest" value="${esc(f.query)}">`) +
      `</div><div id="px-suggest" aria-live="polite">${pxSuggestHtml()}</div>`;
  else if (!f.id) h += `<p>${esc(fmt(PX_TXT.chosen, f.label))} <button class="back" data-a="pxother">${esc(PX_TXT.other)}</button></p>`;
  h += `<div class="grid">` +
    field(esc(PX_TXT.kindField), "px-kind", `<select id="px-kind"><option value="allow" ${f.kind === "allow" ? "selected" : ""}>${esc(PX_TXT.allow)}</option><option value="deny" ${f.kind === "deny" ? "selected" : ""}>${esc(PX_TXT.deny)}</option></select>`) +
    field(esc(PX_TXT.endField), "px-end", `<input id="px-end" type="date" value="${esc(f.endDate)}">`) +
    field(esc(PX_TXT.remarkField), "px-remark", `<input id="px-remark" maxlength="${esc(lim.remark)}" value="${esc(f.remark)}">`) +
    `</div>` + msgHtml(st.pxMsg, "", "", "warn") + impactHtml("px") +
    (st.impact && st.impact.where === "px" ? "" : `<div class="row"><button class="btn" data-a="pxsave">${esc(PX_TXT.save)}</button><button class="btn sec" data-a="pxcancel">${esc(PX_TXT.cancel)}</button></div>`);
  return h + `</div>`;
}

function personalHtml() {
  const s = st.edit;
  let h = `<div class="box" id="px-block"><b>${esc(PX_TXT.title)}</b><p class="hint">${esc(PX_TXT.lead)}</p>`;
  if (!st.px) return h + `<p>${esc(PX_TXT.saveFirst)}</p></div>`;
  const items = st.px.items;
  h += items.length ? `<div class="scroll"><table><thead><tr><th>${esc(PX_TXT.person)}</th><th>${esc(PX_TXT.kind)}</th><th>${esc(PX_TXT.remark)}</th><th>${esc(PX_TXT.endDate)}</th><th>${esc(PX_TXT.createdBy)}</th><th></th></tr></thead><tbody>` +
    items.map(x => `<tr${x.expired ? ` class="muted"` : ""}><td>${esc(pxWho(x))}${x.linked ? "" : `<br><span class="muted-small">${esc(PX_TXT.open)}</span>`}</td>
<td>${esc(x.kind === "allow" ? PX_TXT.allow : PX_TXT.deny)}</td><td>${esc(x.remark)}</td>
<td>${esc(x.endDate ? (x.expired ? fmt(PX_TXT.endExpired, x.endDate) : x.endDate) : PX_TXT.noEnd)}</td>
<td class="muted-small">${esc(fmt(PX_TXT.createdOn, x.createdBy, x.created))}</td>
<td class="nowrap"><button class="btn sec" data-a="pxedit" data-v="${esc(x.id)}" aria-label="${esc(fmt(PX_TXT.editLabel, pxWho(x)))}">${esc(PX_TXT.edit)}</button>
<button class="back" data-a="pxdel" data-v="${esc(x.id)}" aria-label="${esc(fmt(PX_TXT.removeLabel, pxWho(x)))}">${esc(PX_TXT.remove)}</button></td></tr>`).join("") + `</tbody></table></div>`
    : `<p>${esc(PX_TXT.none)}</p>`;
  // "Altijd toelaten" without any rule adds nothing (everyone has access): say so, without changing anything.
  const acc = s.access || { allow: [], exclude: [] };
  if (!acc.allow.length && !acc.exclude.length && (items.some(x => x.kind === "allow") || (st.pxForm && st.pxForm.kind === "allow")))
    h += `<p class="hint" id="px-norules">${esc(PX_TXT.noRules)}</p>`;
  if (st.pxForm) h += personalFormHtml();
  else {
    h += msgHtml(st.pxMsg, "", "", "warn");
    h += impactHtml("pxdel") + `<div class="row"><button class="btn sec" data-a="pxadd">${esc(PX_TXT.add)}</button></div>`;
  }
  return h + `<p class="hint">${esc(fmt(PX_TXT.limits, st.px.limits.max, st.px.limits.remark))}</p></div>`;
}

function collectPersonal() {
  const f = st.pxForm;
  if (!f || !document.getElementById("px-form")) return;
  if (document.getElementById("px-q")) f.query = val("px-q");
  f.kind = val("px-kind"); f.endDate = val("px-end"); f.remark = val("px-remark");
}

// Search for known users while typing (from 2 characters); only the list below the box changes, so the focus stays.
let pxTimer = null;
document.addEventListener("input", e => {
  if (e.target.id !== "px-q" || !st.pxForm) return;
  st.pxForm.query = e.target.value;
  clearTimeout(pxTimer);
  pxTimer = setTimeout(async () => {
    const q = st.pxForm && st.pxForm.query.trim();
    try { st.pxSuggest = q && q.length >= st.px.limits.search ? (await api("/api/admin/access/people/search", "POST", { q })).people : null; }
    catch (err) { st.pxSuggest = null; }
    const box = document.getElementById("px-suggest");
    if (box && st.pxForm) box.innerHTML = pxSuggestHtml();
  }, 250);
});

async function pxSend(url, method, body) {
  try {
    st.px = { ...st.px, items: (await api(url, method, body)).items };
    return true;
  } catch (e) {
    if (impactFrom(e, method === "POST" && url.endsWith("/delete") ? "pxdel" : "px", () => pxSend(url, method, { ...body, confirmImpact: true }))) return false;
    st.pxMsg = errText(e);
    return false;
  }
}

async function pxAct(a, v) {
  const s = st.edit, f = st.pxForm, base = `/api/admin/services/${s.id}/personal`;
  st.pxMsg = "";
  if (a === "pxadd") { st.pxForm = { id: 0, userId: null, email: null, label: "", query: "", kind: "allow", remark: "", endDate: "" }; st.pxSuggest = null; st.impact = null; }
  else if (a === "pxcancel") { st.pxForm = null; st.impact = null; }
  else if (a === "pxother") { Object.assign(f, { userId: null, email: null, label: "" }); }
  else if (a === "pxpick") {
    const u = (st.pxSuggest || []).find(x => x.id === v);
    if (u) Object.assign(f, { userId: u.id, email: null, label: pxWho(u) });
  } else if (a === "pxemail") { const m = f.query.trim(); Object.assign(f, { userId: null, email: m, label: m }); }
  else if (a === "pxedit") {
    const x = st.px.items.find(i => i.id === +v);
    st.pxForm = { id: x.id, label: pxWho(x), kind: x.kind, remark: x.remark, endDate: x.endDate || "" };
    st.impact = null;
  } else if (a === "pxsave") {
    if (!f.id && !f.userId && !f.email) { f.email = looksLikeEmail(f.query || "") ? f.query.trim() : null; }
    const body = { userId: f.userId, email: f.email, kind: f.kind, remark: f.remark, endDate: f.endDate || null, confirmImpact: false };
    if (await pxSend(f.id ? `${base}/${f.id}` : base, f.id ? "PUT" : "POST", body)) { st.pxForm = null; st.ok = PX_TXT.saved; }
  } else if (a === "pxdel") {
    const x = st.px.items.find(i => i.id === +v);
    if (!await askConfirm({ title: DLG_TXT.pxTitle, text: [fmt(PX_TXT.confirmRemove, pxWho(x))], ok: DLG_TXT.pxOk })) return;
    st.impact = null;
    if (await pxSend(`${base}/${x.id}/delete`, "POST", { confirmImpact: false })) st.ok = PX_TXT.removed;
  }
}

async function impactAct(a) {
  const i = st.impact;
  st.impact = null;
  if (a === "impactno" || !i) return;
  if (i.where === "svc") { await saveSvc(true); return; }
  const done = await i.retry();
  if (done) { if (i.where === "px") st.pxForm = null; st.ok = i.where === "pxdel" ? PX_TXT.removed : PX_TXT.saved; }
}

// ---------- services ----------

const tileHtml = s => `<div class="tile static"><div class="pic">${Icons.svg(s.icon)}</div><strong>${esc(s.name || "Naam van de dienst")}</strong><span>${esc(s.subtitle)}</span></div>`;
const period = d => (d.visibleFrom || d.visibleUntil) ? `${d.visibleFrom || "..."} t/m ${d.visibleUntil || "..."}` : "altijd";

// Texts of this part in one place; {0}, {1} are placeholders.
// ---------- the text of the appointment ----------
// One block for the own text of a service and the default text on the tab Agenda en e-mail. The server builds the
// whole message (also for the preview); the screen only shows it, in a sandboxed iframe with its own strict policy.
const APPT_TXT = {
  svcTitle: "Tekst van de afspraak",
  svcHelp: "De tekst van de uitnodiging voor deze dienst. Leeg = de standaardtekst op de pagina Agenda en e-mail, tabblad Afspraaktekst.",
  calTitle: "Standaardtekst van de afspraak",
  calHelp: "Geldt voor elke dienst zonder eigen tekst. Leeg = de tekst van de app; met 'Tekst van de app invullen' zie en wijzig je die.",
  placeholders: "Invulplaatsen: {aanhef}, {naam}, {dienst}, {datum}, {tijd}, {instructies}, {middelen} en {link}. {aanhef} wordt een hele aanhef, zoals 'Beste Jan,' (met de voornaam, of anders de naam); {naam} is de volledige naam. De app vult ze bij het versturen in; een onbekende invulplaats blijft als tekst staan. {middelen} wordt een hele zin met de middelen uit TOPdesk waarvoor de dienst past, zoals 'Neem mee: Laptop W22001 en Smartphone G21001.'; zonder middelen valt de alinea met {middelen} weg. {link} wordt een link naar de app; zonder webadres valt de alinea met {link} weg.",
  fillDefault: "Tekst van de app invullen",
  preview: "Voorbeeld van de afspraak",
  previewTitle: "Voorbeeld van de tekst van de afspraak",
  previewNote: "Zo ziet de uitnodiging eruit, met verzonnen gegevens; de app maakt deze tekst zelf. Een wijziging geldt voor nieuwe afspraken en bij de volgende verzetting, niet voor afspraken die al in de agenda staan.",
  // The server removes the address of each link in a preview; also used by the reminder.
  previewLinks: "Links zijn in het voorbeeld niet aanklikbaar.",
  // The web address is set on the page Instellingen, tabblad Algemeen; here only a sentence.
  appUrlNow: "Webadres van de app (de link in de afspraak en de e-mails): {0}. Wijzigen kan op de pagina Instellingen, tabblad Algemeen.",
  appUrlNotSet: "niet ingesteld",
  instructions: "Instructies (wat moet de gebruiker meenemen?)",
  instructionsHelp: "Staat bij het boeken op het scherm en in de afspraak (invulplaats {instructies})."
};

// The preview of one place ("svc" or "cal"): an iframe without scripts (sandbox) with the page the server made.
function apptPreviewHtml(where) {
  const p = st.apptPreview;
  if (!p || p.where !== where) return "";
  return `<section class="box" aria-label="${esc(APPT_TXT.previewTitle)}"><b>${esc(APPT_TXT.previewTitle)}</b><p class="hint">${esc(APPT_TXT.previewNote)}</p>
${p.note ? `<div class="warn" role="status" id="${esc(where)}-appt-note">${esc(p.note)}</div>` : ""}
<iframe class="mail-preview" id="${esc(where)}-appt-frame" sandbox="" referrerpolicy="no-referrer" title="${esc(APPT_TXT.previewTitle)}" src="${esc(localUrl(p.url))}"></iframe>
<p class="hint" id="${esc(where)}-appt-links">${esc(APPT_TXT.previewLinks)}</p></section>`;
}

async function apptPreview(where) {
  const body = where === "svc"
    ? { serviceText: st.edit.appointmentText || "", instructions: st.edit.instructions || "", serviceName: st.edit.name, serviceSubtitle: st.edit.subtitle }
    : { defaultText: st.calDraft.appointmentText || "" };
  const r = await api("/api/admin/calendar/preview", "POST", body);
  st.apptPreview = { where, url: r.url, note: r.note };
}

const SVC_TXT = {
  // The description is shown nowhere to users and is not in the appointment or the e-mail.
  description: "Omschrijving (alleen zichtbaar voor beheerders)",
  lead: "De tegels die gebruikers op de startpagina zien. Een dienst die niet actief is of buiten zijn zichtbaarheidsperiode valt, is verborgen. Een dienst die je niet meer gebruikt, maak je niet actief (gearchiveerd): bestaande afspraken en de historie blijven dan kloppen. Heeft een dienst die niet actief is geen toekomstige afspraken meer, dan kun je hem in het blok 'Niet actief' definitief verwijderen, met zijn afspraken uit het verleden.",
  active: "Actief",
  inactive: "Niet actief",
  inactiveBlock: "Niet actief ({0})",
  noneActive: "Er zijn geen actieve diensten.",
  edit: "Wijzigen",
  newService: "Nieuwe dienst",
  copy: "Kopiëren",
  // The direct link to the calendar of the service (BookingLink on the server).
  linkTitle: "Directe link naar de kalender",
  linkHelp: "Met deze link opent een gebruiker na het aanmelden meteen de kalender van deze dienst, als de dienst voor hem een tegel is; anders ziet hij de tegels. De link geeft geen extra rechten.",
  linkCopy: "Link kopiëren",
  linkCopied: "De link is gekopieerd.",
  linkCopyFailed: "Kopiëren lukte niet. Selecteer de link en kopieer hem met Ctrl+C.",
  linkNoAppUrl: "Stel eerst het webadres van de app in (pagina Instellingen, tabblad Algemeen); daarna staat hier de link.",
  restore: "Terugzetten",
  copyLabel: "{0} kopiëren",
  editLabel: "{0} wijzigen",
  restoreLabel: "{0} terugzetten",
  titleCopy: "Nieuwe dienst (kopie van {0})",
  copyNotice: "Deze dienst is nog niet zichtbaar voor gebruikers. Zet 'Actief' aan als alles klopt.",
  activeCheckbox: "Actief (uitvinken = niet actief maken: de tegel verdwijnt, bestaande afspraken blijven)",
  confirmDeactivateOne: "Er staat nog 1 afspraak voor deze dienst. Die blijft staan, maar niemand kan nog nieuwe afspraken maken voor deze dienst. Toch niet actief maken?",
  confirmDeactivate: "Er staan nog {0} afspraken voor deze dienst. Ze blijven staan, maar niemand kan nog nieuwe afspraken maken voor deze dienst. Toch niet actief maken?",
  confirmRestore: "'{0}' weer actief maken? De tegel wordt zichtbaar voor gebruikers binnen de zichtbaarheidsperiode.",
  confirmRestorePast: "'{0}' weer actief maken? Let op: 'zichtbaar tot' ({1}) ligt in het verleden, dus de tegel blijft verborgen tot je die datum aanpast.",
  saved: "De dienst is opgeslagen.",
  savedInactive: "De dienst is opgeslagen. Hij is nog niet actief; je vindt hem onder 'Niet actief'.",
  restored: "'{0}' is weer actief.",
  iconCombo: "Combinatie",
  iconFirst: "Eerste icoon (linksboven)",
  iconSecond: "Tweede icoon (rechtsonder)",
  iconPreview: "Voorbeeld",
  iconSame: "Kies twee verschillende iconen.",
  // Deleting a service: only in the block "Niet actief", with a typed confirmation.
  del: "Verwijderen", delLabel: "{0} verwijderen",
  delTitle: "Dienst verwijderen: {0}",
  delNone: "Deze dienst heeft geen afspraken; alleen de dienst zelf verdwijnt, met zijn toegangsregels en persoonlijke uitzonderingen.",
  delWhatOne: "Met deze dienst verdwijnt 1 afspraak uit het verleden (geannuleerd {1}, verschenen {2}, niet verschenen {3}, niet geregistreerd {4}, voorbij zonder registratie {5}), met de herinnering en de uitnodiging die erbij horen.",
  delWhat: "Met deze dienst verdwijnen {0} afspraken uit het verleden (geannuleerd {1}, verschenen {2}, niet verschenen {3}, niet geregistreerd {4}, voorbij zonder registratie {5}), met de herinneringen en uitnodigingen die erbij horen.",
  delAlso: "Ook de toegangsregels ({0}) en de persoonlijke uitzonderingen ({1}) van deze dienst verdwijnen.",
  delExport: "Wil je de afspraken bewaren? Exporteer ze dan eerst op de pagina Overzicht en export (CSV of Excel), met deze dienst als filter. Daarna staan ze niet meer in het overzicht, de exports en de rapporten.",
  delCalendar: "Afspraken die al in de agenda van de balie staan, blijven daar staan: de app past ze niet meer aan, net als bij de opschoontaak voor de bewaartermijn.",
  delPendingOne: "Let op: 1 wijziging voor de agenda (bijvoorbeeld een annulering) is nog niet in Exchange verwerkt; die wordt niet meer verwerkt.",
  delPending: "Let op: {0} wijzigingen voor de agenda (bijvoorbeeld annuleringen) zijn nog niet in Exchange verwerkt; die worden niet meer verwerkt.",
  delFinal: "Dit kan niet ongedaan worden gemaakt (alleen met een back-up).",
  delType: "Typ ter bevestiging de naam van de dienst zoals in de lijst: {0}",
  delOk: "Definitief verwijderen", delCancel: "Annuleren", delClose: "Sluiten", delBusy: "Bezig met verwijderen…",
  delRefused: "Deze dienst kan niet worden verwijderd."
};

// ---- deleting a service in the dialog of the app (BE3) ----
// The same texts as the panel before: the numbers per kind, the reminder to export, the appointments in the agenda and
// the typed name (the button works only with the exact name); the server checks the name as well.
// The counts from the server, then the dialog of the app with the typed name (the server checks it too).
async function campaignDeleteEnded(id) {
  const check = await api(`/api/admin/campaigns/${id}/ended/check`, "POST", {});
  const title = fmt(CMP_TXT.endedDelTitle, check.name);
  st.dialogBack = true;
  if (!check.allowed) {
    await Dialog.ask({ title, text: [check.message], buttons: [{ id: "close", text: CMP_TXT.endedDelClose, primary: true }], safe: "close" });
    return;
  }
  const r = await Dialog.ask({ title, text: [fmt(CMP_TXT.endedDelWhat, check.people, check.mails), CMP_TXT.endedDelExport, CMP_TXT.endedDelAppointments],
    warn: check.mailedToday ? [CMP_TXT.endedDelToday, CMP_TXT.endedDelFinal] : [CMP_TXT.endedDelFinal], danger: true, safe: "no",
    input: { label: fmt(CMP_TXT.endedDelType, check.name), expected: check.name },
    buttons: [{ id: "ok", text: CMP_TXT.endedDelOk, danger: true, needsInput: true }, { id: "no", text: CMP_TXT.endedDelCancel }] });
  if (r.button !== "ok") return;
  try {
    const res = await api(`/api/admin/campaigns/${id}/ended/delete`, "POST", { name: r.value });
    await loadCampaigns();
    st.ok = res.message;
  } catch (e) {
    st.msg = e.data && e.data.message ? e.data.message : errText(e);
    if (e.status === 404) await loadCampaigns();
    if (e.status === 401) st.me = null;
  }
}

async function svcDeleteOpen(id) {
  const check = await api(`/api/admin/services/${id}/delete/check`, "POST", {});
  const title = fmt(SVC_TXT.delTitle, check.label);
  st.dialogBack = true;
  if (!check.allowed) {
    await Dialog.ask({ title, text: [check.message || SVC_TXT.delRefused], buttons: [{ id: "close", text: SVC_TXT.delClose, primary: true }], safe: "close" });
    return;
  }
  const c = check.counts;
  const lines = [c.reservations === 0 ? SVC_TXT.delNone
    : fmt(plural(c.reservations, SVC_TXT.delWhatOne, SVC_TXT.delWhat), c.reservations, c.cancelled, c.attended, c.noShow, c.unregistered, c.pastBooked)];
  if (c.reservations > 0) lines.push(fmt(SVC_TXT.delAlso, c.accessRules, c.personalExceptions), SVC_TXT.delExport, SVC_TXT.delCalendar);
  const warn = c.calendarPending > 0 ? [fmt(plural(c.calendarPending, SVC_TXT.delPendingOne, SVC_TXT.delPending), c.calendarPending)] : [];
  warn.push(SVC_TXT.delFinal);
  const r = await Dialog.ask({ title, text: lines, warn, danger: true, safe: "no",
    input: { label: fmt(SVC_TXT.delType, check.label), expected: check.label },
    buttons: [{ id: "ok", text: SVC_TXT.delOk, danger: true, needsInput: true }, { id: "no", text: SVC_TXT.delCancel }] });
  if (r.button !== "ok") return;
  try {
    const res = await api(`/api/admin/services/${id}/delete`, "POST", { name: r.value });
    st.ok = res.message;
    st.services = await api("/api/admin/services");
  } catch (e) {
    st.msg = e.data && e.data.message ? e.data.message : errText(e);
    if (e.status === 404) st.services = await api("/api/admin/services");
    if (e.status === 401) st.me = null;
  }
}
const fmt = (t, ...a) => t.replace(/\{(\d)\}/g, (_, i) => a[+i]);
const todayIso = () => { const d = new Date(); return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, "0")}-${String(d.getDate()).padStart(2, "0")}`; };

function serviceRowHtml(d, i, count) {
  const orderHtml = d.active
    ? `<button class="back" data-a="svcup" data-v="${esc(i)}" ${i === 0 ? "disabled" : ""} aria-label="Omhoog">&#9650;</button>
<button class="back" data-a="svcdown" data-v="${esc(i)}" ${i === count - 1 ? "disabled" : ""} aria-label="Omlaag">&#9660;</button>` : "";
  const restoreHtml = d.active ? "" : `<button class="btn sec" data-a="restoresvc" data-v="${esc(d.id)}" aria-label="${esc(fmt(SVC_TXT.restoreLabel, d.name))}">${SVC_TXT.restore}</button>`
    // Verwijderen only on a service that is not active (the block "Niet actief").
    + `<button class="btn sec" data-a="delsvc" data-v="${esc(d.id)}" id="svc-del-${esc(d.id)}" aria-label="${esc(fmt(SVC_TXT.delLabel, d.name))}">${SVC_TXT.del}</button>`;
  return `<tr${st.edit && st.edit.id === d.id ? ` class="sel"` : ""}><td class="icon-cell">${Icons.svg(d.icon, 40)}</td>
<td><button type="button" class="link-btn" data-a="editsvc" data-v="${esc(d.id)}" aria-label="${esc(fmt(SVC_TXT.editLabel, d.name))}"${st.edit && st.edit.id === d.id ? ` aria-current="true"` : ""}>${esc(d.name)}</button><br><span class="muted">${esc(d.subtitle)}</span></td>
<td class="col-opt">${esc(period(d))}</td><td>${d.active ? SVC_TXT.active : SVC_TXT.inactive}</td><td class="muted-small col-opt">${esc(d.access && (d.access.allow.length || d.access.exclude.length) ? d.accessSummary : ACC_TXT.everyone)}</td><td class="muted-small col-opt">${esc(d.assetTypes && d.assetTypes.length ? d.assetTypes.map(t => t.templateName).join(" + ") : AST_TXT.noColumn)}</td><td>${esc(d.futureReservations)}</td>
<td class="fit col-opt">${orderHtml}
<button class="btn sec" data-a="copysvc" data-v="${esc(d.id)}" aria-label="${esc(fmt(SVC_TXT.copyLabel, d.name))}">${SVC_TXT.copy}</button>
${restoreHtml}</td></tr>`;
}

function servicesTableHtml(list) {
  return `<div class="scroll"><table><thead><tr><th></th><th>Dienst</th><th class="col-opt">Zichtbaar</th><th>Status</th><th class="col-opt">${esc(ACC_TXT.title)}</th><th class="col-opt">${esc(AST_TXT.column)}</th><th>Afspraken</th><th class="fit col-opt"></th></tr></thead><tbody>` +
    list.map((d, i) => serviceRowHtml(d, i, list.length)).join("") + `</tbody></table></div>`;
}

function servicesHtml() {
  const active = st.services.filter(d => d.active), inactive = st.services.filter(d => !d.active);
  // The list stays; a service opens in a panel next to it (on a narrower screen over the list).
  let listHtml = "";
  listHtml += active.length ? servicesTableHtml(active) : `<p>${SVC_TXT.noneActive}</p>`;
  if (inactive.length)
    listHtml += `<details id="svc-inactive" class="box" ${st.inactiveOpen ? "open" : ""}><summary><b>${esc(fmt(SVC_TXT.inactiveBlock, inactive.length))}</b></summary>${servicesTableHtml(inactive)}</details>`;
  return `<h1>Diensten</h1><p class="lead">${SVC_TXT.lead}</p>` + toolbarHtml([toolBtnHtml(`data-a="newsvc"`, SVC_TXT.newService, true)]) +
    `<div class="split svc-split${st.edit ? " has-panel" : ""}"><div class="split-list">${listHtml}</div>${st.edit ? serviceFormHtml() : ""}</div>`;
}

// The icon picker: one icon from the library, or "Combinatie" with two different icons.
function iconPickerHtml(icon) {
  // Split by hand, so that a pair being edited (also two equal icons) stays a combination on screen.
  const raw = String(icon || "").split(Icons.separator), combo = raw.length === 2;
  const known = k => Icons.list.some(i => i.key === k);
  const first = known(raw[0]) ? raw[0] : Icons.list[0].key;
  const second = combo && known(raw[1]) ? raw[1] : Icons.list.find(i => i.key !== first).key;
  const iconOptHtml = (key, label, svgHtml, on) => `<label class="icon-opt ${on ? "on" : ""}"><input class="sr" type="radio" name="icon" value="${esc(key)}" ${on ? "checked" : ""}>${svgHtml}<span>${esc(label)}</span></label>`;
  const chooseHtml = (id, v) => `<select id="${esc(id)}">${Icons.list.map(i => `<option value="${esc(i.key)}" ${i.key === v ? "selected" : ""}>${esc(i.label)}</option>`).join("")}</select>`;
  const pair = first + Icons.separator + second;
  return `<div class="icons">${Icons.list.map(i => iconOptHtml(i.key, i.label, Icons.svg(i.key, 36), !combo && icon === i.key)).join("")}` +
    iconOptHtml("combo", SVC_TXT.iconCombo, `<span id="s-combo-mini">${Icons.svg(pair, 36)}</span>`, combo) + `</div>
<div id="s-combo" ${combo ? "" : "hidden"}><div class="grid combo-pick">` +
    field(esc(SVC_TXT.iconFirst), "s-icon1", chooseHtml("s-icon1", first)) +
    field(esc(SVC_TXT.iconSecond), "s-icon2", chooseHtml("s-icon2", second)) +
    `<div><span class="combo-label">${esc(SVC_TXT.iconPreview)}</span><div class="combo-preview" id="s-combo-prev" role="img" aria-label="${esc(Icons.label(pair))}">${Icons.svg(pair, 64)}</div></div>
</div><p class="warn" id="s-combo-same" role="alert" ${first === second ? "" : "hidden"}>${esc(SVC_TXT.iconSame)}</p></div>`;
}

// The direct link: only for a saved service; the web address of the app is the one source.
function svcLinkHtml(s) {
  if (!s.id || s.copiedFromId) return "";
  const link = st.appUrl ? st.appUrl.replace(/\/+$/, "") + "/?service=" + s.id : "";
  return `<div class="box"><b id="s-link-label">${esc(SVC_TXT.linkTitle)}</b><p class="hint">${esc(SVC_TXT.linkHelp)}</p>` +
    (link ? `<input id="s-link" aria-labelledby="s-link-label" value="${esc(link)}" title="${esc(link)}" readonly spellcheck="false">
<div class="row"><button class="btn sec" data-a="svclinkcopy">${esc(SVC_TXT.linkCopy)}</button></div>`
      : `<p class="note">${esc(SVC_TXT.linkNoAppUrl)}</p>`) + `</div>`;
}

function serviceFormHtml() {
  const s = st.edit;
  const iconsHtml = iconPickerHtml(s.icon);
  const titleHtml = s.copiedFromId ? esc(fmt(SVC_TXT.titleCopy, s.copyOf)) : s.id ? "Dienst wijzigen" : "Nieuwe dienst";
  // Everything of the service screen in a panel with three tabs; one Opslaan for the whole service
  // (the API saves a service as a whole), the personal exceptions are still saved at once.
  const generalHtml = `<div class="box"><div class="grid">` +
    field("Naam", "s-name", `<input id="s-name" maxlength="80" value="${esc(s.name)}">`) +
    field("Ondertitel", "s-sub", `<input id="s-sub" maxlength="120" value="${esc(s.subtitle)}">`) +
    `</div>
<label for="s-description">${esc(SVC_TXT.description)}</label><textarea id="s-description" maxlength="1000">${esc(s.description)}</textarea>
<label id="s-instr-label">${esc(APPT_TXT.instructions)}</label>${editorBox("s-instr", "s-instr-label", APPT_TXT.instructions)}
<p class="hint">${esc(APPT_TXT.instructionsHelp)}</p></div>
<div class="box" id="s-icon-box"><b>Icoon</b>${iconsHtml}</div>
<div class="box"><b>Planning</b><div class="grid">` +
    field("Sloturatie (min.)", "s-slot", `<input id="s-slot" type="number" min="5" max="240" value="${esc(s.slotMinutes)}">`) +
    field("Wijzigen/annuleren tot (uur vooraf)", "s-deadline", `<input id="s-deadline" type="number" min="0" max="336" value="${esc(s.changeDeadlineHours)}">`) +
    field("Herinneringsmail (dagen vooraf, 0 = geen)", "s-reminder", `<input id="s-reminder" type="number" min="0" max="14" value="${esc(s.reminderDays)}">`) +
    field("Zichtbaar van", "s-from", `<input id="s-from" type="date" value="${esc(s.visibleFrom)}">`) +
    field("Zichtbaar tot (laatste dag)", "s-until", `<input id="s-until" type="date" value="${esc(s.visibleUntil)}">`) +
    `</div><label class="check"><input id="s-active" type="checkbox" ${s.active ? "checked" : ""}> ${SVC_TXT.activeCheckbox}</label></div>
<div class="box"><b>Zo ziet de tegel eruit</b><div class="tiles tile-preview" id="svc-preview"></div></div>` + svcLinkHtml(s);
  const textHtml = `<div class="box" id="s-appt-box"><b id="s-appt-label">${esc(APPT_TXT.svcTitle)}</b><p class="hint">${esc(APPT_TXT.svcHelp)}</p>
${editorBox("s-appt", "s-appt-label", APPT_TXT.svcTitle)}<p class="hint">${esc(APPT_TXT.placeholders)}</p>
<div class="row"><button class="btn sec" data-a="apptpreview" data-v="svc">${esc(APPT_TXT.preview)}</button></div></div>
${apptPreviewHtml("svc")}`;
  return `<aside class="side-panel" id="svc-panel" aria-labelledby="svc-panel-title">
<div class="panel-head"><button class="back" data-a="cancelsvc">${esc(PANEL_TXT.back)}</button><h2 id="svc-panel-title" tabindex="-1">${titleHtml}</h2></div>
${s.copiedFromId ? `<div class="warn" role="note">${SVC_TXT.copyNotice}</div>` : ""}
<div id="svc-form">${tabsHtml("svc")}${panelHtml("svc", "general", generalHtml)}${panelHtml("svc", "access", accessHtml() + personalHtml())}${panelHtml("svc", "text", textHtml)}${panelHtml("svc", "assets", svcAssetsHtml())}</div>
<div class="panel-foot">${impactHtml("svc") || `<div class="row"><button class="btn" data-a="savesvc">Opslaan</button>${st.edit.id ? `<button class="btn sec" data-a="copysvc" data-v="${esc(st.edit.id)}" aria-label="${esc(fmt(SVC_TXT.copyLabel, st.edit.name))}">${SVC_TXT.copy}</button>` : ""}<button class="btn sec" data-a="cancelsvc">Annuleren</button></div>`}</div>
</aside>`;
}

// The tab Middelen: one row per Soort with a choice list of the templates, the dates and Verwijderen.
function svcAssetsHtml() {
  const s = st.edit, list = s.assetTypes || [], t = st.tdTemplates;
  const options = cur => {
    const known = (t && t.templates) || [];
    const all = cur.templateId && !known.some(x => x.id.toLowerCase() === cur.templateId.toLowerCase()) ? [{ id: cur.templateId, name: cur.templateName }, ...known] : known;
    return `<option value="">${esc(AST_TXT.choose)}</option>` + all.map(x => `<option value="${esc(x.id)}" ${cur.templateId && x.id.toLowerCase() === cur.templateId.toLowerCase() ? "selected" : ""}>${esc(x.name)}</option>`).join("");
  };
  let h = `<div class="box" id="s-assets-box"><b>${esc(AST_TXT.title)}</b><p class="hint">${esc(AST_TXT.help)}</p>` +
    (t && !t.ok ? `<p class="warn" role="status" id="s-assets-down">${esc(AST_TXT.templatesDown)}</p>` : "");
  if (!list.length) h += `<p id="s-assets-none">${esc(AST_TXT.none)}</p>`;
  list.forEach((x, i) => {
    h += `<div class="grid asset-row" data-asset="${esc(i)}">` +
      field(esc(AST_TXT.template), `s-at-${i}`, `<select id="s-at-${esc(i)}">${options(x)}</select>`) +
      field(esc(AST_TXT.from), `s-af-${i}`, `<input id="s-af-${esc(i)}" type="date" value="${esc(x.purchasedFrom)}">`) +
      field(esc(AST_TXT.until), `s-au-${i}`, `<input id="s-au-${esc(i)}" type="date" value="${esc(x.purchasedUntil)}">`) +
      `<div><button class="btn sec" data-a="svcassetdel" data-v="${esc(i)}" aria-label="${esc(fmt(AST_TXT.removeLabel, x.templateName || i + 1))}">${esc(AST_TXT.remove)}</button></div></div>`;
  });
  h += `<div class="row"><button class="btn sec" data-a="svcassetadd">${esc(AST_TXT.add)}</button></div>` +
    `<label class="check"><input id="s-combined" type="checkbox" ${s.showWhenCombined ? "checked" : ""} aria-describedby="s-combined-help"> ${esc(AST_TXT.combined)}</label>` +
    `<p id="s-combined-help" class="hint">${esc(AST_TXT.combinedHelp)}</p></div>`;
  return h;
}

function collectSvcAssets() {
  const s = st.edit;
  if (!s || !document.getElementById("s-assets-box")) return;
  s.assetTypes = (s.assetTypes || []).map((x, i) => {
    const sel = document.getElementById(`s-at-${i}`);
    const opt = sel && sel.selectedOptions[0];
    return {
      templateId: sel ? sel.value : x.templateId,
      templateName: opt && sel.value ? opt.textContent : x.templateName,
      purchasedFrom: val(`s-af-${i}`) || null,
      purchasedUntil: val(`s-au-${i}`) || null
    };
  });
  s.showWhenCombined = checked("s-combined");
}

// The templates for the tab Middelen, asked once per opened panel (limit per admin).
async function loadTemplates() {
  try { st.tdTemplates = await api("/api/admin/topdesk/templates"); }
  catch (e) { if (e.status === 401) throw e; st.tdTemplates = { ok: false, templates: [] }; }
}

function collectSvc() {
  const f = document.getElementById("svc-form");
  if (!f || !st.edit) return;
  const s = st.edit, v = id => document.getElementById(id).value;
  s.name = v("s-name"); s.subtitle = v("s-sub"); s.description = v("s-description");
  const instr = editorHtml("s-instr"), appt = editorHtml("s-appt");
  if (instr !== null) s.instructions = instr;
  if (appt !== null) s.appointmentText = appt;
  s.slotMinutes = +v("s-slot"); s.changeDeadlineHours = +v("s-deadline"); s.reminderDays = +v("s-reminder");
  s.visibleFrom = v("s-from") || null; s.visibleUntil = v("s-until") || null;
  s.active = document.getElementById("s-active").checked;
  const r = f.querySelector('input[name="icon"]:checked');
  if (r) s.icon = r.value === "combo" ? v("s-icon1") + Icons.separator + v("s-icon2") : r.value;
  collectAccess();
  collectPersonal();
  collectSvcAssets();
}

function updatePreview() {
  collectSvc();
  const p = document.getElementById("svc-preview"), html = st.edit && tileHtml(st.edit);
  // Only when the tile really changes: replacing it on every blur made the browser lose its scroll anchor and jump,
  // so a click on a button right after leaving a field could miss (seen with the personal exceptions).
  if (p && st.edit && p.dataset.tile !== html) {
    // html-safe: html is tileHtml(st.edit), the markup of the tile list, with esc() for every value.
    p.innerHTML = html; p.dataset.tile = html;
  }
  document.querySelectorAll(".icon-opt").forEach(l => l.classList.toggle("on", l.querySelector("input").checked));
  updateComboPicker();
}

// The part "Combinatie" of the icon picker: shown only when chosen, with the preview and its name kept up to date.
function updateComboPicker() {
  const box = document.getElementById("s-combo"), r = document.querySelector('#svc-form input[name="icon"]:checked');
  if (!box) return;
  const a = document.getElementById("s-icon1").value, b = document.getElementById("s-icon2").value, pair = a + Icons.separator + b;
  box.hidden = !r || r.value !== "combo";
  document.getElementById("s-combo-same").hidden = a !== b;
  const prev = document.getElementById("s-combo-prev"), html = Icons.svg(pair, 64);
  if (prev.dataset.pair !== pair) {
    // html-safe: html is Icons.svg(pair, 64): fixed SVG from the icon library, the pair only selects a known icon.
    prev.innerHTML = html; prev.dataset.pair = pair;
    prev.setAttribute("aria-label", Icons.label(pair));
    document.getElementById("s-combo-mini").innerHTML = Icons.svg(pair, 36);
  }
}

async function saveSvc(confirmImpact) {
  collectSvc();
  const s = st.edit;
  const existing = st.services.find(d => d.id === s.id);
  if (!confirmImpact && existing && existing.active && !s.active && existing.futureReservations > 0 &&
      !await askConfirm({ title: DLG_TXT.deactivateTitle, text: [fmt(plural(existing.futureReservations, SVC_TXT.confirmDeactivateOne, SVC_TXT.confirmDeactivate), existing.futureReservations)], ok: DLG_TXT.deactivateOk })) return;
  // Appointments of users who would lose access: the server answers 409 and the screen asks first.
  if (s.id) { try { await api(`/api/admin/services/${s.id}`, "PUT", { ...s, confirmImpact: !!confirmImpact }); } catch (e) { if (impactFrom(e, "svc")) return; throw e; } }
  else await api("/api/admin/services", "POST", s);
  st.services = await api("/api/admin/services");
  st.edit = null;
  st.ok = s.active ? SVC_TXT.saved : SVC_TXT.savedInactive;
}

async function copySvc(id) {
  const source = st.services.find(d => d.id === id);
  st.edit = await api(`/api/admin/services/${id}/copy`);
  st.edit.copiedFromId = id;
  st.edit.copyOf = source ? source.name : "";
}

async function restoreSvc(id) {
  const d = st.services.find(x => x.id === id);
  if (!d) return;
  const past = d.visibleUntil && d.visibleUntil < todayIso();
  if (!await askConfirm({ title: DLG_TXT.restoreTitle, text: [past ? fmt(SVC_TXT.confirmRestorePast, d.name, d.visibleUntil) : fmt(SVC_TXT.confirmRestore, d.name)], ok: DLG_TXT.restoreOk })) return;
  await api(`/api/admin/services/${id}`, "PUT", { ...d, active: true });
  st.services = await api("/api/admin/services");
  st.ok = fmt(SVC_TXT.restored, d.name);
}

// ---------- read input ----------
function collectRules() {
  if (!st.rules || !document.getElementById("f-cap")) return;
  const o = st.rules.options;
  o.capacity = +val("f-cap"); o.marginMinutes = +val("f-margin"); o.startStepMinutes = +val("f-step");
  o.openingStart = timeVal("f-start"); o.openingEnd = timeVal("f-end");
  o.minDaysAhead = +val("f-min"); o.leadTimeMinutes = +val("f-lead"); o.maxWeeksAhead = +val("f-max"); o.holdMinutes = +val("f-hold");
  o.breaks = [...document.querySelectorAll("[data-br]")].map(r => ({ from: tq(r, ".br-from"), to: tq(r, ".br-to") }));
  o.closedDates = [...document.querySelectorAll(".cd")].map(i => i.value).filter(Boolean);
  st.rules.overrides = [...document.querySelectorAll("[data-ov]")].map(r => ({
    id: null, date: q(r, ".ov-date") || null, weekday: q(r, ".ov-wd") ? +q(r, ".ov-wd") : null,
    validFrom: q(r, ".ov-vf") || null, validUntil: q(r, ".ov-vu") || null,
    from: tq(r, ".ov-from") || null, to: tq(r, ".ov-to") || null,
    places: +q(r, ".ov-places"), reason: q(r, ".ov-reason")
  }));
}

async function saveRules(confirmShortWindow) {
  collectRules();
  st.rulesConfirm = null;
  const c = await api("/api/admin/rules/check", "POST", st.rules);
  // Closed days with appointments first; the server builds these texts.
  if (c.closedDays && c.closedDays.length) {
    const list = c.closedDays.slice(0, 8).map(x => x.line);
    if (!await askConfirm({ title: DLG_TXT.closedTitle, text: [c.closedDaysIntro], list, after: [c.closedDaysFooter], save: true })) return;
  }
  if (c.overbooked.length) {
    const list = c.overbooked.slice(0, 8).map(overLine);
    if (!await askConfirm({ title: DLG_TXT.overTitle, text: [fmt(plural(c.overbooked.length, OVER_TXT.confirmOne, OVER_TXT.confirm), c.overbooked.length)], list, after: [OVER_TXT.confirmFooter], save: true })) return;
  }
  try {
    await api("/api/admin/rules", "PUT", { options: st.rules.options, overrides: st.rules.overrides, confirmShortWindow: confirmShortWindow === true });
  } catch (e) {
    if (e.status === 409 && e.data && e.data.error === "ConfirmShortWindow") { st.rulesConfirm = e.data.message; return; }
    throw e;
  }
  await loadAll();
  st.ok = "De regels zijn opgeslagen en gelden direct.";
}

// ---------- calendar and e-mail ----------
// The server validates everything again. A changed URL or mailbox switches the link off; switching it on answers 409
// with the number of waiting appointments, and this screen asks for confirmation. There is no password field.

// Texts of the tab "Agenda en e-mail" (one place). {0}: filled in by fmt().
const CAL_TXT = {
  title: "Agenda en e-mail",
  // The one counter per minute of all loose mail (on the tab Verbinding).
  // The value is the setting perMinute of /calendar/reminders, as before.
  sendingTitle: "Verzending van e-mail",
  perMinute: "Maximaal aantal mails per minuut",
  perMinuteHelp: "Geldt voor alle mails van de app samen: herinneringen, opnieuw uitnodigen, annuleren door de balie en de campagnes. Van {0} tot en met {1}.",
  lead: "De koppeling met de agenda van de balie-postbus. Wijzigingen gelden direct en komen in de auditlog.",
  notYet: "Met de koppeling aan komt elke nieuwe afspraak in de balie-agenda, met een uitnodiging aan de gebruiker. Verzetten en annuleren volgen in de agenda, met een bijwerking of afzegging aan de gebruiker. De uitnodiging gaat naar het actuele adres uit de adreslijst van Exchange; kent Exchange de gebruiker niet, dan naar het laatst bekende adres. Een bijwerking of afzegging gaat naar het adres van de uitnodiging.",
  statusTitle: "Status",
  statusOn: "De koppeling staat aan.",
  statusOff: "De koppeling staat uit: er wordt niets naar de agenda verstuurd.",
  paused: "Gepauzeerd tot {0}: {1}",
  lastSuccess: "Laatste geslaagde actie: {0}.",
  lastNever: "Nog geen geslaagde actie.",
  pendingOne: "Wachtend: 1 afspraak.",
  pending: "Wachtend: {0} afspraken.",
  failedTitle: "Mislukt",
  failedNone: "Er zijn geen mislukte afspraken.",
  warningsTitle: "Opmerkingen",
  colDate: "Datum", colService: "Dienst", colName: "Naam", colReason: "Reden",
  retry: "Opnieuw proberen",
  retryLabel: "Opnieuw proberen: {0}, {1}",
  retried: "De afspraak wordt opnieuw geprobeerd.",
  devDomain: "E-maildomein voor testgebruikers (alleen in Development)",
  devDomainHelp: "Een testgebruiker zoals user1 krijgt dan user1@<dit domein>, zodat de uitnodiging in de postbus van de testomgeving aankomt. Zet het domein ook bij de toegestane ontvangstdomeinen. Alleen in de lokale database, niet in de repository.",
  link: "Koppeling",
  kind: "Soort koppeling",
  enabled: "Koppeling aan",
  url: "EWS-URL",
  urlHelp: "Alleen https met poort 443 en de volledige naam van de server (geen IP-adres), bijvoorbeeld {0}. Doorverwijzingen worden niet gevolgd. Een andere URL of postbus zet de koppeling uit.",
  mailbox: "Adres van de balie-postbus",
  mailboxHelp: "De gedeelde postbus waarin de afspraken komen. Het account waaronder de app draait, heeft daar volledige toegang toe.",
  noPassword: "Er is geen wachtwoordveld: de app meldt zich aan met het account waaronder hij draait (op de server de identiteit van de app pool).",
  security: "Beveiliging",
  kerberos: "Alleen Kerberos (aanbevolen)",
  kerberosHelp: "Zonder Kerberos-ticket voor de server in de EWS-URL doet de app geen enkele aanroep.",
  kerberosOff: "Let op: met 'Alleen Kerberos' uit mag de app NTLM gebruiken. Dan gaat een NTLM-antwoord naar de server in de EWS-URL. Zet dit alleen bewust uit.",
  content: "Afspraken en ontvangers",
  domains: "Toegestane ontvangstdomeinen (één per regel)",
  domainsHelp: "Uitnodigingen gaan alleen naar adressen in deze domeinen, bijvoorbeeld voorbeeld.nl. Deze lijst staat los van de accepted domains in Exchange. Maximaal {0}.",
  location: "Locatie in de afspraak",
  category: "Categorie in de afspraak",
  trace: "SOAP-trace (alleen in Development, zonder kopregels): {0}",
  save: "Opslaan",
  test: "Verbinding testen",
  testBusy: "Bezig met testen…",
  testHint: "De test gebruikt de opgeslagen instellingen en verstuurt niets.",
  confirmEnableOne: "Als je de koppeling aanzet, wordt 1 toekomstige afspraak alsnog naar de agenda verstuurd, met een uitnodiging. Doorgaan?",
  confirmEnable: "Als je de koppeling aanzet, worden {0} toekomstige afspraken alsnog naar de agenda verstuurd, met een uitnodiging. Doorgaan?",
  saved: "De instellingen zijn opgeslagen.",
  nothing: "Er was niets gewijzigd.",
  switchedOff: "De instellingen zijn opgeslagen. De koppeling staat nu uit, omdat de EWS-URL of de balie-postbus is gewijzigd. Test de verbinding en zet de koppeling daarna weer aan.",
  testOk: "De verbinding werkt.",
  testFailed: "De verbinding werkt niet. Zie de stappen hieronder.",
  testTitle: "Uitkomst van de verbindingstest",
  colStep: "Stap", colResult: "Uitkomst", colText: "Toelichting",
  status: { Ok: "Gelukt", Failed: "Mislukt", Warning: "Let op", NotRun: "Niet uitgevoerd" }
};

async function loadCalendar() {
  st.apptPreview = null;
  st.cal = await api("/api/admin/calendar");
  st.calStatus = await api("/api/admin/calendar/status");
  const c = st.cal;
  st.calDraft = { enabled: c.enabled, kind: c.kind, serviceUrl: c.serviceUrl, mailbox: c.mailbox, kerberosOnly: c.kerberosOnly,
    allowedDomains: c.allowedDomains.join("\n"), location: c.location, category: c.category, devEmailDomain: c.devEmailDomain || "",
    appointmentText: c.appointmentText || "" };
  await loadReminders();
  await loadInvitation();
  await loadCancellation();
  // The block loads apart: if it fails, the rest of the tab still works.
  try { await loadDayReport(); } catch (e) { if (e.status === 401) throw e; st.dr = null; st.drDraft = null; }
  try { await loadAlerts(); } catch (e) { if (e.status === 401) throw e; st.ntf = null; st.ntfDraft = null; }
}

// ---------- reminders ----------
// The block "Herinneringen" on the tab Agenda en e-mail, with its own settings and save button (/calendar/reminders).
// The status shows only numbers, times, services and reasons: never names or addresses.
const REM_TXT = {
  title: "Herinneringen",
  lead: "Met de herinneringen aan krijgt een gebruiker een aantal dagen vóór de afspraak een e-mail vanuit de balie-postbus, in dezelfde opmaak als de afspraak. Hoeveel dagen vooraf stel je per dienst in (0 = geen herinnering). Valt die dag in een weekend of op een gesloten dag, dan gaat de herinnering op de laatste open dag ervoor. Is het moment al voorbij bij het boeken of verzetten, dan komt er geen herinnering. Een gemiste herinnering wordt ingehaald tot een uur vóór de afspraak. De herinneringen werken alleen met de koppeling aan en vragen Send As van het serviceaccount op de balie-postbus (zie de handleiding inrichting en overdracht, kopje 4a. De rechten in Exchange).",
  enabled: "Herinneringen versturen",
  time: "Tijdstip van versturen",
  prefix: "Voorvoegsel van het onderwerp",
  prefixHelp: "Komt vóór 'Herinnering: [dienst] op [dag]' en vóór het onderwerp van de andere mails aan gebruikers. Standaard leeg. Zet hier een naam die gebruikers kennen, bijvoorbeeld [Servicedesk] met een spatie erachter; een handvat voor regels in Outlook en de mailgateway. Hooguit {0} tekens.",
  textTitle: "Tekst van de herinnering",
  textHelp: "Geldt voor alle diensten. Leeg = de tekst van de app; met 'Tekst van de app invullen' zie en wijzig je die. Dezelfde invulplaatsen als de afspraak.",
  fillDefault: "Tekst van de app invullen",
  preview: "Voorbeeld van de herinnering",
  previewTitle: "Voorbeeld van de herinnering",
  previewSubject: "Onderwerp: {0}",
  save: "Herinneringen opslaan",
  saved: "De instellingen van de herinneringen zijn opgeslagen.",
  nothing: "Er was niets gewijzigd.",
  statusTitle: "Status van de herinneringen",
  sentTodayOne: "Vandaag verstuurd: 1.",
  sentToday: "Vandaag verstuurd: {0}.",
  waitingOne: "Wachtend: 1.",
  waiting: "Wachtend: {0}.",
  lastRun: "Laatste ronde: {0}; de volgende binnen een minuut.",
  noRun: "Nog geen ronde sinds de start van de app.",
  nextPlanned: "Eerstvolgende geplande herinnering: {0}.",
  off: "De herinneringen staan uit: er wordt niets verstuurd.",
  linkOff: "De agendakoppeling staat uit: er gaan geen herinneringen weg.",
  failedTitle: "Mislukte herinneringen",
  failedNone: "Er zijn geen mislukte herinneringen.",
  colDate: "Datum", colService: "Dienst", colReason: "Reden",
  retry: "Opnieuw proberen",
  retryLabel: "Herinnering opnieuw proberen: {0}, {1}",
  retried: "De herinnering wordt opnieuw geprobeerd.",
  testTitle: "Testmail versturen",
  testHelp: "Stuur één herinnering met verzonnen gegevens (Jan Voorbeeld, een werkdag over een week om 10:00) naar een adres in de toegestane ontvangstdomeinen. Zo test je Send As en de opmaak zonder echte afspraak. Werkt ook met de herinneringen uit.",
  testService: "Dienst",
  testAddress: "E-mailadres",
  testSend: "Testmail versturen",
  testBusy: "Bezig met versturen…"
};

async function loadReminders() {
  st.rem = await api("/api/admin/calendar/reminders");
  const r = st.rem, old = st.remDraft || {};
  st.remDraft = { enabled: r.enabled, time: r.time, perMinute: r.perMinute, subjectPrefix: r.subjectPrefix, text: r.text || "",
    testService: old.testService || (r.services[0] ? String(r.services[0].id) : ""), testAddress: old.testAddress || "" };
}

function remindersHtml() {
  const r = st.rem, d = st.remDraft;
  if (!r || !d) return "";
  const t = r.status;
  const servicesHtml = r.services.map(x => `<option value="${esc(x.id)}" ${String(x.id) === d.testService ? "selected" : ""}>${esc(x.name)}</option>`).join("");
  const failedHtml = t.failed.length ? `<div class="scroll"><table><thead><tr><th>${esc(REM_TXT.colDate)}</th><th>${esc(REM_TXT.colService)}</th><th>${esc(REM_TXT.colReason)}</th><th></th></tr></thead><tbody>` +
    t.failed.map(x => `<tr><td>${esc(x.start)}</td><td>${esc(x.service)}</td><td>${esc(x.reason)}</td><td><button class="btn sec" data-a="remretry" data-v="${esc(x.id)}" aria-label="${esc(fmt(REM_TXT.retryLabel, x.service, x.start))}">${esc(REM_TXT.retry)}</button></td></tr>`).join("") +
    `</tbody></table></div>` : `<p>${esc(REM_TXT.failedNone)}</p>`;
  const state = !st.cal.enabled ? REM_TXT.linkOff : !r.enabled ? REM_TXT.off : "";
  const p = st.remPreview;
  return `<section class="box" id="rem-form" aria-labelledby="rem-title"><h2 id="rem-title">${esc(REM_TXT.title)}</h2><p class="hint">${esc(REM_TXT.lead)}</p>
<div class="box" id="rem-status"><h3 class="status-head">${esc(REM_TXT.statusTitle)}</h3>
<p>${esc(state)} ${esc(fmt(plural(t.sentToday, REM_TXT.sentTodayOne, REM_TXT.sentToday), t.sentToday))} ${esc(fmt(plural(t.waiting, REM_TXT.waitingOne, REM_TXT.waiting), t.waiting))} ${esc(t.lastRun ? fmt(REM_TXT.lastRun, t.lastRun) : REM_TXT.noRun)} ${esc(t.nextPlanned ? fmt(REM_TXT.nextPlanned, t.nextPlanned) : "")}</p>
<h3 class="status-head">${esc(REM_TXT.failedTitle)}</h3>${failedHtml}</div>
<label class="check plain"><input id="r-enabled" type="checkbox" ${d.enabled ? "checked" : ""}> ${esc(REM_TXT.enabled)}</label>
<div class="grid">` +
    field(REM_TXT.time, "r-time-h", timeField({ id: "r-time", label: REM_TXT.time, value: d.time })) +
    field(REM_TXT.prefix, "r-prefix", `<input id="r-prefix" maxlength="${esc(r.maxPrefix)}" value="${esc(d.subjectPrefix)}" aria-describedby="r-prefix-help">`) +
    `</div><p id="r-prefix-help" class="hint">${esc(fmt(REM_TXT.prefixHelp, r.maxPrefix))}</p>
<div class="box"><b id="c-rem-label">${esc(REM_TXT.textTitle)}</b><p class="hint">${esc(REM_TXT.textHelp)}</p>
${editorBox("c-rem", "c-rem-label", REM_TXT.textTitle)}<p class="hint">${esc(APPT_TXT.placeholders)}</p>
<div class="row"><button class="btn sec" data-a="remdefault">${esc(REM_TXT.fillDefault)}</button><button class="btn sec" data-a="rempreview">${esc(REM_TXT.preview)}</button></div></div>
${p ? `<section class="box" aria-label="${esc(REM_TXT.previewTitle)}"><b>${esc(REM_TXT.previewTitle)}</b><p class="hint" id="rem-subject">${esc(fmt(REM_TXT.previewSubject, p.subject))}</p>
${p.note ? `<div class="warn" role="status" id="rem-note">${esc(p.note)}</div>` : ""}
<iframe class="mail-preview" id="rem-frame" sandbox="" referrerpolicy="no-referrer" title="${esc(REM_TXT.previewTitle)}" src="${esc(localUrl(p.url))}"></iframe>
<p class="hint" id="rem-links">${esc(APPT_TXT.previewLinks)}</p></section>` : ""}
<div class="row"><button class="btn" data-a="remsave">${esc(REM_TXT.save)}</button></div>
<div class="box"><b>${esc(REM_TXT.testTitle)}</b><p class="hint" id="r-test-help">${esc(REM_TXT.testHelp)}</p><div class="grid">` +
    field(REM_TXT.testService, "r-testservice", `<select id="r-testservice">${servicesHtml}</select>`) +
    field(REM_TXT.testAddress, "r-testaddress", `<input id="r-testaddress" type="email" maxlength="254" spellcheck="false" value="${esc(d.testAddress)}" aria-describedby="r-test-help">`) +
    `</div><div class="row"><button class="btn sec" data-a="remtest"${st.remTesting ? ' disabled aria-busy="true"' : ""}>${esc(st.remTesting ? REM_TXT.testBusy : REM_TXT.testSend)}</button></div></div>
${msgHtml(st.remMsg, st.remOk, "r-msg")}
</section>`;
}

function collectReminders() {
  if (!st.remDraft || !document.getElementById("rem-form")) return;
  const d = st.remDraft;
  d.enabled = document.getElementById("r-enabled").checked;
  d.time = timeVal("r-time");
  d.subjectPrefix = document.getElementById("r-prefix").value;
  d.testService = val("r-testservice");
  d.testAddress = val("r-testaddress");
  const text = editorHtml("c-rem");
  if (text !== null) d.text = text;
}

// Reminder actions show their outcome in the block itself (r-msg), next to the buttons.
async function remAct(a, v) {
  const d = st.remDraft;
  try {
    if (a === "remsave") {
      // The number per minute lives on the tab Verbinding: here the saved value goes along (a save per tab).
      const r = await api("/api/admin/calendar/reminders", "PUT", { enabled: d.enabled, time: d.time, perMinute: st.rem.perMinute, subjectPrefix: d.subjectPrefix, text: d.text });
      await loadReminders();
      st.remOk = r.changes === "geen wijzigingen" ? REM_TXT.nothing : REM_TXT.saved;
    } else if (a === "rempreview") {
      const r = await api("/api/admin/calendar/reminders/preview", "POST", { text: d.text || "", subjectPrefix: d.subjectPrefix, serviceId: d.testService ? +d.testService : null });
      st.remPreview = { url: r.url, subject: r.subject, note: r.note };
    } else if (a === "remdefault") { d.text = st.rem.defaultTemplate; st.remPreview = null; }
    else if (a === "remretry") {
      await api(`/api/admin/calendar/reminders/retry/${encodeURIComponent(v)}`, "POST", {});
      await loadReminders(); st.remOk = REM_TXT.retried;
    } else if (a === "remtest") {
      st.remTesting = true; render();
      try { st.remOk = (await api("/api/admin/calendar/reminders/test", "POST", { serviceId: +d.testService, address: d.testAddress })).message; }
      finally { st.remTesting = false; }
      await loadReminders();
    }
  } catch (e) {
    st.remMsg = e.data && e.data.message ? e.data.message : errText(e);
    if (e.status === 401) st.me = null;
  }
}

// ---------- the text of "Opnieuw uitnodigen" ----------
// Its own block with its own save button; the request itself is on the tab Afspraken.
const INV_TXT = {
  title: "Opnieuw uitnodigen",
  lead: "Zet de balie een afspraak op Niet verschenen, dan kan ze de gebruiker één keer opnieuw uitnodigen: een e-mail vanuit de balie-postbus met een link naar de app om een nieuwe afspraak te maken. De mail noemt alleen de dienst en de datum van de gemiste afspraak. Dezelfde regels als de herinneringen (toegestane ontvangstdomeinen, Send As, het voorvoegsel van het onderwerp), maar zonder eigen schakelaar: alleen de EWS-URL, de balie-postbus en het webadres van de app (pagina Instellingen, tabblad Algemeen) moeten zijn ingevuld.",
  textTitle: "Tekst van de uitnodiging",
  textHelp: "Leeg = de tekst van de app; met 'Tekst van de app invullen' zie en wijzig je die. Invulplaatsen: {aanhef}, {naam}, {dienst}, {datum} en {link}; {tijd} en {instructies} blijven in deze mail leeg.",
  fillDefault: "Tekst van de app invullen",
  preview: "Voorbeeld van de uitnodiging",
  previewSubject: "Onderwerp: {0}",
  save: "Tekst van de uitnodiging opslaan",
  saved: "De tekst van de uitnodiging is opgeslagen.",
  nothing: "Er was niets gewijzigd."
};

async function loadInvitation() {
  st.inv = await api("/api/admin/calendar/invitation");
  st.invDraft = { text: st.inv.text || "" };
  st.invPreview = null;
}

function invitationHtml() {
  const r = st.inv, d = st.invDraft;
  if (!r || !d) return "";
  const p = st.invPreview;
  return `<section class="box" id="inv-form" aria-labelledby="inv-title"><h2 id="inv-title">${esc(INV_TXT.title)}</h2><p class="hint">${esc(INV_TXT.lead)}</p>
${r.note ? `<div class="warn" role="status" id="inv-note">${esc(r.note)}</div>` : ""}
<div class="box"><b id="c-inv-label">${esc(INV_TXT.textTitle)}</b><p class="hint">${esc(INV_TXT.textHelp)}</p>
${editorBox("c-inv", "c-inv-label", INV_TXT.textTitle)}
<div class="row"><button class="btn sec" data-a="invdefault">${esc(INV_TXT.fillDefault)}</button><button class="btn sec" data-a="invpreview">${esc(INV_TXT.preview)}</button></div></div>
${p ? `<section class="box" aria-label="${esc(INV_TXT.preview)}"><b>${esc(INV_TXT.preview)}</b><p class="hint" id="inv-subject">${esc(fmt(INV_TXT.previewSubject, p.subject))}</p>
${p.note ? `<div class="warn" role="status">${esc(p.note)}</div>` : ""}
<iframe class="mail-preview" id="inv-frame" sandbox="" referrerpolicy="no-referrer" title="${esc(INV_TXT.preview)}" src="${esc(localUrl(p.url))}"></iframe>
<p class="hint">${esc(APPT_TXT.previewLinks)}</p></section>` : ""}
<div class="row"><button class="btn" data-a="invsave">${esc(INV_TXT.save)}</button></div>
${msgHtml(st.invMsg, st.invOk, "inv-msg")}
</section>`;
}

function collectInvitation() {
  if (!st.invDraft || !document.getElementById("inv-form")) return;
  const text = editorHtml("c-inv");
  if (text !== null) st.invDraft.text = text;
}

async function invAct(a) {
  const d = st.invDraft;
  try {
    if (a === "invsave") {
      const r = await api("/api/admin/calendar/invitation", "PUT", { text: d.text });
      await loadInvitation();
      st.invOk = r.changes === "geen wijzigingen" ? INV_TXT.nothing : INV_TXT.saved;
    } else if (a === "invpreview") {
      const r = await api("/api/admin/calendar/invitation/preview", "POST", { text: d.text || "" });
      st.invPreview = { url: r.url, subject: r.subject, note: r.note };
    } else if (a === "invdefault") { d.text = st.inv.defaultTemplate; st.invPreview = null; }
  } catch (e) {
    st.invMsg = e.data && e.data.errors ? e.data.errors.join(" ") : e.data && e.data.message ? e.data.message : errText(e);
    if (e.status === 401) st.me = null;
  }
}

// ---------- the mail at a cancellation by the desk ----------
// Its own tab with its own save button; cancelling itself is on the page Afspraken.
const CXL_TXT = {
  title: "Annuleren door de balie",
  lead: "Annuleert een baliemedewerker of beheerder op de pagina Afspraken een afspraak, dan krijgt de gebruiker de afzegging in de agenda (als de agendakoppeling aan staat) en een e-mail vanuit de balie-postbus met de reden en een link om een nieuwe afspraak te maken. Dezelfde regels als de herinneringen (toegestane ontvangstdomeinen, Send As, het voorvoegsel van het onderwerp). De EWS-URL en de balie-postbus moeten zijn ingevuld; zonder webadres van de app (pagina Instellingen, tabblad Algemeen) gaat de e-mail zonder de zin met de link.",
  enabled: "E-mail sturen bij annuleren door de balie",
  textTitle: "Tekst van de e-mail",
  textHelp: "Leeg = de tekst van de app; met 'Tekst van de app invullen' zie en wijzig je die. Invulplaatsen: {aanhef}, {naam}, {dienst}, {datum}, {tijd}, {reden} (de reden die de balie typt) en {link}; {instructies} blijft in deze mail leeg.",
  fillDefault: "Tekst van de app invullen",
  preview: "Voorbeeld van de e-mail",
  previewSubject: "Onderwerp: {0}",
  save: "Annuleren door de balie opslaan",
  saved: "De instellingen voor annuleren door de balie zijn opgeslagen.",
  nothing: "Er was niets gewijzigd."
};

async function loadCancellation() {
  st.cxl = await api("/api/admin/calendar/cancellation");
  st.cxlDraft = { enabled: st.cxl.enabled, text: st.cxl.text || "" };
  st.cxlPreview = null;
}

function cancellationHtml() {
  const r = st.cxl, d = st.cxlDraft;
  if (!r || !d) return "";
  const p = st.cxlPreview;
  return `<section class="box" id="cxl-form" aria-labelledby="cxl-title"><h2 id="cxl-title">${esc(CXL_TXT.title)}</h2><p class="hint">${esc(CXL_TXT.lead)}</p>
${r.note ? `<div class="warn" role="status" id="cxl-note">${esc(r.note)}</div>` : ""}
<label class="check"><input id="cxl-enabled" type="checkbox" ${d.enabled ? "checked" : ""}> ${esc(CXL_TXT.enabled)}</label>
<div class="box"><b id="c-cxl-label">${esc(CXL_TXT.textTitle)}</b><p class="hint">${esc(CXL_TXT.textHelp)}</p>
${editorBox("c-cxl", "c-cxl-label", CXL_TXT.textTitle)}
<div class="row"><button class="btn sec" data-a="cxldefault">${esc(CXL_TXT.fillDefault)}</button><button class="btn sec" data-a="cxlpreview">${esc(CXL_TXT.preview)}</button></div></div>
${p ? `<section class="box" aria-label="${esc(CXL_TXT.preview)}"><b>${esc(CXL_TXT.preview)}</b><p class="hint" id="cxl-subject">${esc(fmt(CXL_TXT.previewSubject, p.subject))}</p>
${p.note ? `<div class="warn" role="status">${esc(p.note)}</div>` : ""}
<iframe class="mail-preview" id="cxl-frame" sandbox="" referrerpolicy="no-referrer" title="${esc(CXL_TXT.preview)}" src="${esc(localUrl(p.url))}"></iframe>
<p class="hint">${esc(APPT_TXT.previewLinks)}</p></section>` : ""}
<div class="row"><button class="btn" data-a="cxlsave">${esc(CXL_TXT.save)}</button></div>
${msgHtml(st.cxlMsg, st.cxlOk, "cxl-msg")}
</section>`;
}

function collectCancellation() {
  if (!st.cxlDraft || !document.getElementById("cxl-form")) return;
  st.cxlDraft.enabled = document.getElementById("cxl-enabled").checked;
  const text = editorHtml("c-cxl");
  if (text !== null) st.cxlDraft.text = text;
}

async function cxlAct(a) {
  const d = st.cxlDraft;
  try {
    if (a === "cxlsave") {
      const r = await api("/api/admin/calendar/cancellation", "PUT", { enabled: d.enabled, text: d.text });
      await loadCancellation();
      st.cxlOk = r.changes === "geen wijzigingen" ? CXL_TXT.nothing : CXL_TXT.saved;
    } else if (a === "cxlpreview") {
      const r = await api("/api/admin/calendar/cancellation/preview", "POST", { text: d.text || "" });
      st.cxlPreview = { url: r.url, subject: r.subject, note: r.note };
    } else if (a === "cxldefault") { d.text = st.cxl.defaultTemplate; st.cxlPreview = null; }
  } catch (e) {
    st.cxlMsg = e.data && e.data.errors ? e.data.errors.join(" ") : e.data && e.data.message ? e.data.message : errText(e);
    if (e.status === 401) st.me = null;
  }
}

// ---------- the day report by e-mail ----------
// Its own block with its own save button on the tab Agenda en e-mail; "Nu mailen" is on the tab Afspraken.
const DR_TXT = {
  title: "Dagrapport per e-mail",
  lead: "Elke werkdag op het ingestelde tijdstip de PDF 'Afspraken per dag' als bijlage naar een of meer interne adressen, vanuit de balie-postbus. Op een gesloten dag of een dag zonder afspraken gaat er niets uit. Werkt ook als de agendakoppeling uit staat; de EWS-URL, de balie-postbus en het webadres van de app (pagina Instellingen, tabblad Algemeen) moeten zijn ingevuld, en zonder Send As lukt het versturen niet (zie de herinneringen).",
  enabled: "Dagrapport versturen",
  recipients: "Ontvangers (één per regel)",
  recipientsHelp: "Alleen adressen binnen de toegestane ontvangstdomeinen (tabblad Verbinding); hooguit {0}. Liefst een functionele postbus van de balie.",
  time: "Tijdstip (op werkdagen)",
  forLabel: "Rapport voor", forNext: "De volgende werkdag", forToday: "Vandaag",
  subject: "Onderwerp", subjectHelp: "Invulplaatsen: {dag} (de weekdag, bijvoorbeeld maandag), {datum} (bijvoorbeeld 9 november 2026) en {aantal} (het aantal afspraken van die dag).",
  textTitle: "Tekst van de e-mail",
  textHelp: "Leeg = de tekst van de app; met 'Tekst van de app invullen' zie en wijzig je die. Invulplaatsen: {dag}, {datum}, {aantal} en {link} (het beheer).",
  fillDefault: "Tekst van de app invullen",
  preview: "Voorbeeld van het dagrapport", previewSubject: "Onderwerp: {0}", previewAttachment: "Bijlage: {0}",
  // {0} = the day written out, {1} = "3 afspraken": the real number of that day.
  previewFor: "Het voorbeeld is het rapport van {0}, met de afspraken die nu in de app staan: {1}.",
  save: "Dagrapport opslaan", saved: "Het dagrapport is opgeslagen.", nothing: "Er was niets gewijzigd.",
  statusTitle: "Status",
  last: "Laatste dagrapport: {0} ({1}).", lastNone: "Er is nog geen dagrapport gepland.",
  state: { Pending: "wacht op versturen", Sent: "verstuurd op {0} naar {1}", Failed: "mislukt: {0}", Skipped: "niet verstuurd: {0}" },
  recipientsOne: "1 ontvanger", recipientsMany: "{0} ontvangers",
  next: "Volgende: {0}, het rapport van {1}.", off: "Het dagrapport staat uit."
};

async function loadDayReport() {
  st.dr = await api("/api/admin/calendar/dayreport");
  st.drDraft = { enabled: st.dr.enabled, recipients: (st.dr.recipients || []).join("\n"), sendTime: st.dr.sendTime, for: st.dr.for, subject: st.dr.subject, text: st.dr.text || "" };
  st.drPreview = null;
}

function dayReportStatusLine(s) {
  if (!s.lastState) return DR_TXT.lastNone;
  const who = fmt(plural(s.lastRecipients, DR_TXT.recipientsOne, DR_TXT.recipientsMany), s.lastRecipients);
  const state = s.lastState === "Sent" ? fmt(DR_TXT.state.Sent, s.lastSent || "", who) : fmt(DR_TXT.state[s.lastState] || s.lastState, s.lastReason || "");
  return fmt(DR_TXT.last, s.lastDate, state);
}

function dayReportHtml() {
  const r = st.dr, d = st.drDraft;
  if (!r || !d || !r.status) return "";
  const p = st.drPreview, s = r.status;
  const optHtml = (v, label) => `<option value="${esc(v)}" ${d.for === v ? "selected" : ""}>${esc(label)}</option>`;
  return `<section class="box" id="dr-form" aria-labelledby="dr-title"><h2 id="dr-title">${esc(DR_TXT.title)}</h2><p class="hint">${esc(DR_TXT.lead)}</p>
${s.notPossible ? `<div class="warn" role="status" id="dr-note">${esc(s.notPossible)}</div>` : ""}
<div class="box" id="dr-status"><b>${esc(DR_TXT.statusTitle)}</b><p id="dr-last">${esc(dayReportStatusLine(s))}</p>
<p id="dr-next">${esc(s.next ? fmt(DR_TXT.next, s.next, s.nextReport) : DR_TXT.off)}</p></div>
<label class="check plain"><input id="dr-enabled" type="checkbox" ${d.enabled ? "checked" : ""}> ${esc(DR_TXT.enabled)}</label>
<div class="grid">` +
    field(DR_TXT.time, "dr-time-h", timeField({ id: "dr-time", label: DR_TXT.time, value: d.sendTime })) +
    field(DR_TXT.forLabel, "dr-for", `<select id="dr-for">${optHtml("NextWorkday", DR_TXT.forNext)}${optHtml("Today", DR_TXT.forToday)}</select>`) +
    `</div>
<label for="dr-recipients">${esc(DR_TXT.recipients)}</label>
<textarea id="dr-recipients" rows="3" spellcheck="false" aria-describedby="dr-recipients-help">${esc(d.recipients)}</textarea>
<p id="dr-recipients-help" class="hint">${esc(fmt(DR_TXT.recipientsHelp, r.maxRecipients))}</p>
<div class="grid">` + field(DR_TXT.subject, "dr-subject", `<input id="dr-subject" maxlength="150" value="${esc(d.subject)}" aria-describedby="dr-subject-help">`) + `</div>
<p id="dr-subject-help" class="hint">${esc(DR_TXT.subjectHelp)}</p>
<div class="box"><b id="c-dr-label">${esc(DR_TXT.textTitle)}</b><p class="hint">${esc(DR_TXT.textHelp)}</p>
${editorBox("c-dr", "c-dr-label", DR_TXT.textTitle)}
<div class="row"><button class="btn sec" data-a="drdefault">${esc(DR_TXT.fillDefault)}</button><button class="btn sec" data-a="drpreview">${esc(DR_TXT.preview)}</button></div></div>
${p ? `<section class="box" aria-label="${esc(DR_TXT.preview)}"><b>${esc(DR_TXT.preview)}</b><p class="hint" id="dr-subject-preview">${esc(fmt(DR_TXT.previewSubject, p.subject))}</p>
<p class="hint" id="dr-attachment">${esc(fmt(DR_TXT.previewAttachment, p.attachment))}</p>
<p class="hint" id="dr-preview-day">${esc(fmt(DR_TXT.previewFor, p.day, fmt(plural(p.count, DAY_TXT.countOne, DAY_TXT.count), p.count)))}</p>
${p.dayNote ? `<div class="note" role="status" id="dr-day-note">${esc(p.dayNote)}</div>` : ""}
${p.note ? `<div class="warn" role="status">${esc(p.note)}</div>` : ""}
<iframe class="mail-preview" id="dr-frame" sandbox="" referrerpolicy="no-referrer" title="${esc(DR_TXT.preview)}" src="${esc(localUrl(p.url))}"></iframe>
<p class="hint">${esc(APPT_TXT.previewLinks)}</p></section>` : ""}
<div class="row"><button class="btn" data-a="drsave">${esc(DR_TXT.save)}</button></div>
${msgHtml(st.drMsg, st.drOk, "dr-msg")}
</section>`;
}

function collectDayReport() {
  if (!st.drDraft || !document.getElementById("dr-form")) return;
  const d = st.drDraft;
  d.enabled = document.getElementById("dr-enabled").checked;
  d.sendTime = timeVal("dr-time");
  d.for = val("dr-for");
  d.recipients = val("dr-recipients");
  d.subject = val("dr-subject");
  const text = editorHtml("c-dr");
  if (text !== null) d.text = text;
}

async function drAct(a) {
  const d = st.drDraft;
  try {
    if (a === "drsave") {
      const r = await api("/api/admin/calendar/dayreport", "PUT", { enabled: d.enabled, recipients: d.recipients.split("\n"), sendTime: d.sendTime, for: d.for, subject: d.subject, text: d.text });
      await loadDayReport();
      st.drOk = r.changes === "geen wijzigingen" ? DR_TXT.nothing : DR_TXT.saved;
    } else if (a === "drpreview") {
      const r = await api("/api/admin/calendar/dayreport/preview", "POST", { text: d.text || "", subject: d.subject, for: d.for, sendTime: d.sendTime });
      st.drPreview = { url: r.url, subject: r.subject, attachment: r.attachment, note: r.note, day: r.day, count: r.count, dayNote: r.dayNote };
    } else if (a === "drdefault") { d.text = st.dr.defaultTemplate; st.drPreview = null; }
  } catch (e) {
    st.drMsg = e.data && e.data.errors ? e.data.errors.join(" ") : e.data && e.data.message ? e.data.message : errText(e);
    if (e.status === 401) st.me = null;
  }
}

// ---------- alerts by e-mail ----------
// The tab Meldingen on the page Agenda en e-mail: its own settings, save button and test; the status has no addresses.
const NTF_TXT = {
  title: "Meldingen per e-mail",
  lead: "Bij een storing krijgen de ontvangers een e-mail vanuit de balie-postbus: als de storing begint, elke 4 uur zolang hij duurt, en als hij voorbij is. Hetzelfde moment als de melding in het Windows-logboek. Werkt ook als de agendakoppeling uit staat; de EWS-URL en de balie-postbus (tabblad Verbinding) moeten zijn ingevuld, en zonder Send As lukt het versturen niet. Is Exchange zelf weg, dan komt er geen e-mail: kijk dan in het Windows-logboek.",
  enabled: "Meldingen per e-mail versturen",
  recipients: "Ontvangers (één per regel)",
  recipientsHelp: "Alleen adressen binnen de toegestane ontvangstdomeinen (tabblad Verbinding); hooguit {0}. Liefst een functionele postbus van de beheerders.",
  kinds: "Soorten meldingen",
  save: "Meldingen opslaan", saved: "De meldingen zijn opgeslagen.", nothing: "Er was niets gewijzigd.",
  test: "Testmelding versturen",
  testHelp: "Stuurt een voorbeeld van de melding 'Storing' naar de opgeslagen ontvangers, met '(test)' in het onderwerp. Werkt ook als de meldingen uit staan.",
  statusTitle: "Status",
  lastNone: "Er is nog geen melding verstuurd sinds de start van de app.",
  // {0} = moment, {1} = kind, {2} = what happened.
  last: "Laatste melding: {0}, {1}: {2}.",
  lastTest: "Laatste melding: {0}, testmelding: {1}.",
  phase: { Started: "storing begonnen", Repeated: "storing duurt nog", Recovered: "opgelost" },
  ok: "verstuurd", failed: "niet verstuurd: {0}",
  topdeskDown: "TOPdesk: nu een storing, sinds {0}.",
  topdeskOk: "TOPdesk: nu geen storing.",
  waitingOne: "1 melding wacht op een nieuwe poging.", waitingMany: "{0} meldingen wachten op een nieuwe poging."
};

async function loadAlerts() {
  st.ntf = await api("/api/admin/calendar/alerts");
  st.ntfDraft = { enabled: st.ntf.enabled, recipients: (st.ntf.recipients || []).join("\n"), on: st.ntf.kinds.filter(k => k.on).map(k => k.id) };
}

function alertsStatusHtml(s) {
  const l = s.last;
  const line = !l ? NTF_TXT.lastNone
    : l.test ? fmt(NTF_TXT.lastTest, l.at, l.ok ? NTF_TXT.ok : fmt(NTF_TXT.failed, l.reason || ""))
    : fmt(NTF_TXT.last, l.at, l.kind + " (" + (NTF_TXT.phase[l.phase] || l.phase) + ")", l.ok ? NTF_TXT.ok : fmt(NTF_TXT.failed, l.reason || ""));
  return `<div class="box" id="ntf-status"><b>${esc(NTF_TXT.statusTitle)}</b><p id="ntf-last">${esc(line)}</p>` +
    `<p id="ntf-topdesk">${esc(s.topdeskDown ? fmt(NTF_TXT.topdeskDown, s.topdeskSince || "") : NTF_TXT.topdeskOk)}</p>` +
    (s.waiting ? `<p id="ntf-waiting">${esc(fmt(plural(s.waiting, NTF_TXT.waitingOne, NTF_TXT.waitingMany), s.waiting))}</p>` : "") + `</div>`;
}

function alertsHtml() {
  const r = st.ntf, d = st.ntfDraft;
  if (!r || !d || !r.status) return "";
  const msgAtHtml = which => st.ntfAt === which ? msgHtml(st.ntfMsg, st.ntfOk, "ntf-msg") : "";
  return `<section class="box" id="ntf-form" aria-labelledby="ntf-title"><h2 id="ntf-title">${esc(NTF_TXT.title)}</h2><p class="hint">${esc(NTF_TXT.lead)}</p>
${r.status.notPossible ? `<div class="warn" role="status" id="ntf-note">${esc(r.status.notPossible)}</div>` : ""}
${alertsStatusHtml(r.status)}
<label class="check plain"><input id="ntf-enabled" type="checkbox" ${d.enabled ? "checked" : ""}> ${esc(NTF_TXT.enabled)}</label>
<label for="ntf-recipients">${esc(NTF_TXT.recipients)}</label>
<textarea id="ntf-recipients" rows="3" spellcheck="false" aria-describedby="ntf-recipients-help">${esc(d.recipients)}</textarea>
<p id="ntf-recipients-help" class="hint">${esc(fmt(NTF_TXT.recipientsHelp, r.maxRecipients))}</p>
<fieldset class="day-filter"><legend>${esc(NTF_TXT.kinds)}</legend><div class="checks check-cols">` +
    r.kinds.map(k => `<label class="check"><input id="ntf-kind-${esc(k.id)}" type="checkbox" data-kind="${esc(k.id)}" ${d.on.includes(k.id) ? "checked" : ""}> ${esc(k.label)}</label>`).join("") +
    `</div></fieldset>
<div class="row"><button class="btn" data-a="ntfsave">${esc(NTF_TXT.save)}</button></div>
${msgAtHtml("ntfsave")}
<p class="hint" id="ntf-test-help">${esc(NTF_TXT.testHelp)}</p>
<div class="row"><button class="btn sec" data-a="ntftest"${st.ntfTesting ? ` disabled aria-busy="true"` : ""}>${esc(NTF_TXT.test)}</button></div>
${msgAtHtml("ntftest")}
</section>`;
}

function collectAlerts() {
  if (!st.ntfDraft || !document.getElementById("ntf-form")) return;
  const d = st.ntfDraft;
  d.enabled = document.getElementById("ntf-enabled").checked;
  d.recipients = val("ntf-recipients");
  d.on = [...document.querySelectorAll("#ntf-form input[data-kind]")].filter(x => x.checked).map(x => +x.dataset.kind);
}

async function ntfAct(a) {
  const d = st.ntfDraft;
  st.ntfAt = a;
  try {
    if (a === "ntfsave") {
      const r = await api("/api/admin/calendar/alerts", "PUT", { enabled: d.enabled, recipients: d.recipients.split("\n"), on: d.on });
      await loadAlerts();
      st.ntfOk = r.changes === "geen wijzigingen" ? NTF_TXT.nothing : NTF_TXT.saved;
    } else if (a === "ntftest") {
      if (st.ntfTesting) return;
      st.ntfTesting = true; render();
      try { const r = await api("/api/admin/calendar/alerts/test", "POST", {}); st.ntf.status = r.status; st.ntfOk = r.message; }
      finally { st.ntfTesting = false; }
    }
  } catch (e) {
    if (e.data && e.data.status) st.ntf.status = e.data.status;
    st.ntfMsg = e.data && e.data.errors ? e.data.errors.join(" ") : e.data && e.data.message ? e.data.message : errText(e);
    if (e.status === 401) st.me = null;
  }
}

function calendarStatusHtml() {
  const c = st.cal, t = st.calStatus;
  if (!t) return "";
  const tableHtml = (rows, withRetry) => `<div class="scroll"><table><thead><tr><th>${esc(CAL_TXT.colDate)}</th><th>${esc(CAL_TXT.colService)}</th><th>${esc(CAL_TXT.colName)}</th><th>${esc(CAL_TXT.colReason)}</th>${withRetry ? "<th></th>" : ""}</tr></thead><tbody>` +
    rows.map(x => `<tr><td>${esc(x.start)}</td><td>${esc(x.service)}</td><td>${esc(x.name)}</td><td>${esc(x.reason)}</td>` +
      (withRetry ? `<td><button class="btn sec" data-a="calretry" data-v="${esc(x.id)}" aria-label="${esc(fmt(CAL_TXT.retryLabel, x.name, x.start))}">${esc(CAL_TXT.retry)}</button></td>` : "") + `</tr>`).join("") +
    `</tbody></table></div>`;
  // The title of the box and its parts are headings of the same level and size.
  return `<div class="box" id="cal-status"><h2 class="status-head">${esc(CAL_TXT.statusTitle)}</h2>
<p>${esc(c.enabled ? CAL_TXT.statusOn : CAL_TXT.statusOff)} ${esc(t.lastSuccess ? fmt(CAL_TXT.lastSuccess, t.lastSuccess) : CAL_TXT.lastNever)} ${esc(fmt(plural(t.pending, CAL_TXT.pendingOne, CAL_TXT.pending), t.pending))}</p>
<h2 class="status-head">${esc(CAL_TXT.failedTitle)}</h2>${t.failed.length ? tableHtml(t.failed, true) : `<p>${esc(CAL_TXT.failedNone)}</p>`}
${t.warnings.length ? `<h2 class="status-head">${esc(CAL_TXT.warningsTitle)}</h2>${tableHtml(t.warnings, false)}` : ""}</div>`;
}

function calendarHtml() {
  if (!st.cal) return "";
  const c = st.cal, d = st.calDraft, t = st.calStatus, rem = st.rem && st.rem.status;
  const kindsHtml = c.kinds.map(k => `<option value="${esc(k.id)}" ${k.id === d.kind ? "selected" : ""}>${esc(k.name)}</option>`).join("");
  // The message of the page stands in the chosen tab, near its buttons; render() scrolls to it.
  const msgHere = tab => subOf("calendar") !== tab ? ""
    : msgHtml(st.msg, st.ok, "c-msg");
  // Above the tabs: the pause of the link and a missing Send As, visible on every tab.
  const topHtml = `<h1>${esc(CAL_TXT.title)}</h1><p class="lead">${esc(CAL_TXT.lead)}</p>` +
    (t && t.pausedUntil ? `<div class="warn" role="alert" id="c-paused">${esc(fmt(CAL_TXT.paused, t.pausedUntil, t.pauseReason || ""))}</div>` : "") +
    (rem && rem.blocked ? `<div class="warn" role="alert" id="rem-blocked">${esc(rem.blocked)}</div>` : "");
  const overviewHtml = `<div class="note">${esc(CAL_TXT.notYet)}</div>${calendarStatusHtml()}${msgHere("overview")}`;
  let connectionHtml = `<div id="cal-form">
<div class="box"><b>${esc(CAL_TXT.link)}</b><div class="grid">` +
    field(CAL_TXT.kind, "c-kind", `<select id="c-kind">${kindsHtml}</select>`) +
    `</div><label class="check plain"><input id="c-enabled" type="checkbox" ${d.enabled ? "checked" : ""}> ${esc(CAL_TXT.enabled)}</label>` +
    field(CAL_TXT.url, "c-url", `<input id="c-url" class="input-wide" maxlength="300" spellcheck="false" value="${esc(d.serviceUrl)}" aria-describedby="c-url-help">`) +
    `<p id="c-url-help" class="hint">${esc(fmt(CAL_TXT.urlHelp, c.urlExample))}</p>` +
    field(CAL_TXT.mailbox, "c-mailbox", `<input id="c-mailbox" class="input-wide" maxlength="254" spellcheck="false" value="${esc(d.mailbox)}" aria-describedby="c-mailbox-help">`) +
    `<p id="c-mailbox-help" class="hint">${esc(CAL_TXT.mailboxHelp)} ${esc(CAL_TXT.noPassword)}</p></div>
<div class="box"><b>${esc(CAL_TXT.security)}</b>
<label class="check plain"><input id="c-kerberos" type="checkbox" ${d.kerberosOnly ? "checked" : ""} aria-describedby="c-kerberos-help"> ${esc(CAL_TXT.kerberos)}</label>
<p id="c-kerberos-help" class="hint">${esc(CAL_TXT.kerberosHelp)}</p>
${d.kerberosOnly ? "" : `<div class="warn" role="alert" id="c-kerberos-warn">${esc(CAL_TXT.kerberosOff)}</div>`}</div>
<div class="box"><b>${esc(CAL_TXT.content)}</b>
<label for="c-domains">${esc(CAL_TXT.domains)}</label>
<textarea id="c-domains" rows="4" spellcheck="false" aria-describedby="c-domains-help">${esc(d.allowedDomains)}</textarea>
<p id="c-domains-help" class="hint">${esc(fmt(CAL_TXT.domainsHelp, c.maxDomains))}</p><div class="grid">` +
    field(CAL_TXT.location, "c-location", `<input id="c-location" maxlength="200" value="${esc(d.location)}">`) +
    field(CAL_TXT.category, "c-category", `<input id="c-category" maxlength="100" value="${esc(d.category)}">`) +
    `</div>` + (c.development ? field(CAL_TXT.devDomain, "c-devdomain", `<input id="c-devdomain" maxlength="253" spellcheck="false" value="${esc(d.devEmailDomain)}" aria-describedby="c-devdomain-help">`) +
    `<p id="c-devdomain-help" class="hint">${esc(CAL_TXT.devDomainHelp)}</p>` : "") + `</div>
<p class="hint" id="c-appurl-now">${esc(fmt(APPT_TXT.appUrlNow, c.appUrl || APPT_TXT.appUrlNotSet))}</p>` +
    (st.rem && st.remDraft ? `<div class="box"><b>${esc(CAL_TXT.sendingTitle)}</b><div class="grid">` +
      field(CAL_TXT.perMinute, "c-perminute", `<input id="c-perminute" type="number" min="${esc(st.rem.minPerMinute)}" max="${esc(st.rem.maxPerMinute)}" value="${esc(st.remDraft.perMinute)}" aria-describedby="c-perminute-help">`) +
      `</div><p id="c-perminute-help" class="hint">${esc(fmt(CAL_TXT.perMinuteHelp, st.rem.minPerMinute, st.rem.maxPerMinute))}</p></div>` : "") + `</div>
${c.traceFolder ? `<p class="hint">${esc(fmt(CAL_TXT.trace, c.traceFolder))}</p>` : ""}
<div class="row"><button class="btn" data-a="calsave" data-v="connection">${esc(CAL_TXT.save)}</button><button class="btn sec" data-a="caltest" aria-describedby="c-test-help"${st.calTesting ? " disabled aria-busy=\"true\"" : ""}>${esc(st.calTesting ? CAL_TXT.testBusy : CAL_TXT.test)}</button></div>
<p id="c-test-help" class="hint">${esc(CAL_TXT.testHint)}</p>
${msgHere("connection")}`;
  if (st.calTest) {
    const r = st.calTest;
    connectionHtml += `<h2>${esc(CAL_TXT.testTitle)}</h2><div class="${r.ok ? "note" : "warn"}" role="alert" id="c-test-outcome">${esc(r.ok ? CAL_TXT.testOk : CAL_TXT.testFailed)}</div>
<div class="scroll"><table><thead><tr><th>${esc(CAL_TXT.colStep)}</th><th>${esc(CAL_TXT.colResult)}</th><th>${esc(CAL_TXT.colText)}</th></tr></thead><tbody>` +
      r.steps.map(x => `<tr><td>${esc(x.name)}</td><td><b>${esc(CAL_TXT.status[x.status] || x.status)}</b></td><td>${esc(x.text)}</td></tr>`).join("") +
      `</tbody></table></div><p class="hint">${esc(r.sendAsNote)}</p>`;
  }
  const textHtml = `<div class="box" id="c-appt-box"><b id="c-appt-label">${esc(APPT_TXT.calTitle)}</b><p class="hint">${esc(APPT_TXT.calHelp)}</p>
${editorBox("c-appt", "c-appt-label", APPT_TXT.calTitle)}<p class="hint">${esc(APPT_TXT.placeholders)}</p>
<div class="row"><button class="btn sec" data-a="apptdefault">${esc(APPT_TXT.fillDefault)}</button><button class="btn sec" data-a="apptpreview" data-v="cal">${esc(APPT_TXT.preview)}</button></div></div>
${apptPreviewHtml("cal")}
<div class="row"><button class="btn" data-a="calsave" data-v="text">${esc(CAL_TXT.save)}</button></div>
${msgHere("text")}`;
  const endHtml = tab => msgHere(tab);
  return topHtml + tabsHtml("calendar") + panelHtml("calendar", "overview", overviewHtml) + panelHtml("calendar", "connection", connectionHtml)
    + panelHtml("calendar", "text", textHtml) + panelHtml("calendar", "reminders", remindersHtml() + endHtml("reminders"))
    + panelHtml("calendar", "invitation", invitationHtml() + endHtml("invitation"))
    + panelHtml("calendar", "cancellation", cancellationHtml() + endHtml("cancellation")) + panelHtml("calendar", "dayreport", dayReportHtml() + endHtml("dayreport"))
    + panelHtml("calendar", "alerts", alertsHtml() + endHtml("alerts"));
}

function collectCalendar() {
  if (!st.calDraft || !document.getElementById("cal-form")) return;
  const d = st.calDraft;
  d.kind = val("c-kind"); d.enabled = document.getElementById("c-enabled").checked;
  d.serviceUrl = val("c-url"); d.mailbox = val("c-mailbox"); d.kerberosOnly = document.getElementById("c-kerberos").checked;
  d.allowedDomains = val("c-domains"); d.location = val("c-location"); d.category = val("c-category");
  if (document.getElementById("c-devdomain")) d.devEmailDomain = val("c-devdomain");
  if (st.remDraft && document.getElementById("c-perminute")) st.remDraft.perMinute = parseInt(val("c-perminute"), 10);
  const appt = editorHtml("c-appt");
  if (appt !== null) d.appointmentText = appt;
}

// The fields of the tabs Verbinding and Afspraaktekst (a save button per tab).
const CAL_FIELDS = {
  connection: ["enabled", "kind", "serviceUrl", "mailbox", "kerberosOnly", "allowedDomains", "location", "category", "devEmailDomain"],
  text: ["appointmentText"]
};
// Saves only the fields of one tab: the other fields go as last loaded from the server (the saved values), so the API
// and the server do not change. Unsaved input in the other tab stays on the screen.
async function saveCalendar(tab) {
  const d = st.calDraft, c = st.cal, mine = new Set(CAL_FIELDS[tab] || []);
  const pick = k => mine.has(k) ? d[k] : k === "allowedDomains" ? c.allowedDomains.join("\n") : k === "devEmailDomain" ? (c.devEmailDomain || "")
    : k === "appointmentText" ? (c.appointmentText || "") : c[k];
  const body = { enabled: pick("enabled"), kind: pick("kind"), serviceUrl: pick("serviceUrl"), mailbox: pick("mailbox"), kerberosOnly: pick("kerberosOnly"),
    allowedDomains: pick("allowedDomains").split("\n"), location: pick("location"), category: pick("category"), devEmailDomain: pick("devEmailDomain"),
    appointmentText: pick("appointmentText"), confirmEnable: false };
  // The number per minute (tab Verbinding) is saved with the settings of the reminders, the rest of those as saved.
  const rem = st.rem, per = st.remDraft ? st.remDraft.perMinute : null;
  const perChanged = tab === "connection" && rem && per !== null && per !== rem.perMinute;
  let r;
  try { r = await api("/api/admin/calendar", "PUT", body); }
  catch (e) {
    if (!(e.status === 409 && e.data && e.data.error === "ConfirmEnable")) throw e;
    if (!await askConfirm({ title: DLG_TXT.calTitle, text: [fmt(plural(e.data.pendingFuture, CAL_TXT.confirmEnableOne, CAL_TXT.confirmEnable), e.data.pendingFuture)], save: true })) return;
    r = await api("/api/admin/calendar", "PUT", { ...body, confirmEnable: true });
  }
  if (perChanged)
    await api("/api/admin/calendar/reminders", "PUT", { enabled: rem.enabled, time: rem.time, perMinute: per, subjectPrefix: rem.subjectPrefix, text: rem.text || "" });
  const others = Object.keys(CAL_FIELDS).filter(x => x !== tab).flatMap(x => CAL_FIELDS[x]).map(k => [k, d[k]]);
  await loadCalendar();
  for (const [k, v] of others) st.calDraft[k] = v;
  st.calTest = null;
  st.ok = r.switchedOff ? CAL_TXT.switchedOff : r.changes === "geen wijzigingen" && !perChanged ? CAL_TXT.nothing : CAL_TXT.saved;
}

// ---------- actions ----------
async function act(a, v, el) {
  // A second click while the connection test runs would start a second test.
  if (a === "caltest" && st.calTesting) return;
  if (a === "remtest" && st.remTesting) return;
  // Printing the data inventory changes nothing on the page (the print layout is in site.css, @media print).
  if (a === "print") { window.print(); return; }
  // Every message stays until the next action: now they all go, and the new one stands under this button.
  st.origin = originOf(a, v, el);
  st.msg = ""; st.ok = ""; st.remMsg = ""; st.remOk = ""; st.anMsg = ""; st.anOk = ""; st.invMsg = ""; st.invOk = ""; st.cxlMsg = ""; st.cxlOk = ""; st.drMsg = ""; st.drOk = ""; st.ntfMsg = ""; st.ntfOk = "";
  st.bkpResult = null; st.retResult = null; st.pxMsg = ""; st.invalid = [];
  collectStartPage();
  collectAnnouncement();
  collectSettings();
  collectBackup();
  collectRetention();
  collectCalendar();
  collectReminders();
  collectInvitation();
  collectCancellation();
  collectDayReport();
  collectAlerts();
  collectUsers();
  collectSso();
  collectTopdesk();
  collectSvc();
  collectCampaign();
  try {
    if (a === "login") {
      st.me = await api("/api/auth/login", "POST", { username: val("u"), password: val("p") });
      if (!st.me.mustChangePassword) await loadAll();
    } else if (a === "logout") {
      // Signed in with SSO: end that session; otherwise the local admin session.
      // With SSO the answer can name the provider to sign out there too; the session of the app is already gone.
      const out = await api(st.me && st.me.source === "sso" ? "/api/sso/logout" : "/api/auth/logout", "POST", {}); st.me = null; st.rules = null;
      st.tab = "day"; st.sub = {}; st.day = null; st.dayFilter = [];
      if (out && out.redirect) { location.href = out.redirect; return; }
      try { st.signin = await api("/api/sign-in-options"); } catch { st.signin = null; }
    } else if (a === "changepw") {
      await changePassword();
      st.me = await api("/api/auth/me"); await loadAll(); st.ok = PW_TXT.forcedDone;
    } else if (a === "pwopen") {
      // Its own page in the frame, not in the menu: Annuleren goes back to the page you came from; nothing is reloaded.
      if (st.tab !== "password") st.pwBack = st.tab;
      st.tab = "password"; st.focus = "#pw0";
    } else if (a === "pwcancel") {
      st.tab = st.pwBack || "day"; st.focus = "#pw-open";
    } else if (a === "pwsave") {
      await changePassword();
      // The server gave this session a new cookie (same sign-in time); the other sessions of the account end.
      st.tab = st.pwBack || "day"; st.ok = PW_TXT.done; st.focus = "#pw-open";
    } else if (a === "tab") {
      // Opened from the menu: the first tab of the page, and its data fresh from the server (as before).
      collectRules(); st.tab = v; st.rulesConfirm = null; delete st.sub[v]; st.userSel = null;
      if (v === "day") await loadDay(st.day && st.day.date);
      if (v === "reports") await loadReports();
      if (v === "bookings") await loadBookings();
      if (v === "audit") await loadAudit();
      if (v === "privacy") st.privacy = await api("/api/admin/privacy");
      if (v === "services") { st.services = await api("/api/admin/services"); st.edit = null; }
      if (v === "startPage") { await loadStartPage(); await loadAnnouncement(); }
      if (v === "settings") await loadSettings();
      if (v === "calendar") { await loadCalendar(); st.calTest = null; }
      if (v === "users") { await loadUsers(); await loadAccess(); }
      if (v === "sso") { await loadSso(); st.ssoTest = null; }
      if (v === "topdesk") { await loadTopdesk(); st.tdTest = null; }
      if (v === "campaigns") await loadCampaigns();
    } else if (a === "dayquick") { collectDayFilter(); await loadDay(st.day[v]); }
    else if (a === "daygo") { collectDayFilter(); await loadDay(v); }
    else if (a === "att") { collectDayFilter(); await dayAttend(v); }
    else if (a === "attall") { collectDayFilter(); await dayAll(); }
    else if (a === "invite") { collectDayFilter(); await dayInvite(v); }
    else if (a === "daycancel") { collectDayFilter(); await dayCancel(v); }
    else if (a === "daycancelall") { collectDayFilter(); await dayCancelAll(); }
    else if (a === "daycancelretry") { collectDayFilter(); await dayCancelRetry(v); }
    else if (a === "daypdf") { collectDayFilter(); await dayPdf(); }
    else if (a === "daymail") { collectDayFilter(); await dayMail(); }
    else if (a === "reppdf") { collectReports(); await reportPdf(v); }
    else if (a === "logosave") { await saveLogo(); }
    else if (a === "logoremove") { await removeLogo(); }
    else if (a === "bksearch") { collectBookings(); st.bkFilter.page = 1; await loadBookings(); }
    else if (a === "ausearch") { collectAudit(); st.auFilter.page = 1; await loadAudit(); }
    else if (a === "aupage") { st.auFilter.page = Math.max(1, st.auFilter.page + +v); await loadAudit(); }
    else if (a === "auexport") { collectAudit(); await exportAudit(v || "csv"); }
    else if (a === "bkpage") { st.bkFilter.page = Math.max(1, st.bkFilter.page + +v); await loadBookings(); }
    else if (a === "bkexport") { collectBookings(); await exportBookings(v || "csv"); }
    else if (a === "addbreak") { collectRules(); st.rules.options.breaks.push({ from: "", to: "" }); }
    else if (a === "delbreak") { collectRules(); st.rules.options.breaks.splice(+v, 1); }
    else if (a === "addcd") { collectRules(); st.rules.options.closedDates.push(""); }
    else if (a === "delcd") { collectRules(); st.rules.options.closedDates.splice(+v, 1); }
    else if (a === "addov") { collectRules(); st.rules.overrides.push({ id: null, date: null, weekday: null, validFrom: null, validUntil: null, from: null, to: null, places: 3, reason: "" }); }
    else if (a === "delov") { collectRules(); st.rules.overrides.splice(+v, 1); }
    else if (a === "save") { await saveRules(); }
    else if (a === "rulessaveconfirm") { await saveRules(true); }
    // Nothing is saved; the tab shows the saved values again.
    else if (a === "rulescancel") { st.rulesConfirm = null; await loadAll(); }
    else if (a === "newsvc") { st.edit = { id: 0, name: "", subtitle: "", icon: "laptop", description: "", instructions: "", appointmentText: "", slotMinutes: 25, changeDeadlineHours: 24, reminderDays: 1, visibleFrom: null, visibleUntil: null, active: true, showWithoutAccess: false, showWhenCombined: false, assetTypes: [], access: { allow: [], exclude: [] } }; await openSvcForm(); }
    else if (a === "editsvc") { st.edit = JSON.parse(JSON.stringify(st.services.find(d => d.id === +v))); await openSvcForm(); }
    else if (a === "copysvc") { await copySvc(+v); await openSvcForm(); st.focusBack = `[data-a=copysvc][data-v="${v}"]`; }
    else if (a.startsWith("acc") && st.edit) { await accAct(a, v); }
    else if (a.startsWith("px") && st.edit && st.px) { await pxAct(a, v); }
    else if (a === "impactno" || a === "impactyes") { await impactAct(a); }
    else if (a === "sepsave") {
      await api("/api/admin/access/separator", "PUT", { separator: document.getElementById("u-sep").value });
      const draft = st.accessDraft; await loadAccess(); st.accessDraft = draft; st.accValues = null; st.ok = USR_TXT.sepSaved;
    }
    else if (a === "restoresvc") { await restoreSvc(+v); }
    else if (a === "delsvc") { await svcDeleteOpen(+v); }
    else if (a === "cancelsvc") { closeSvcPanel(); st.edit = null; st.impact = null; }
    else if (a === "savesvc") { const id = st.edit && st.edit.id; await saveSvc(); if (!st.edit) { st.edit = { id }; closeSvcPanel(); st.edit = null; } }
    else if (a === "settingssave") { await saveSettings(false); }
    else if (a === "backupsave") { await saveBackup(); }
    else if (a === "backuprun") { if (!st.bkpRunning) await runBackup(); }
    else if (a === "retsave") { await saveRetention(); }
    else if (a === "retpreview") { if (!st.retBusy) await previewRetention(); }
    else if (a === "retrun") { if (!st.retBusy && st.retPreview) await runRetention(); }
    else if (a === "usersearch") { await loadUsers(); }
    else if (a === "userrole") {
      const role = document.querySelector(`[data-user="${CSS.escape(v)}"] .u-role`).value;
      await api(`/api/admin/users/${encodeURIComponent(v)}/role`, "PUT", { role }); await loadUsers(); st.ok = USR_TXT.roleSaved;
    }
    else if (a === "userblock") {
      if (!await askConfirm({ title: DLG_TXT.blockTitle, text: [USR_TXT.confirmBlock], ok: DLG_TXT.blockOk })) return render();
      await api(`/api/admin/users/${encodeURIComponent(v)}/block`, "POST", {}); await loadUsers(); st.ok = USR_TXT.blockedOk;
    }
    else if (a === "useropen") { st.userSel = v; st.focus = "#user-panel-title"; }
    else if (a === "userclose") { st.focus = `[data-a=useropen][data-v="${CSS.escape(st.userSel || "")}"]`; st.userSel = null; }
    else if (a === "userunblock") { await api(`/api/admin/users/${encodeURIComponent(v)}/unblock`, "POST", {}); await loadUsers(); st.ok = USR_TXT.unblockedOk; }
    else if (a === "orgadd") {
      const name = val("u-org-new").trim();
      if (name && !st.accessDraft.some(o => o.toLowerCase() === name.toLowerCase())) st.accessDraft.push(name);
    }
    else if (a === "orgremove") { st.accessDraft.splice(+v, 1); }
    else if (a === "orgsave") {
      try { await api("/api/admin/access", "PUT", { allowedOrganizations: st.accessDraft }); }
      catch (e) {
        // Users with a role would be shut out: ask first, then save with confirmation.
        if (!(e.status === 409 && e.data && e.data.error === "ExcludesRoles")) throw e;
        if (!await askConfirm({ title: DLG_TXT.excludeTitle, text: [e.data.message], list: e.data.users, save: true })) return render();
        await api("/api/admin/access", "PUT", { allowedOrganizations: st.accessDraft, confirmExclusion: true });
      }
      await loadAccess(); st.ok = USR_TXT.accessSaved;
    }
    else if (a === "ssosave") { st.ssoConfirm = null; await saveSso(v, false); }
    else if (a === "ssosaveconfirm") { st.ssoConfirm = null; await saveSso(v, true); }
    else if (a === "ssocancel") { st.ssoConfirm = null; }
    else if (a === "ssosecretclear") {
      if (!await askConfirm({ title: DLG_TXT.secretTitle, text: [SSO_TXT.secretClearConfirm], ok: DLG_TXT.secretOk, danger: true })) return render();
      const r = await api("/api/admin/sso/secret/clear", "POST", {});
      await loadSso(); st.ok = r.turnedOff ? SSO_TXT.secretClearedOff : SSO_TXT.secretCleared;
    }
    else if (a === "tdsave") { await saveTopdesk(); }
    else if (a === "cmpnew") {
      const df = st.cmp.defaults;
      st.cmpEdit = { id: null, name: "", status: "Concept", serviceIds: [], startDate: "", deadline: "", perSendDay: df.perSendDay, sendDays: df.sendDays.slice(),
        sendFrom: df.sendFrom, sendUntil: df.sendUntil, reminderEveryDays: df.reminderEveryDays, maxReminders: df.maxReminders };
      st.cmpPreview = null; delete st.sub.campaign; st.focus = "#cm-name";
    }
    else if (a === "cmpopen") {
      st.cmpEdit = JSON.parse(JSON.stringify(st.cmp.campaigns.find(x => x.id === +v)));
      delete st.sub.campaign; st.cmpSearch = ""; st.cmpPage = 1; st.cmpParts = null;
      st.cmpPreview = await api(`/api/admin/campaigns/${v}/preview`);
      st.cmpSending = await api(`/api/admin/campaigns/${v}/sending`); st.cmpMailPreview = null; st.cmpTest = null;
      if (st.cmpPreview.status === "running") pollPreview(+v);
    }
    else if (a === "cmpdefault") {
      if (v === "reminder") st.cmpEdit.reminderText = st.cmp.texts.reminderText; else st.cmpEdit.invitationText = st.cmp.texts.invitationText;
      st.cmpMailPreview = null;
    }
    else if (a === "cmpmailpreview") {
      const c = st.cmpEdit;
      const r = await api(`/api/admin/campaigns/${c.id}/mailpreview`, "POST", { kind: v, subjectPrefix: c.subjectPrefix, invitationSubject: c.invitationSubject,
        invitationText: c.invitationText || "", reminderSubject: c.reminderSubject, reminderText: c.reminderText || "" });
      st.cmpMailPreview = { url: r.url, subject: r.subject, note: r.note };
    }
    else if (a === "cmptextsave") {
      const c = st.cmpEdit;
      const r = await api(`/api/admin/campaigns/${c.id}/texts`, "PUT", { subjectPrefix: c.subjectPrefix, invitationSubject: c.invitationSubject,
        invitationText: c.invitationText || "", reminderSubject: c.reminderSubject, reminderText: c.reminderText || "" });
      st.cmpEdit = JSON.parse(JSON.stringify(r.campaign)); st.ok = r.message;
    }
    else if (a === "cmpstart") {
      const p = st.cmpPreview;
      if (!p || p.status !== "done") { st.msg = CMP_TXT.startNeedsPreview; return render(); }
      if (!await askConfirm({ title: CMP_TXT.startTitle, text: [fmt(plural(p.invited, CMP_TXT.startTextOne, CMP_TXT.startText), p.invited), CMP_TXT.startText2], ok: CMP_TXT.startOk })) return render();
      const id = st.cmpEdit.id;
      await api(`/api/admin/campaigns/${id}/start`, "POST", { confirm: true });
      st.cmpPreview = { status: "running", start: true, pages: 0 }; st.sub.campaign = "sending";
      pollPreview(id);
    }
    else if (a === "cmppause" || a === "cmpresume") {
      const id = st.cmpEdit.id;
      const r = await api(`/api/admin/campaigns/${id}/${a === "cmppause" ? "pause" : "resume"}`, "POST", {});
      await reloadCampaign(id); st.ok = r.message;
    }
    else if (a === "cmpend") {
      if (!await askConfirm({ title: CMP_TXT.endTitle, text: [fmt(CMP_TXT.endText, st.cmpEdit.name)], ok: CMP_TXT.endOk, danger: true })) return render();
      const id = st.cmpEdit.id;
      const r = await api(`/api/admin/campaigns/${id}/end`, "POST", { confirm: true });
      await reloadCampaign(id); st.ok = r.message;
    }
    else if (a === "cmptest") {
      if (st.cmpTesting) return;
      const t = st.cmpTest || { kind: "invitation", address: "" };
      st.cmpTesting = true; render();
      try { const r = await api(`/api/admin/campaigns/${st.cmpEdit.id}/testmail`, "POST", { kind: t.kind, address: t.address }); st.ok = r.message; }
      finally { st.cmpTesting = false; }
    }
    else if (a === "cmpback") { await loadCampaigns(); }
    else if (a === "cmpsave") { await saveCampaign(false); }
    else if (a === "cmpdelete") {
      if (!await askConfirm({ title: CMP_TXT.removeTitle, text: [fmt(CMP_TXT.removeText, st.cmpEdit.name)], ok: CMP_TXT.removeOk, danger: true })) return render();
      const r = await api(`/api/admin/campaigns/${st.cmpEdit.id}/delete`, "POST", {});
      await loadCampaigns(); st.ok = r.message;
    }
    else if (a === "cmpdeleteended") { await campaignDeleteEnded(st.cmpEdit.id); }
    else if (a === "cmppreview") {
      await api(`/api/admin/campaigns/${st.cmpEdit.id}/preview`, "POST", {});
      st.cmpPreview = { status: "running", pages: 0 }; st.cmpSearch = ""; st.cmpPage = 1; st.sub.campaign = "preview";
      pollPreview(st.cmpEdit.id);
    }
    else if (a === "cmpsearch") { st.cmpPage = 1; st.focus = "#cm-search"; }
    else if (a === "cmppartsearch") { st.cmpParts.page = 1; await loadParts(st.cmpEdit.id); st.focus = "#cm-psearch"; }
    else if (a === "cmppartpage") { st.cmpParts.page = +v; await loadParts(st.cmpEdit.id); st.focus = "#cm-parts-page"; }
    else if (a === "cmpexport") { await exportParts(v); }
    else if (a === "cmpnewsearch") {
      const id = st.cmpEdit.id;
      await api(`/api/admin/campaigns/${id}/newpeople`, "POST", {});
      st.cmpPreview = { status: "running", mode: "search", pages: 0 };
      pollPreview(id);
    }
    else if (a === "cmpnewadd") {
      const p = st.cmpPreview;
      if (!p || p.mode !== "search" || p.status !== "done") return render();
      if (!await askConfirm({ title: CMP_TXT.addTitle, text: [fmt(plural(p.found, CMP_TXT.addTextOne, CMP_TXT.addText), p.found), CMP_TXT.addText2], ok: CMP_TXT.addOk })) return render();
      const id = st.cmpEdit.id;
      await api(`/api/admin/campaigns/${id}/newpeople/add`, "POST", { confirm: true });
      st.cmpPreview = { status: "running", mode: "add", pages: 0 };
      pollPreview(id);
    }
    else if (a === "cmppage") { st.cmpPage = +v; }
    else if (a === "tdfiltersave") {
      const f = st.tdFilter;
      const r = await api("/api/admin/topdesk/filter", "PUT", { enabled: f.enabled, showAllLink: f.showAllLink, dateField: f.dateField, yearFallback: f.yearFallback,
        organizationField: f.organizationField, departmentField: f.departmentField });
      st.td = r.topdesk; st.tdFilter = Object.assign({}, st.td.filter); st.ok = TD_TXT.filterSaved;
    }
    else if (a === "tdusertest") {
      if (st.tdUserTesting) return;
      st.tdUserTesting = true; st.tdUserTest = null; render();
      try { st.tdUserTest = await api("/api/admin/topdesk/usertest", "POST", { username: st.tdUserName }); }
      finally { st.tdUserTesting = false; }
    }
    else if (a === "svcassetadd") { collectSvc(); st.edit.assetTypes.push({ templateId: "", templateName: "", purchasedFrom: null, purchasedUntil: null }); st.focus = `#s-at-${st.edit.assetTypes.length - 1}`; }
    else if (a === "svcassetdel") { collectSvc(); st.edit.assetTypes.splice(+v, 1); st.focus = st.edit.assetTypes.length ? `#s-at-${Math.min(+v, st.edit.assetTypes.length - 1)}` : `[data-a="svcassetadd"]`; }
    else if (a === "tdpasswordclear") {
      if (!await askConfirm({ title: DLG_TXT.tdPasswordTitle, text: [TD_TXT.passwordClearConfirm], ok: DLG_TXT.secretOk, danger: true })) return render();
      await api("/api/admin/topdesk/password/clear", "POST", {});
      await loadTopdesk(); st.tdTest = null; st.ok = TD_TXT.passwordCleared;
    }
    else if (a === "tdtest") {
      if (st.tdTesting) return;
      st.tdTesting = true; render();
      try {
        st.tdTest = await api("/api/admin/topdesk/test", "POST", {});
        const fresh = await api("/api/admin/topdesk");
        st.td = Object.assign(st.td, { tested: fresh.tested, waitUntil: fresh.waitUntil, health: fresh.health });
      }
      finally { st.tdTesting = false; }
    }
    else if (a === "ssotest") {
      if (st.ssoTesting) return;
      st.ssoTesting = true; render();
      try {
        st.ssoTest = await api("/api/admin/sso/test", "POST", { authority: st.ssoDraft.authority, usePkce: st.ssoDraft.usePkce, providerSignOut: st.ssoDraft.providerSignOut });
        const fresh = await api("/api/admin/sso");
        st.sso = Object.assign(st.sso, { testedAuthority: fresh.testedAuthority, endSession: fresh.endSession });
      }
      finally { st.ssoTesting = false; }
    }
    else if (a === "usercopyid") {
      // The internal id only in the panel: the audit log shows its first characters.
      try { await navigator.clipboard.writeText(v); st.ok = USR_TXT.idCopied; }
      catch { st.msg = USR_TXT.idCopyFailed; }
    }
    else if (a === "svclinkcopy") {
      try { await navigator.clipboard.writeText(document.getElementById("s-link").value); st.ok = SVC_TXT.linkCopied; }
      catch { st.msg = SVC_TXT.linkCopyFailed; }
    }
    else if (a === "ssocopy") {
      // Only the address shown in the read-only field; the clipboard needs https or localhost.
      try { await navigator.clipboard.writeText(document.getElementById(v).value); st.ok = SSO_TXT.copied; }
      catch { st.msg = SSO_TXT.copyFailed; }
    }
    else if (a === "calsave") { await saveCalendar(v); }
    else if (a.startsWith("rem") && st.remDraft) { await remAct(a, v); }
    else if (a.startsWith("inv") && st.invDraft) { await invAct(a); }
    else if (a.startsWith("cxl") && st.cxlDraft) { await cxlAct(a); }
    else if (a.startsWith("dr") && st.drDraft) { await drAct(a); }
    else if (a.startsWith("ntf") && st.ntfDraft) { await ntfAct(a); }
    else if (a === "caltest") {
      st.calTesting = true; render();
      try { st.calTest = await api("/api/admin/calendar/test", "POST", {}); st.calStatus = await api("/api/admin/calendar/status"); }
      finally { st.calTesting = false; }
    }
    else if (a === "calretry") { await api(`/api/admin/calendar/retry/${encodeURIComponent(v)}`, "POST", {}); st.calStatus = await api("/api/admin/calendar/status"); st.ok = CAL_TXT.retried; }
    else if (a === "settingssaveconfirm") {
      if (!document.getElementById("i-confirm").checked) { st.msg = "Vink eerst aan dat je begrijpt dat je jezelf buitensluit, of kies 'Niet opslaan'."; st.invalid = ["i-confirm"]; }
      else await saveSettings(true);
    }
    else if (a === "settingscancelwarning") { st.settingsWarning = null; }
    else if (a === "apptpreview") { await apptPreview(v); }
    else if (a === "apptdefault") { st.calDraft.appointmentText = st.cal.defaultTemplate; st.apptPreview = null; }
    else if (a === "sppreview") {
      const r = await api("/api/admin/start-page/preview", "POST", st.spDraft);
      st.spPreview = { label: "Voorbeeld van je wijzigingen (nog niet opgeslagen)", text: r.text };
      if (r.errors.length) st.msg = r.errors.join(" ");
    } else if (a === "ansave") { await anSave();
    } else if (a === "spsave") {
      await api("/api/admin/start-page", "PUT", st.spDraft);
      await loadStartPage(); st.ok = "De teksten zijn opgeslagen en direct zichtbaar voor gebruikers.";
    } else if (a === "spdefault") {
      if (!await askConfirm({ title: DLG_TXT.spDefaultTitle, text: ["De teksten worden vervangen door de standaardtekst. De huidige tekst blijft bewaard bij de vorige versies. Doorgaan?"], ok: DLG_TXT.spDefaultOk })) return render();
      await api("/api/admin/start-page/default", "POST", {});
      await loadStartPage(); st.ok = "De standaardtekst is hersteld.";
    } else if (a === "spview") {
      const ver = st.sp.versions[+v];
      st.spPreview = { label: `Versie ${ver.number} (${ver.time}, ${ver.who})`, text: ver, version: true };
    } else if (a === "sprestore") {
      const ver = st.sp.versions[+v];
      if (!await askConfirm({ title: DLG_TXT.spRestoreTitle, text: [`Versie ${ver.number} terugzetten? De huidige tekst blijft bewaard bij de vorige versies.`], ok: DLG_TXT.spRestoreOk })) return render();
      await api(`/api/admin/start-page/restore/${ver.number}`, "POST", {});
      await loadStartPage(); st.ok = `Versie ${ver.number} is teruggezet en direct zichtbaar voor gebruikers.`;
    }
    else if (a === "svcup" || a === "svcdown") {
      // The arrows only move active services; inactive ones keep their order after them.
      const active = st.services.filter(d => d.active), i = +v, j = a === "svcup" ? i - 1 : i + 1;
      [active[i], active[j]] = [active[j], active[i]];
      const ids = active.concat(st.services.filter(d => !d.active)).map(d => d.id);
      await api("/api/admin/services/order", "POST", { ids });
      st.services = await api("/api/admin/services");
    }
  } catch (e) {
    st.msg = errText(e);
    if (e.status === 401 && a !== "login") st.me = null;
  }
  st.focusMsg = true;
  render();
}

document.addEventListener("click", e => {
  const s = e.target.closest("[data-sub]");
  if (s) { const [page, id] = s.dataset.sub.split(":"); showSub(page, id); return; }
  if (e.target.closest("#menu-toggle")) { setMenu(document.getElementById("menu-toggle").getAttribute("aria-expanded") !== "true"); return; }
  const b = e.target.closest("[data-a]"); if (b) act(b.dataset.a, b.dataset.v, b);
});
// The toolbar: the arrow keys, Home and End move between its buttons (one tab stop).
document.addEventListener("keydown", e => {
  const bar = e.target.closest && e.target.closest("[role=toolbar]");
  if (!bar || !["ArrowLeft", "ArrowRight", "Home", "End"].includes(e.key)) return;
  e.preventDefault();
  const all = [...bar.querySelectorAll("button:not([disabled])")], i = all.indexOf(e.target);
  const next = all[e.key === "Home" ? 0 : e.key === "End" ? all.length - 1 : (i + (e.key === "ArrowRight" ? 1 : -1) + all.length) % all.length];
  if (!next) return;
  all.forEach(b => { b.tabIndex = b === next ? 0 : -1; });
  next.focus();
});
// Escape closes an open panel, only when nothing in it was changed; otherwise nothing happens and no input is lost.
document.addEventListener("keydown", e => {
  if (e.key !== "Escape" || document.querySelector("dialog[open]")) return;
  const toggle = document.getElementById("menu-toggle");
  if (toggle && toggle.getAttribute("aria-expanded") === "true") return;
  if (st.tab === "services" && st.edit && document.getElementById("svc-panel") && !st.impact && !st.pxForm) {
    collectSvc();
    if (JSON.stringify(st.edit) === st.svcSnap) { e.preventDefault(); act("cancelsvc"); }
  } else if (st.tab === "users" && st.userSel && document.getElementById("user-panel")) {
    const x = st.users.users.find(u => u.id === st.userSel), r = document.getElementById("u-role");
    if (x && r && r.value === x.role) { e.preventDefault(); act("userclose"); }
  }
});
// Another period choice switches the date fields on and off at once, without drawing the page again.
document.addEventListener("change", e => {
  const p = e.target.name === "bk-mode" ? "bk" : e.target.name === "au-mode" ? "au" : null;
  if (!p) return;
  const m = e.target.value;
  document.getElementById(p + "-date").disabled = m !== "day";
  document.getElementById(p + "-from").disabled = m !== "range";
  document.getElementById(p + "-to").disabled = m !== "range";
});
// Tabs with the arrow keys, Home and End (the WAI-ARIA pattern); Escape closes the menu on a narrow screen.
document.addEventListener("keydown", e => {
  const toggle = document.getElementById("menu-toggle");
  if (e.key === "Escape" && toggle && toggle.getAttribute("aria-expanded") === "true") { setMenu(false, true); return; }
  const tab = e.target.closest && e.target.closest("[role=tab][data-sub]");
  if (!tab || !["ArrowLeft", "ArrowRight", "Home", "End"].includes(e.key)) return;
  e.preventDefault();
  const all = [...tab.parentElement.querySelectorAll("[role=tab]")], i = all.indexOf(tab);
  const next = e.key === "Home" ? 0 : e.key === "End" ? all.length - 1 : (i + (e.key === "ArrowRight" ? 1 : -1) + all.length) % all.length;
  const [page, id] = all[next].dataset.sub.split(":");
  showSub(page, id, true);
});
// Time field: choosing an hour with an empty minute shows 00; emptying the hour empties the minute (the field is empty).
document.addEventListener("change", e => {
  if (!e.target.classList || !e.target.classList.contains("tf-h")) return;
  const m = e.target.closest("[data-time]").querySelector(".tf-m");
  if (e.target.value && !m.value) m.value = "00";
  if (!e.target.value) m.value = "";
});
document.addEventListener("input", e => { if (e.target.closest && e.target.closest("#svc-form")) updatePreview(); });
document.addEventListener("input", e => { if (e.target.closest && e.target.closest("#an-form")) updateAnnouncementPreview(); });
document.addEventListener("change", e => { if (e.target.closest && e.target.closest("#an-form")) updateAnnouncementPreview(); });
// "toggle" does not bubble; remember the open/closed state of the inactive block across re-renders.
document.addEventListener("toggle", e => {
  if (e.target.id === "svc-inactive") st.inactiveOpen = e.target.open;
  if (e.target.id === "cmp-ended") st.cmpEndedOpen = e.target.open;
}, true);
document.addEventListener("change", e => { if (e.target.closest && e.target.closest("#svc-form")) updatePreview(); });
document.addEventListener("change", e => { if (e.target.id === "c-kerberos" && st.calDraft) { collectCalendar(); render(); } });
// The preview of a campaign: another outcome filters the list at once.
document.addEventListener("change", e => {
  if (e.target.id !== "cm-outcome" || !st.cmpPreview) return;
  collectCampaign(); st.cmpOutcome = e.target.value; st.cmpPage = 1; st.focus = "#cm-outcome"; render();
});
// The tab Deelnemers of a campaign: another state shows that selection at once (fresh from the server).
document.addEventListener("change", async e => {
  if (e.target.id !== "cm-pstate" || !st.cmpParts || !st.cmpEdit) return;
  collectCampaign(); st.cmpParts.page = 1; st.msg = ""; st.ok = ""; st.origin = null;
  try { await loadParts(st.cmpEdit.id); } catch (err) { st.msg = errText(err); if (err.status === 401) st.me = null; }
  st.focus = "#cm-pstate"; render();
});
// The rule editor: a new attribute, operator or a chosen value changes the rules at once.
document.addEventListener("change", async e => {
  const row = e.target.closest && e.target.closest(".acc-cond");
  if (!row || !st.edit || e.target.classList.contains("acc-type")) return;
  collectSvc();
  const p = accAt(row.dataset.acc);
  if (e.target.classList.contains("acc-attr")) p.cond.attribute = e.target.value;
  else if (e.target.classList.contains("acc-op")) p.cond.operator = e.target.value;
  else if (e.target.classList.contains("acc-pick")) accAddValue(p.cond, e.target.value);
  st.accTest = null;
  try { await accRefresh(); } catch (err) { st.origin = null; st.msg = errText(err); }
  render();
});
// Tab "Afspraken": another date or another choice of services shows that day at once (fresh from the server).
document.addEventListener("change", async e => {
  const t = e.target;
  if (!(t.id === "d-date" || (t.classList && t.classList.contains("day-svc"))) || !st.day) return;
  collectDayFilter();
  st.msg = ""; st.ok = ""; st.origin = null;
  try { await loadDay(t.id === "d-date" ? t.value : st.day.date); }
  catch (err) { st.msg = errText(err); if (err.status === 401) st.me = null; }
  const again = t.id === "d-date" ? "#d-date" : `.day-svc[value="${t.value}"]`;
  render();
  const el = document.querySelector(again);
  if (el) el.focus();
});
document.addEventListener("change", e => {
  if (e.target.id === "i-tz" && st.settings) document.getElementById("i-tz-warn").hidden = e.target.value === st.settings.timeZone;
});
document.addEventListener("keydown", e => {
  if (e.key === "Enter" && e.target.id === "p") act("login");
  // Enter in the last field of the password form is the button of that form (Wijzigen after a reset, Opslaan on the page).
  if (e.key === "Enter" && e.target.id === "pw2") act(st.me && st.me.mustChangePassword ? "changepw" : "pwsave");
  if (e.key === "Enter" && e.target.id === "u-q") act("usersearch");
  if (e.key === "Enter" && e.target.id === "cm-psearch") act("cmppartsearch");
  if (e.key === "Enter" && e.target.id === "u-org-new") act("orgadd");
  if (e.key === "Enter" && e.target.classList && e.target.classList.contains("acc-type")) { e.preventDefault(); act("accvaladd", e.target.closest(".acc-cond").dataset.acc); }
  if (e.key === "Enter" && e.target.id === "acc-q") act("acctestfind");
  if (e.key === "Enter" && e.target.id === "px-q" && looksLikeEmail(e.target.value)) { e.preventDefault(); act("pxemail"); }
});

(async function init() {
  try { st.me = await api("/api/auth/me"); } catch { st.me = null; }
  if (!st.me) { try { st.signin = await api("/api/sign-in-options"); } catch { st.signin = null; } }
  if (st.me && !st.me.mustChangePassword) {
    try { await loadAll(); } catch (e) { st.msg = errText(e); }
  }
  render();
})();
