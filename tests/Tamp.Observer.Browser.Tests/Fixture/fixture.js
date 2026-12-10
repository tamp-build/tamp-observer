// The fixture page's logic (TOBS-237). Kept out of masking.html so no marker string sits in the page's own DOM as script
// text. Loads the real recorder: /fixture/recorder.js is the committed connector bundle
// (src/Tamp.Observer.Connector.Blazor/wwwroot/Tamp.Observer.Connector.Blazor.lib.module.js), which is the SPA's own
// rrweb recorder and masking (frontend/src/lib/replay) built by `npm run build:connector`.
import { start, stop } from "/fixture/recorder.js";

const params = new URLSearchParams(location.search);
const pause = (ms) => new Promise((resolve) => setTimeout(resolve, ms));

// Drawn, never written: canvas recording is off at every level, so this text must never reach a recording.
const canvas = document.getElementById("canvas").getContext("2d");
canvas.font = "20px sans-serif";
canvas.fillText("QxzCanvasText", 10, 35);

// An open shadow tree, present before the first snapshot: an element's text, text placed directly in the shadow root
// (TOBS-109), an email, an input value and a text attribute.
const shadow = document.getElementById("shadow-host").attachShadow({ mode: "open" });
shadow.innerHTML =
  '<p id="shadow-name">QxzShadowName</p>' +
  '<p id="shadow-email">qxz.shadowemail@example.test</p>' +
  '<input id="shadow-input" value="QxzShadowInput">' +
  '<span id="shadow-title" title="QxzShadowTitle">t</span>';
shadow.appendChild(document.createTextNode(" QxzShadowRootText "));

// A comment directly under the document, outside <html>: it has no parent element, so rrweb masks no change to it.
// Changed to a marker after the first snapshot (mutate).
const rootComment = document.createComment(" fixture root comment ");
document.insertBefore(rootComment, document.documentElement);

window.fixture = {
  /** Start recording the way an embedder does. Resolves once rrweb runs: the session id and the level it applied. */
  async begin() {
    const sessionId = start({
      projectKey: params.get("key"),
      endpoint: "",
      maskingLevel: params.get("level"),
      errors: false,
      // ADR 0011 (PR #208): the host's consent verdict, given up front. Ignored by a recorder that predates consent.
      replayConsent: "preapproved",
    });
    const state = globalThis[Symbol.for("tamp.observer.browser")];
    const level = await state.recording.ready;
    return { sessionId, level };
  },

  /** Change the page after the first snapshot, so every masked kind also goes through rrweb's incremental events. The
   *  steps are spaced out so the recording has a timeline to seek along. Then #fixture-done, which the player check
   *  looks for after seeking, and last #fixture-end, so the check knows the whole recording has landed once it sees it
   *  (and, as the recording's last event, that the player shows it at the end of the track, TOBS-240).
   *  Every level keeps both (ids). */
  async mutate() {
    const dynamic = document.getElementById("dynamic");
    const add = (text) => {
      const p = document.createElement("p");
      p.textContent = text;
      dynamic.appendChild(p);
      return p;
    };

    add("Added QxzDynamicName");
    await pause(400);
    add("Added qxz.dynemail@example.test");
    await pause(400);
    document.getElementById("text-change").firstChild.data = "Status QxzChangedText";
    await pause(400);
    const titled = document.getElementById("attr-title-name");
    titled.setAttribute("title", "qxz.dyntitle@example.test");
    titled.setAttribute("data-state", "QxzDynData");
    await pause(400);
    const scripted = document.getElementById("input-scripted");
    scripted.value = "QxzScriptedValue";
    scripted.dispatchEvent(new Event("input", { bubbles: true }));
    await pause(400);
    shadow.appendChild(document.createTextNode(" QxzDynShadowRoot "));
    shadow.appendChild(document.createTextNode(" qxz.dynshadow@example.test "));
    await pause(400);
    const img = document.createElement("img");
    img.src = "/fixture/img/qxzdynimg.png";
    img.className = "box";
    dynamic.appendChild(img);
    await pause(400);
    console.log("QxzConsoleName qxz.consolemail@example.test");
    await fetch("/fixture/api/qxznetpath?q=QxzNetQueryValue");
    await pause(400);
    // CSS strings through the CSSOM (TOBS-239): a rule inserted into the page's stylesheet, a declaration set on that
    // rule, and a custom property set on an element's inline style (a style attribute change).
    const sheet = document.querySelector("style").sheet;
    const at = sheet.insertRule('#css-content::after { content: " QxzRuleContent"; }', sheet.cssRules.length);
    await pause(400);
    sheet.cssRules[at].style.setProperty("quotes", '"QxzRuleSetContent" "x"');
    await pause(400);
    document.getElementById("css-content").style.setProperty("--note", '"QxzDynInlineContent"');
    await pause(400);
    // Comments after the first snapshot: one added, then changed, and the root comment changed.
    const note = document.createComment(" QxzDynComment ");
    dynamic.appendChild(note);
    await pause(400);
    note.data = " QxzChangedComment ";
    rootComment.data = " QxzRootComment ";
    await pause(400);

    const done = document.createElement("div");
    done.id = "fixture-done";
    dynamic.appendChild(done);
    await pause(500);

    const end = document.createElement("div");
    end.id = "fixture-end";
    dynamic.appendChild(end);
  },

  stop() {
    stop();
  },
};
