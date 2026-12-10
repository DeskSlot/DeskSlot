// One dialog in the style of the app instead of the windows of the browser (confirm; alert; prompt; BE3).
// Used by the admin pages and the user page. Built with DOM elements and textContent only: no HTML from data.
//
// Dialog.ask(o) returns a promise with { button, value }:
//   o.title    the name of the dialog (aria-labelledby)
//   o.text     paragraphs (aria-describedby); o.list: lines shown as a list; o.after: paragraphs after the list;
//   o.warn     paragraphs in the look of a warning
//   o.buttons  [{ id, text, primary, danger, needsInput }] in the order on the screen
//   o.safe     the id of the safe button: the first focus, and what Escape means
//   o.input    { label, value, hint, maxLength, expected, check(value) -> error text or "" } (optional)
//              hint: a line under the label (aria-describedby of the field); maxLength: the most characters
//              expected: the button with needsInput works only when the field is exactly that (after trimming)
//              check: a refusal stays in the dialog, the field gets the focus
//   o.danger   a red border (a final action)
// While the dialog is open the rest of the page cannot be used (showModal), Tab and Shift+Tab go round inside it,
// and on closing the focus goes back to the element that had it.
(function () {
  let seq = 0;
  const el = (tag, cls, text) => {
    const x = document.createElement(tag);
    if (cls) x.className = cls;
    if (text != null) x.textContent = text;
    return x;
  };
  const focusables = d => [...d.querySelectorAll("button, input")].filter(x => !x.disabled && x.offsetParent !== null);

  function ask(o) {
    return new Promise(resolve => {
      const id = "dlg-" + (++seq);
      const opener = document.activeElement;
      const d = el("dialog", "app-dialog" + (o.danger ? " danger" : ""));
      d.id = id;
      d.setAttribute("role", "alertdialog");
      d.setAttribute("aria-modal", "true");
      d.setAttribute("aria-labelledby", id + "-title");
      d.setAttribute("aria-describedby", id + "-text");
      d.appendChild(el("h2", "", o.title)).id = id + "-title";
      const body = el("div", "dialog-text");
      body.id = id + "-text";
      for (const t of o.text || []) body.appendChild(el("p", "", t));
      if (o.list && o.list.length) {
        const ul = el("ul", "dialog-list");
        for (const t of o.list) ul.appendChild(el("li", "", t));
        body.appendChild(ul);
      }
      for (const t of o.after || []) body.appendChild(el("p", "", t));
      for (const t of o.warn || []) body.appendChild(el("p", "warn", t));
      d.appendChild(body);

      let input = null, err = null, hint = null;
      if (o.input) {
        const label = el("label", "", o.input.label);
        label.htmlFor = id + "-input";
        input = el("input");
        input.id = id + "-input";
        input.autocomplete = "off";
        input.spellcheck = false;
        input.value = o.input.value || "";
        if (o.input.maxLength) input.maxLength = o.input.maxLength;
        if (o.input.hint) {
          hint = el("p", "hint", o.input.hint);
          hint.id = id + "-hint";
          input.setAttribute("aria-describedby", hint.id);
        }
        err = el("div", "msg");
        err.id = id + "-err";
        err.setAttribute("role", "alert");
        err.hidden = true;
        d.append(label);
        if (hint) d.append(hint);
        d.append(input, err);
      }

      const row = el("div", "row");
      const buttons = {};
      for (const b of o.buttons) {
        const x = el("button", "btn" + (b.danger ? " danger" : b.primary ? "" : " sec"), b.text);
        x.type = "button";
        x.dataset.dialog = b.id;
        buttons[b.id] = x;
        row.appendChild(x);
      }
      d.appendChild(row);

      const follow = () => {
        if (!input || o.input.expected == null) return;
        const ok = input.value.trim() === o.input.expected;
        for (const b of o.buttons) if (b.needsInput) buttons[b.id].disabled = !ok;
      };
      follow();

      let done = false;
      const finish = button => {
        if (done) return;
        done = true;
        d.close();
        d.remove();
        if (opener && opener.isConnected && typeof opener.focus === "function") opener.focus();
        resolve({ button, value: input ? input.value.trim() : null });
      };
      const choose = bid => {
        if (bid !== o.safe && input && o.input.check) {
          const e = o.input.check(input.value.trim());
          if (e) {
            err.textContent = e; err.hidden = false;
            input.setAttribute("aria-invalid", "true");
            input.setAttribute("aria-describedby", (hint ? hint.id + " " : "") + err.id);
            input.focus();
            return;
          }
        }
        finish(bid);
      };

      row.addEventListener("click", e => {
        const b = e.target.closest("[data-dialog]");
        if (b && !b.disabled) choose(b.dataset.dialog);
      });
      if (input) {
        input.addEventListener("input", () => {
          follow();
          if (err.hidden) return;
          err.hidden = true;
          input.removeAttribute("aria-invalid");
          if (hint) input.setAttribute("aria-describedby", hint.id); else input.removeAttribute("aria-describedby");
        });
        // Enter in the field: the first button that is not the safe one (as OK in the window of the browser).
        input.addEventListener("keydown", e => {
          if (e.key !== "Enter") return;
          e.preventDefault();
          const b = o.buttons.find(x => x.id !== o.safe);
          if (b && !buttons[b.id].disabled) choose(b.id);
        });
      }
      // Escape = the safe choice. Nothing else on the page sees the key (it would otherwise close a panel).
      d.addEventListener("cancel", e => { e.preventDefault(); finish(o.safe); });
      d.addEventListener("keydown", e => {
        if (e.key === "Escape") { e.preventDefault(); e.stopPropagation(); finish(o.safe); return; }
        if (e.key !== "Tab") return;
        const all = focusables(d);
        if (!all.length) return;
        const i = all.indexOf(document.activeElement);
        const next = e.shiftKey ? (i <= 0 ? all.length - 1 : i - 1) : (i === all.length - 1 ? 0 : i + 1);
        e.preventDefault();
        all[next].focus();
      });
      // Clicks and keys inside the dialog do not reach the handlers of the page.
      d.addEventListener("click", e => e.stopPropagation());
      d.addEventListener("input", e => e.stopPropagation());

      document.body.appendChild(d);
      d.showModal();
      (input || buttons[o.safe] || focusables(d)[0]).focus();
    });
  }

  window.Dialog = { ask };
})();
