"use strict";
const ERR = {
  SlotNotAvailable: "Deze tijd is zojuist door iemand anders gekozen. Kies een andere tijd.",
  HoldExpired: "Je tijd is verlopen. Kies opnieuw.",
  // Also when the same user chose a time in another tab (that replaces this hold).
  HoldNotFound: "Deze tijd wordt niet meer voor je vastgehouden: je hebt te lang gewacht, of je hebt in een ander tabblad een tijd gekozen. Kies opnieuw.",
  AlreadyBooked: "Je hebt al een afspraak voor deze dienst. Wil je die wijzigen?",
  DayNotBookable: "Deze dag is niet beschikbaar. Kies een andere dag.",
  // The time has started, or starts too soon to be booked.
  SlotTooSoon: "Deze tijd is al begonnen of begint te snel om nog te boeken. Kies een andere tijd.",
  TooLateToChange: "Wijzigen of annuleren kan niet meer. Neem contact op met de Servicedesk.",
  NotYourReservation: "Deze afspraak hoort bij een ander account.",
  ServiceNotFound: "Voor deze dienst kun je nu geen afspraak maken of verzetten. Neem contact op met de Servicedesk.",
  // Access rules per service: the same texts on a disabled tile and after a refused step.
  NoAccess: "Geen toegang tot deze dienst.",
  AccessIncomplete: "Je gegevens zijn niet compleet; neem contact op met de Servicedesk.",
  AccessUnavailable: "Je toegang tot deze dienst kan nu niet worden gecontroleerd. Probeer het later opnieuw.",
  CsrfCheckFailed: "Dit verzoek is geweigerd, omdat het niet van deze pagina leek te komen. Vernieuw de pagina (F5) en probeer het opnieuw.",
  TooManyRequests: "Je hebt in korte tijd te veel verzoeken gedaan. Wacht een minuut en probeer het dan opnieuw.",
  // A request above the limit of the app (413).
  TooLarge: "Wat je hebt ingevuld is te lang. Controleer het en probeer het opnieuw.",
  default: "Er ging iets mis. Probeer het zo opnieuw."
};
// Texts for an existing appointment. {0}, {1}: filled in by fmt().
const MINE_TXT = {
  // the service can no longer be booked (inactive or outside "visible from/until")
  noReschedule: "Een andere tijd kiezen kan niet meer voor deze dienst. Neem daarvoor contact op met de Servicedesk.",
  // {0} = change deadline of the service, see DURATION_TXT
  tooLate: "Wijzigen of annuleren kan niet meer: dat kan tot {0} voor de afspraak. Neem contact op met de Servicedesk.",
  // {0} = day, {1} = time
  existing: "Je hebt al een afspraak voor deze dienst op {0} om {1}.",
  confirmCancel: "Weet je zeker dat je deze afspraak wilt annuleren?",
  confirmCancelFinal: "Weet je zeker dat je deze afspraak wilt annuleren? Voor deze dienst kun je daarna niet opnieuw een afspraak maken; neem daarvoor contact op met de Servicedesk.",
  // The dialog of the app instead of the window of the browser (BE3).
  cancelTitle: "Afspraak annuleren", cancelYes: "Ja, annuleren", cancelNo: "Nee, terug"
};
// Change deadline in words: whole days as days, otherwise hours.
// Texts on the booked screen.
const DONE_TXT = {
  invitation: "Je ontvangt binnen enkele minuten een uitnodiging voor deze afspraak in je agenda.",
  noInvitation: "Er wordt geen agenda-uitnodiging verstuurd. Noteer de afspraak zelf."
};
// Signing in and out. {0} = name, {1} = user name or test name.
const SIGNIN_TXT = {
  title: "Aanmelden",
  lead: "Meld je aan om een afspraak te maken of je afspraken te bekijken.",
  sso: "Aanmelden met SSO",
  local: "Lokaal aanmelden",
  signedOut: "Je bent afgemeld.",
  // When the provider could not end its own session too.
  signedOutApp: {
    unsupported: "Je bent afgemeld bij deze app. De aanbieder ondersteunt geen afmelden: je blijft daar aangemeld tot je de browser sluit.",
    unavailable: "Je bent afgemeld bij deze app. Afmelden bij de aanbieder is niet gelukt, omdat die niet bereikbaar was. Sluit de browser om ook daar af te melden."
  },
  notSignedIn: "Je bent niet ingelogd.",
  logout: "Afmelden",
  whoSso: "Ingelogd als {0}",
  whoSsoName: "Ingelogd als {0} ({1})",
  whoDev: "Ingelogd als {0} ({1}) · testversie"
};
// The TOPdesk filter on the tiles. {0} = asset id, {1} = date or year, {2} = the list of assets.
const TILE_TXT = {
  nothingFits: "Er is op dit moment geen afspraak voor je te maken. Denk je dat dit niet klopt? Neem contact op met de Servicedesk.",
  // The subtitle of the start page when the filter left exactly one tile (without tiles there is no subtitle and no body).
  oneFits: "Deze dienst past bij jouw apparaat.",
  showAll: "Mijn apparaat staat er niet bij",
  showMine: "Alleen de diensten voor mijn apparaten tonen",
  allNote: "Je ziet nu alle diensten, ook die niet bij je apparaten passen volgens de gegevens van de Servicedesk.",
  assets: "Het gaat om: {0}.",
  asset: "{0} (aangeschaft op {1})",
  assetYear: "{0} (uit {1})",
  and: ", ",
  // On the confirmation: the assets stored with the appointment (the same sentence as {middelen} in the mail, BookedAssetTexts).
  // bring: {0} = the list; bringItem: {0} = Soort, {1} = asset id; bringLastTwo: {0} = all but the last, {1} = the last.
  bring: "Neem mee: {0}.", bringItem: "{0} {1}", bringLastTwo: "{0} en {1}"
};
const SHORTDAYF = new Intl.DateTimeFormat("nl-NL", { day: "numeric", month: "long", year: "numeric" });
// The assets of a tile in one sentence, for the summary: "Het gaat om: W21001 (aangeschaft op 1 maart 2021)."
function assetsText(list) {
  if (!list || !list.length) return "";
  return fmt(TILE_TXT.assets, list.map(a => a.purchased ? fmt(TILE_TXT.asset, a.id, SHORTDAYF.format(pd(a.purchased))) : fmt(TILE_TXT.assetYear, a.id, a.year)).join(TILE_TXT.and));
}
// "Laptop W22007 en Smartphone G20005": Soort and asset id, the last two joined with "en" (BookedAssets.List on the server).
function assetList(list) {
  const items = list.map(a => a.type ? fmt(TILE_TXT.bringItem, a.type, a.id) : a.id);
  return items.length === 1 ? items[0] : fmt(TILE_TXT.bringLastTwo, items.slice(0, -1).join(TILE_TXT.and), items[items.length - 1]);
}
// "Neem mee: Laptop W22007 en Smartphone G20005." (the assets of the booked appointment); empty without assets.
function bringText(list) {
  return list && list.length ? fmt(TILE_TXT.bring, assetList(list)) : "";
}
// The answer of /api/services: the tiles, and what the TOPdesk filter did.
async function loadServices() {
  const r = await api("/api/services" + (st.allTiles ? "?all=1" : ""));
  st.services = r.tiles; st.tileInfo = r;
}
// Texts on the calendar.
const CAL_TXT = {
  noFreeDays: "Er zijn nu geen vrije momenten voor deze dienst.",
  // Above the calendar of a new appointment: {0} = the service, {1} = the assets of the tile.
  forService: "Je maakt een afspraak voor {0}: {1}.",
  forServiceOnly: "Je maakt een afspraak voor {0}."
};
// The direct link to one service (BookingLink on the server): /?service=12. Only digits; anything else is ignored.
const LINK_SERVICE = (() => {
  const v = new URLSearchParams(location.search).get("service");
  return /^[1-9][0-9]{0,8}$/.test(v || "") ? +v : null;
})();
// The sign-in address of the server with the direct link as the address to come back to.
function withLinkReturn(url) {
  if (!LINK_SERVICE) return url;
  const u = new URL(url, location.origin);
  u.searchParams.set("returnUrl", "/?service=" + LINK_SERVICE);
  return u.pathname + u.search;
}
// The list of times: a time that starts before 12:00 is morning. The hour comes from the label of the
// server, which is in the time zone of the organisation (always HH:mm).
const SLOT_TXT = { morning: "Ochtend", afternoon: "Middag" };
const MORNING_UNTIL_HOUR = 12;
// The countdown of the hold on the summary. {0} = the remaining time in words.
const HOLD_TXT = {
  left: "Deze tijd wordt nog {0} voor je vastgehouden.",
  minute: "1 minuut", minutes: "{0} minuten", second: "1 seconde", seconds: "{0} seconden", and: "{0} en {1}",
  // Announced once to a screen reader, at one minute left (the countdown itself is silent).
  oneMinute: "Nog 1 minuut om te boeken.",
  chooseAgain: "Opnieuw een tijd kiezen"
};
const HOLD_WARN_SECONDS = 60;
const DURATION_TXT = { day: "1 dag", days: "{0} dagen", hour: "1 uur", hours: "{0} uur" };
const DAYF = new Intl.DateTimeFormat("nl-NL", { weekday: "long", day: "numeric", month: "long", year: "numeric" });
const MONF = new Intl.DateTimeFormat("nl-NL", { month: "long", year: "numeric" });
const app = document.getElementById("app");
const st = { step: "tiles", home: null, services: [], mine: [], svc: null, month: null, win: null, days: new Set(), noFree: false, firstMonth: null,
             date: null, slots: [], slot: null, holdId: null, replace: null, cur: null, actOn: null, msg: "",
             // the hold: when it expires (ms, server clock), the difference server minus browser clock, expired, the timer
             holdExpires: 0, clockOffset: 0, holdExpired: false, holdTimer: null, holdWarned: false };

const esc = s => String(s ?? "").replace(/[&<>"']/g, c => ({ "&": "&amp;", "<": "&lt;", ">": "&gt;", '"': "&quot;", "'": "&#39;" }[c]));
// An address of the app itself: only a path that starts with one "/" goes into an href or src;
// anything else (another scheme such as javascript:, or "//host") becomes "#". HtmlBuildTests checks every href and src.
const localUrl = u => { const s = String(u ?? ""); return /^\/(?![\/\\])/.test(s) ? s : "#"; };
const pd = s => { const p = s.split("-"); return new Date(+p[0], +p[1] - 1, +p[2]); };
const fmt = (t, ...a) => t.replace(/\{(\d)\}/g, (_, i) => a[+i]);
// Singular or plural: two whole texts, one for exactly 1 and one for any other number. The same rule as Plural.Pick on the server.
const plural = (n, one, other) => n === 1 ? one : other;
// The instructions of a service are edited text, already cleaned by the server; shown as HTML.
const instructionsHtml = withLabel => !st.svc.instructions ? "" :
  (withLabel ? `<p>Ook meenemen:</p>` : "") + `<div class="rich instr">${/* html-safe: the instructions are cleaned on the server (RichText, HtmlSanitizer) */ st.svc.instructions}</div>`;
function duration(hours) {
  if (hours > 0 && hours % 24 === 0) return fmt(plural(hours / 24, DURATION_TXT.day, DURATION_TXT.days), hours / 24);
  return fmt(plural(hours, DURATION_TXT.hour, DURATION_TXT.hours), hours);
}
// The remaining time of the hold in words ("9 minuten en 42 seconden", "1 minuut", "30 seconden").
function remainingText(seconds) {
  const m = Math.floor(seconds / 60), s = seconds % 60;
  const mt = fmt(plural(m, HOLD_TXT.minute, HOLD_TXT.minutes), m), stx = fmt(plural(s, HOLD_TXT.second, HOLD_TXT.seconds), s);
  return m === 0 ? stx : s === 0 ? mt : fmt(HOLD_TXT.and, mt, stx);
}
// Seconds left on the hold, by the clock of the server (the offset was taken from the answer of /api/hold).
const holdSecondsLeft = () => Math.max(0, Math.ceil((st.holdExpires - (Date.now() + st.clockOffset)) / 1000));
function stopHoldTimer() { if (st.holdTimer) { clearInterval(st.holdTimer); st.holdTimer = null; } }
// Every second only the text of the countdown changes (aria-live off); the note at one minute and the message when
// the time is up are the only things a screen reader hears. The server still decides: this is information only.
function startHoldTimer() {
  stopHoldTimer();
  const tick = () => {
    const left = holdSecondsLeft();
    const el = document.getElementById("hold-left");
    if (el) el.textContent = remainingText(left);
    if (left <= HOLD_WARN_SECONDS && left > 0 && !st.holdWarned) {
      st.holdWarned = true;
      const note = document.getElementById("hold-note");
      if (note) note.textContent = HOLD_TXT.oneMinute;
    }
    if (left <= 0) { stopHoldTimer(); st.holdExpired = true; st.msg = ERR.HoldExpired; render(); }
  };
  tick();
  if (!st.holdExpired) st.holdTimer = setInterval(tick, 1000);
}
// The same text on the tiles screen, the appointment screen and after TooLateToChange; without the deadline the general text.
const tooLateText = r => r && Number.isInteger(r.changeDeadlineHours) ? fmt(MINE_TXT.tooLate, duration(r.changeDeadlineHours)) : ERR.TooLateToChange;
// A service with its subtitle: "name (subtitle)", without brackets when the subtitle is empty or only spaces. The same
// rule as ServiceNaming.Label on the server. nameHtml is already escaped (it may carry markup, such as <b>).
const svcLabel = (nameHtml, subtitle) => (subtitle ?? "").trim() ? `${nameHtml} (${esc(subtitle.trim().toLowerCase())})` : nameHtml;
const ymd = d => d.getFullYear() + "-" + String(d.getMonth() + 1).padStart(2, "0") + "-" + String(d.getDate()).padStart(2, "0");

async function api(url, body) {
  const r = await fetch(url, body === undefined ? undefined :
    { method: "POST", headers: { "Content-Type": "application/json", "X-DeskSlot-Request": "1" }, body: JSON.stringify(body) });
  let d = null;
  try { d = await r.json(); } catch { /* no JSON */ }
  if (!r.ok) { const e = new Error("api"); e.status = r.status; e.code = d && d.error; throw e; }
  return d;
}

// first: the server picks the month, the first one with a free day in the booking window.
async function loadMonth(first) {
  const m = st.month;
  const q = `serviceId=${st.svc.id}` + (first ? "" : `&year=${m.getFullYear()}&month=${m.getMonth() + 1}`) + (st.replace ? `&replace=${st.replace}` : "");
  const d = await api("/api/availability?" + q);
  if (first) { st.month = st.firstMonth = new Date(d.year, d.month - 1, 1); st.noFree = d.noFreeDays === true; }
  st.days = new Set(d.days);
  st.win = { from: d.from, to: d.to };
}
async function loadSlots() {
  const q = `serviceId=${st.svc.id}&date=${st.date}` + (st.replace ? `&replace=${st.replace}` : "");
  st.slots = await api("/api/slots?" + q);
}
async function refreshMine() { st.mine = await api("/api/my-reservations"); }

async function fail(e) {
  if (e.status === 401) { st.msg = SIGNIN_TXT.notSignedIn; return; }
  if (e.code === "TooLateToChange") {
    const r = st.mine.find(x => x.id === st.actOn) || st.mine.find(x => x.id === st.replace);
    st.msg = tooLateText(r);
    try { await refreshMine(); } catch { /* the message stays */ }
    return;
  }
  if (e.code === "AlreadyBooked") {
    // Safety net: a tile with an existing appointment normally opens the appointment screen, not the calendar.
    try { await refreshMine(); } catch { /* the message stays */ }
    const r = st.svc && st.mine.find(x => x.serviceId === st.svc.id);
    st.msg = r && !r.canChange ? tooLateText(r) : ERR.AlreadyBooked;
    return;
  }
  st.msg = ERR[e.code] || ERR.default;
  if (["SlotNotAvailable", "SlotTooSoon", "HoldExpired", "HoldNotFound", "DayNotBookable"].includes(e.code)) {
    st.step = "cal";
    try { await loadMonth(); } catch { /* the message stays */ }
  }
}
async function run(fn) {
  try { st.msg = ""; await fn(); } catch (e) { await fail(e); }
  render();
  // After a dialog that changed nothing (BE3): the focus back to the button, which render() has drawn anew.
  if (st.refocus) { const el = document.querySelector(st.refocus); st.refocus = null; if (el) el.focus(); }
}

function headHtml(n, t, lead) {
  return `<p class="steps">Stap ${esc(n)} van 4</p><h1>${esc(t)}</h1>` + (lead ? `<p class="lead">${esc(lead)}</p>` : "");
}
const msgBoxHtml = () => st.msg ? `<div class="msg" role="alert">${esc(st.msg)}</div>` : "";
// Buttons or explanation for an existing appointment (tiles screen and appointment screen).
function mineActionsHtml(r) {
  return `<div class="row mine-actions">` +
    (!r.canChange
      ? `<span class="note">${esc(tooLateText(r))}</span>`
      : r.canReschedule
        ? `<button class="btn sec" data-a="change" data-v="${esc(r.id)}">Wijzigen</button><button class="btn sec" data-a="cancel" data-v="${esc(r.id)}">Annuleren</button>`
        : `<button class="btn sec" data-a="cancel" data-v="${esc(r.id)}">Annuleren</button><span class="note">${esc(MINE_TXT.noReschedule)}</span>`) + `</div>`;
}

function render() {
  let h = "";
  // No session: the choice screen (SSO and, in Development, the test users). Links, so the browser navigates.
  if (st.step === "signin") {
    const o = st.signin;
    h = `<h1>${esc(SIGNIN_TXT.title)}</h1><p class="lead">${esc(SIGNIN_TXT.lead)}</p>` +
      (o.signedOut ? (SIGNIN_TXT.signedOutApp[o.signedOutNote]
        ? `<div class="warn" role="status">${esc(SIGNIN_TXT.signedOutApp[o.signedOutNote])}</div>`
        : `<div class="note" role="status">${esc(SIGNIN_TXT.signedOut)}</div>`) : "") +
      (o.sso ? `<div class="row"><a class="btn" href="${esc(localUrl(withLinkReturn(o.ssoUrl)))}">${esc(SIGNIN_TXT.sso)}</a></div>` : "") +
      (o.local ? `<p><a href="/api/dev/login?sam=DEMO${LINK_SERVICE ? "&amp;service=" + LINK_SERVICE : ""}">${esc(SIGNIN_TXT.local)}</a></p>` : "");
  }
  if (st.step === "tiles") {
    h = msgBoxHtml();
    if (st.mine.length) {
      h += `<div class="box"><b>Je afspraken</b>`;
      st.mine.forEach(r => {
        h += `<p>${svcLabel(esc(r.serviceName), r.subtitle)}: <b>${esc(DAYF.format(pd(r.date)))}</b> om <b>${esc(r.time)}</b></p>` + mineActionsHtml(r);
      });
      h += `</div>`;
    }
    // Title, subtitle and body come from admin (Start page tab). Without any tile they would contradict the sentence that
    // there is nothing to book ("Kies hieronder de dienst…"): then only the title. With exactly one tile left by the
    // TOPdesk filter the subtitle says that it fits.
    const info = st.tileInfo || {};
    if (st.home) h += StartPage.html(info.nothingFits ? { title: st.home.title }
      : info.applied && !info.all && st.services.length === 1 ? Object.assign({}, st.home, { subtitle: TILE_TXT.oneFits })
      : st.home);
    if (info.all) h += `<div class="note" role="status">${esc(TILE_TXT.allNote)}</div>`;
    if (info.nothingFits) h += `<div class="note" role="status">${esc(TILE_TXT.nothingFits)}</div>`;
    h += `<div class="tiles tiles-home">`;
    st.services.forEach(x => {
      // Without access the tile is shown only when the service says so, or when data is missing: not clickable, with the reason.
      h += x.noAccess
        ? `<div class="tile no-access"><div class="pic">${Icons.svg(x.icon)}</div><strong>${esc(x.name)}</strong><span>${esc(x.subtitle)}</span><span class="tile-note">${esc(ERR[x.noAccess] || ERR.NoAccess)}</span></div>`
        : `<button class="tile" data-a="svc" data-v="${esc(x.id)}"><div class="pic">${Icons.svg(x.icon)}</div><strong>${esc(x.name)}</strong><span>${esc(x.subtitle)}</span></button>`;
    });
    h += `</div>`;
    // The link of the TOPdesk filter (only when it is on and the filter left something out).
    if (info.showAllLink) h += `<p class="tiles-more"><button type="button" class="link-btn" data-a="alltiles" data-v="${info.all ? "0" : "1"}">${esc(info.all ? TILE_TXT.showMine : TILE_TXT.showAll)}</button></p>`;
  }

  // A tile for a service with an active appointment: show that appointment instead of the calendar.
  if (st.step === "mine") {
    const r = st.cur;
    h = `<button class="back" data-a="tiles">Terug</button><h1>${esc(st.svc.name)}</h1><p class="lead">${esc(st.svc.subtitle)}</p>` + msgBoxHtml() +
      `<div class="box"><p>${fmt(esc(MINE_TXT.existing), `<b>${esc(DAYF.format(pd(r.date)))}</b>`, `<b>${esc(r.time)}</b>`)}</p>${mineActionsHtml(r)}</div>`;
  }

  if (st.step === "cal") {
    const m = st.month, y = m.getFullYear(), mo = m.getMonth();
    h = `<button class="back" data-a="tiles">Terug</button>` + headHtml(1, st.svc.name + ": kies een dag", st.svc.subtitle) + msgBoxHtml() +
      (st.replace ? `<div class="note">Je verplaatst je bestaande afspraak. Kies een nieuwe dag.</div>`
        : `<p id="cal-for">${fmt(esc(st.svc.assets && st.svc.assets.length ? CAL_TXT.forService : CAL_TXT.forServiceOnly),
            svcLabel(`<b>${esc(st.svc.name)}</b>`, st.svc.subtitle), st.svc.assets && st.svc.assets.length ? esc(assetList(st.svc.assets)) : "")}</p>`) +
      (st.noFree ? `<div class="warn" role="status">${esc(CAL_TXT.noFreeDays)}</div>` : "");
    // Without any free day the server opened the current month: "‹" goes back to that month.
    // Otherwise "‹" stops at the first month with a day in the booking window.
    const prevOk = st.noFree ? m > st.firstMonth : new Date(y, mo, 0) >= pd(st.win.from);
    const nextOk = new Date(y, mo + 1, 1) <= pd(st.win.to);
    h += `<div class="nav"><button class="btn sec" data-a="mon" data-v="-1" ${prevOk ? "" : "disabled"} aria-label="Vorige maand">&lsaquo;</button><strong>${esc(MONF.format(m))}</strong><button class="btn sec" data-a="mon" data-v="1" ${nextOk ? "" : "disabled"} aria-label="Volgende maand">&rsaquo;</button></div><div class="cal">`;
    ["ma", "di", "wo", "do", "vr"].forEach(n => { h += `<div class="dh">${esc(n)}</div>`; });
    const dim = new Date(y, mo + 1, 0).getDate();
    let lead = false;
    for (let i = 1; i <= dim; i++) {
      const d = new Date(y, mo, i), w = d.getDay();
      if (w === 0 || w === 6) continue;
      if (!lead) { for (let j = 1; j < w; j++) h += `<div class="d empty"></div>`; lead = true; }
      const key = ymd(d), label = DAYF.format(d);
      h += st.days.has(key)
        ? `<button class="d on" data-a="day" data-v="${esc(key)}" aria-label="${esc(label)}, beschikbaar">${esc(i)}</button>`
        : `<div class="d off" aria-label="${esc(label)}, niet beschikbaar">${esc(i)}</div>`;
    }
    h += `</div><div class="legend"><span><i class="sw-on"></i>Beschikbaar</span><span><i class="sw-off"></i>Niet beschikbaar</span></div>`;
  }

  if (st.step === "slots") {
    h = `<button class="back" data-a="cal">Terug</button>` + headHtml(2, st.svc.name + " – " + DAYF.format(pd(st.date)), "Beschikbare tijden:") + msgBoxHtml();
    if (!st.slots.length) h += `<div class="note">Er zijn op deze dag geen tijden meer beschikbaar.</div>`;
    // Morning and afternoon in a grid of equal buttons; a heading only when there are times under it. The buttons
    // keep their order (data-v is the index in st.slots), so the keyboard goes from early to late.
    const isMorning = s => parseInt(s.label, 10) < MORNING_UNTIL_HOUR;
    for (const [title, test] of [[SLOT_TXT.morning, isMorning], [SLOT_TXT.afternoon, s => !isMorning(s)]]) {
      const part = st.slots.map((s, i) => [s, i]).filter(([s]) => test(s));
      if (!part.length) continue;
      h += `<h2 class="slot-group">${esc(title)}</h2><div class="slots">`;
      part.forEach(([s, i]) => { h += `<button class="slot" data-a="slot" data-v="${esc(i)}">${esc(s.label)}</button>`; });
      h += `</div>`;
    }
  }

  if (st.step === "sum") {
    // The countdown: the text of the seconds changes silently (aria-live off); the note is filled once at one minute.
    // Expired: the message, "Ja, boeken" disabled and a button to choose a time again.
    const leftHtml = st.holdExpired ? "" : `<p class="hold-left" aria-live="off">${fmt(esc(HOLD_TXT.left), `<span id="hold-left">${esc(remainingText(holdSecondsLeft()))}</span>`)}</p><p id="hold-note" class="hold-note" role="status"></p>`;
    h = headHtml(3, "Controleer je reservering") + msgBoxHtml() +
      `<div class="box"><p>Je hebt gekozen voor <b>${svcLabel(esc(st.svc.name), st.svc.subtitle)}</b> op <b>${esc(DAYF.format(pd(st.date)))}</b> om <b>${esc(st.slot.label)}</b>.</p>
${st.svc.assets && st.svc.assets.length ? `<p>${esc(assetsText(st.svc.assets))}</p>` : ""}
${instructionsHtml(true)}<p>Klopt dit en wil je de reservering boeken?</p>${leftHtml}</div>
<div class="row"><button class="btn" data-a="yes"${st.holdExpired ? " disabled" : ""}>Ja, boeken</button>` +
      (st.holdExpired ? `<button class="btn" data-a="slots">${esc(HOLD_TXT.chooseAgain)}</button>` : `<button class="btn sec" data-a="slots">Nee, terug</button>`) +
      `<button class="btn sec" data-a="tiles">Opnieuw beginnen</button></div>`;
  }

  if (st.step === "done") {
    h = headHtml(4, "Je afspraak is geboekt.") +
      `<div class="box ok"><p>${svcLabel(`<b>${esc(st.svc.name)}</b>`, st.svc.subtitle)}</p><p>${esc(DAYF.format(pd(st.date)))} om ${esc(st.slot.label)}</p>${instructionsHtml(false)}${bringText(st.bookedAssets) ? `<p id="done-assets">${esc(bringText(st.bookedAssets))}</p>` : ""}</div>
<div class="note">${esc(st.invitation ? DONE_TXT.invitation : DONE_TXT.noInvitation)}</div>
<div class="row"><button class="btn" data-a="tiles">Sluiten</button></div>`;
  }
  // html-safe: h is built above per step: data goes through esc(), the rest are ids, numbers, fixed texts or HTML cleaned by the server.
  app.innerHTML = h;
  window.scrollTo(0, 0);
  if (st.step === "sum" && !st.holdExpired) startHoldTimer(); else stopHoldTimer();
}

document.addEventListener("click", e => {
  const b = e.target.closest("[data-a]");
  if (!b || b.disabled) return;
  const a = b.dataset.a, v = b.dataset.v;
  st.actOn = a === "cancel" ? v : null;
  run(async () => {
    if (a === "svc" || a === "change") {
      if (a === "svc") {
        st.svc = st.services.find(x => x.id === +v); st.replace = null;
        await refreshMine();
        const r = st.mine.find(x => x.serviceId === st.svc.id);
        if (r) { st.cur = r; st.step = "mine"; return; }
      }
      else { const r = st.mine.find(x => x.id === v); st.svc = st.services.find(x => x.id === r.serviceId); st.replace = r.id; }
      await loadMonth(true); st.step = "cal";
    } else if (a === "tiles") { st.step = "tiles"; st.replace = null; await refreshMine(); }
    else if (a === "alltiles") { st.allTiles = v === "1"; await loadServices(); st.step = "tiles"; st.refocus = `[data-a="alltiles"]`; }
    else if (a === "cal") { await loadMonth(); st.step = "cal"; }
    else if (a === "mon") { st.month = new Date(st.month.getFullYear(), st.month.getMonth() + +v, 1); await loadMonth(); }
    else if (a === "day") { st.date = v; await loadSlots(); st.step = "slots"; }
    else if (a === "slot") {
      const s = st.slots[+v];
      const hold = await api("/api/hold", { serviceId: st.svc.id, startUtc: s.startUtc, replaceReservationId: st.replace });
      st.slot = s; st.holdId = hold.holdId; st.step = "sum";
      // The countdown runs on the clock of the server: nowUtc in the answer against the clock of the browser.
      st.holdExpires = Date.parse(hold.expiresUtc); st.clockOffset = hold.nowUtc ? Date.parse(hold.nowUtc) - Date.now() : 0;
      st.holdExpired = false; st.holdWarned = false;
    } else if (a === "slots") { await loadSlots(); st.step = "slots"; }
    else if (a === "yes") {
      if (st.holdExpired) return;
      const booked = await api("/api/book", { holdId: st.holdId });
      st.invitation = booked.invitation === true; st.bookedAssets = booked.assets || []; st.step = "done"; await refreshMine();
    }
    else if (a === "logout") {
      // The session of the app is gone; with an address the browser goes on to the provider to sign out there too.
      const out = await api("/api/sso/logout", {});
      location.href = out && out.redirect ? out.redirect : "/";
    }
    else if (a === "cancel") {
      const r = st.mine.find(x => x.id === v);
      const answer = await Dialog.ask({ title: MINE_TXT.cancelTitle, text: [r && !r.canReschedule ? MINE_TXT.confirmCancelFinal : MINE_TXT.confirmCancel], safe: "no",
        buttons: [{ id: "yes", text: MINE_TXT.cancelYes, primary: true }, { id: "no", text: MINE_TXT.cancelNo }] });
      if (answer.button !== "yes") { st.refocus = `[data-a="cancel"][data-v="${CSS.escape(v)}"]`; return; }
      await api(`/api/reservations/${v}/cancel`, {}); await refreshMine();
      if (st.step === "mine") st.step = "tiles";
    }
  });
});

// The parameter of the direct link (any value, also an invalid or empty one) leaves the address bar as soon as the
// page has loaded, so F5 and "Opnieuw beginnen" start normally. LINK_SERVICE was read before.
function stripLinkParameter() {
  const u = new URL(location.href);
  if (!u.searchParams.has("service")) return;
  u.searchParams.delete("service");
  history.replaceState(null, "", u.pathname + u.search + u.hash);
}
// The direct link: the calendar of that service when it is one of the tiles (or its appointment, as a
// tile does); otherwise the tiles.
async function openLink() {
  if (!LINK_SERVICE) return;
  const svc = st.services.find(x => x.id === LINK_SERVICE && !x.noAccess);
  if (!svc) return;
  st.svc = svc; st.replace = null;
  const r = st.mine.find(x => x.serviceId === svc.id);
  if (r) { st.cur = r; st.step = "mine"; return; }
  await loadMonth(true); st.step = "cal";
}

(async function init() {
  // The announcement banner: public, so also on the choice screen; js/notice.js fetches it now and
  // every 5 minutes.
  Notice.start();
  stripLinkParameter();
  try {
    const me = await api("/api/me");
    const who = document.getElementById("who");
    who.textContent = me.source === "sso"
      ? (me.username ? fmt(SIGNIN_TXT.whoSsoName, me.name, me.username) : fmt(SIGNIN_TXT.whoSso, me.name))
      : fmt(SIGNIN_TXT.whoDev, me.name, me.sam);
    if (me.source === "sso") who.insertAdjacentHTML("afterend", `<button class="btn sec btn-head" data-a="logout">${esc(SIGNIN_TXT.logout)}</button>`);
    st.home = await api("/api/start-page");
    await loadServices();
    await refreshMine();
    await openLink();
  } catch (e) {
    if (e.status !== 401) st.msg = ERR[e.code] || ERR.default;
    else {
      try { st.signin = await api("/api/sign-in-options"); } catch { st.signin = null; }
      if (st.signin && (st.signin.sso || st.signin.local)) st.step = "signin";
      else st.msg = SIGNIN_TXT.notSignedIn;
    }
  }
  render();
})();
