// @ts-check
// slow-browser-notice.js: tells a visitor when the browser runs WebAssembly slowly, or not at all.
//
// A browser's security setting can switch its WebAssembly compiler off (Edge's "Enhance your security on the web",
// whose Balanced level applies to sites you rarely visit). .NET then runs in an interpreter, ten to twenty times
// slower, and no page can switch the compiler back on. So the page says so, with what to change.
//
// No browser says whether its compiler is on. The host therefore judges by work it does anyway, set against what this
// computer should take, which referenceSortMs measures (BrowserSpeedCheck.cs does the arithmetic). Nothing else runs to
// find out.
//
// Two ways in:
// - BrowserSpeedCheck imports it, after the work it judges.
// - index.html loads it with <script type="module" src="_content/SharpAstro.WebGl/slow-browser-notice.js"></script>.
//   .NET cannot start in a browser with no WebAssembly, so only the page itself can say that. A host without the tag
//   loses that message and nothing else.

const NOTICE_ID = "slow-browser-notice";
const isEdge = / Edg\//.test(navigator.userAgent);
const site = location.host || "this site";
const edgeException =
  `add ${site} under Settings, Privacy, search, and services, Security, Exceptions, then reload.`;

// A fixed surface, so nothing on the page moves when it appears or goes. :where() keeps the specificity at zero: any
// rule of the host's own wins, and the variables recolour it without one.
const STYLE = `
:where(.slow-browser-notice) {
  position: fixed; right: 16px; bottom: 40px; z-index: 20; box-sizing: border-box;
  width: min(36rem, calc(100% - 32px));
  display: flex; align-items: flex-start; gap: 10px; padding: 10px 8px 10px 14px;
  border: 1px solid var(--slow-browser-notice-border, #3a4148); border-radius: 8px;
  background: var(--slow-browser-notice-background, #202428); color: var(--slow-browser-notice-text, #e6e9ec);
  box-shadow: 0 4px 16px rgba(0, 0, 0, .5); font-size: .9rem; line-height: 1.45;
}
:where(.slow-browser-notice[hidden]) { display: none; }
:where(.slow-browser-notice-mark) { flex: none; }
:where(.slow-browser-notice-text) { flex: 1; min-width: 0; overflow-wrap: anywhere; }
:where(.slow-browser-notice-dismiss) {
  flex: none; width: 28px; height: 28px; border: none; border-radius: 4px; background: transparent;
  color: var(--slow-browser-notice-dim, #a3abb3); font-size: .95rem; cursor: pointer;
}
:where(.slow-browser-notice-dismiss:hover) { background: var(--slow-browser-notice-border, #3a4148); }
`;

/**
 * Shows the notice, building it the first time.
 * @param {string} what
 * @param {string | null} storageKey - where a dismissal is remembered; null for a notice that cannot be dismissed.
 */
function say(what, storageKey) {
  let notice = document.getElementById(NOTICE_ID);
  if (!notice) {
    const style = document.createElement("style");
    style.textContent = STYLE;
    document.head.append(style);

    notice = document.createElement("div");
    notice.id = NOTICE_ID;
    notice.className = "slow-browser-notice";
    notice.setAttribute("role", "status");

    const mark = document.createElement("span");
    mark.className = "slow-browser-notice-mark";
    mark.setAttribute("aria-hidden", "true");
    mark.textContent = "\u26A0";

    const text = document.createElement("span");
    text.className = "slow-browser-notice-text";

    const dismiss = document.createElement("button");
    dismiss.type = "button";
    dismiss.className = "slow-browser-notice-dismiss";
    dismiss.title = "Dismiss";
    dismiss.setAttribute("aria-label", "Dismiss");
    dismiss.textContent = "\u2715";

    notice.append(mark, text, dismiss);
    document.body.append(notice);
  }

  const shown = notice;
  const text = /** @type {HTMLElement} */ (shown.querySelector(".slow-browser-notice-text"));
  const dismiss = /** @type {HTMLButtonElement} */ (shown.querySelector(".slow-browser-notice-dismiss"));
  text.textContent = what;
  dismiss.hidden = storageKey === null;
  dismiss.onclick = () => {
    shown.hidden = true;
    if (storageKey === null) return;
    try { localStorage.setItem(storageKey, "dismissed"); } catch { /* storage blocked: it comes back next visit */ }
  };
  shown.hidden = false;
}

/**
 * This computer's own speed: how long one sort of 4096 numbers takes, in milliseconds. The sort is a builtin the browser
 * was itself compiled with, so it takes the same time with the WebAssembly compiler on or off. A reading of 1 ms or more
 * is a stall (a garbage collection, another tab) and is taken again, up to three times. The least counts, because a
 * stall only lengthens a reading, and a lengthened one would make slow work look as expected.
 * @returns {number}
 */
export function referenceSortMs() {
  const source = new Float64Array(crypto.getRandomValues(new Uint32Array(4096)));
  const work = new Float64Array(source.length);
  let least = Infinity;
  for (let i = 0; i < 3 && least >= 1; i++) {
    const start = performance.now();
    work.set(source);
    work.sort();
    least = Math.min(least, performance.now() - start);
  }
  return least;
}

/**
 * Tells an Edge visitor that the compiler is off and what to change. Another browser is told nothing, since the setting
 * named is Edge's, and neither is a visitor who has dismissed the notice before.
 * @param {string} what - what was slow, as the start of a sentence: "The engine took 2.1 s over its move".
 * @param {number} times - how many times longer that was than this computer should take.
 * @param {string} storageKey - the localStorage key a dismissal is kept under.
 * @returns {boolean} whether the notice is shown.
 */
export function showSlowNotice(what, times, storageKey) {
  if (!isEdge) return false;
  let dismissed = false;
  try { dismissed = localStorage.getItem(storageKey) === "dismissed"; } catch { /* storage blocked: show it */ }
  if (dismissed) return false;
  say(`${what}, about ${Math.round(times)} times what this computer should take, so Edge is running the site with its `
    + `WebAssembly compiler switched off. It does that while "Enhance your security on the web" applies to a site: `
    + edgeException, storageKey);
  return true;
}

if (typeof WebAssembly !== "object") {
  // For the host's own CSS: whatever says "loading" will never be replaced. No dismissing this one: with the app not
  // running, there is nothing behind it.
  document.documentElement.setAttribute("data-no-webassembly", "");
  say("This browser has WebAssembly switched off, so the site cannot run. A browser security setting usually does that: "
    + (isEdge
      ? `in Edge, "Enhance your security on the web"; ${edgeException}`
      : `allow ${site} in it and reload.`), null);
}
