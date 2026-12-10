"use strict";
/* Fixed icon set: line drawings in one style (64x64, stroke width 3, rounded corners) in the brand colour
   (currentColor). The keys must match DeskSlot.Core/IconLibrary.cs. "box" is the drawing's own bounding box
   (x0, y0, x1, y1, without the stroke), used to place two icons of a combination; the screen test
   IconComboTests checks it against the drawing, so measure it again when you change or add an icon.
   A service icon is one key ("laptop") or a combination of two different keys ("laptop&phone"). */
(function () {
  const list = [
  {
    "key": "laptop",
    "label": "Laptop",
    "box": [5, 14, 59, 53],
    "body": "<rect x=\"12\" y=\"14\" width=\"40\" height=\"28\" rx=\"3\"/><path d=\"M5 48h54l-4 5H9z\"/>"
  },
  {
    "key": "phone",
    "label": "Telefoon",
    "box": [20, 6, 44, 58],
    "body": "<rect x=\"20\" y=\"6\" width=\"24\" height=\"52\" rx=\"5\"/><path d=\"M29 51h6\"/>"
  },
  {
    "key": "monitor",
    "label": "Monitor",
    "box": [7, 9, 57, 54],
    "body": "<rect x=\"7\" y=\"9\" width=\"50\" height=\"34\" rx=\"3\"/><path d=\"M32 43v10M20 54h24\"/>"
  },
  {
    "key": "tablet",
    "label": "Tablet",
    "box": [12, 5, 52, 59],
    "body": "<rect x=\"12\" y=\"5\" width=\"40\" height=\"54\" rx=\"5\"/><path d=\"M12 47h40\"/><circle cx=\"32\" cy=\"53\" r=\"1.5\"/>"
  },
  {
    "key": "cable",
    "label": "Kabel",
    "box": [4, 16, 60, 38],
    "body": "<rect x=\"4\" y=\"26\" width=\"10\" height=\"12\" rx=\"2\"/><rect x=\"50\" y=\"26\" width=\"10\" height=\"12\" rx=\"2\"/><path d=\"M14 32c10 0 8-16 18-16s8 16 18 16\"/>"
  },
  {
    "key": "charger",
    "label": "Adapter / lader",
    "box": [6, 18, 52, 46],
    "body": "<rect x=\"16\" y=\"18\" width=\"26\" height=\"28\" rx=\"4\"/><path d=\"M42 27h10M42 37h10M16 32H6\"/>"
  },
  {
    "key": "keyboard",
    "label": "Toetsenbord",
    "box": [4, 16, 60, 48],
    "body": "<rect x=\"4\" y=\"16\" width=\"56\" height=\"32\" rx=\"4\"/><path d=\"M12 25h2M22 25h2M32 25h2M42 25h2M12 33h2M22 33h2M32 33h2M42 33h2M18 41h28\"/>"
  },
  {
    "key": "mouse",
    "label": "Muis",
    "box": [19, 7, 45, 57],
    "body": "<rect x=\"19\" y=\"7\" width=\"26\" height=\"50\" rx=\"13\"/><path d=\"M32 7v18M19 25h26\"/>"
  },
  {
    "key": "headset",
    "label": "Headset",
    "box": [8, 10, 56, 58],
    "body": "<path d=\"M12 36v-6a20 20 0 0 1 40 0v6\"/><rect x=\"8\" y=\"34\" width=\"10\" height=\"16\" rx=\"3\"/><rect x=\"46\" y=\"34\" width=\"10\" height=\"16\" rx=\"3\"/><path d=\"M51 50c0 6-6 8-14 8\"/>"
  },
  {
    "key": "dockingstation",
    "label": "Dockingstation",
    "box": [6, 18, 58, 50],
    "body": "<rect x=\"6\" y=\"34\" width=\"52\" height=\"16\" rx=\"3\"/><path d=\"M14 42h6M26 42h4M38 42h12M32 34V18M24 18h16\"/>"
  },
  {
    "key": "printer",
    "label": "Printer",
    "box": [6, 8, 58, 56],
    "body": "<rect x=\"16\" y=\"8\" width=\"32\" height=\"16\"/><rect x=\"6\" y=\"24\" width=\"52\" height=\"22\" rx=\"3\"/><rect x=\"16\" y=\"38\" width=\"32\" height=\"18\"/><path d=\"M46 31h4\"/>"
  },
  {
    "key": "accesscard",
    "label": "Toegangspas",
    "box": [14, 6, 50, 58],
    "body": "<rect x=\"14\" y=\"6\" width=\"36\" height=\"52\" rx=\"4\"/><circle cx=\"32\" cy=\"24\" r=\"6\"/><path d=\"M24 40h16M26 47h12M28 12h8\"/>"
  },
  {
    "key": "simcard",
    "label": "Simkaart",
    "box": [16, 6, 48, 58],
    "body": "<path d=\"M18 6h20l10 10v40a2 2 0 0 1-2 2H18a2 2 0 0 1-2-2V8a2 2 0 0 1 2-2z\"/><rect x=\"24\" y=\"30\" width=\"16\" height=\"16\" rx=\"2\"/><path d=\"M24 38h16M32 30v16\"/>"
  },
  {
    "key": "usbstick",
    "label": "USB-stick",
    "box": [22, 6, 42, 58],
    "body": "<rect x=\"22\" y=\"24\" width=\"20\" height=\"34\" rx=\"3\"/><rect x=\"26\" y=\"6\" width=\"12\" height=\"18\"/><path d=\"M30 13h1M34 13h1\"/>"
  },
  {
    "key": "bag",
    "label": "Tas / rugzak",
    "box": [12, 12.5, 52, 58],
    "body": "<path d=\"M22 20c0-10 20-10 20 0\"/><rect x=\"12\" y=\"20\" width=\"40\" height=\"38\" rx=\"8\"/><path d=\"M12 36h40M26 44h12\"/>"
  },
  {
    "key": "case",
    "label": "Hoes",
    "box": [18, 5, 46, 59],
    "body": "<rect x=\"18\" y=\"5\" width=\"28\" height=\"54\" rx=\"7\"/><rect x=\"24\" y=\"11\" width=\"16\" height=\"36\" rx=\"2\"/><circle cx=\"32\" cy=\"53\" r=\"1.5\"/>"
  },
  {
    "key": "webcam",
    "label": "Webcam",
    "box": [16, 8, 48, 56],
    "body": "<circle cx=\"32\" cy=\"24\" r=\"16\"/><circle cx=\"32\" cy=\"24\" r=\"6\"/><path d=\"M26 40l-4 14h20l-4-14M16 56h32\"/>"
  },
  {
    "key": "powerbank",
    "label": "Powerbank",
    "box": [16, 6, 48, 58],
    "body": "<rect x=\"16\" y=\"6\" width=\"32\" height=\"52\" rx=\"6\"/><path d=\"M36 20l-8 12h8l-8 12\"/>"
  },
  {
    "key": "securitykey",
    "label": "Security key",
    "box": [20, 8, 44, 58],
    "body": "<rect x=\"20\" y=\"22\" width=\"24\" height=\"36\" rx=\"5\"/><circle cx=\"32\" cy=\"40\" r=\"6\"/><path d=\"M26 22V8h12v14\"/>"
  },
  {
    "key": "return",
    "label": "Retour / inleveren",
    "box": [8, 8, 56, 58],
    "body": "<path d=\"M8 20l24-12 24 12v26L32 58 8 46z\"/><path d=\"M8 20l24 12 24-12M32 32v26\"/>"
  },
  {
    "key": "newstarter",
    "label": "Nieuwe medewerker",
    "box": [9, 11, 59, 54],
    "body": "<circle cx=\"25\" cy=\"20\" r=\"9\"/><path d=\"M9 54c0-11 7-18 16-18s16 7 16 18\"/><path d=\"M51 27v16M43 35h16\"/>"
  },
  {
    "key": "leaver",
    "label": "Uit dienst",
    "box": [8, 6, 54, 58],
    "body": "<path d=\"M8 58V6h22v52\"/><circle cx=\"47\" cy=\"13\" r=\"5\"/><path d=\"M46 22l-4 15 8 8v13M42 37l-5 21M45 26l-8 6M45 26l9 7\"/>"
  },
  {
    "key": "account",
    "label": "Account, wachtwoord of MFA",
    "box": [12, 9, 52, 56],
    "body": "<rect x=\"12\" y=\"28\" width=\"40\" height=\"28\" rx=\"4\"/><path d=\"M21 28v-8a11 11 0 0 1 22 0v8\"/><path d=\"M22.5 42h1M31.5 42h1M40.5 42h1\"/>"
  },
  {
    "key": "repair",
    "label": "Reparatie",
    "box": [7.3, 6.8, 57.2, 56.7],
    "body": "<path d=\"M45 7a13 13 0 0 0-14 18L9 47a5 5 0 0 0 8 8l22-22a13 13 0 0 0 18-14l-8 8-7-1-1-7z\"/>"
  },
  {
    "key": "pickup",
    "label": "Ophalen",
    "box": [12, 4, 52, 62],
    "body": "<path d=\"M12 38l20-10 20 10v14L32 62 12 52z\"/><path d=\"M12 38l20 10 20-10M32 48v14\"/><path d=\"M32 22V4M25 11l7-7 7 7\"/>"
  },
  {
    "key": "general",
    "label": "Algemeen / overig",
    "box": [9, 9, 55, 55],
    "body": "<circle cx=\"32\" cy=\"32\" r=\"23\"/><path d=\"M32 29v14M32 21v1\"/>"
  }
];
  // Texts of this part in one place; {0}, {1} are placeholders.
  const TXT = { combination: "{0} en {1}" };
  const SEP = "&";
  // The ampersand of a combination, drawn as a line in the same style; its own geometry is AW x AH.
  const AMP = "M14 18.5L5.2 8.2C3 5.8 3.8 1.5 7.2 1.5S11.4 5.6 8.4 7.8L4.6 10.6C1.2 13.2 2.2 18.5 6.8 18.5C9.8 18.5 12.4 16.4 14 12.6";
  const AW = 14, AH = 19;
  // Edge of a drawing inside the 64 box, half the stroke, and the gap between two strokes (all in the 64 box).
  const EDGE = 2.5, HALF = 1.5, GAP = 3, MAX_SCALE = 0.8, MIN_SCALE = 0.3;
  const byKey = {};
  list.forEach(i => { byKey[i.key] = i; });
  const fill = (t, a) => t.replace(/\{(\d)\}/g, (_, i) => a[+i]);
  const open = n => '<svg width="' + n + '" height="' + n + '" viewBox="0 0 64 64" fill="none" stroke="currentColor" stroke-width="3" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true">';

  // The keys of a valid icon: one key, or two different keys; anything else is null (shown as "general").
  function parts(key) {
    if (typeof key !== "string") return null;
    const p = key.split(SEP);
    if (p.length > 2 || p.some(k => !byKey[k]) || (p.length === 2 && p[0] === p[1])) return null;
    return p;
  }

  // Two rectangles (drawing coordinates) do not touch: the strokes are at least GAP apart.
  const apart = (r, q) => r[2] + HALF + GAP <= q[0] - HALF || q[2] + HALF + GAP <= r[0] - HALF ||
    r[3] + HALF + GAP <= q[1] - HALF || q[3] + HALF + GAP <= r[1] - HALF;

  // The largest scale at which the first icon (top left) and the second (bottom right) do not touch, and the
  // ampersand fits in one of the two free corners (top right or bottom left, the larger one).
  function layout(a, b) {
    const A = byKey[a].box, B = byKey[b].box;
    const wA = A[2] - A[0], hA = A[3] - A[1], wB = B[2] - B[0], hB = B[3] - B[1];
    for (let n = Math.round(MAX_SCALE * 100); n >= MIN_SCALE * 100; n--) {
      const s = n / 100;
      const ra = [EDGE, EDGE, EDGE + wA * s, EDGE + hA * s], rb = [64 - EDGE - wB * s, 64 - EDGE - hB * s, 64 - EDGE, 64 - EDGE];
      if (ra[2] > 64 - EDGE || ra[3] > 64 - EDGE || rb[0] < EDGE || rb[1] < EDGE || !apart(ra, rb)) continue;
      const room = HALF + GAP + HALF;
      const corners = [[ra[2] + room, EDGE, 64 - EDGE, rb[1] - room], [EDGE, ra[3] + room, rb[0] - room, 64 - EDGE]]
        .sort((p, q) => Math.min(q[2] - q[0], q[3] - q[1]) - Math.min(p[2] - p[0], p[3] - p[1]));
      const f = corners.find(c => c[2] - c[0] >= AW && c[3] - c[1] >= AH);
      if (!f) continue;
      const cx = (f[0] + f[2]) / 2, cy = (f[1] + f[3]) / 2;
      return { scale: s, first: ra, second: rb, amp: [cx - AW / 2, cy - AH / 2, cx + AW / 2, cy + AH / 2] };
    }
    return null;
  }

  const cache = {};
  function comboBody(a, b) {
    const k = a + SEP + b;
    if (k in cache) return cache[k];
    const L = layout(a, b);
    if (!L) return (cache[k] = null);
    const r2 = v => Math.round(v * 100) / 100;
    // Each icon keeps the stroke width 3 of the 64 box, so the lines are as thick as those of a single icon.
    const g = (key, r, part) => '<g data-part="' + part + '" transform="translate(' + r2(r[0] - byKey[key].box[0] * L.scale) + ' ' +
      r2(r[1] - byKey[key].box[1] * L.scale) + ') scale(' + L.scale + ')" stroke-width="' + r2(3 / L.scale) + '">' + byKey[key].body + '</g>';
    return (cache[k] = g(a, L.first, "first") + g(b, L.second, "second") +
      '<path data-part="amp" transform="translate(' + r2(L.amp[0]) + ' ' + r2(L.amp[1]) + ')" d="' + AMP + '"/>');
  }

  window.Icons = {
    list: list,
    separator: SEP,
    parts: parts,
    layout: layout,
    // The SVG of a service icon: one icon, a combination, or "general" for anything that is not valid.
    svg: function (key, size) {
      const p = parts(key), n = size || 64;
      const body = p && p.length === 2 ? comboBody(p[0], p[1]) : p ? byKey[p[0]].body : null;
      return open(n) + (body || byKey.general.body) + '</svg>';
    },
    // The name for screen readers: "Laptop", "Laptop en Telefoon", or the name of "general".
    label: function (key) {
      const p = parts(key);
      if (!p) return byKey.general.label;
      return p.length === 2 ? fill(TXT.combination, [byKey[p[0]].label, byKey[p[1]].label]) : byKey[p[0]].label;
    }
  };
})();
