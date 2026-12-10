var xo = Object.defineProperty, Ro = (e, t, n) => t in e ? xo(e, t, { enumerable: !0, configurable: !0, writable: !0, value: n }) : e[t] = n, A = (e, t, n) => Ro(e, typeof t != "symbol" ? t + "" : t, n), On, Eo = Object.defineProperty, Oo = (e, t, n) => t in e ? Eo(e, t, { enumerable: !0, configurable: !0, writable: !0, value: n }) : e[t] = n, Mn = (e, t, n) => Oo(e, typeof t != "symbol" ? t + "" : t, n), Z = /* @__PURE__ */ ((e) => (e[e.Document = 0] = "Document", e[e.DocumentType = 1] = "DocumentType", e[e.Element = 2] = "Element", e[e.Text = 3] = "Text", e[e.CDATA = 4] = "CDATA", e[e.Comment = 5] = "Comment", e))(Z || {});
const In = {
  Node: [
    "childNodes",
    "parentNode",
    "parentElement",
    "textContent",
    "ownerDocument",
    "firstChild",
    "lastChild",
    "nextSibling",
    "previousSibling"
  ],
  ShadowRoot: ["host", "styleSheets"],
  Element: ["shadowRoot", "querySelector", "querySelectorAll"],
  MutationObserver: []
}, An = {
  Node: ["contains", "getRootNode"],
  ShadowRoot: ["getSelection"],
  Element: [],
  MutationObserver: ["constructor"]
}, Ke = {}, di = {}, Mo = () => !!globalThis.Zone;
function tn(e) {
  if (Ke[e])
    return Ke[e];
  const t = globalThis[e], n = t.prototype, s = e in In ? In[e] : void 0, r = !!(s && // @ts-expect-error 2345
  s.every(
    (d) => {
      var l, p;
      return !!((p = (l = Object.getOwnPropertyDescriptor(n, d)) == null ? void 0 : l.get) != null && p.toString().includes("[native code]"));
    }
  )), o = e in An ? An[e] : void 0, c = !!(o && o.every(
    // @ts-expect-error 2345
    (d) => {
      var l;
      return typeof n[d] == "function" && ((l = n[d]) == null ? void 0 : l.toString().includes("[native code]"));
    }
  ));
  if (r && c && !Mo())
    return Ke[e] = t.prototype, t.prototype;
  try {
    const d = document.createElement("iframe");
    d.style.display = "none", document.body.appendChild(d);
    const l = d.contentWindow;
    if (!l) return t.prototype;
    const p = l[e].prototype;
    if (!p)
      return d.remove(), n;
    const i = navigator.userAgent;
    return i.includes("Safari") && !i.includes("Chrome") ? (d.classList.add("rr-block"), d.setAttribute("__rrwebUntaintedMutationObserver", ""), di[e] = () => d.remove()) : d.remove(), Ke[e] = p;
  } catch {
    return n;
  }
}
const Pt = {};
function ue(e, t, n) {
  var s, r;
  const o = (s = Pt[e]) == null ? void 0 : s[n];
  if (o) return o.call(t);
  const c = tn(e), d = (r = Object.getOwnPropertyDescriptor(
    c,
    n
  )) == null ? void 0 : r.get;
  return d ? ((Pt[e] || (Pt[e] = {}))[n] = d, d.call(t)) : t[n];
}
const Dt = {};
function pi(e, t, n) {
  const s = `${e}.${String(n)}`;
  if (Dt[s])
    return Dt[s].bind(
      t
    );
  const o = tn(e)[n];
  return typeof o != "function" ? t[n] : (Dt[s] = o, o.bind(t));
}
function Io(e) {
  return ue("Node", e, "ownerDocument");
}
function Ao(e) {
  return ue("Node", e, "childNodes");
}
function ko(e) {
  return ue("Node", e, "parentNode");
}
function No(e) {
  return ue("Node", e, "parentElement");
}
function Lo(e) {
  return ue("Node", e, "textContent");
}
function To(e) {
  return ue("Node", e, "firstChild");
}
function _o(e) {
  return ue("Node", e, "lastChild");
}
function Po(e) {
  return ue("Node", e, "nextSibling");
}
function Do(e) {
  return ue("Node", e, "previousSibling");
}
function Uo(e, t) {
  return pi("Node", e, "contains")(t);
}
function $o(e) {
  return pi("Node", e, "getRootNode")();
}
function Fo(e) {
  return !e || !("host" in e) ? null : ue("ShadowRoot", e, "host");
}
function Bo(e) {
  return e.styleSheets;
}
function zo(e) {
  return !e || !("shadowRoot" in e) ? null : ue("Element", e, "shadowRoot");
}
function Wo(e, t) {
  return ue("Element", e, "querySelector")(t);
}
function jo(e, t) {
  return ue("Element", e, "querySelectorAll")(t);
}
function qo() {
  return [
    tn("MutationObserver").constructor,
    di.MutationObserver ?? (() => {
    })
  ];
}
let mi = Date.now;
/* @__PURE__ */ /[1-9][0-9]{12}/.test(Date.now().toString()) || (mi = () => (/* @__PURE__ */ new Date()).getTime());
function Ho(e, t, n) {
  try {
    if (!(t in e))
      return () => {
      };
    const s = e[t], r = n(s);
    return typeof r == "function" && (r.prototype = r.prototype || {}, Object.defineProperties(r, {
      __rrweb_original__: {
        enumerable: !1,
        value: s
      }
    })), e[t] = r, () => {
      e[t] = s;
    };
  } catch {
    return () => {
    };
  }
}
const ee = {
  ownerDocument: Io,
  childNodes: Ao,
  parentNode: ko,
  parentElement: No,
  textContent: Lo,
  firstChild: To,
  lastChild: _o,
  nextSibling: Po,
  previousSibling: Do,
  contains: Uo,
  getRootNode: $o,
  host: Fo,
  styleSheets: Bo,
  shadowRoot: zo,
  querySelector: Wo,
  querySelectorAll: jo,
  nowTimestamp: mi,
  mutationObserverCtor: qo,
  patch: Ho
};
function gi(e) {
  return e.nodeType === e.ELEMENT_NODE;
}
function Be(e) {
  const t = (
    // anchor and textarea elements also have a `host` property
    // but only shadow roots have a `mode` property
    e && "host" in e && "mode" in e && ee.host(e) || null
  );
  return !!(t && "shadowRoot" in t && ee.shadowRoot(t) === e);
}
function ze(e) {
  return Object.prototype.toString.call(e) === "[object ShadowRoot]";
}
function Go(e) {
  return e.includes(" background-clip: text;") && !e.includes(" -webkit-background-clip: text;") && (e = e.replace(
    /\sbackground-clip:\s*text;/g,
    " -webkit-background-clip: text; background-clip: text;"
  )), e;
}
function Vo(e) {
  const { cssText: t } = e;
  if (t.split('"').length < 3) return t;
  const n = ["@import", `url(${JSON.stringify(e.href)})`];
  return e.layerName === "" ? n.push("layer") : e.layerName && n.push(`layer(${e.layerName})`), e.supportsText && n.push(`supports(${e.supportsText})`), e.media.length && n.push(e.media.mediaText), n.join(" ") + ";";
}
function qr(e) {
  try {
    const t = e.rules || e.cssRules;
    if (!t)
      return null;
    let n = e.href;
    !n && e.ownerNode && (n = e.ownerNode.baseURI);
    const s = Array.from(
      t,
      (r) => yi(r, n)
    ).join("");
    return Go(s);
  } catch {
    return null;
  }
}
function yi(e, t) {
  if (Yo(e)) {
    let n;
    try {
      n = // for same-origin stylesheets,
      // we can access the imported stylesheet rules directly
      qr(e.styleSheet) || // work around browser issues with the raw string `@import url(...)` statement
      Vo(e);
    } catch {
      n = e.cssText;
    }
    return e.styleSheet.href ? ht(n, e.styleSheet.href) : n;
  } else {
    let n = e.cssText;
    return Ko(e) && e.selectorText.includes(":") && (n = Jo(n)), t ? ht(n, t) : n;
  }
}
function Jo(e) {
  const t = /(\[(?:[\w-]+)[^\\])(:(?:[\w-]+)\])/gm;
  return e.replace(t, "$1\\$2");
}
function Yo(e) {
  return "styleSheet" in e;
}
function Ko(e) {
  return "selectorText" in e;
}
class wi {
  constructor() {
    Mn(this, "idNodeMap", /* @__PURE__ */ new Map()), Mn(this, "nodeMetaMap", /* @__PURE__ */ new WeakMap());
  }
  getId(t) {
    var n;
    return t ? ((n = this.getMeta(t)) == null ? void 0 : n.id) ?? -1 : -1;
  }
  getNode(t) {
    return this.idNodeMap.get(t) || null;
  }
  getIds() {
    return Array.from(this.idNodeMap.keys());
  }
  getMeta(t) {
    return this.nodeMetaMap.get(t) || null;
  }
  // removes the node from idNodeMap
  // doesn't remove the node from nodeMetaMap
  removeNodeFromMap(t) {
    const n = this.getId(t);
    this.idNodeMap.delete(n), t.childNodes && t.childNodes.forEach(
      (s) => this.removeNodeFromMap(s)
    );
  }
  has(t) {
    return this.idNodeMap.has(t);
  }
  hasNode(t) {
    return this.nodeMetaMap.has(t);
  }
  add(t, n) {
    const s = n.id;
    this.idNodeMap.set(s, t), this.nodeMetaMap.set(t, n);
  }
  replace(t, n) {
    const s = this.getNode(t);
    if (s) {
      const r = this.nodeMetaMap.get(s);
      r && this.nodeMetaMap.set(n, r);
    }
    this.idNodeMap.set(t, n);
  }
  reset() {
    this.idNodeMap = /* @__PURE__ */ new Map(), this.nodeMetaMap = /* @__PURE__ */ new WeakMap();
  }
}
function Xo() {
  return new wi();
}
function ct({
  element: e,
  maskInputOptions: t,
  tagName: n,
  type: s,
  value: r,
  maskInputFn: o
}) {
  let c = r || "";
  const d = s && xe(s);
  return (t[n.toLowerCase()] || d && t[d]) && (o ? c = o(c, e) : c = "*".repeat(c.length)), c;
}
function xe(e) {
  return e.toLowerCase();
}
const kn = "__rrweb_original__";
function Qo(e) {
  const t = e.getContext("2d");
  if (!t) return !0;
  const n = 50;
  for (let s = 0; s < e.width; s += n)
    for (let r = 0; r < e.height; r += n) {
      const o = t.getImageData, c = kn in o ? o[kn] : o;
      if (new Uint32Array(
        // eslint-disable-next-line @typescript-eslint/no-unsafe-argument, @typescript-eslint/no-unsafe-member-access
        c.call(
          t,
          s,
          r,
          Math.min(n, e.width - s),
          Math.min(n, e.height - r)
        ).data.buffer
      ).some((l) => l !== 0)) return !1;
    }
  return !0;
}
function ft(e) {
  const t = e.type;
  return e.hasAttribute("data-rr-is-password") ? "password" : t ? (
    // eslint-disable-next-line @typescript-eslint/no-unnecessary-type-assertion
    xe(t)
  ) : null;
}
function bi(e, t) {
  let n;
  try {
    n = new URL(e, t ?? window.location.href);
  } catch {
    return null;
  }
  const s = /\.([0-9a-z]+)(?:$)/i, r = n.pathname.match(s);
  return r?.[1] ?? null;
}
function Zo(e) {
  let t = "";
  return e.indexOf("//") > -1 ? t = e.split("/").slice(0, 3).join("/") : t = e.split("/")[0], t = t.split("?")[0], t;
}
const ea = /url\((?:(')([^']*)'|(")(.*?)"|([^)]*))\)/gm, ta = /^(?:[a-z+]+:)?\/\//i, ra = /^www\..*/i, na = /^(data:)([^,]*),(.*)/i;
function ht(e, t) {
  return (e || "").replace(
    ea,
    (n, s, r, o, c, d) => {
      const l = r || c || d, p = s || o || "";
      if (!l)
        return n;
      if (ta.test(l) || ra.test(l))
        return `url(${p}${l}${p})`;
      if (na.test(l))
        return `url(${p}${l}${p})`;
      if (l[0] === "/")
        return `url(${p}${Zo(t) + l}${p})`;
      const i = l.split("#")[0], h = l.substring(i.length), u = t.split("#")[0].split("/"), a = i.split("/");
      u.pop();
      for (const m of a)
        m !== "." && (m === ".." ? u.pop() : u.push(m));
      return `url(${p}${u.join("/")}${h}${p})`;
    }
  );
}
const Si = "(?:/\\*[^*]*\\*/)|[\\s;]", sa = new RegExp(`${Si}|\\b(0)px?`, "g"), ia = new RegExp(Si, "g");
function Xe(e, t = !1) {
  return t ? e.replace(ia, "") : e.replace(sa, "$1");
}
function oa(e, t, n = !1) {
  const s = Array.from(t.childNodes), r = [];
  let o = 0;
  if (s.length > 1 && e && typeof e == "string") {
    let c = Xe(e, n);
    const d = c.length / e.length;
    for (let l = 1; l < s.length; l++)
      if (s[l].textContent && typeof s[l].textContent == "string") {
        const p = Xe(
          s[l].textContent,
          n
        ), i = 100;
        let h = 3;
        for (; h < p.length && // keep consuming css identifiers (to get a decent chunk more quickly)
        (p[h].match(/[a-zA-Z0-9]/) || // substring needs to be unique to this section
        p.indexOf(p.substring(0, h), 1) !== -1); h++)
          ;
        for (; h < p.length; h++) {
          let u = p.substring(0, h), a = c.split(u), m = -1;
          if (a.length === 2)
            m = a[0].length;
          else if (a.length > 2 && a[0] === "" && s[l - 1].textContent !== "")
            m = c.indexOf(u, 1);
          else if (a.length === 1) {
            if (u = u.substring(
              0,
              u.length - 1
            ), a = c.split(u), a.length <= 1)
              return r.push(e), r;
            h = i + 1;
          } else h === p.length - 1 && (m = c.indexOf(u));
          if (a.length >= 2 && h > i) {
            const f = s[l - 1].textContent;
            if (f && typeof f == "string") {
              const g = Xe(f).length;
              m = c.indexOf(u, g);
            }
            m === -1 && (m = a[0].length);
          }
          if (m !== -1) {
            let f = Math.floor(m / d);
            for (; f > 0 && f < e.length; ) {
              if (o += 1, o > 50 * s.length)
                return r.push(e), r;
              const g = Xe(
                e.substring(0, f),
                n
              );
              if (g.length === m) {
                r.push(e.substring(0, f)), e = e.substring(f), c = c.substring(m);
                break;
              } else g.length < m ? f += Math.max(
                1,
                Math.floor((m - g.length) / d)
              ) : f -= Math.max(
                1,
                Math.floor((g.length - m) * d)
              );
            }
            break;
          }
        }
      }
  }
  return r.push(e), r;
}
function aa(e, t) {
  return oa(e, t).join("/* rr_split */");
}
let la = 1;
const ua = new RegExp("[^a-z0-9-_:]"), dt = -2;
function vi() {
  return la++;
}
function ca(e) {
  if (e instanceof HTMLFormElement)
    return "form";
  const t = xe(e.tagName);
  return ua.test(t) ? "div" : t;
}
let Ne, Nn;
const fa = /^[^ \t\n\r\u000c]+/, ha = /^[, \t\n\r\u000c]+/;
function da(e, t) {
  if (t.trim() === "")
    return t;
  let n = 0;
  function s(o) {
    let c;
    const d = o.exec(t.substring(n));
    return d ? (c = d[0], n += c.length, c) : "";
  }
  const r = [];
  for (; s(ha), !(n >= t.length); ) {
    let o = s(fa);
    if (o.slice(-1) === ",")
      o = Pe(e, o.substring(0, o.length - 1)), r.push(o);
    else {
      let c = "";
      o = Pe(e, o);
      let d = !1;
      for (; ; ) {
        const l = t.charAt(n);
        if (l === "") {
          r.push((o + c).trim());
          break;
        } else if (d)
          l === ")" && (d = !1);
        else if (l === ",") {
          n += 1, r.push((o + c).trim());
          break;
        } else l === "(" && (d = !0);
        c += l, n += 1;
      }
    }
  }
  return r.join(", ");
}
const Ln = /* @__PURE__ */ new WeakMap();
function Pe(e, t) {
  return !t || t.trim() === "" ? t : rn(e, t);
}
function pa(e) {
  return !!(e.tagName === "svg" || e.ownerSVGElement);
}
function rn(e, t) {
  let n = Ln.get(e);
  if (n || (n = e.createElement("a"), Ln.set(e, n)), !t)
    t = "";
  else if (t.startsWith("blob:") || t.startsWith("data:"))
    return t;
  return n.setAttribute("href", t), n.href;
}
function Ci(e, t, n, s) {
  return s && (n === "src" || n === "href" && !(t === "use" && s[0] === "#") || n === "xlink:href" && s[0] !== "#" || n === "background" && ["table", "td", "th"].includes(t) ? Pe(e, s) : n === "srcset" ? da(e, s) : n === "style" ? ht(s, rn(e)) : t === "object" && n === "data" ? Pe(e, s) : s);
}
function xi(e, t, n) {
  return ["video", "audio"].includes(e) && xe(t) === "autoplay";
}
function ma(e, t, n) {
  try {
    if (typeof t == "string") {
      if (e.classList.contains(t))
        return !0;
    } else
      for (let s = e.classList.length; s--; ) {
        const r = e.classList[s];
        if (t.test(r))
          return !0;
      }
    if (n)
      return e.matches(n);
  } catch {
  }
  return !1;
}
function pt(e, t, n) {
  if (!e) return !1;
  if (e.nodeType !== e.ELEMENT_NODE)
    return n ? pt(ee.parentNode(e), t, n) : !1;
  for (let s = e.classList.length; s--; ) {
    const r = e.classList[s];
    if (t.test(r))
      return !0;
  }
  return n ? pt(ee.parentNode(e), t, n) : !1;
}
function Ri(e, t, n, s) {
  let r;
  if (gi(e)) {
    if (r = e, !ee.childNodes(r).length)
      return !1;
  } else {
    if (ee.parentElement(e) === null)
      return !1;
    r = ee.parentElement(e);
  }
  try {
    if (typeof t == "string") {
      if (s) {
        if (r.closest(`.${t}`)) return !0;
      } else if (r.classList.contains(t)) return !0;
    } else if (pt(r, t, s)) return !0;
    if (n) {
      if (s) {
        if (r.closest(n)) return !0;
      } else if (r.matches(n)) return !0;
    }
  } catch {
  }
  return !1;
}
function ga(e, t, n) {
  const s = e.contentWindow;
  if (!s)
    return;
  let r = !1, o;
  try {
    o = s.document.readyState;
  } catch {
    return;
  }
  if (o !== "complete") {
    const d = setTimeout(() => {
      r || (t(), r = !0);
    }, n);
    e.addEventListener("load", () => {
      clearTimeout(d), r = !0, t();
    });
    return;
  }
  const c = "about:blank";
  if (s.location.href !== c || e.src === c || e.src === "")
    return setTimeout(t, 0), e.addEventListener("load", t);
  e.addEventListener("load", t);
}
function ya(e, t, n) {
  let s = !1, r;
  try {
    r = e.sheet;
  } catch {
    return;
  }
  if (r) return;
  const o = setTimeout(() => {
    s || (t(), s = !0);
  }, n);
  e.addEventListener("load", () => {
    clearTimeout(o), s = !0, t();
  });
}
function wa(e, t) {
  const {
    doc: n,
    mirror: s,
    blockClass: r,
    blockSelector: o,
    needsMask: c,
    inlineStylesheet: d,
    maskInputOptions: l = {},
    maskTextFn: p,
    maskInputFn: i,
    dataURLOptions: h = {},
    inlineImages: u,
    recordCanvas: a,
    keepIframeSrcFn: m,
    newlyAddedElement: f = !1,
    cssCaptured: g = !1
  } = t, v = ba(n, s);
  switch (e.nodeType) {
    case e.DOCUMENT_NODE:
      return e.compatMode !== "CSS1Compat" ? {
        type: Z.Document,
        childNodes: [],
        compatMode: e.compatMode
        // probably "BackCompat"
      } : {
        type: Z.Document,
        childNodes: []
      };
    case e.DOCUMENT_TYPE_NODE:
      return {
        type: Z.DocumentType,
        name: e.name,
        publicId: e.publicId,
        systemId: e.systemId,
        rootId: v
      };
    case e.ELEMENT_NODE:
      return va(e, {
        doc: n,
        blockClass: r,
        blockSelector: o,
        inlineStylesheet: d,
        maskInputOptions: l,
        maskInputFn: i,
        dataURLOptions: h,
        inlineImages: u,
        recordCanvas: a,
        keepIframeSrcFn: m,
        newlyAddedElement: f,
        rootId: v
      });
    case e.TEXT_NODE:
      return Sa(e, {
        doc: n,
        needsMask: c,
        maskTextFn: p,
        rootId: v,
        cssCaptured: g
      });
    case e.CDATA_SECTION_NODE:
      return {
        type: Z.CDATA,
        textContent: "",
        rootId: v
      };
    case e.COMMENT_NODE:
      return {
        type: Z.Comment,
        textContent: ee.textContent(e) || "",
        rootId: v
      };
    default:
      return !1;
  }
}
function ba(e, t) {
  if (!t.hasNode(e)) return;
  const n = t.getId(e);
  return n === 1 ? void 0 : n;
}
function Sa(e, t) {
  const { needsMask: n, maskTextFn: s, rootId: r, cssCaptured: o } = t, c = ee.parentNode(e), d = c && c.tagName;
  let l = "";
  const p = d === "STYLE" ? !0 : void 0, i = d === "SCRIPT" ? !0 : void 0;
  return i ? l = "SCRIPT_PLACEHOLDER" : o || (l = ee.textContent(e), p && l && (l = ht(l, rn(t.doc)))), !p && !i && l && n && (l = s ? s(l, ee.parentElement(e)) : l.replace(/[\S]/g, "*")), {
    type: Z.Text,
    textContent: l || "",
    rootId: r
  };
}
function va(e, t) {
  const {
    doc: n,
    blockClass: s,
    blockSelector: r,
    inlineStylesheet: o,
    maskInputOptions: c = {},
    maskInputFn: d,
    dataURLOptions: l = {},
    inlineImages: p,
    recordCanvas: i,
    keepIframeSrcFn: h,
    newlyAddedElement: u = !1,
    rootId: a
  } = t, m = ma(e, s, r), f = ca(e);
  let g = {};
  const v = e.attributes.length;
  for (let S = 0; S < v; S++) {
    const x = e.attributes[S];
    xi(f, x.name, x.value) || (g[x.name] = Ci(
      n,
      f,
      xe(x.name),
      x.value
    ));
  }
  if (f === "link" && o) {
    const S = Array.from(n.styleSheets).find((w) => w.href === e.href);
    let x = null;
    S && (x = qr(S)), x && (delete g.rel, delete g.href, g._cssText = x);
  }
  if (f === "style" && e.sheet) {
    let S = qr(
      e.sheet
    );
    S && (e.childNodes.length > 1 && (S = aa(S, e)), g._cssText = S);
  }
  if (["input", "textarea", "select"].includes(f)) {
    const S = e.value, x = e.checked;
    g.type !== "radio" && g.type !== "checkbox" && g.type !== "submit" && g.type !== "button" && S ? g.value = ct({
      element: e,
      type: ft(e),
      tagName: f,
      value: S,
      maskInputOptions: c,
      maskInputFn: d
    }) : x && (g.checked = x);
  }
  if (f === "option" && (e.selected && !c.select ? g.selected = !0 : delete g.selected), f === "dialog" && e.open && (g.rr_open_mode = e.matches("dialog:modal") ? "modal" : "non-modal"), f === "canvas" && i) {
    if (e.__context === "2d")
      Qo(e) || (g.rr_dataURL = e.toDataURL(
        l.type,
        l.quality
      ));
    else if (!("__context" in e)) {
      const S = e.toDataURL(
        l.type,
        l.quality
      ), x = n.createElement("canvas");
      x.width = e.width, x.height = e.height;
      const w = x.toDataURL(
        l.type,
        l.quality
      );
      S !== w && (g.rr_dataURL = S);
    }
  }
  if (f === "img" && p) {
    Ne || (Ne = n.createElement("canvas"), Nn = Ne.getContext("2d"));
    const S = e, x = S.currentSrc || S.getAttribute("src") || "<unknown-src>", w = S.crossOrigin, y = () => {
      S.removeEventListener("load", y);
      try {
        Ne.width = S.naturalWidth, Ne.height = S.naturalHeight, Nn.drawImage(S, 0, 0), g.rr_dataURL = Ne.toDataURL(
          l.type,
          l.quality
        );
      } catch (C) {
        if (S.crossOrigin !== "anonymous") {
          S.crossOrigin = "anonymous", S.complete && S.naturalWidth !== 0 ? y() : S.addEventListener("load", y);
          return;
        } else
          console.warn(
            `Cannot inline img src=${x}! Error: ${C}`
          );
      }
      S.crossOrigin === "anonymous" && (w ? g.crossOrigin = w : S.removeAttribute("crossorigin"));
    };
    S.complete && S.naturalWidth !== 0 ? y() : S.addEventListener("load", y);
  }
  if (["audio", "video"].includes(f)) {
    const S = g;
    S.rr_mediaState = e.paused ? "paused" : "played", S.rr_mediaCurrentTime = e.currentTime, S.rr_mediaPlaybackRate = e.playbackRate, S.rr_mediaMuted = e.muted, S.rr_mediaLoop = e.loop, S.rr_mediaVolume = e.volume;
  }
  if (u || (e.scrollLeft && (g.rr_scrollLeft = e.scrollLeft), e.scrollTop && (g.rr_scrollTop = e.scrollTop)), m) {
    const { width: S, height: x } = e.getBoundingClientRect();
    g = {
      class: g.class,
      rr_width: `${S}px`,
      rr_height: `${x}px`
    };
  }
  f === "iframe" && !h(g.src) && (e.contentDocument || (g.rr_src = g.src), delete g.src);
  let b;
  try {
    customElements.get(f) && (b = !0);
  } catch {
  }
  return {
    type: Z.Element,
    tagName: f,
    attributes: g,
    childNodes: [],
    isSVG: pa(e) || void 0,
    needBlock: m,
    rootId: a,
    isCustom: b
  };
}
function H(e) {
  return e == null ? "" : e.toLowerCase();
}
function Ei(e) {
  return e === !0 || e === "all" ? {
    script: !0,
    comment: !0,
    headFavicon: !0,
    headWhitespace: !0,
    headMetaSocial: !0,
    headMetaRobots: !0,
    headMetaHttpEquiv: !0,
    headMetaVerification: !0,
    // the following are off for slimDOMOptions === true,
    // as they destroy some (hidden) info:
    headMetaAuthorship: e === "all",
    headMetaDescKeywords: e === "all",
    headTitleMutations: e === "all"
  } : e || {};
}
function Ca(e, t) {
  if (t.comment && e.type === Z.Comment)
    return !0;
  if (e.type === Z.Element) {
    if (t.script && // script tag
    (e.tagName === "script" || // (module)preload link
    e.tagName === "link" && (e.attributes.rel === "preload" && e.attributes.as === "script" || e.attributes.rel === "modulepreload") || // prefetch link
    e.tagName === "link" && e.attributes.rel === "prefetch" && typeof e.attributes.href == "string" && bi(e.attributes.href) === "js"))
      return !0;
    if (t.headFavicon && (e.tagName === "link" && e.attributes.rel === "shortcut icon" || e.tagName === "meta" && (H(e.attributes.name).match(
      /^msapplication-tile(image|color)$/
    ) || H(e.attributes.name) === "application-name" || H(e.attributes.rel) === "icon" || H(e.attributes.rel) === "apple-touch-icon" || H(e.attributes.rel) === "shortcut icon")))
      return !0;
    if (e.tagName === "meta") {
      if (t.headMetaDescKeywords && H(e.attributes.name).match(/^description|keywords$/))
        return !0;
      if (t.headMetaSocial && (H(e.attributes.property).match(/^(og|twitter|fb):/) || // og = opengraph (facebook)
      H(e.attributes.name).match(/^(og|twitter):/) || H(e.attributes.name) === "pinterest"))
        return !0;
      if (t.headMetaRobots && (H(e.attributes.name) === "robots" || H(e.attributes.name) === "googlebot" || H(e.attributes.name) === "bingbot"))
        return !0;
      if (t.headMetaHttpEquiv && e.attributes["http-equiv"] !== void 0)
        return !0;
      if (t.headMetaAuthorship && (H(e.attributes.name) === "author" || H(e.attributes.name) === "generator" || H(e.attributes.name) === "framework" || H(e.attributes.name) === "publisher" || H(e.attributes.name) === "progid" || H(e.attributes.property).match(/^article:/) || H(e.attributes.property).match(/^product:/)))
        return !0;
      if (t.headMetaVerification && (H(e.attributes.name) === "google-site-verification" || H(e.attributes.name) === "yandex-verification" || H(e.attributes.name) === "csrf-token" || H(e.attributes.name) === "p:domain_verify" || H(e.attributes.name) === "verify-v1" || H(e.attributes.name) === "verification" || H(e.attributes.name) === "shopify-checkout-api-token"))
        return !0;
    }
  }
  return !1;
}
function De(e, t) {
  const {
    doc: n,
    mirror: s,
    blockClass: r,
    blockSelector: o,
    maskTextClass: c,
    maskTextSelector: d,
    skipChild: l = !1,
    inlineStylesheet: p = !0,
    maskInputOptions: i = {},
    maskTextFn: h,
    maskInputFn: u,
    slimDOMOptions: a,
    dataURLOptions: m = {},
    inlineImages: f = !1,
    recordCanvas: g = !1,
    onSerialize: v,
    onIframeLoad: b,
    iframeLoadTimeout: S = 5e3,
    onStylesheetLoad: x,
    stylesheetLoadTimeout: w = 5e3,
    keepIframeSrcFn: y = () => !1,
    newlyAddedElement: C = !1,
    cssCaptured: E = !1
  } = t;
  let { needsMask: I } = t, { preserveWhiteSpace: O = !0 } = t;
  I || (I = Ri(
    e,
    c,
    d,
    I === void 0
  ));
  const L = wa(e, {
    doc: n,
    mirror: s,
    blockClass: r,
    blockSelector: o,
    needsMask: I,
    inlineStylesheet: p,
    maskInputOptions: i,
    maskTextFn: h,
    maskInputFn: u,
    dataURLOptions: m,
    inlineImages: f,
    recordCanvas: g,
    keepIframeSrcFn: y,
    newlyAddedElement: C,
    cssCaptured: E
  });
  if (!L)
    return console.warn(e, "not serialized"), null;
  let N;
  s.hasNode(e) ? N = s.getId(e) : Ca(L, a) || !O && L.type === Z.Text && !L.textContent.replace(/^\s+|\s+$/gm, "").length ? N = dt : N = vi();
  const R = Object.assign(L, { id: N });
  if (s.add(e, R), N === dt)
    return null;
  v && v(e);
  let oe = !l;
  if (R.type === Z.Element) {
    oe = oe && !R.needBlock, delete R.needBlock;
    const z = ee.shadowRoot(e);
    z && ze(z) && (R.isShadowHost = !0);
  }
  if ((R.type === Z.Document || R.type === Z.Element) && oe) {
    a.headWhitespace && R.type === Z.Element && R.tagName === "head" && (O = !1);
    const z = {
      doc: n,
      mirror: s,
      blockClass: r,
      blockSelector: o,
      needsMask: I,
      maskTextClass: c,
      maskTextSelector: d,
      skipChild: l,
      inlineStylesheet: p,
      maskInputOptions: i,
      maskTextFn: h,
      maskInputFn: u,
      slimDOMOptions: a,
      dataURLOptions: m,
      inlineImages: f,
      recordCanvas: g,
      preserveWhiteSpace: O,
      onSerialize: v,
      onIframeLoad: b,
      iframeLoadTimeout: S,
      onStylesheetLoad: x,
      stylesheetLoadTimeout: w,
      keepIframeSrcFn: y,
      cssCaptured: !1
    };
    if (!(R.type === Z.Element && R.tagName === "textarea" && R.attributes.value !== void 0)) {
      R.type === Z.Element && R.attributes._cssText !== void 0 && typeof R.attributes._cssText == "string" && (z.cssCaptured = !0);
      for (const T of Array.from(ee.childNodes(e))) {
        const W = De(T, z);
        W && R.childNodes.push(W);
      }
    }
    let k = null;
    if (gi(e) && (k = ee.shadowRoot(e)))
      for (const T of Array.from(ee.childNodes(k))) {
        const W = De(T, z);
        W && (ze(k) && (W.isShadow = !0), R.childNodes.push(W));
      }
  }
  const te = ee.parentNode(e);
  return te && Be(te) && ze(te) && (R.isShadow = !0), R.type === Z.Element && R.tagName === "iframe" && ga(
    e,
    () => {
      const z = e.contentDocument;
      if (z && b) {
        const k = De(z, {
          doc: z,
          mirror: s,
          blockClass: r,
          blockSelector: o,
          needsMask: I,
          maskTextClass: c,
          maskTextSelector: d,
          skipChild: !1,
          inlineStylesheet: p,
          maskInputOptions: i,
          maskTextFn: h,
          maskInputFn: u,
          slimDOMOptions: a,
          dataURLOptions: m,
          inlineImages: f,
          recordCanvas: g,
          preserveWhiteSpace: O,
          onSerialize: v,
          onIframeLoad: b,
          iframeLoadTimeout: S,
          onStylesheetLoad: x,
          stylesheetLoadTimeout: w,
          keepIframeSrcFn: y
        });
        k && b(
          e,
          k
        );
      }
    },
    S
  ), R.type === Z.Element && R.tagName === "link" && typeof R.attributes.rel == "string" && (R.attributes.rel === "stylesheet" || R.attributes.rel === "preload" && typeof R.attributes.href == "string" && bi(R.attributes.href) === "css") && ya(
    e,
    () => {
      if (x) {
        const z = De(e, {
          doc: n,
          mirror: s,
          blockClass: r,
          blockSelector: o,
          needsMask: I,
          maskTextClass: c,
          maskTextSelector: d,
          skipChild: !1,
          inlineStylesheet: p,
          maskInputOptions: i,
          maskTextFn: h,
          maskInputFn: u,
          slimDOMOptions: a,
          dataURLOptions: m,
          inlineImages: f,
          recordCanvas: g,
          preserveWhiteSpace: O,
          onSerialize: v,
          onIframeLoad: b,
          iframeLoadTimeout: S,
          onStylesheetLoad: x,
          stylesheetLoadTimeout: w,
          keepIframeSrcFn: y
        });
        z && x(
          e,
          z
        );
      }
    },
    w
  ), R;
}
function xa(e, t) {
  const {
    mirror: n = new wi(),
    blockClass: s = "rr-block",
    blockSelector: r = null,
    maskTextClass: o = "rr-mask",
    maskTextSelector: c = null,
    inlineStylesheet: d = !0,
    inlineImages: l = !1,
    recordCanvas: p = !1,
    maskAllInputs: i = !1,
    maskTextFn: h,
    maskInputFn: u,
    slimDOM: a = !1,
    dataURLOptions: m,
    preserveWhiteSpace: f,
    onSerialize: g,
    onIframeLoad: v,
    iframeLoadTimeout: b,
    onStylesheetLoad: S,
    stylesheetLoadTimeout: x,
    keepIframeSrcFn: w = () => !1
  } = t, y = i === !0 ? {
    color: !0,
    date: !0,
    "datetime-local": !0,
    email: !0,
    month: !0,
    number: !0,
    range: !0,
    search: !0,
    tel: !0,
    text: !0,
    time: !0,
    url: !0,
    week: !0,
    textarea: !0,
    select: !0,
    password: !0
  } : i === !1 ? {
    password: !0
  } : i, C = Ei(a);
  return De(e, {
    doc: e,
    mirror: n,
    blockClass: s,
    blockSelector: r,
    maskTextClass: o,
    maskTextSelector: c,
    skipChild: !1,
    inlineStylesheet: d,
    maskInputOptions: y,
    maskTextFn: h,
    maskInputFn: u,
    slimDOMOptions: C,
    dataURLOptions: m,
    inlineImages: l,
    recordCanvas: p,
    preserveWhiteSpace: f,
    onSerialize: g,
    onIframeLoad: v,
    iframeLoadTimeout: b,
    onStylesheetLoad: S,
    stylesheetLoadTimeout: x,
    keepIframeSrcFn: w,
    newlyAddedElement: !1
  });
}
function Ra(e) {
  return e && e.__esModule && Object.prototype.hasOwnProperty.call(e, "default") ? e.default : e;
}
function Ea(e) {
  if (e.__esModule) return e;
  var t = e.default;
  if (typeof t == "function") {
    var n = function s() {
      return this instanceof s ? Reflect.construct(t, arguments, this.constructor) : t.apply(this, arguments);
    };
    n.prototype = t.prototype;
  } else n = {};
  return Object.defineProperty(n, "__esModule", { value: !0 }), Object.keys(e).forEach(function(s) {
    var r = Object.getOwnPropertyDescriptor(e, s);
    Object.defineProperty(n, s, r.get ? r : {
      enumerable: !0,
      get: function() {
        return e[s];
      }
    });
  }), n;
}
var Qe = { exports: {} }, Tn;
function Oa() {
  if (Tn) return Qe.exports;
  Tn = 1;
  var e = String, t = function() {
    return { isColorSupported: !1, reset: e, bold: e, dim: e, italic: e, underline: e, inverse: e, hidden: e, strikethrough: e, black: e, red: e, green: e, yellow: e, blue: e, magenta: e, cyan: e, white: e, gray: e, bgBlack: e, bgRed: e, bgGreen: e, bgYellow: e, bgBlue: e, bgMagenta: e, bgCyan: e, bgWhite: e };
  };
  return Qe.exports = t(), Qe.exports.createColors = t, Qe.exports;
}
const Ma = {}, Ia = /* @__PURE__ */ Object.freeze(/* @__PURE__ */ Object.defineProperty({
  __proto__: null,
  default: Ma
}, Symbol.toStringTag, { value: "Module" })), pe = /* @__PURE__ */ Ea(Ia);
var Ut, _n;
function nn() {
  if (_n) return Ut;
  _n = 1;
  let e = /* @__PURE__ */ Oa(), t = pe;
  class n extends Error {
    constructor(r, o, c, d, l, p) {
      super(r), this.name = "CssSyntaxError", this.reason = r, l && (this.file = l), d && (this.source = d), p && (this.plugin = p), typeof o < "u" && typeof c < "u" && (typeof o == "number" ? (this.line = o, this.column = c) : (this.line = o.line, this.column = o.column, this.endLine = c.line, this.endColumn = c.column)), this.setMessage(), Error.captureStackTrace && Error.captureStackTrace(this, n);
    }
    setMessage() {
      this.message = this.plugin ? this.plugin + ": " : "", this.message += this.file ? this.file : "<css input>", typeof this.line < "u" && (this.message += ":" + this.line + ":" + this.column), this.message += ": " + this.reason;
    }
    showSourceCode(r) {
      if (!this.source) return "";
      let o = this.source;
      r == null && (r = e.isColorSupported), t && r && (o = t(o));
      let c = o.split(/\r?\n/), d = Math.max(this.line - 3, 0), l = Math.min(this.line + 2, c.length), p = String(l).length, i, h;
      if (r) {
        let { bold: u, gray: a, red: m } = e.createColors(!0);
        i = (f) => u(m(f)), h = (f) => a(f);
      } else
        i = h = (u) => u;
      return c.slice(d, l).map((u, a) => {
        let m = d + 1 + a, f = " " + (" " + m).slice(-p) + " | ";
        if (m === this.line) {
          let g = h(f.replace(/\d/g, " ")) + u.slice(0, this.column - 1).replace(/[^\t]/g, " ");
          return i(">") + h(f) + u + `
 ` + g + i("^");
        }
        return " " + h(f) + u;
      }).join(`
`);
    }
    toString() {
      let r = this.showSourceCode();
      return r && (r = `

` + r + `
`), this.name + ": " + this.message + r;
    }
  }
  return Ut = n, n.default = n, Ut;
}
var Ze = {}, Pn;
function sn() {
  return Pn || (Pn = 1, Ze.isClean = Symbol("isClean"), Ze.my = Symbol("my")), Ze;
}
var $t, Dn;
function Oi() {
  if (Dn) return $t;
  Dn = 1;
  const e = {
    after: `
`,
    beforeClose: `
`,
    beforeComment: `
`,
    beforeDecl: `
`,
    beforeOpen: " ",
    beforeRule: `
`,
    colon: ": ",
    commentLeft: " ",
    commentRight: " ",
    emptyBody: "",
    indent: "    ",
    semicolon: !1
  };
  function t(s) {
    return s[0].toUpperCase() + s.slice(1);
  }
  class n {
    constructor(r) {
      this.builder = r;
    }
    atrule(r, o) {
      let c = "@" + r.name, d = r.params ? this.rawValue(r, "params") : "";
      if (typeof r.raws.afterName < "u" ? c += r.raws.afterName : d && (c += " "), r.nodes)
        this.block(r, c + d);
      else {
        let l = (r.raws.between || "") + (o ? ";" : "");
        this.builder(c + d + l, r);
      }
    }
    beforeAfter(r, o) {
      let c;
      r.type === "decl" ? c = this.raw(r, null, "beforeDecl") : r.type === "comment" ? c = this.raw(r, null, "beforeComment") : o === "before" ? c = this.raw(r, null, "beforeRule") : c = this.raw(r, null, "beforeClose");
      let d = r.parent, l = 0;
      for (; d && d.type !== "root"; )
        l += 1, d = d.parent;
      if (c.includes(`
`)) {
        let p = this.raw(r, null, "indent");
        if (p.length)
          for (let i = 0; i < l; i++) c += p;
      }
      return c;
    }
    block(r, o) {
      let c = this.raw(r, "between", "beforeOpen");
      this.builder(o + c + "{", r, "start");
      let d;
      r.nodes && r.nodes.length ? (this.body(r), d = this.raw(r, "after")) : d = this.raw(r, "after", "emptyBody"), d && this.builder(d), this.builder("}", r, "end");
    }
    body(r) {
      let o = r.nodes.length - 1;
      for (; o > 0 && r.nodes[o].type === "comment"; )
        o -= 1;
      let c = this.raw(r, "semicolon");
      for (let d = 0; d < r.nodes.length; d++) {
        let l = r.nodes[d], p = this.raw(l, "before");
        p && this.builder(p), this.stringify(l, o !== d || c);
      }
    }
    comment(r) {
      let o = this.raw(r, "left", "commentLeft"), c = this.raw(r, "right", "commentRight");
      this.builder("/*" + o + r.text + c + "*/", r);
    }
    decl(r, o) {
      let c = this.raw(r, "between", "colon"), d = r.prop + c + this.rawValue(r, "value");
      r.important && (d += r.raws.important || " !important"), o && (d += ";"), this.builder(d, r);
    }
    document(r) {
      this.body(r);
    }
    raw(r, o, c) {
      let d;
      if (c || (c = o), o && (d = r.raws[o], typeof d < "u"))
        return d;
      let l = r.parent;
      if (c === "before" && (!l || l.type === "root" && l.first === r || l && l.type === "document"))
        return "";
      if (!l) return e[c];
      let p = r.root();
      if (p.rawCache || (p.rawCache = {}), typeof p.rawCache[c] < "u")
        return p.rawCache[c];
      if (c === "before" || c === "after")
        return this.beforeAfter(r, c);
      {
        let i = "raw" + t(c);
        this[i] ? d = this[i](p, r) : p.walk((h) => {
          if (d = h.raws[o], typeof d < "u") return !1;
        });
      }
      return typeof d > "u" && (d = e[c]), p.rawCache[c] = d, d;
    }
    rawBeforeClose(r) {
      let o;
      return r.walk((c) => {
        if (c.nodes && c.nodes.length > 0 && typeof c.raws.after < "u")
          return o = c.raws.after, o.includes(`
`) && (o = o.replace(/[^\n]+$/, "")), !1;
      }), o && (o = o.replace(/\S/g, "")), o;
    }
    rawBeforeComment(r, o) {
      let c;
      return r.walkComments((d) => {
        if (typeof d.raws.before < "u")
          return c = d.raws.before, c.includes(`
`) && (c = c.replace(/[^\n]+$/, "")), !1;
      }), typeof c > "u" ? c = this.raw(o, null, "beforeDecl") : c && (c = c.replace(/\S/g, "")), c;
    }
    rawBeforeDecl(r, o) {
      let c;
      return r.walkDecls((d) => {
        if (typeof d.raws.before < "u")
          return c = d.raws.before, c.includes(`
`) && (c = c.replace(/[^\n]+$/, "")), !1;
      }), typeof c > "u" ? c = this.raw(o, null, "beforeRule") : c && (c = c.replace(/\S/g, "")), c;
    }
    rawBeforeOpen(r) {
      let o;
      return r.walk((c) => {
        if (c.type !== "decl" && (o = c.raws.between, typeof o < "u"))
          return !1;
      }), o;
    }
    rawBeforeRule(r) {
      let o;
      return r.walk((c) => {
        if (c.nodes && (c.parent !== r || r.first !== c) && typeof c.raws.before < "u")
          return o = c.raws.before, o.includes(`
`) && (o = o.replace(/[^\n]+$/, "")), !1;
      }), o && (o = o.replace(/\S/g, "")), o;
    }
    rawColon(r) {
      let o;
      return r.walkDecls((c) => {
        if (typeof c.raws.between < "u")
          return o = c.raws.between.replace(/[^\s:]/g, ""), !1;
      }), o;
    }
    rawEmptyBody(r) {
      let o;
      return r.walk((c) => {
        if (c.nodes && c.nodes.length === 0 && (o = c.raws.after, typeof o < "u"))
          return !1;
      }), o;
    }
    rawIndent(r) {
      if (r.raws.indent) return r.raws.indent;
      let o;
      return r.walk((c) => {
        let d = c.parent;
        if (d && d !== r && d.parent && d.parent === r && typeof c.raws.before < "u") {
          let l = c.raws.before.split(`
`);
          return o = l[l.length - 1], o = o.replace(/\S/g, ""), !1;
        }
      }), o;
    }
    rawSemicolon(r) {
      let o;
      return r.walk((c) => {
        if (c.nodes && c.nodes.length && c.last.type === "decl" && (o = c.raws.semicolon, typeof o < "u"))
          return !1;
      }), o;
    }
    rawValue(r, o) {
      let c = r[o], d = r.raws[o];
      return d && d.value === c ? d.raw : c;
    }
    root(r) {
      this.body(r), r.raws.after && this.builder(r.raws.after);
    }
    rule(r) {
      this.block(r, this.rawValue(r, "selector")), r.raws.ownSemicolon && this.builder(r.raws.ownSemicolon, r, "end");
    }
    stringify(r, o) {
      if (!this[r.type])
        throw new Error(
          "Unknown AST node type " + r.type + ". Maybe you need to change PostCSS stringifier."
        );
      this[r.type](r, o);
    }
  }
  return $t = n, n.default = n, $t;
}
var Ft, Un;
function St() {
  if (Un) return Ft;
  Un = 1;
  let e = Oi();
  function t(n, s) {
    new e(s).stringify(n);
  }
  return Ft = t, t.default = t, Ft;
}
var Bt, $n;
function vt() {
  if ($n) return Bt;
  $n = 1;
  let { isClean: e, my: t } = sn(), n = nn(), s = Oi(), r = St();
  function o(d, l) {
    let p = new d.constructor();
    for (let i in d) {
      if (!Object.prototype.hasOwnProperty.call(d, i) || i === "proxyCache") continue;
      let h = d[i], u = typeof h;
      i === "parent" && u === "object" ? l && (p[i] = l) : i === "source" ? p[i] = h : Array.isArray(h) ? p[i] = h.map((a) => o(a, p)) : (u === "object" && h !== null && (h = o(h)), p[i] = h);
    }
    return p;
  }
  class c {
    constructor(l = {}) {
      this.raws = {}, this[e] = !1, this[t] = !0;
      for (let p in l)
        if (p === "nodes") {
          this.nodes = [];
          for (let i of l[p])
            typeof i.clone == "function" ? this.append(i.clone()) : this.append(i);
        } else
          this[p] = l[p];
    }
    addToError(l) {
      if (l.postcssNode = this, l.stack && this.source && /\n\s{4}at /.test(l.stack)) {
        let p = this.source;
        l.stack = l.stack.replace(
          /\n\s{4}at /,
          `$&${p.input.from}:${p.start.line}:${p.start.column}$&`
        );
      }
      return l;
    }
    after(l) {
      return this.parent.insertAfter(this, l), this;
    }
    assign(l = {}) {
      for (let p in l)
        this[p] = l[p];
      return this;
    }
    before(l) {
      return this.parent.insertBefore(this, l), this;
    }
    cleanRaws(l) {
      delete this.raws.before, delete this.raws.after, l || delete this.raws.between;
    }
    clone(l = {}) {
      let p = o(this);
      for (let i in l)
        p[i] = l[i];
      return p;
    }
    cloneAfter(l = {}) {
      let p = this.clone(l);
      return this.parent.insertAfter(this, p), p;
    }
    cloneBefore(l = {}) {
      let p = this.clone(l);
      return this.parent.insertBefore(this, p), p;
    }
    error(l, p = {}) {
      if (this.source) {
        let { end: i, start: h } = this.rangeBy(p);
        return this.source.input.error(
          l,
          { column: h.column, line: h.line },
          { column: i.column, line: i.line },
          p
        );
      }
      return new n(l);
    }
    getProxyProcessor() {
      return {
        get(l, p) {
          return p === "proxyOf" ? l : p === "root" ? () => l.root().toProxy() : l[p];
        },
        set(l, p, i) {
          return l[p] === i || (l[p] = i, (p === "prop" || p === "value" || p === "name" || p === "params" || p === "important" || /* c8 ignore next */
          p === "text") && l.markDirty()), !0;
        }
      };
    }
    markDirty() {
      if (this[e]) {
        this[e] = !1;
        let l = this;
        for (; l = l.parent; )
          l[e] = !1;
      }
    }
    next() {
      if (!this.parent) return;
      let l = this.parent.index(this);
      return this.parent.nodes[l + 1];
    }
    positionBy(l, p) {
      let i = this.source.start;
      if (l.index)
        i = this.positionInside(l.index, p);
      else if (l.word) {
        p = this.toString();
        let h = p.indexOf(l.word);
        h !== -1 && (i = this.positionInside(h, p));
      }
      return i;
    }
    positionInside(l, p) {
      let i = p || this.toString(), h = this.source.start.column, u = this.source.start.line;
      for (let a = 0; a < l; a++)
        i[a] === `
` ? (h = 1, u += 1) : h += 1;
      return { column: h, line: u };
    }
    prev() {
      if (!this.parent) return;
      let l = this.parent.index(this);
      return this.parent.nodes[l - 1];
    }
    rangeBy(l) {
      let p = {
        column: this.source.start.column,
        line: this.source.start.line
      }, i = this.source.end ? {
        column: this.source.end.column + 1,
        line: this.source.end.line
      } : {
        column: p.column + 1,
        line: p.line
      };
      if (l.word) {
        let h = this.toString(), u = h.indexOf(l.word);
        u !== -1 && (p = this.positionInside(u, h), i = this.positionInside(u + l.word.length, h));
      } else
        l.start ? p = {
          column: l.start.column,
          line: l.start.line
        } : l.index && (p = this.positionInside(l.index)), l.end ? i = {
          column: l.end.column,
          line: l.end.line
        } : typeof l.endIndex == "number" ? i = this.positionInside(l.endIndex) : l.index && (i = this.positionInside(l.index + 1));
      return (i.line < p.line || i.line === p.line && i.column <= p.column) && (i = { column: p.column + 1, line: p.line }), { end: i, start: p };
    }
    raw(l, p) {
      return new s().raw(this, l, p);
    }
    remove() {
      return this.parent && this.parent.removeChild(this), this.parent = void 0, this;
    }
    replaceWith(...l) {
      if (this.parent) {
        let p = this, i = !1;
        for (let h of l)
          h === this ? i = !0 : i ? (this.parent.insertAfter(p, h), p = h) : this.parent.insertBefore(p, h);
        i || this.remove();
      }
      return this;
    }
    root() {
      let l = this;
      for (; l.parent && l.parent.type !== "document"; )
        l = l.parent;
      return l;
    }
    toJSON(l, p) {
      let i = {}, h = p == null;
      p = p || /* @__PURE__ */ new Map();
      let u = 0;
      for (let a in this) {
        if (!Object.prototype.hasOwnProperty.call(this, a) || a === "parent" || a === "proxyCache") continue;
        let m = this[a];
        if (Array.isArray(m))
          i[a] = m.map((f) => typeof f == "object" && f.toJSON ? f.toJSON(null, p) : f);
        else if (typeof m == "object" && m.toJSON)
          i[a] = m.toJSON(null, p);
        else if (a === "source") {
          let f = p.get(m.input);
          f == null && (f = u, p.set(m.input, u), u++), i[a] = {
            end: m.end,
            inputId: f,
            start: m.start
          };
        } else
          i[a] = m;
      }
      return h && (i.inputs = [...p.keys()].map((a) => a.toJSON())), i;
    }
    toProxy() {
      return this.proxyCache || (this.proxyCache = new Proxy(this, this.getProxyProcessor())), this.proxyCache;
    }
    toString(l = r) {
      l.stringify && (l = l.stringify);
      let p = "";
      return l(this, (i) => {
        p += i;
      }), p;
    }
    warn(l, p, i) {
      let h = { node: this };
      for (let u in i) h[u] = i[u];
      return l.warn(p, h);
    }
    get proxyOf() {
      return this;
    }
  }
  return Bt = c, c.default = c, Bt;
}
var zt, Fn;
function Ct() {
  if (Fn) return zt;
  Fn = 1;
  let e = vt();
  class t extends e {
    constructor(s) {
      s && typeof s.value < "u" && typeof s.value != "string" && (s = { ...s, value: String(s.value) }), super(s), this.type = "decl";
    }
    get variable() {
      return this.prop.startsWith("--") || this.prop[0] === "$";
    }
  }
  return zt = t, t.default = t, zt;
}
var Wt, Bn;
function Aa() {
  if (Bn) return Wt;
  Bn = 1;
  let e = "useandom-26T198340PX75pxJACKVERYMINDBUSHWOLF_GQZbfghjklqvwyzrict";
  return Wt = { nanoid: (s = 21) => {
    let r = "", o = s;
    for (; o--; )
      r += e[Math.random() * 64 | 0];
    return r;
  }, customAlphabet: (s, r = 21) => (o = r) => {
    let c = "", d = o;
    for (; d--; )
      c += s[Math.random() * s.length | 0];
    return c;
  } }, Wt;
}
var jt, zn;
function Mi() {
  if (zn) return jt;
  zn = 1;
  let { SourceMapConsumer: e, SourceMapGenerator: t } = pe, { existsSync: n, readFileSync: s } = pe, { dirname: r, join: o } = pe;
  function c(l) {
    return Buffer ? Buffer.from(l, "base64").toString() : window.atob(l);
  }
  class d {
    constructor(p, i) {
      if (i.map === !1) return;
      this.loadAnnotation(p), this.inline = this.startWith(this.annotation, "data:");
      let h = i.map ? i.map.prev : void 0, u = this.loadMap(i.from, h);
      !this.mapFile && i.from && (this.mapFile = i.from), this.mapFile && (this.root = r(this.mapFile)), u && (this.text = u);
    }
    consumer() {
      return this.consumerCache || (this.consumerCache = new e(this.text)), this.consumerCache;
    }
    decodeInline(p) {
      let i = /^data:application\/json;charset=utf-?8;base64,/, h = /^data:application\/json;base64,/, u = /^data:application\/json;charset=utf-?8,/, a = /^data:application\/json,/;
      if (u.test(p) || a.test(p))
        return decodeURIComponent(p.substr(RegExp.lastMatch.length));
      if (i.test(p) || h.test(p))
        return c(p.substr(RegExp.lastMatch.length));
      let m = p.match(/data:application\/json;([^,]+),/)[1];
      throw new Error("Unsupported source map encoding " + m);
    }
    getAnnotationURL(p) {
      return p.replace(/^\/\*\s*# sourceMappingURL=/, "").trim();
    }
    isMap(p) {
      return typeof p != "object" ? !1 : typeof p.mappings == "string" || typeof p._mappings == "string" || Array.isArray(p.sections);
    }
    loadAnnotation(p) {
      let i = p.match(/\/\*\s*# sourceMappingURL=/gm);
      if (!i) return;
      let h = p.lastIndexOf(i.pop()), u = p.indexOf("*/", h);
      h > -1 && u > -1 && (this.annotation = this.getAnnotationURL(p.substring(h, u)));
    }
    loadFile(p) {
      if (this.root = r(p), n(p))
        return this.mapFile = p, s(p, "utf-8").toString().trim();
    }
    loadMap(p, i) {
      if (i === !1) return !1;
      if (i) {
        if (typeof i == "string")
          return i;
        if (typeof i == "function") {
          let h = i(p);
          if (h) {
            let u = this.loadFile(h);
            if (!u)
              throw new Error(
                "Unable to load previous source map: " + h.toString()
              );
            return u;
          }
        } else {
          if (i instanceof e)
            return t.fromSourceMap(i).toString();
          if (i instanceof t)
            return i.toString();
          if (this.isMap(i))
            return JSON.stringify(i);
          throw new Error(
            "Unsupported previous source map format: " + i.toString()
          );
        }
      } else {
        if (this.inline)
          return this.decodeInline(this.annotation);
        if (this.annotation) {
          let h = this.annotation;
          return p && (h = o(r(p), h)), this.loadFile(h);
        }
      }
    }
    startWith(p, i) {
      return p ? p.substr(0, i.length) === i : !1;
    }
    withContent() {
      return !!(this.consumer().sourcesContent && this.consumer().sourcesContent.length > 0);
    }
  }
  return jt = d, d.default = d, jt;
}
var qt, Wn;
function xt() {
  if (Wn) return qt;
  Wn = 1;
  let { SourceMapConsumer: e, SourceMapGenerator: t } = pe, { fileURLToPath: n, pathToFileURL: s } = pe, { isAbsolute: r, resolve: o } = pe, { nanoid: c } = /* @__PURE__ */ Aa(), d = pe, l = nn(), p = Mi(), i = Symbol("fromOffsetCache"), h = !!(e && t), u = !!(o && r);
  class a {
    constructor(f, g = {}) {
      if (f === null || typeof f > "u" || typeof f == "object" && !f.toString)
        throw new Error(`PostCSS received ${f} instead of CSS string`);
      if (this.css = f.toString(), this.css[0] === "\uFEFF" || this.css[0] === "￾" ? (this.hasBOM = !0, this.css = this.css.slice(1)) : this.hasBOM = !1, g.from && (!u || /^\w+:\/\//.test(g.from) || r(g.from) ? this.file = g.from : this.file = o(g.from)), u && h) {
        let v = new p(this.css, g);
        if (v.text) {
          this.map = v;
          let b = v.consumer().file;
          !this.file && b && (this.file = this.mapResolve(b));
        }
      }
      this.file || (this.id = "<input css " + c(6) + ">"), this.map && (this.map.file = this.from);
    }
    error(f, g, v, b = {}) {
      let S, x, w;
      if (g && typeof g == "object") {
        let C = g, E = v;
        if (typeof C.offset == "number") {
          let I = this.fromOffset(C.offset);
          g = I.line, v = I.col;
        } else
          g = C.line, v = C.column;
        if (typeof E.offset == "number") {
          let I = this.fromOffset(E.offset);
          x = I.line, w = I.col;
        } else
          x = E.line, w = E.column;
      } else if (!v) {
        let C = this.fromOffset(g);
        g = C.line, v = C.col;
      }
      let y = this.origin(g, v, x, w);
      return y ? S = new l(
        f,
        y.endLine === void 0 ? y.line : { column: y.column, line: y.line },
        y.endLine === void 0 ? y.column : { column: y.endColumn, line: y.endLine },
        y.source,
        y.file,
        b.plugin
      ) : S = new l(
        f,
        x === void 0 ? g : { column: v, line: g },
        x === void 0 ? v : { column: w, line: x },
        this.css,
        this.file,
        b.plugin
      ), S.input = { column: v, endColumn: w, endLine: x, line: g, source: this.css }, this.file && (s && (S.input.url = s(this.file).toString()), S.input.file = this.file), S;
    }
    fromOffset(f) {
      let g, v;
      if (this[i])
        v = this[i];
      else {
        let S = this.css.split(`
`);
        v = new Array(S.length);
        let x = 0;
        for (let w = 0, y = S.length; w < y; w++)
          v[w] = x, x += S[w].length + 1;
        this[i] = v;
      }
      g = v[v.length - 1];
      let b = 0;
      if (f >= g)
        b = v.length - 1;
      else {
        let S = v.length - 2, x;
        for (; b < S; )
          if (x = b + (S - b >> 1), f < v[x])
            S = x - 1;
          else if (f >= v[x + 1])
            b = x + 1;
          else {
            b = x;
            break;
          }
      }
      return {
        col: f - v[b] + 1,
        line: b + 1
      };
    }
    mapResolve(f) {
      return /^\w+:\/\//.test(f) ? f : o(this.map.consumer().sourceRoot || this.map.root || ".", f);
    }
    origin(f, g, v, b) {
      if (!this.map) return !1;
      let S = this.map.consumer(), x = S.originalPositionFor({ column: g, line: f });
      if (!x.source) return !1;
      let w;
      typeof v == "number" && (w = S.originalPositionFor({ column: b, line: v }));
      let y;
      r(x.source) ? y = s(x.source) : y = new URL(
        x.source,
        this.map.consumer().sourceRoot || s(this.map.mapFile)
      );
      let C = {
        column: x.column,
        endColumn: w && w.column,
        endLine: w && w.line,
        line: x.line,
        url: y.toString()
      };
      if (y.protocol === "file:")
        if (n)
          C.file = n(y);
        else
          throw new Error("file: protocol is not available in this PostCSS build");
      let E = S.sourceContentFor(x.source);
      return E && (C.source = E), C;
    }
    toJSON() {
      let f = {};
      for (let g of ["hasBOM", "css", "file", "id"])
        this[g] != null && (f[g] = this[g]);
      return this.map && (f.map = { ...this.map }, f.map.consumerCache && (f.map.consumerCache = void 0)), f;
    }
    get from() {
      return this.file || this.id;
    }
  }
  return qt = a, a.default = a, d && d.registerInput && d.registerInput(a), qt;
}
var Ht, jn;
function Ii() {
  if (jn) return Ht;
  jn = 1;
  let { SourceMapConsumer: e, SourceMapGenerator: t } = pe, { dirname: n, relative: s, resolve: r, sep: o } = pe, { pathToFileURL: c } = pe, d = xt(), l = !!(e && t), p = !!(n && r && s && o);
  class i {
    constructor(u, a, m, f) {
      this.stringify = u, this.mapOpts = m.map || {}, this.root = a, this.opts = m, this.css = f, this.originalCSS = f, this.usesFileUrls = !this.mapOpts.from && this.mapOpts.absolute, this.memoizedFileURLs = /* @__PURE__ */ new Map(), this.memoizedPaths = /* @__PURE__ */ new Map(), this.memoizedURLs = /* @__PURE__ */ new Map();
    }
    addAnnotation() {
      let u;
      this.isInline() ? u = "data:application/json;base64," + this.toBase64(this.map.toString()) : typeof this.mapOpts.annotation == "string" ? u = this.mapOpts.annotation : typeof this.mapOpts.annotation == "function" ? u = this.mapOpts.annotation(this.opts.to, this.root) : u = this.outputFile() + ".map";
      let a = `
`;
      this.css.includes(`\r
`) && (a = `\r
`), this.css += a + "/*# sourceMappingURL=" + u + " */";
    }
    applyPrevMaps() {
      for (let u of this.previous()) {
        let a = this.toUrl(this.path(u.file)), m = u.root || n(u.file), f;
        this.mapOpts.sourcesContent === !1 ? (f = new e(u.text), f.sourcesContent && (f.sourcesContent = null)) : f = u.consumer(), this.map.applySourceMap(f, a, this.toUrl(this.path(m)));
      }
    }
    clearAnnotation() {
      if (this.mapOpts.annotation !== !1)
        if (this.root) {
          let u;
          for (let a = this.root.nodes.length - 1; a >= 0; a--)
            u = this.root.nodes[a], u.type === "comment" && u.text.indexOf("# sourceMappingURL=") === 0 && this.root.removeChild(a);
        } else this.css && (this.css = this.css.replace(/\n*?\/\*#[\S\s]*?\*\/$/gm, ""));
    }
    generate() {
      if (this.clearAnnotation(), p && l && this.isMap())
        return this.generateMap();
      {
        let u = "";
        return this.stringify(this.root, (a) => {
          u += a;
        }), [u];
      }
    }
    generateMap() {
      if (this.root)
        this.generateString();
      else if (this.previous().length === 1) {
        let u = this.previous()[0].consumer();
        u.file = this.outputFile(), this.map = t.fromSourceMap(u, {
          ignoreInvalidMapping: !0
        });
      } else
        this.map = new t({
          file: this.outputFile(),
          ignoreInvalidMapping: !0
        }), this.map.addMapping({
          generated: { column: 0, line: 1 },
          original: { column: 0, line: 1 },
          source: this.opts.from ? this.toUrl(this.path(this.opts.from)) : "<no source>"
        });
      return this.isSourcesContent() && this.setSourcesContent(), this.root && this.previous().length > 0 && this.applyPrevMaps(), this.isAnnotation() && this.addAnnotation(), this.isInline() ? [this.css] : [this.css, this.map];
    }
    generateString() {
      this.css = "", this.map = new t({
        file: this.outputFile(),
        ignoreInvalidMapping: !0
      });
      let u = 1, a = 1, m = "<no source>", f = {
        generated: { column: 0, line: 0 },
        original: { column: 0, line: 0 },
        source: ""
      }, g, v;
      this.stringify(this.root, (b, S, x) => {
        if (this.css += b, S && x !== "end" && (f.generated.line = u, f.generated.column = a - 1, S.source && S.source.start ? (f.source = this.sourcePath(S), f.original.line = S.source.start.line, f.original.column = S.source.start.column - 1, this.map.addMapping(f)) : (f.source = m, f.original.line = 1, f.original.column = 0, this.map.addMapping(f))), g = b.match(/\n/g), g ? (u += g.length, v = b.lastIndexOf(`
`), a = b.length - v) : a += b.length, S && x !== "start") {
          let w = S.parent || { raws: {} };
          (!(S.type === "decl" || S.type === "atrule" && !S.nodes) || S !== w.last || w.raws.semicolon) && (S.source && S.source.end ? (f.source = this.sourcePath(S), f.original.line = S.source.end.line, f.original.column = S.source.end.column - 1, f.generated.line = u, f.generated.column = a - 2, this.map.addMapping(f)) : (f.source = m, f.original.line = 1, f.original.column = 0, f.generated.line = u, f.generated.column = a - 1, this.map.addMapping(f)));
        }
      });
    }
    isAnnotation() {
      return this.isInline() ? !0 : typeof this.mapOpts.annotation < "u" ? this.mapOpts.annotation : this.previous().length ? this.previous().some((u) => u.annotation) : !0;
    }
    isInline() {
      if (typeof this.mapOpts.inline < "u")
        return this.mapOpts.inline;
      let u = this.mapOpts.annotation;
      return typeof u < "u" && u !== !0 ? !1 : this.previous().length ? this.previous().some((a) => a.inline) : !0;
    }
    isMap() {
      return typeof this.opts.map < "u" ? !!this.opts.map : this.previous().length > 0;
    }
    isSourcesContent() {
      return typeof this.mapOpts.sourcesContent < "u" ? this.mapOpts.sourcesContent : this.previous().length ? this.previous().some((u) => u.withContent()) : !0;
    }
    outputFile() {
      return this.opts.to ? this.path(this.opts.to) : this.opts.from ? this.path(this.opts.from) : "to.css";
    }
    path(u) {
      if (this.mapOpts.absolute || u.charCodeAt(0) === 60 || /^\w+:\/\//.test(u)) return u;
      let a = this.memoizedPaths.get(u);
      if (a) return a;
      let m = this.opts.to ? n(this.opts.to) : ".";
      typeof this.mapOpts.annotation == "string" && (m = n(r(m, this.mapOpts.annotation)));
      let f = s(m, u);
      return this.memoizedPaths.set(u, f), f;
    }
    previous() {
      if (!this.previousMaps)
        if (this.previousMaps = [], this.root)
          this.root.walk((u) => {
            if (u.source && u.source.input.map) {
              let a = u.source.input.map;
              this.previousMaps.includes(a) || this.previousMaps.push(a);
            }
          });
        else {
          let u = new d(this.originalCSS, this.opts);
          u.map && this.previousMaps.push(u.map);
        }
      return this.previousMaps;
    }
    setSourcesContent() {
      let u = {};
      if (this.root)
        this.root.walk((a) => {
          if (a.source) {
            let m = a.source.input.from;
            if (m && !u[m]) {
              u[m] = !0;
              let f = this.usesFileUrls ? this.toFileUrl(m) : this.toUrl(this.path(m));
              this.map.setSourceContent(f, a.source.input.css);
            }
          }
        });
      else if (this.css) {
        let a = this.opts.from ? this.toUrl(this.path(this.opts.from)) : "<no source>";
        this.map.setSourceContent(a, this.css);
      }
    }
    sourcePath(u) {
      return this.mapOpts.from ? this.toUrl(this.mapOpts.from) : this.usesFileUrls ? this.toFileUrl(u.source.input.from) : this.toUrl(this.path(u.source.input.from));
    }
    toBase64(u) {
      return Buffer ? Buffer.from(u).toString("base64") : window.btoa(unescape(encodeURIComponent(u)));
    }
    toFileUrl(u) {
      let a = this.memoizedFileURLs.get(u);
      if (a) return a;
      if (c) {
        let m = c(u).toString();
        return this.memoizedFileURLs.set(u, m), m;
      } else
        throw new Error(
          "`map.absolute` option is not available in this PostCSS build"
        );
    }
    toUrl(u) {
      let a = this.memoizedURLs.get(u);
      if (a) return a;
      o === "\\" && (u = u.replace(/\\/g, "/"));
      let m = encodeURI(u).replace(/[#?]/g, encodeURIComponent);
      return this.memoizedURLs.set(u, m), m;
    }
  }
  return Ht = i, Ht;
}
var Gt, qn;
function Rt() {
  if (qn) return Gt;
  qn = 1;
  let e = vt();
  class t extends e {
    constructor(s) {
      super(s), this.type = "comment";
    }
  }
  return Gt = t, t.default = t, Gt;
}
var Vt, Hn;
function Ie() {
  if (Hn) return Vt;
  Hn = 1;
  let { isClean: e, my: t } = sn(), n = Ct(), s = Rt(), r = vt(), o, c, d, l;
  function p(u) {
    return u.map((a) => (a.nodes && (a.nodes = p(a.nodes)), delete a.source, a));
  }
  function i(u) {
    if (u[e] = !1, u.proxyOf.nodes)
      for (let a of u.proxyOf.nodes)
        i(a);
  }
  class h extends r {
    append(...a) {
      for (let m of a) {
        let f = this.normalize(m, this.last);
        for (let g of f) this.proxyOf.nodes.push(g);
      }
      return this.markDirty(), this;
    }
    cleanRaws(a) {
      if (super.cleanRaws(a), this.nodes)
        for (let m of this.nodes) m.cleanRaws(a);
    }
    each(a) {
      if (!this.proxyOf.nodes) return;
      let m = this.getIterator(), f, g;
      for (; this.indexes[m] < this.proxyOf.nodes.length && (f = this.indexes[m], g = a(this.proxyOf.nodes[f], f), g !== !1); )
        this.indexes[m] += 1;
      return delete this.indexes[m], g;
    }
    every(a) {
      return this.nodes.every(a);
    }
    getIterator() {
      this.lastEach || (this.lastEach = 0), this.indexes || (this.indexes = {}), this.lastEach += 1;
      let a = this.lastEach;
      return this.indexes[a] = 0, a;
    }
    getProxyProcessor() {
      return {
        get(a, m) {
          return m === "proxyOf" ? a : a[m] ? m === "each" || typeof m == "string" && m.startsWith("walk") ? (...f) => a[m](
            ...f.map((g) => typeof g == "function" ? (v, b) => g(v.toProxy(), b) : g)
          ) : m === "every" || m === "some" ? (f) => a[m](
            (g, ...v) => f(g.toProxy(), ...v)
          ) : m === "root" ? () => a.root().toProxy() : m === "nodes" ? a.nodes.map((f) => f.toProxy()) : m === "first" || m === "last" ? a[m].toProxy() : a[m] : a[m];
        },
        set(a, m, f) {
          return a[m] === f || (a[m] = f, (m === "name" || m === "params" || m === "selector") && a.markDirty()), !0;
        }
      };
    }
    index(a) {
      return typeof a == "number" ? a : (a.proxyOf && (a = a.proxyOf), this.proxyOf.nodes.indexOf(a));
    }
    insertAfter(a, m) {
      let f = this.index(a), g = this.normalize(m, this.proxyOf.nodes[f]).reverse();
      f = this.index(a);
      for (let b of g) this.proxyOf.nodes.splice(f + 1, 0, b);
      let v;
      for (let b in this.indexes)
        v = this.indexes[b], f < v && (this.indexes[b] = v + g.length);
      return this.markDirty(), this;
    }
    insertBefore(a, m) {
      let f = this.index(a), g = f === 0 ? "prepend" : !1, v = this.normalize(m, this.proxyOf.nodes[f], g).reverse();
      f = this.index(a);
      for (let S of v) this.proxyOf.nodes.splice(f, 0, S);
      let b;
      for (let S in this.indexes)
        b = this.indexes[S], f <= b && (this.indexes[S] = b + v.length);
      return this.markDirty(), this;
    }
    normalize(a, m) {
      if (typeof a == "string")
        a = p(o(a).nodes);
      else if (typeof a > "u")
        a = [];
      else if (Array.isArray(a)) {
        a = a.slice(0);
        for (let g of a)
          g.parent && g.parent.removeChild(g, "ignore");
      } else if (a.type === "root" && this.type !== "document") {
        a = a.nodes.slice(0);
        for (let g of a)
          g.parent && g.parent.removeChild(g, "ignore");
      } else if (a.type)
        a = [a];
      else if (a.prop) {
        if (typeof a.value > "u")
          throw new Error("Value field is missed in node creation");
        typeof a.value != "string" && (a.value = String(a.value)), a = [new n(a)];
      } else if (a.selector)
        a = [new c(a)];
      else if (a.name)
        a = [new d(a)];
      else if (a.text)
        a = [new s(a)];
      else
        throw new Error("Unknown node type in node creation");
      return a.map((g) => (g[t] || h.rebuild(g), g = g.proxyOf, g.parent && g.parent.removeChild(g), g[e] && i(g), typeof g.raws.before > "u" && m && typeof m.raws.before < "u" && (g.raws.before = m.raws.before.replace(/\S/g, "")), g.parent = this.proxyOf, g));
    }
    prepend(...a) {
      a = a.reverse();
      for (let m of a) {
        let f = this.normalize(m, this.first, "prepend").reverse();
        for (let g of f) this.proxyOf.nodes.unshift(g);
        for (let g in this.indexes)
          this.indexes[g] = this.indexes[g] + f.length;
      }
      return this.markDirty(), this;
    }
    push(a) {
      return a.parent = this, this.proxyOf.nodes.push(a), this;
    }
    removeAll() {
      for (let a of this.proxyOf.nodes) a.parent = void 0;
      return this.proxyOf.nodes = [], this.markDirty(), this;
    }
    removeChild(a) {
      a = this.index(a), this.proxyOf.nodes[a].parent = void 0, this.proxyOf.nodes.splice(a, 1);
      let m;
      for (let f in this.indexes)
        m = this.indexes[f], m >= a && (this.indexes[f] = m - 1);
      return this.markDirty(), this;
    }
    replaceValues(a, m, f) {
      return f || (f = m, m = {}), this.walkDecls((g) => {
        m.props && !m.props.includes(g.prop) || m.fast && !g.value.includes(m.fast) || (g.value = g.value.replace(a, f));
      }), this.markDirty(), this;
    }
    some(a) {
      return this.nodes.some(a);
    }
    walk(a) {
      return this.each((m, f) => {
        let g;
        try {
          g = a(m, f);
        } catch (v) {
          throw m.addToError(v);
        }
        return g !== !1 && m.walk && (g = m.walk(a)), g;
      });
    }
    walkAtRules(a, m) {
      return m ? a instanceof RegExp ? this.walk((f, g) => {
        if (f.type === "atrule" && a.test(f.name))
          return m(f, g);
      }) : this.walk((f, g) => {
        if (f.type === "atrule" && f.name === a)
          return m(f, g);
      }) : (m = a, this.walk((f, g) => {
        if (f.type === "atrule")
          return m(f, g);
      }));
    }
    walkComments(a) {
      return this.walk((m, f) => {
        if (m.type === "comment")
          return a(m, f);
      });
    }
    walkDecls(a, m) {
      return m ? a instanceof RegExp ? this.walk((f, g) => {
        if (f.type === "decl" && a.test(f.prop))
          return m(f, g);
      }) : this.walk((f, g) => {
        if (f.type === "decl" && f.prop === a)
          return m(f, g);
      }) : (m = a, this.walk((f, g) => {
        if (f.type === "decl")
          return m(f, g);
      }));
    }
    walkRules(a, m) {
      return m ? a instanceof RegExp ? this.walk((f, g) => {
        if (f.type === "rule" && a.test(f.selector))
          return m(f, g);
      }) : this.walk((f, g) => {
        if (f.type === "rule" && f.selector === a)
          return m(f, g);
      }) : (m = a, this.walk((f, g) => {
        if (f.type === "rule")
          return m(f, g);
      }));
    }
    get first() {
      if (this.proxyOf.nodes)
        return this.proxyOf.nodes[0];
    }
    get last() {
      if (this.proxyOf.nodes)
        return this.proxyOf.nodes[this.proxyOf.nodes.length - 1];
    }
  }
  return h.registerParse = (u) => {
    o = u;
  }, h.registerRule = (u) => {
    c = u;
  }, h.registerAtRule = (u) => {
    d = u;
  }, h.registerRoot = (u) => {
    l = u;
  }, Vt = h, h.default = h, h.rebuild = (u) => {
    u.type === "atrule" ? Object.setPrototypeOf(u, d.prototype) : u.type === "rule" ? Object.setPrototypeOf(u, c.prototype) : u.type === "decl" ? Object.setPrototypeOf(u, n.prototype) : u.type === "comment" ? Object.setPrototypeOf(u, s.prototype) : u.type === "root" && Object.setPrototypeOf(u, l.prototype), u[t] = !0, u.nodes && u.nodes.forEach((a) => {
      h.rebuild(a);
    });
  }, Vt;
}
var Jt, Gn;
function on() {
  if (Gn) return Jt;
  Gn = 1;
  let e = Ie(), t, n;
  class s extends e {
    constructor(o) {
      super({ type: "document", ...o }), this.nodes || (this.nodes = []);
    }
    toResult(o = {}) {
      return new t(new n(), this, o).stringify();
    }
  }
  return s.registerLazyResult = (r) => {
    t = r;
  }, s.registerProcessor = (r) => {
    n = r;
  }, Jt = s, s.default = s, Jt;
}
var Yt, Vn;
function Ai() {
  if (Vn) return Yt;
  Vn = 1;
  let e = {};
  return Yt = function(n) {
    e[n] || (e[n] = !0, typeof console < "u" && console.warn && console.warn(n));
  }, Yt;
}
var Kt, Jn;
function ki() {
  if (Jn) return Kt;
  Jn = 1;
  class e {
    constructor(n, s = {}) {
      if (this.type = "warning", this.text = n, s.node && s.node.source) {
        let r = s.node.rangeBy(s);
        this.line = r.start.line, this.column = r.start.column, this.endLine = r.end.line, this.endColumn = r.end.column;
      }
      for (let r in s) this[r] = s[r];
    }
    toString() {
      return this.node ? this.node.error(this.text, {
        index: this.index,
        plugin: this.plugin,
        word: this.word
      }).message : this.plugin ? this.plugin + ": " + this.text : this.text;
    }
  }
  return Kt = e, e.default = e, Kt;
}
var Xt, Yn;
function an() {
  if (Yn) return Xt;
  Yn = 1;
  let e = ki();
  class t {
    constructor(s, r, o) {
      this.processor = s, this.messages = [], this.root = r, this.opts = o, this.css = void 0, this.map = void 0;
    }
    toString() {
      return this.css;
    }
    warn(s, r = {}) {
      r.plugin || this.lastPlugin && this.lastPlugin.postcssPlugin && (r.plugin = this.lastPlugin.postcssPlugin);
      let o = new e(s, r);
      return this.messages.push(o), o;
    }
    warnings() {
      return this.messages.filter((s) => s.type === "warning");
    }
    get content() {
      return this.css;
    }
  }
  return Xt = t, t.default = t, Xt;
}
var Qt, Kn;
function ka() {
  if (Kn) return Qt;
  Kn = 1;
  const e = 39, t = 34, n = 92, s = 47, r = 10, o = 32, c = 12, d = 9, l = 13, p = 91, i = 93, h = 40, u = 41, a = 123, m = 125, f = 59, g = 42, v = 58, b = 64, S = /[\t\n\f\r "#'()/;[\\\]{}]/g, x = /[\t\n\f\r !"#'():;@[\\\]{}]|\/(?=\*)/g, w = /.[\r\n"'(/\\]/, y = /[\da-f]/i;
  return Qt = function(E, I = {}) {
    let O = E.css.valueOf(), L = I.ignoreErrors, N, R, oe, te, z, k, T, W, P, U, X = O.length, M = 0, ae = [], K = [];
    function Ee() {
      return M;
    }
    function re(_) {
      throw E.error("Unclosed " + _, M);
    }
    function he() {
      return K.length === 0 && M >= X;
    }
    function Oe(_) {
      if (K.length) return K.pop();
      if (M >= X) return;
      let Q = _ ? _.ignoreUnclosed : !1;
      switch (N = O.charCodeAt(M), N) {
        case r:
        case o:
        case d:
        case l:
        case c: {
          R = M;
          do
            R += 1, N = O.charCodeAt(R);
          while (N === o || N === r || N === d || N === l || N === c);
          U = ["space", O.slice(M, R)], M = R - 1;
          break;
        }
        case p:
        case i:
        case a:
        case m:
        case v:
        case f:
        case u: {
          let j = String.fromCharCode(N);
          U = [j, j, M];
          break;
        }
        case h: {
          if (W = ae.length ? ae.pop()[1] : "", P = O.charCodeAt(M + 1), W === "url" && P !== e && P !== t && P !== o && P !== r && P !== d && P !== c && P !== l) {
            R = M;
            do {
              if (k = !1, R = O.indexOf(")", R + 1), R === -1)
                if (L || Q) {
                  R = M;
                  break;
                } else
                  re("bracket");
              for (T = R; O.charCodeAt(T - 1) === n; )
                T -= 1, k = !k;
            } while (k);
            U = ["brackets", O.slice(M, R + 1), M, R], M = R;
          } else
            R = O.indexOf(")", M + 1), te = O.slice(M, R + 1), R === -1 || w.test(te) ? U = ["(", "(", M] : (U = ["brackets", te, M, R], M = R);
          break;
        }
        case e:
        case t: {
          oe = N === e ? "'" : '"', R = M;
          do {
            if (k = !1, R = O.indexOf(oe, R + 1), R === -1)
              if (L || Q) {
                R = M + 1;
                break;
              } else
                re("string");
            for (T = R; O.charCodeAt(T - 1) === n; )
              T -= 1, k = !k;
          } while (k);
          U = ["string", O.slice(M, R + 1), M, R], M = R;
          break;
        }
        case b: {
          S.lastIndex = M + 1, S.test(O), S.lastIndex === 0 ? R = O.length - 1 : R = S.lastIndex - 2, U = ["at-word", O.slice(M, R + 1), M, R], M = R;
          break;
        }
        case n: {
          for (R = M, z = !0; O.charCodeAt(R + 1) === n; )
            R += 1, z = !z;
          if (N = O.charCodeAt(R + 1), z && N !== s && N !== o && N !== r && N !== d && N !== l && N !== c && (R += 1, y.test(O.charAt(R)))) {
            for (; y.test(O.charAt(R + 1)); )
              R += 1;
            O.charCodeAt(R + 1) === o && (R += 1);
          }
          U = ["word", O.slice(M, R + 1), M, R], M = R;
          break;
        }
        default: {
          N === s && O.charCodeAt(M + 1) === g ? (R = O.indexOf("*/", M + 2) + 1, R === 0 && (L || Q ? R = O.length : re("comment")), U = ["comment", O.slice(M, R + 1), M, R], M = R) : (x.lastIndex = M + 1, x.test(O), x.lastIndex === 0 ? R = O.length - 1 : R = x.lastIndex - 2, U = ["word", O.slice(M, R + 1), M, R], ae.push(U), M = R);
          break;
        }
      }
      return M++, U;
    }
    function Se(_) {
      K.push(_);
    }
    return {
      back: Se,
      endOfFile: he,
      nextToken: Oe,
      position: Ee
    };
  }, Qt;
}
var Zt, Xn;
function ln() {
  if (Xn) return Zt;
  Xn = 1;
  let e = Ie();
  class t extends e {
    constructor(s) {
      super(s), this.type = "atrule";
    }
    append(...s) {
      return this.proxyOf.nodes || (this.nodes = []), super.append(...s);
    }
    prepend(...s) {
      return this.proxyOf.nodes || (this.nodes = []), super.prepend(...s);
    }
  }
  return Zt = t, t.default = t, e.registerAtRule(t), Zt;
}
var er, Qn;
function He() {
  if (Qn) return er;
  Qn = 1;
  let e = Ie(), t, n;
  class s extends e {
    constructor(o) {
      super(o), this.type = "root", this.nodes || (this.nodes = []);
    }
    normalize(o, c, d) {
      let l = super.normalize(o);
      if (c) {
        if (d === "prepend")
          this.nodes.length > 1 ? c.raws.before = this.nodes[1].raws.before : delete c.raws.before;
        else if (this.first !== c)
          for (let p of l)
            p.raws.before = c.raws.before;
      }
      return l;
    }
    removeChild(o, c) {
      let d = this.index(o);
      return !c && d === 0 && this.nodes.length > 1 && (this.nodes[1].raws.before = this.nodes[d].raws.before), super.removeChild(o);
    }
    toResult(o = {}) {
      return new t(new n(), this, o).stringify();
    }
  }
  return s.registerLazyResult = (r) => {
    t = r;
  }, s.registerProcessor = (r) => {
    n = r;
  }, er = s, s.default = s, e.registerRoot(s), er;
}
var tr, Zn;
function Ni() {
  if (Zn) return tr;
  Zn = 1;
  let e = {
    comma(t) {
      return e.split(t, [","], !0);
    },
    space(t) {
      let n = [" ", `
`, "	"];
      return e.split(t, n);
    },
    split(t, n, s) {
      let r = [], o = "", c = !1, d = 0, l = !1, p = "", i = !1;
      for (let h of t)
        i ? i = !1 : h === "\\" ? i = !0 : l ? h === p && (l = !1) : h === '"' || h === "'" ? (l = !0, p = h) : h === "(" ? d += 1 : h === ")" ? d > 0 && (d -= 1) : d === 0 && n.includes(h) && (c = !0), c ? (o !== "" && r.push(o.trim()), o = "", c = !1) : o += h;
      return (s || o !== "") && r.push(o.trim()), r;
    }
  };
  return tr = e, e.default = e, tr;
}
var rr, es;
function un() {
  if (es) return rr;
  es = 1;
  let e = Ie(), t = Ni();
  class n extends e {
    constructor(r) {
      super(r), this.type = "rule", this.nodes || (this.nodes = []);
    }
    get selectors() {
      return t.comma(this.selector);
    }
    set selectors(r) {
      let o = this.selector ? this.selector.match(/,\s*/) : null, c = o ? o[0] : "," + this.raw("between", "beforeOpen");
      this.selector = r.join(c);
    }
  }
  return rr = n, n.default = n, e.registerRule(n), rr;
}
var nr, ts;
function Na() {
  if (ts) return nr;
  ts = 1;
  let e = Ct(), t = ka(), n = Rt(), s = ln(), r = He(), o = un();
  const c = {
    empty: !0,
    space: !0
  };
  function d(p) {
    for (let i = p.length - 1; i >= 0; i--) {
      let h = p[i], u = h[3] || h[2];
      if (u) return u;
    }
  }
  class l {
    constructor(i) {
      this.input = i, this.root = new r(), this.current = this.root, this.spaces = "", this.semicolon = !1, this.createTokenizer(), this.root.source = { input: i, start: { column: 1, line: 1, offset: 0 } };
    }
    atrule(i) {
      let h = new s();
      h.name = i[1].slice(1), h.name === "" && this.unnamedAtrule(h, i), this.init(h, i[2]);
      let u, a, m, f = !1, g = !1, v = [], b = [];
      for (; !this.tokenizer.endOfFile(); ) {
        if (i = this.tokenizer.nextToken(), u = i[0], u === "(" || u === "[" ? b.push(u === "(" ? ")" : "]") : u === "{" && b.length > 0 ? b.push("}") : u === b[b.length - 1] && b.pop(), b.length === 0)
          if (u === ";") {
            h.source.end = this.getPosition(i[2]), h.source.end.offset++, this.semicolon = !0;
            break;
          } else if (u === "{") {
            g = !0;
            break;
          } else if (u === "}") {
            if (v.length > 0) {
              for (m = v.length - 1, a = v[m]; a && a[0] === "space"; )
                a = v[--m];
              a && (h.source.end = this.getPosition(a[3] || a[2]), h.source.end.offset++);
            }
            this.end(i);
            break;
          } else
            v.push(i);
        else
          v.push(i);
        if (this.tokenizer.endOfFile()) {
          f = !0;
          break;
        }
      }
      h.raws.between = this.spacesAndCommentsFromEnd(v), v.length ? (h.raws.afterName = this.spacesAndCommentsFromStart(v), this.raw(h, "params", v), f && (i = v[v.length - 1], h.source.end = this.getPosition(i[3] || i[2]), h.source.end.offset++, this.spaces = h.raws.between, h.raws.between = "")) : (h.raws.afterName = "", h.params = ""), g && (h.nodes = [], this.current = h);
    }
    checkMissedSemicolon(i) {
      let h = this.colon(i);
      if (h === !1) return;
      let u = 0, a;
      for (let m = h - 1; m >= 0 && (a = i[m], !(a[0] !== "space" && (u += 1, u === 2))); m--)
        ;
      throw this.input.error(
        "Missed semicolon",
        a[0] === "word" ? a[3] + 1 : a[2]
      );
    }
    colon(i) {
      let h = 0, u, a, m;
      for (let [f, g] of i.entries()) {
        if (u = g, a = u[0], a === "(" && (h += 1), a === ")" && (h -= 1), h === 0 && a === ":")
          if (!m)
            this.doubleColon(u);
          else {
            if (m[0] === "word" && m[1] === "progid")
              continue;
            return f;
          }
        m = u;
      }
      return !1;
    }
    comment(i) {
      let h = new n();
      this.init(h, i[2]), h.source.end = this.getPosition(i[3] || i[2]), h.source.end.offset++;
      let u = i[1].slice(2, -2);
      if (/^\s*$/.test(u))
        h.text = "", h.raws.left = u, h.raws.right = "";
      else {
        let a = u.match(/^(\s*)([^]*\S)(\s*)$/);
        h.text = a[2], h.raws.left = a[1], h.raws.right = a[3];
      }
    }
    createTokenizer() {
      this.tokenizer = t(this.input);
    }
    decl(i, h) {
      let u = new e();
      this.init(u, i[0][2]);
      let a = i[i.length - 1];
      for (a[0] === ";" && (this.semicolon = !0, i.pop()), u.source.end = this.getPosition(
        a[3] || a[2] || d(i)
      ), u.source.end.offset++; i[0][0] !== "word"; )
        i.length === 1 && this.unknownWord(i), u.raws.before += i.shift()[1];
      for (u.source.start = this.getPosition(i[0][2]), u.prop = ""; i.length; ) {
        let b = i[0][0];
        if (b === ":" || b === "space" || b === "comment")
          break;
        u.prop += i.shift()[1];
      }
      u.raws.between = "";
      let m;
      for (; i.length; )
        if (m = i.shift(), m[0] === ":") {
          u.raws.between += m[1];
          break;
        } else
          m[0] === "word" && /\w/.test(m[1]) && this.unknownWord([m]), u.raws.between += m[1];
      (u.prop[0] === "_" || u.prop[0] === "*") && (u.raws.before += u.prop[0], u.prop = u.prop.slice(1));
      let f = [], g;
      for (; i.length && (g = i[0][0], !(g !== "space" && g !== "comment")); )
        f.push(i.shift());
      this.precheckMissedSemicolon(i);
      for (let b = i.length - 1; b >= 0; b--) {
        if (m = i[b], m[1].toLowerCase() === "!important") {
          u.important = !0;
          let S = this.stringFrom(i, b);
          S = this.spacesFromEnd(i) + S, S !== " !important" && (u.raws.important = S);
          break;
        } else if (m[1].toLowerCase() === "important") {
          let S = i.slice(0), x = "";
          for (let w = b; w > 0; w--) {
            let y = S[w][0];
            if (x.trim().indexOf("!") === 0 && y !== "space")
              break;
            x = S.pop()[1] + x;
          }
          x.trim().indexOf("!") === 0 && (u.important = !0, u.raws.important = x, i = S);
        }
        if (m[0] !== "space" && m[0] !== "comment")
          break;
      }
      i.some((b) => b[0] !== "space" && b[0] !== "comment") && (u.raws.between += f.map((b) => b[1]).join(""), f = []), this.raw(u, "value", f.concat(i), h), u.value.includes(":") && !h && this.checkMissedSemicolon(i);
    }
    doubleColon(i) {
      throw this.input.error(
        "Double colon",
        { offset: i[2] },
        { offset: i[2] + i[1].length }
      );
    }
    emptyRule(i) {
      let h = new o();
      this.init(h, i[2]), h.selector = "", h.raws.between = "", this.current = h;
    }
    end(i) {
      this.current.nodes && this.current.nodes.length && (this.current.raws.semicolon = this.semicolon), this.semicolon = !1, this.current.raws.after = (this.current.raws.after || "") + this.spaces, this.spaces = "", this.current.parent ? (this.current.source.end = this.getPosition(i[2]), this.current.source.end.offset++, this.current = this.current.parent) : this.unexpectedClose(i);
    }
    endFile() {
      this.current.parent && this.unclosedBlock(), this.current.nodes && this.current.nodes.length && (this.current.raws.semicolon = this.semicolon), this.current.raws.after = (this.current.raws.after || "") + this.spaces, this.root.source.end = this.getPosition(this.tokenizer.position());
    }
    freeSemicolon(i) {
      if (this.spaces += i[1], this.current.nodes) {
        let h = this.current.nodes[this.current.nodes.length - 1];
        h && h.type === "rule" && !h.raws.ownSemicolon && (h.raws.ownSemicolon = this.spaces, this.spaces = "");
      }
    }
    // Helpers
    getPosition(i) {
      let h = this.input.fromOffset(i);
      return {
        column: h.col,
        line: h.line,
        offset: i
      };
    }
    init(i, h) {
      this.current.push(i), i.source = {
        input: this.input,
        start: this.getPosition(h)
      }, i.raws.before = this.spaces, this.spaces = "", i.type !== "comment" && (this.semicolon = !1);
    }
    other(i) {
      let h = !1, u = null, a = !1, m = null, f = [], g = i[1].startsWith("--"), v = [], b = i;
      for (; b; ) {
        if (u = b[0], v.push(b), u === "(" || u === "[")
          m || (m = b), f.push(u === "(" ? ")" : "]");
        else if (g && a && u === "{")
          m || (m = b), f.push("}");
        else if (f.length === 0)
          if (u === ";")
            if (a) {
              this.decl(v, g);
              return;
            } else
              break;
          else if (u === "{") {
            this.rule(v);
            return;
          } else if (u === "}") {
            this.tokenizer.back(v.pop()), h = !0;
            break;
          } else u === ":" && (a = !0);
        else u === f[f.length - 1] && (f.pop(), f.length === 0 && (m = null));
        b = this.tokenizer.nextToken();
      }
      if (this.tokenizer.endOfFile() && (h = !0), f.length > 0 && this.unclosedBracket(m), h && a) {
        if (!g)
          for (; v.length && (b = v[v.length - 1][0], !(b !== "space" && b !== "comment")); )
            this.tokenizer.back(v.pop());
        this.decl(v, g);
      } else
        this.unknownWord(v);
    }
    parse() {
      let i;
      for (; !this.tokenizer.endOfFile(); )
        switch (i = this.tokenizer.nextToken(), i[0]) {
          case "space":
            this.spaces += i[1];
            break;
          case ";":
            this.freeSemicolon(i);
            break;
          case "}":
            this.end(i);
            break;
          case "comment":
            this.comment(i);
            break;
          case "at-word":
            this.atrule(i);
            break;
          case "{":
            this.emptyRule(i);
            break;
          default:
            this.other(i);
            break;
        }
      this.endFile();
    }
    precheckMissedSemicolon() {
    }
    raw(i, h, u, a) {
      let m, f, g = u.length, v = "", b = !0, S, x;
      for (let w = 0; w < g; w += 1)
        m = u[w], f = m[0], f === "space" && w === g - 1 && !a ? b = !1 : f === "comment" ? (x = u[w - 1] ? u[w - 1][0] : "empty", S = u[w + 1] ? u[w + 1][0] : "empty", !c[x] && !c[S] ? v.slice(-1) === "," ? b = !1 : v += m[1] : b = !1) : v += m[1];
      if (!b) {
        let w = u.reduce((y, C) => y + C[1], "");
        i.raws[h] = { raw: w, value: v };
      }
      i[h] = v;
    }
    rule(i) {
      i.pop();
      let h = new o();
      this.init(h, i[0][2]), h.raws.between = this.spacesAndCommentsFromEnd(i), this.raw(h, "selector", i), this.current = h;
    }
    spacesAndCommentsFromEnd(i) {
      let h, u = "";
      for (; i.length && (h = i[i.length - 1][0], !(h !== "space" && h !== "comment")); )
        u = i.pop()[1] + u;
      return u;
    }
    // Errors
    spacesAndCommentsFromStart(i) {
      let h, u = "";
      for (; i.length && (h = i[0][0], !(h !== "space" && h !== "comment")); )
        u += i.shift()[1];
      return u;
    }
    spacesFromEnd(i) {
      let h, u = "";
      for (; i.length && (h = i[i.length - 1][0], h === "space"); )
        u = i.pop()[1] + u;
      return u;
    }
    stringFrom(i, h) {
      let u = "";
      for (let a = h; a < i.length; a++)
        u += i[a][1];
      return i.splice(h, i.length - h), u;
    }
    unclosedBlock() {
      let i = this.current.source.start;
      throw this.input.error("Unclosed block", i.line, i.column);
    }
    unclosedBracket(i) {
      throw this.input.error(
        "Unclosed bracket",
        { offset: i[2] },
        { offset: i[2] + 1 }
      );
    }
    unexpectedClose(i) {
      throw this.input.error(
        "Unexpected }",
        { offset: i[2] },
        { offset: i[2] + 1 }
      );
    }
    unknownWord(i) {
      throw this.input.error(
        "Unknown word",
        { offset: i[0][2] },
        { offset: i[0][2] + i[0][1].length }
      );
    }
    unnamedAtrule(i, h) {
      throw this.input.error(
        "At-rule without name",
        { offset: h[2] },
        { offset: h[2] + h[1].length }
      );
    }
  }
  return nr = l, nr;
}
var sr, rs;
function cn() {
  if (rs) return sr;
  rs = 1;
  let e = Ie(), t = Na(), n = xt();
  function s(r, o) {
    let c = new n(r, o), d = new t(c);
    try {
      d.parse();
    } catch (l) {
      throw process.env.NODE_ENV !== "production" && l.name === "CssSyntaxError" && o && o.from && (/\.scss$/i.test(o.from) ? l.message += `
You tried to parse SCSS with the standard CSS parser; try again with the postcss-scss parser` : /\.sass/i.test(o.from) ? l.message += `
You tried to parse Sass with the standard CSS parser; try again with the postcss-sass parser` : /\.less$/i.test(o.from) && (l.message += `
You tried to parse Less with the standard CSS parser; try again with the postcss-less parser`)), l;
    }
    return d.root;
  }
  return sr = s, s.default = s, e.registerParse(s), sr;
}
var ir, ns;
function Li() {
  if (ns) return ir;
  ns = 1;
  let { isClean: e, my: t } = sn(), n = Ii(), s = St(), r = Ie(), o = on(), c = Ai(), d = an(), l = cn(), p = He();
  const i = {
    atrule: "AtRule",
    comment: "Comment",
    decl: "Declaration",
    document: "Document",
    root: "Root",
    rule: "Rule"
  }, h = {
    AtRule: !0,
    AtRuleExit: !0,
    Comment: !0,
    CommentExit: !0,
    Declaration: !0,
    DeclarationExit: !0,
    Document: !0,
    DocumentExit: !0,
    Once: !0,
    OnceExit: !0,
    postcssPlugin: !0,
    prepare: !0,
    Root: !0,
    RootExit: !0,
    Rule: !0,
    RuleExit: !0
  }, u = {
    Once: !0,
    postcssPlugin: !0,
    prepare: !0
  }, a = 0;
  function m(x) {
    return typeof x == "object" && typeof x.then == "function";
  }
  function f(x) {
    let w = !1, y = i[x.type];
    return x.type === "decl" ? w = x.prop.toLowerCase() : x.type === "atrule" && (w = x.name.toLowerCase()), w && x.append ? [
      y,
      y + "-" + w,
      a,
      y + "Exit",
      y + "Exit-" + w
    ] : w ? [y, y + "-" + w, y + "Exit", y + "Exit-" + w] : x.append ? [y, a, y + "Exit"] : [y, y + "Exit"];
  }
  function g(x) {
    let w;
    return x.type === "document" ? w = ["Document", a, "DocumentExit"] : x.type === "root" ? w = ["Root", a, "RootExit"] : w = f(x), {
      eventIndex: 0,
      events: w,
      iterator: 0,
      node: x,
      visitorIndex: 0,
      visitors: []
    };
  }
  function v(x) {
    return x[e] = !1, x.nodes && x.nodes.forEach((w) => v(w)), x;
  }
  let b = {};
  class S {
    constructor(w, y, C) {
      this.stringified = !1, this.processed = !1;
      let E;
      if (typeof y == "object" && y !== null && (y.type === "root" || y.type === "document"))
        E = v(y);
      else if (y instanceof S || y instanceof d)
        E = v(y.root), y.map && (typeof C.map > "u" && (C.map = {}), C.map.inline || (C.map.inline = !1), C.map.prev = y.map);
      else {
        let I = l;
        C.syntax && (I = C.syntax.parse), C.parser && (I = C.parser), I.parse && (I = I.parse);
        try {
          E = I(y, C);
        } catch (O) {
          this.processed = !0, this.error = O;
        }
        E && !E[t] && r.rebuild(E);
      }
      this.result = new d(w, E, C), this.helpers = { ...b, postcss: b, result: this.result }, this.plugins = this.processor.plugins.map((I) => typeof I == "object" && I.prepare ? { ...I, ...I.prepare(this.result) } : I);
    }
    async() {
      return this.error ? Promise.reject(this.error) : this.processed ? Promise.resolve(this.result) : (this.processing || (this.processing = this.runAsync()), this.processing);
    }
    catch(w) {
      return this.async().catch(w);
    }
    finally(w) {
      return this.async().then(w, w);
    }
    getAsyncError() {
      throw new Error("Use process(css).then(cb) to work with async plugins");
    }
    handleError(w, y) {
      let C = this.result.lastPlugin;
      try {
        if (y && y.addToError(w), this.error = w, w.name === "CssSyntaxError" && !w.plugin)
          w.plugin = C.postcssPlugin, w.setMessage();
        else if (C.postcssVersion && process.env.NODE_ENV !== "production") {
          let E = C.postcssPlugin, I = C.postcssVersion, O = this.result.processor.version, L = I.split("."), N = O.split(".");
          (L[0] !== N[0] || parseInt(L[1]) > parseInt(N[1])) && console.error(
            "Unknown error from PostCSS plugin. Your current PostCSS version is " + O + ", but " + E + " uses " + I + ". Perhaps this is the source of the error below."
          );
        }
      } catch (E) {
        console && console.error && console.error(E);
      }
      return w;
    }
    prepareVisitors() {
      this.listeners = {};
      let w = (y, C, E) => {
        this.listeners[C] || (this.listeners[C] = []), this.listeners[C].push([y, E]);
      };
      for (let y of this.plugins)
        if (typeof y == "object")
          for (let C in y) {
            if (!h[C] && /^[A-Z]/.test(C))
              throw new Error(
                `Unknown event ${C} in ${y.postcssPlugin}. Try to update PostCSS (${this.processor.version} now).`
              );
            if (!u[C])
              if (typeof y[C] == "object")
                for (let E in y[C])
                  E === "*" ? w(y, C, y[C][E]) : w(
                    y,
                    C + "-" + E.toLowerCase(),
                    y[C][E]
                  );
              else typeof y[C] == "function" && w(y, C, y[C]);
          }
      this.hasListener = Object.keys(this.listeners).length > 0;
    }
    async runAsync() {
      this.plugin = 0;
      for (let w = 0; w < this.plugins.length; w++) {
        let y = this.plugins[w], C = this.runOnRoot(y);
        if (m(C))
          try {
            await C;
          } catch (E) {
            throw this.handleError(E);
          }
      }
      if (this.prepareVisitors(), this.hasListener) {
        let w = this.result.root;
        for (; !w[e]; ) {
          w[e] = !0;
          let y = [g(w)];
          for (; y.length > 0; ) {
            let C = this.visitTick(y);
            if (m(C))
              try {
                await C;
              } catch (E) {
                let I = y[y.length - 1].node;
                throw this.handleError(E, I);
              }
          }
        }
        if (this.listeners.OnceExit)
          for (let [y, C] of this.listeners.OnceExit) {
            this.result.lastPlugin = y;
            try {
              if (w.type === "document") {
                let E = w.nodes.map(
                  (I) => C(I, this.helpers)
                );
                await Promise.all(E);
              } else
                await C(w, this.helpers);
            } catch (E) {
              throw this.handleError(E);
            }
          }
      }
      return this.processed = !0, this.stringify();
    }
    runOnRoot(w) {
      this.result.lastPlugin = w;
      try {
        if (typeof w == "object" && w.Once) {
          if (this.result.root.type === "document") {
            let y = this.result.root.nodes.map(
              (C) => w.Once(C, this.helpers)
            );
            return m(y[0]) ? Promise.all(y) : y;
          }
          return w.Once(this.result.root, this.helpers);
        } else if (typeof w == "function")
          return w(this.result.root, this.result);
      } catch (y) {
        throw this.handleError(y);
      }
    }
    stringify() {
      if (this.error) throw this.error;
      if (this.stringified) return this.result;
      this.stringified = !0, this.sync();
      let w = this.result.opts, y = s;
      w.syntax && (y = w.syntax.stringify), w.stringifier && (y = w.stringifier), y.stringify && (y = y.stringify);
      let E = new n(y, this.result.root, this.result.opts).generate();
      return this.result.css = E[0], this.result.map = E[1], this.result;
    }
    sync() {
      if (this.error) throw this.error;
      if (this.processed) return this.result;
      if (this.processed = !0, this.processing)
        throw this.getAsyncError();
      for (let w of this.plugins) {
        let y = this.runOnRoot(w);
        if (m(y))
          throw this.getAsyncError();
      }
      if (this.prepareVisitors(), this.hasListener) {
        let w = this.result.root;
        for (; !w[e]; )
          w[e] = !0, this.walkSync(w);
        if (this.listeners.OnceExit)
          if (w.type === "document")
            for (let y of w.nodes)
              this.visitSync(this.listeners.OnceExit, y);
          else
            this.visitSync(this.listeners.OnceExit, w);
      }
      return this.result;
    }
    then(w, y) {
      return process.env.NODE_ENV !== "production" && ("from" in this.opts || c(
        "Without `from` option PostCSS could generate wrong source map and will not find Browserslist config. Set it to CSS file path or to `undefined` to prevent this warning."
      )), this.async().then(w, y);
    }
    toString() {
      return this.css;
    }
    visitSync(w, y) {
      for (let [C, E] of w) {
        this.result.lastPlugin = C;
        let I;
        try {
          I = E(y, this.helpers);
        } catch (O) {
          throw this.handleError(O, y.proxyOf);
        }
        if (y.type !== "root" && y.type !== "document" && !y.parent)
          return !0;
        if (m(I))
          throw this.getAsyncError();
      }
    }
    visitTick(w) {
      let y = w[w.length - 1], { node: C, visitors: E } = y;
      if (C.type !== "root" && C.type !== "document" && !C.parent) {
        w.pop();
        return;
      }
      if (E.length > 0 && y.visitorIndex < E.length) {
        let [O, L] = E[y.visitorIndex];
        y.visitorIndex += 1, y.visitorIndex === E.length && (y.visitors = [], y.visitorIndex = 0), this.result.lastPlugin = O;
        try {
          return L(C.toProxy(), this.helpers);
        } catch (N) {
          throw this.handleError(N, C);
        }
      }
      if (y.iterator !== 0) {
        let O = y.iterator, L;
        for (; L = C.nodes[C.indexes[O]]; )
          if (C.indexes[O] += 1, !L[e]) {
            L[e] = !0, w.push(g(L));
            return;
          }
        y.iterator = 0, delete C.indexes[O];
      }
      let I = y.events;
      for (; y.eventIndex < I.length; ) {
        let O = I[y.eventIndex];
        if (y.eventIndex += 1, O === a) {
          C.nodes && C.nodes.length && (C[e] = !0, y.iterator = C.getIterator());
          return;
        } else if (this.listeners[O]) {
          y.visitors = this.listeners[O];
          return;
        }
      }
      w.pop();
    }
    walkSync(w) {
      w[e] = !0;
      let y = f(w);
      for (let C of y)
        if (C === a)
          w.nodes && w.each((E) => {
            E[e] || this.walkSync(E);
          });
        else {
          let E = this.listeners[C];
          if (E && this.visitSync(E, w.toProxy()))
            return;
        }
    }
    warnings() {
      return this.sync().warnings();
    }
    get content() {
      return this.stringify().content;
    }
    get css() {
      return this.stringify().css;
    }
    get map() {
      return this.stringify().map;
    }
    get messages() {
      return this.sync().messages;
    }
    get opts() {
      return this.result.opts;
    }
    get processor() {
      return this.result.processor;
    }
    get root() {
      return this.sync().root;
    }
    get [Symbol.toStringTag]() {
      return "LazyResult";
    }
  }
  return S.registerPostcss = (x) => {
    b = x;
  }, ir = S, S.default = S, p.registerLazyResult(S), o.registerLazyResult(S), ir;
}
var or, ss;
function La() {
  if (ss) return or;
  ss = 1;
  let e = Ii(), t = St(), n = Ai(), s = cn();
  const r = an();
  class o {
    constructor(d, l, p) {
      l = l.toString(), this.stringified = !1, this._processor = d, this._css = l, this._opts = p, this._map = void 0;
      let i, h = t;
      this.result = new r(this._processor, i, this._opts), this.result.css = l;
      let u = this;
      Object.defineProperty(this.result, "root", {
        get() {
          return u.root;
        }
      });
      let a = new e(h, i, this._opts, l);
      if (a.isMap()) {
        let [m, f] = a.generate();
        m && (this.result.css = m), f && (this.result.map = f);
      } else
        a.clearAnnotation(), this.result.css = a.css;
    }
    async() {
      return this.error ? Promise.reject(this.error) : Promise.resolve(this.result);
    }
    catch(d) {
      return this.async().catch(d);
    }
    finally(d) {
      return this.async().then(d, d);
    }
    sync() {
      if (this.error) throw this.error;
      return this.result;
    }
    then(d, l) {
      return process.env.NODE_ENV !== "production" && ("from" in this._opts || n(
        "Without `from` option PostCSS could generate wrong source map and will not find Browserslist config. Set it to CSS file path or to `undefined` to prevent this warning."
      )), this.async().then(d, l);
    }
    toString() {
      return this._css;
    }
    warnings() {
      return [];
    }
    get content() {
      return this.result.css;
    }
    get css() {
      return this.result.css;
    }
    get map() {
      return this.result.map;
    }
    get messages() {
      return [];
    }
    get opts() {
      return this.result.opts;
    }
    get processor() {
      return this.result.processor;
    }
    get root() {
      if (this._root)
        return this._root;
      let d, l = s;
      try {
        d = l(this._css, this._opts);
      } catch (p) {
        this.error = p;
      }
      if (this.error)
        throw this.error;
      return this._root = d, d;
    }
    get [Symbol.toStringTag]() {
      return "NoWorkResult";
    }
  }
  return or = o, o.default = o, or;
}
var ar, is;
function Ta() {
  if (is) return ar;
  is = 1;
  let e = La(), t = Li(), n = on(), s = He();
  class r {
    constructor(c = []) {
      this.version = "8.4.38", this.plugins = this.normalize(c);
    }
    normalize(c) {
      let d = [];
      for (let l of c)
        if (l.postcss === !0 ? l = l() : l.postcss && (l = l.postcss), typeof l == "object" && Array.isArray(l.plugins))
          d = d.concat(l.plugins);
        else if (typeof l == "object" && l.postcssPlugin)
          d.push(l);
        else if (typeof l == "function")
          d.push(l);
        else if (typeof l == "object" && (l.parse || l.stringify)) {
          if (process.env.NODE_ENV !== "production")
            throw new Error(
              "PostCSS syntaxes cannot be used as plugins. Instead, please use one of the syntax/parser/stringifier options as outlined in your PostCSS runner documentation."
            );
        } else
          throw new Error(l + " is not a PostCSS plugin");
      return d;
    }
    process(c, d = {}) {
      return !this.plugins.length && !d.parser && !d.stringifier && !d.syntax ? new e(this, c, d) : new t(this, c, d);
    }
    use(c) {
      return this.plugins = this.plugins.concat(this.normalize([c])), this;
    }
  }
  return ar = r, r.default = r, s.registerProcessor(r), n.registerProcessor(r), ar;
}
var lr, os;
function _a() {
  if (os) return lr;
  os = 1;
  let e = Ct(), t = Mi(), n = Rt(), s = ln(), r = xt(), o = He(), c = un();
  function d(l, p) {
    if (Array.isArray(l)) return l.map((u) => d(u));
    let { inputs: i, ...h } = l;
    if (i) {
      p = [];
      for (let u of i) {
        let a = { ...u, __proto__: r.prototype };
        a.map && (a.map = {
          ...a.map,
          __proto__: t.prototype
        }), p.push(a);
      }
    }
    if (h.nodes && (h.nodes = l.nodes.map((u) => d(u, p))), h.source) {
      let { inputId: u, ...a } = h.source;
      h.source = a, u != null && (h.source.input = p[u]);
    }
    if (h.type === "root")
      return new o(h);
    if (h.type === "decl")
      return new e(h);
    if (h.type === "rule")
      return new c(h);
    if (h.type === "comment")
      return new n(h);
    if (h.type === "atrule")
      return new s(h);
    throw new Error("Unknown node type: " + l.type);
  }
  return lr = d, d.default = d, lr;
}
var ur, as;
function Pa() {
  if (as) return ur;
  as = 1;
  let e = nn(), t = Ct(), n = Li(), s = Ie(), r = Ta(), o = St(), c = _a(), d = on(), l = ki(), p = Rt(), i = ln(), h = an(), u = xt(), a = cn(), m = Ni(), f = un(), g = He(), v = vt();
  function b(...S) {
    return S.length === 1 && Array.isArray(S[0]) && (S = S[0]), new r(S);
  }
  return b.plugin = function(x, w) {
    let y = !1;
    function C(...I) {
      console && console.warn && !y && (y = !0, console.warn(
        x + `: postcss.plugin was deprecated. Migration guide:
https://evilmartians.com/chronicles/postcss-8-plugin-migration`
      ), process.env.LANG && process.env.LANG.startsWith("cn") && console.warn(
        x + `: 里面 postcss.plugin 被弃用. 迁移指南:
https://www.w3ctech.com/topic/2226`
      ));
      let O = w(...I);
      return O.postcssPlugin = x, O.postcssVersion = new r().version, O;
    }
    let E;
    return Object.defineProperty(C, "postcss", {
      get() {
        return E || (E = C()), E;
      }
    }), C.process = function(I, O, L) {
      return b([C(L)]).process(I, O);
    }, C;
  }, b.stringify = o, b.parse = a, b.fromJSON = c, b.list = m, b.comment = (S) => new p(S), b.atRule = (S) => new i(S), b.decl = (S) => new t(S), b.rule = (S) => new f(S), b.root = (S) => new g(S), b.document = (S) => new d(S), b.CssSyntaxError = e, b.Declaration = t, b.Container = s, b.Processor = r, b.Document = d, b.Comment = p, b.Warning = l, b.AtRule = i, b.Result = h, b.Input = u, b.Rule = f, b.Root = g, b.Node = v, n.registerPostcss(b), ur = b, b.default = b, ur;
}
var Da = Pa();
const G = /* @__PURE__ */ Ra(Da);
G.stringify;
G.fromJSON;
G.plugin;
G.parse;
G.list;
G.document;
G.comment;
G.atRule;
G.rule;
G.decl;
G.root;
G.CssSyntaxError;
G.Declaration;
G.Container;
G.Processor;
G.Document;
G.Comment;
G.Warning;
G.AtRule;
G.Result;
G.Input;
G.Rule;
G.Root;
G.Node;
var Ua = Object.defineProperty, $a = (e, t, n) => t in e ? Ua(e, t, { enumerable: !0, configurable: !0, writable: !0, value: n }) : e[t] = n, fe = (e, t, n) => $a(e, typeof t != "symbol" ? t + "" : t, n);
Date.now().toString();
function Fa(e) {
  return e && e.__esModule && Object.prototype.hasOwnProperty.call(e, "default") ? e.default : e;
}
function Ba(e) {
  if (e.__esModule) return e;
  var t = e.default;
  if (typeof t == "function") {
    var n = function s() {
      return this instanceof s ? Reflect.construct(t, arguments, this.constructor) : t.apply(this, arguments);
    };
    n.prototype = t.prototype;
  } else n = {};
  return Object.defineProperty(n, "__esModule", { value: !0 }), Object.keys(e).forEach(function(s) {
    var r = Object.getOwnPropertyDescriptor(e, s);
    Object.defineProperty(n, s, r.get ? r : {
      enumerable: !0,
      get: function() {
        return e[s];
      }
    });
  }), n;
}
var et = { exports: {} }, ls;
function za() {
  if (ls) return et.exports;
  ls = 1;
  var e = String, t = function() {
    return { isColorSupported: !1, reset: e, bold: e, dim: e, italic: e, underline: e, inverse: e, hidden: e, strikethrough: e, black: e, red: e, green: e, yellow: e, blue: e, magenta: e, cyan: e, white: e, gray: e, bgBlack: e, bgRed: e, bgGreen: e, bgYellow: e, bgBlue: e, bgMagenta: e, bgCyan: e, bgWhite: e };
  };
  return et.exports = t(), et.exports.createColors = t, et.exports;
}
const Wa = {}, ja = /* @__PURE__ */ Object.freeze(/* @__PURE__ */ Object.defineProperty({
  __proto__: null,
  default: Wa
}, Symbol.toStringTag, { value: "Module" })), me = /* @__PURE__ */ Ba(ja);
var cr, us;
function fn() {
  if (us) return cr;
  us = 1;
  let e = /* @__PURE__ */ za(), t = me;
  class n extends Error {
    constructor(r, o, c, d, l, p) {
      super(r), this.name = "CssSyntaxError", this.reason = r, l && (this.file = l), d && (this.source = d), p && (this.plugin = p), typeof o < "u" && typeof c < "u" && (typeof o == "number" ? (this.line = o, this.column = c) : (this.line = o.line, this.column = o.column, this.endLine = c.line, this.endColumn = c.column)), this.setMessage(), Error.captureStackTrace && Error.captureStackTrace(this, n);
    }
    setMessage() {
      this.message = this.plugin ? this.plugin + ": " : "", this.message += this.file ? this.file : "<css input>", typeof this.line < "u" && (this.message += ":" + this.line + ":" + this.column), this.message += ": " + this.reason;
    }
    showSourceCode(r) {
      if (!this.source) return "";
      let o = this.source;
      r == null && (r = e.isColorSupported), t && r && (o = t(o));
      let c = o.split(/\r?\n/), d = Math.max(this.line - 3, 0), l = Math.min(this.line + 2, c.length), p = String(l).length, i, h;
      if (r) {
        let { bold: u, gray: a, red: m } = e.createColors(!0);
        i = (f) => u(m(f)), h = (f) => a(f);
      } else
        i = h = (u) => u;
      return c.slice(d, l).map((u, a) => {
        let m = d + 1 + a, f = " " + (" " + m).slice(-p) + " | ";
        if (m === this.line) {
          let g = h(f.replace(/\d/g, " ")) + u.slice(0, this.column - 1).replace(/[^\t]/g, " ");
          return i(">") + h(f) + u + `
 ` + g + i("^");
        }
        return " " + h(f) + u;
      }).join(`
`);
    }
    toString() {
      let r = this.showSourceCode();
      return r && (r = `

` + r + `
`), this.name + ": " + this.message + r;
    }
  }
  return cr = n, n.default = n, cr;
}
var tt = {}, cs;
function hn() {
  return cs || (cs = 1, tt.isClean = Symbol("isClean"), tt.my = Symbol("my")), tt;
}
var fr, fs;
function Ti() {
  if (fs) return fr;
  fs = 1;
  const e = {
    after: `
`,
    beforeClose: `
`,
    beforeComment: `
`,
    beforeDecl: `
`,
    beforeOpen: " ",
    beforeRule: `
`,
    colon: ": ",
    commentLeft: " ",
    commentRight: " ",
    emptyBody: "",
    indent: "    ",
    semicolon: !1
  };
  function t(s) {
    return s[0].toUpperCase() + s.slice(1);
  }
  class n {
    constructor(r) {
      this.builder = r;
    }
    atrule(r, o) {
      let c = "@" + r.name, d = r.params ? this.rawValue(r, "params") : "";
      if (typeof r.raws.afterName < "u" ? c += r.raws.afterName : d && (c += " "), r.nodes)
        this.block(r, c + d);
      else {
        let l = (r.raws.between || "") + (o ? ";" : "");
        this.builder(c + d + l, r);
      }
    }
    beforeAfter(r, o) {
      let c;
      r.type === "decl" ? c = this.raw(r, null, "beforeDecl") : r.type === "comment" ? c = this.raw(r, null, "beforeComment") : o === "before" ? c = this.raw(r, null, "beforeRule") : c = this.raw(r, null, "beforeClose");
      let d = r.parent, l = 0;
      for (; d && d.type !== "root"; )
        l += 1, d = d.parent;
      if (c.includes(`
`)) {
        let p = this.raw(r, null, "indent");
        if (p.length)
          for (let i = 0; i < l; i++) c += p;
      }
      return c;
    }
    block(r, o) {
      let c = this.raw(r, "between", "beforeOpen");
      this.builder(o + c + "{", r, "start");
      let d;
      r.nodes && r.nodes.length ? (this.body(r), d = this.raw(r, "after")) : d = this.raw(r, "after", "emptyBody"), d && this.builder(d), this.builder("}", r, "end");
    }
    body(r) {
      let o = r.nodes.length - 1;
      for (; o > 0 && r.nodes[o].type === "comment"; )
        o -= 1;
      let c = this.raw(r, "semicolon");
      for (let d = 0; d < r.nodes.length; d++) {
        let l = r.nodes[d], p = this.raw(l, "before");
        p && this.builder(p), this.stringify(l, o !== d || c);
      }
    }
    comment(r) {
      let o = this.raw(r, "left", "commentLeft"), c = this.raw(r, "right", "commentRight");
      this.builder("/*" + o + r.text + c + "*/", r);
    }
    decl(r, o) {
      let c = this.raw(r, "between", "colon"), d = r.prop + c + this.rawValue(r, "value");
      r.important && (d += r.raws.important || " !important"), o && (d += ";"), this.builder(d, r);
    }
    document(r) {
      this.body(r);
    }
    raw(r, o, c) {
      let d;
      if (c || (c = o), o && (d = r.raws[o], typeof d < "u"))
        return d;
      let l = r.parent;
      if (c === "before" && (!l || l.type === "root" && l.first === r || l && l.type === "document"))
        return "";
      if (!l) return e[c];
      let p = r.root();
      if (p.rawCache || (p.rawCache = {}), typeof p.rawCache[c] < "u")
        return p.rawCache[c];
      if (c === "before" || c === "after")
        return this.beforeAfter(r, c);
      {
        let i = "raw" + t(c);
        this[i] ? d = this[i](p, r) : p.walk((h) => {
          if (d = h.raws[o], typeof d < "u") return !1;
        });
      }
      return typeof d > "u" && (d = e[c]), p.rawCache[c] = d, d;
    }
    rawBeforeClose(r) {
      let o;
      return r.walk((c) => {
        if (c.nodes && c.nodes.length > 0 && typeof c.raws.after < "u")
          return o = c.raws.after, o.includes(`
`) && (o = o.replace(/[^\n]+$/, "")), !1;
      }), o && (o = o.replace(/\S/g, "")), o;
    }
    rawBeforeComment(r, o) {
      let c;
      return r.walkComments((d) => {
        if (typeof d.raws.before < "u")
          return c = d.raws.before, c.includes(`
`) && (c = c.replace(/[^\n]+$/, "")), !1;
      }), typeof c > "u" ? c = this.raw(o, null, "beforeDecl") : c && (c = c.replace(/\S/g, "")), c;
    }
    rawBeforeDecl(r, o) {
      let c;
      return r.walkDecls((d) => {
        if (typeof d.raws.before < "u")
          return c = d.raws.before, c.includes(`
`) && (c = c.replace(/[^\n]+$/, "")), !1;
      }), typeof c > "u" ? c = this.raw(o, null, "beforeRule") : c && (c = c.replace(/\S/g, "")), c;
    }
    rawBeforeOpen(r) {
      let o;
      return r.walk((c) => {
        if (c.type !== "decl" && (o = c.raws.between, typeof o < "u"))
          return !1;
      }), o;
    }
    rawBeforeRule(r) {
      let o;
      return r.walk((c) => {
        if (c.nodes && (c.parent !== r || r.first !== c) && typeof c.raws.before < "u")
          return o = c.raws.before, o.includes(`
`) && (o = o.replace(/[^\n]+$/, "")), !1;
      }), o && (o = o.replace(/\S/g, "")), o;
    }
    rawColon(r) {
      let o;
      return r.walkDecls((c) => {
        if (typeof c.raws.between < "u")
          return o = c.raws.between.replace(/[^\s:]/g, ""), !1;
      }), o;
    }
    rawEmptyBody(r) {
      let o;
      return r.walk((c) => {
        if (c.nodes && c.nodes.length === 0 && (o = c.raws.after, typeof o < "u"))
          return !1;
      }), o;
    }
    rawIndent(r) {
      if (r.raws.indent) return r.raws.indent;
      let o;
      return r.walk((c) => {
        let d = c.parent;
        if (d && d !== r && d.parent && d.parent === r && typeof c.raws.before < "u") {
          let l = c.raws.before.split(`
`);
          return o = l[l.length - 1], o = o.replace(/\S/g, ""), !1;
        }
      }), o;
    }
    rawSemicolon(r) {
      let o;
      return r.walk((c) => {
        if (c.nodes && c.nodes.length && c.last.type === "decl" && (o = c.raws.semicolon, typeof o < "u"))
          return !1;
      }), o;
    }
    rawValue(r, o) {
      let c = r[o], d = r.raws[o];
      return d && d.value === c ? d.raw : c;
    }
    root(r) {
      this.body(r), r.raws.after && this.builder(r.raws.after);
    }
    rule(r) {
      this.block(r, this.rawValue(r, "selector")), r.raws.ownSemicolon && this.builder(r.raws.ownSemicolon, r, "end");
    }
    stringify(r, o) {
      if (!this[r.type])
        throw new Error(
          "Unknown AST node type " + r.type + ". Maybe you need to change PostCSS stringifier."
        );
      this[r.type](r, o);
    }
  }
  return fr = n, n.default = n, fr;
}
var hr, hs;
function Et() {
  if (hs) return hr;
  hs = 1;
  let e = Ti();
  function t(n, s) {
    new e(s).stringify(n);
  }
  return hr = t, t.default = t, hr;
}
var dr, ds;
function Ot() {
  if (ds) return dr;
  ds = 1;
  let { isClean: e, my: t } = hn(), n = fn(), s = Ti(), r = Et();
  function o(d, l) {
    let p = new d.constructor();
    for (let i in d) {
      if (!Object.prototype.hasOwnProperty.call(d, i) || i === "proxyCache") continue;
      let h = d[i], u = typeof h;
      i === "parent" && u === "object" ? l && (p[i] = l) : i === "source" ? p[i] = h : Array.isArray(h) ? p[i] = h.map((a) => o(a, p)) : (u === "object" && h !== null && (h = o(h)), p[i] = h);
    }
    return p;
  }
  class c {
    constructor(l = {}) {
      this.raws = {}, this[e] = !1, this[t] = !0;
      for (let p in l)
        if (p === "nodes") {
          this.nodes = [];
          for (let i of l[p])
            typeof i.clone == "function" ? this.append(i.clone()) : this.append(i);
        } else
          this[p] = l[p];
    }
    addToError(l) {
      if (l.postcssNode = this, l.stack && this.source && /\n\s{4}at /.test(l.stack)) {
        let p = this.source;
        l.stack = l.stack.replace(
          /\n\s{4}at /,
          `$&${p.input.from}:${p.start.line}:${p.start.column}$&`
        );
      }
      return l;
    }
    after(l) {
      return this.parent.insertAfter(this, l), this;
    }
    assign(l = {}) {
      for (let p in l)
        this[p] = l[p];
      return this;
    }
    before(l) {
      return this.parent.insertBefore(this, l), this;
    }
    cleanRaws(l) {
      delete this.raws.before, delete this.raws.after, l || delete this.raws.between;
    }
    clone(l = {}) {
      let p = o(this);
      for (let i in l)
        p[i] = l[i];
      return p;
    }
    cloneAfter(l = {}) {
      let p = this.clone(l);
      return this.parent.insertAfter(this, p), p;
    }
    cloneBefore(l = {}) {
      let p = this.clone(l);
      return this.parent.insertBefore(this, p), p;
    }
    error(l, p = {}) {
      if (this.source) {
        let { end: i, start: h } = this.rangeBy(p);
        return this.source.input.error(
          l,
          { column: h.column, line: h.line },
          { column: i.column, line: i.line },
          p
        );
      }
      return new n(l);
    }
    getProxyProcessor() {
      return {
        get(l, p) {
          return p === "proxyOf" ? l : p === "root" ? () => l.root().toProxy() : l[p];
        },
        set(l, p, i) {
          return l[p] === i || (l[p] = i, (p === "prop" || p === "value" || p === "name" || p === "params" || p === "important" || /* c8 ignore next */
          p === "text") && l.markDirty()), !0;
        }
      };
    }
    markDirty() {
      if (this[e]) {
        this[e] = !1;
        let l = this;
        for (; l = l.parent; )
          l[e] = !1;
      }
    }
    next() {
      if (!this.parent) return;
      let l = this.parent.index(this);
      return this.parent.nodes[l + 1];
    }
    positionBy(l, p) {
      let i = this.source.start;
      if (l.index)
        i = this.positionInside(l.index, p);
      else if (l.word) {
        p = this.toString();
        let h = p.indexOf(l.word);
        h !== -1 && (i = this.positionInside(h, p));
      }
      return i;
    }
    positionInside(l, p) {
      let i = p || this.toString(), h = this.source.start.column, u = this.source.start.line;
      for (let a = 0; a < l; a++)
        i[a] === `
` ? (h = 1, u += 1) : h += 1;
      return { column: h, line: u };
    }
    prev() {
      if (!this.parent) return;
      let l = this.parent.index(this);
      return this.parent.nodes[l - 1];
    }
    rangeBy(l) {
      let p = {
        column: this.source.start.column,
        line: this.source.start.line
      }, i = this.source.end ? {
        column: this.source.end.column + 1,
        line: this.source.end.line
      } : {
        column: p.column + 1,
        line: p.line
      };
      if (l.word) {
        let h = this.toString(), u = h.indexOf(l.word);
        u !== -1 && (p = this.positionInside(u, h), i = this.positionInside(u + l.word.length, h));
      } else
        l.start ? p = {
          column: l.start.column,
          line: l.start.line
        } : l.index && (p = this.positionInside(l.index)), l.end ? i = {
          column: l.end.column,
          line: l.end.line
        } : typeof l.endIndex == "number" ? i = this.positionInside(l.endIndex) : l.index && (i = this.positionInside(l.index + 1));
      return (i.line < p.line || i.line === p.line && i.column <= p.column) && (i = { column: p.column + 1, line: p.line }), { end: i, start: p };
    }
    raw(l, p) {
      return new s().raw(this, l, p);
    }
    remove() {
      return this.parent && this.parent.removeChild(this), this.parent = void 0, this;
    }
    replaceWith(...l) {
      if (this.parent) {
        let p = this, i = !1;
        for (let h of l)
          h === this ? i = !0 : i ? (this.parent.insertAfter(p, h), p = h) : this.parent.insertBefore(p, h);
        i || this.remove();
      }
      return this;
    }
    root() {
      let l = this;
      for (; l.parent && l.parent.type !== "document"; )
        l = l.parent;
      return l;
    }
    toJSON(l, p) {
      let i = {}, h = p == null;
      p = p || /* @__PURE__ */ new Map();
      let u = 0;
      for (let a in this) {
        if (!Object.prototype.hasOwnProperty.call(this, a) || a === "parent" || a === "proxyCache") continue;
        let m = this[a];
        if (Array.isArray(m))
          i[a] = m.map((f) => typeof f == "object" && f.toJSON ? f.toJSON(null, p) : f);
        else if (typeof m == "object" && m.toJSON)
          i[a] = m.toJSON(null, p);
        else if (a === "source") {
          let f = p.get(m.input);
          f == null && (f = u, p.set(m.input, u), u++), i[a] = {
            end: m.end,
            inputId: f,
            start: m.start
          };
        } else
          i[a] = m;
      }
      return h && (i.inputs = [...p.keys()].map((a) => a.toJSON())), i;
    }
    toProxy() {
      return this.proxyCache || (this.proxyCache = new Proxy(this, this.getProxyProcessor())), this.proxyCache;
    }
    toString(l = r) {
      l.stringify && (l = l.stringify);
      let p = "";
      return l(this, (i) => {
        p += i;
      }), p;
    }
    warn(l, p, i) {
      let h = { node: this };
      for (let u in i) h[u] = i[u];
      return l.warn(p, h);
    }
    get proxyOf() {
      return this;
    }
  }
  return dr = c, c.default = c, dr;
}
var pr, ps;
function Mt() {
  if (ps) return pr;
  ps = 1;
  let e = Ot();
  class t extends e {
    constructor(s) {
      s && typeof s.value < "u" && typeof s.value != "string" && (s = { ...s, value: String(s.value) }), super(s), this.type = "decl";
    }
    get variable() {
      return this.prop.startsWith("--") || this.prop[0] === "$";
    }
  }
  return pr = t, t.default = t, pr;
}
var mr, ms;
function qa() {
  if (ms) return mr;
  ms = 1;
  let e = "useandom-26T198340PX75pxJACKVERYMINDBUSHWOLF_GQZbfghjklqvwyzrict";
  return mr = { nanoid: (s = 21) => {
    let r = "", o = s;
    for (; o--; )
      r += e[Math.random() * 64 | 0];
    return r;
  }, customAlphabet: (s, r = 21) => (o = r) => {
    let c = "", d = o;
    for (; d--; )
      c += s[Math.random() * s.length | 0];
    return c;
  } }, mr;
}
var gr, gs;
function _i() {
  if (gs) return gr;
  gs = 1;
  let { SourceMapConsumer: e, SourceMapGenerator: t } = me, { existsSync: n, readFileSync: s } = me, { dirname: r, join: o } = me;
  function c(l) {
    return Buffer ? Buffer.from(l, "base64").toString() : window.atob(l);
  }
  class d {
    constructor(p, i) {
      if (i.map === !1) return;
      this.loadAnnotation(p), this.inline = this.startWith(this.annotation, "data:");
      let h = i.map ? i.map.prev : void 0, u = this.loadMap(i.from, h);
      !this.mapFile && i.from && (this.mapFile = i.from), this.mapFile && (this.root = r(this.mapFile)), u && (this.text = u);
    }
    consumer() {
      return this.consumerCache || (this.consumerCache = new e(this.text)), this.consumerCache;
    }
    decodeInline(p) {
      let i = /^data:application\/json;charset=utf-?8;base64,/, h = /^data:application\/json;base64,/, u = /^data:application\/json;charset=utf-?8,/, a = /^data:application\/json,/;
      if (u.test(p) || a.test(p))
        return decodeURIComponent(p.substr(RegExp.lastMatch.length));
      if (i.test(p) || h.test(p))
        return c(p.substr(RegExp.lastMatch.length));
      let m = p.match(/data:application\/json;([^,]+),/)[1];
      throw new Error("Unsupported source map encoding " + m);
    }
    getAnnotationURL(p) {
      return p.replace(/^\/\*\s*# sourceMappingURL=/, "").trim();
    }
    isMap(p) {
      return typeof p != "object" ? !1 : typeof p.mappings == "string" || typeof p._mappings == "string" || Array.isArray(p.sections);
    }
    loadAnnotation(p) {
      let i = p.match(/\/\*\s*# sourceMappingURL=/gm);
      if (!i) return;
      let h = p.lastIndexOf(i.pop()), u = p.indexOf("*/", h);
      h > -1 && u > -1 && (this.annotation = this.getAnnotationURL(p.substring(h, u)));
    }
    loadFile(p) {
      if (this.root = r(p), n(p))
        return this.mapFile = p, s(p, "utf-8").toString().trim();
    }
    loadMap(p, i) {
      if (i === !1) return !1;
      if (i) {
        if (typeof i == "string")
          return i;
        if (typeof i == "function") {
          let h = i(p);
          if (h) {
            let u = this.loadFile(h);
            if (!u)
              throw new Error(
                "Unable to load previous source map: " + h.toString()
              );
            return u;
          }
        } else {
          if (i instanceof e)
            return t.fromSourceMap(i).toString();
          if (i instanceof t)
            return i.toString();
          if (this.isMap(i))
            return JSON.stringify(i);
          throw new Error(
            "Unsupported previous source map format: " + i.toString()
          );
        }
      } else {
        if (this.inline)
          return this.decodeInline(this.annotation);
        if (this.annotation) {
          let h = this.annotation;
          return p && (h = o(r(p), h)), this.loadFile(h);
        }
      }
    }
    startWith(p, i) {
      return p ? p.substr(0, i.length) === i : !1;
    }
    withContent() {
      return !!(this.consumer().sourcesContent && this.consumer().sourcesContent.length > 0);
    }
  }
  return gr = d, d.default = d, gr;
}
var yr, ys;
function It() {
  if (ys) return yr;
  ys = 1;
  let { SourceMapConsumer: e, SourceMapGenerator: t } = me, { fileURLToPath: n, pathToFileURL: s } = me, { isAbsolute: r, resolve: o } = me, { nanoid: c } = /* @__PURE__ */ qa(), d = me, l = fn(), p = _i(), i = Symbol("fromOffsetCache"), h = !!(e && t), u = !!(o && r);
  class a {
    constructor(f, g = {}) {
      if (f === null || typeof f > "u" || typeof f == "object" && !f.toString)
        throw new Error(`PostCSS received ${f} instead of CSS string`);
      if (this.css = f.toString(), this.css[0] === "\uFEFF" || this.css[0] === "￾" ? (this.hasBOM = !0, this.css = this.css.slice(1)) : this.hasBOM = !1, g.from && (!u || /^\w+:\/\//.test(g.from) || r(g.from) ? this.file = g.from : this.file = o(g.from)), u && h) {
        let v = new p(this.css, g);
        if (v.text) {
          this.map = v;
          let b = v.consumer().file;
          !this.file && b && (this.file = this.mapResolve(b));
        }
      }
      this.file || (this.id = "<input css " + c(6) + ">"), this.map && (this.map.file = this.from);
    }
    error(f, g, v, b = {}) {
      let S, x, w;
      if (g && typeof g == "object") {
        let C = g, E = v;
        if (typeof C.offset == "number") {
          let I = this.fromOffset(C.offset);
          g = I.line, v = I.col;
        } else
          g = C.line, v = C.column;
        if (typeof E.offset == "number") {
          let I = this.fromOffset(E.offset);
          x = I.line, w = I.col;
        } else
          x = E.line, w = E.column;
      } else if (!v) {
        let C = this.fromOffset(g);
        g = C.line, v = C.col;
      }
      let y = this.origin(g, v, x, w);
      return y ? S = new l(
        f,
        y.endLine === void 0 ? y.line : { column: y.column, line: y.line },
        y.endLine === void 0 ? y.column : { column: y.endColumn, line: y.endLine },
        y.source,
        y.file,
        b.plugin
      ) : S = new l(
        f,
        x === void 0 ? g : { column: v, line: g },
        x === void 0 ? v : { column: w, line: x },
        this.css,
        this.file,
        b.plugin
      ), S.input = { column: v, endColumn: w, endLine: x, line: g, source: this.css }, this.file && (s && (S.input.url = s(this.file).toString()), S.input.file = this.file), S;
    }
    fromOffset(f) {
      let g, v;
      if (this[i])
        v = this[i];
      else {
        let S = this.css.split(`
`);
        v = new Array(S.length);
        let x = 0;
        for (let w = 0, y = S.length; w < y; w++)
          v[w] = x, x += S[w].length + 1;
        this[i] = v;
      }
      g = v[v.length - 1];
      let b = 0;
      if (f >= g)
        b = v.length - 1;
      else {
        let S = v.length - 2, x;
        for (; b < S; )
          if (x = b + (S - b >> 1), f < v[x])
            S = x - 1;
          else if (f >= v[x + 1])
            b = x + 1;
          else {
            b = x;
            break;
          }
      }
      return {
        col: f - v[b] + 1,
        line: b + 1
      };
    }
    mapResolve(f) {
      return /^\w+:\/\//.test(f) ? f : o(this.map.consumer().sourceRoot || this.map.root || ".", f);
    }
    origin(f, g, v, b) {
      if (!this.map) return !1;
      let S = this.map.consumer(), x = S.originalPositionFor({ column: g, line: f });
      if (!x.source) return !1;
      let w;
      typeof v == "number" && (w = S.originalPositionFor({ column: b, line: v }));
      let y;
      r(x.source) ? y = s(x.source) : y = new URL(
        x.source,
        this.map.consumer().sourceRoot || s(this.map.mapFile)
      );
      let C = {
        column: x.column,
        endColumn: w && w.column,
        endLine: w && w.line,
        line: x.line,
        url: y.toString()
      };
      if (y.protocol === "file:")
        if (n)
          C.file = n(y);
        else
          throw new Error("file: protocol is not available in this PostCSS build");
      let E = S.sourceContentFor(x.source);
      return E && (C.source = E), C;
    }
    toJSON() {
      let f = {};
      for (let g of ["hasBOM", "css", "file", "id"])
        this[g] != null && (f[g] = this[g]);
      return this.map && (f.map = { ...this.map }, f.map.consumerCache && (f.map.consumerCache = void 0)), f;
    }
    get from() {
      return this.file || this.id;
    }
  }
  return yr = a, a.default = a, d && d.registerInput && d.registerInput(a), yr;
}
var wr, ws;
function Pi() {
  if (ws) return wr;
  ws = 1;
  let { SourceMapConsumer: e, SourceMapGenerator: t } = me, { dirname: n, relative: s, resolve: r, sep: o } = me, { pathToFileURL: c } = me, d = It(), l = !!(e && t), p = !!(n && r && s && o);
  class i {
    constructor(u, a, m, f) {
      this.stringify = u, this.mapOpts = m.map || {}, this.root = a, this.opts = m, this.css = f, this.originalCSS = f, this.usesFileUrls = !this.mapOpts.from && this.mapOpts.absolute, this.memoizedFileURLs = /* @__PURE__ */ new Map(), this.memoizedPaths = /* @__PURE__ */ new Map(), this.memoizedURLs = /* @__PURE__ */ new Map();
    }
    addAnnotation() {
      let u;
      this.isInline() ? u = "data:application/json;base64," + this.toBase64(this.map.toString()) : typeof this.mapOpts.annotation == "string" ? u = this.mapOpts.annotation : typeof this.mapOpts.annotation == "function" ? u = this.mapOpts.annotation(this.opts.to, this.root) : u = this.outputFile() + ".map";
      let a = `
`;
      this.css.includes(`\r
`) && (a = `\r
`), this.css += a + "/*# sourceMappingURL=" + u + " */";
    }
    applyPrevMaps() {
      for (let u of this.previous()) {
        let a = this.toUrl(this.path(u.file)), m = u.root || n(u.file), f;
        this.mapOpts.sourcesContent === !1 ? (f = new e(u.text), f.sourcesContent && (f.sourcesContent = null)) : f = u.consumer(), this.map.applySourceMap(f, a, this.toUrl(this.path(m)));
      }
    }
    clearAnnotation() {
      if (this.mapOpts.annotation !== !1)
        if (this.root) {
          let u;
          for (let a = this.root.nodes.length - 1; a >= 0; a--)
            u = this.root.nodes[a], u.type === "comment" && u.text.indexOf("# sourceMappingURL=") === 0 && this.root.removeChild(a);
        } else this.css && (this.css = this.css.replace(/\n*?\/\*#[\S\s]*?\*\/$/gm, ""));
    }
    generate() {
      if (this.clearAnnotation(), p && l && this.isMap())
        return this.generateMap();
      {
        let u = "";
        return this.stringify(this.root, (a) => {
          u += a;
        }), [u];
      }
    }
    generateMap() {
      if (this.root)
        this.generateString();
      else if (this.previous().length === 1) {
        let u = this.previous()[0].consumer();
        u.file = this.outputFile(), this.map = t.fromSourceMap(u, {
          ignoreInvalidMapping: !0
        });
      } else
        this.map = new t({
          file: this.outputFile(),
          ignoreInvalidMapping: !0
        }), this.map.addMapping({
          generated: { column: 0, line: 1 },
          original: { column: 0, line: 1 },
          source: this.opts.from ? this.toUrl(this.path(this.opts.from)) : "<no source>"
        });
      return this.isSourcesContent() && this.setSourcesContent(), this.root && this.previous().length > 0 && this.applyPrevMaps(), this.isAnnotation() && this.addAnnotation(), this.isInline() ? [this.css] : [this.css, this.map];
    }
    generateString() {
      this.css = "", this.map = new t({
        file: this.outputFile(),
        ignoreInvalidMapping: !0
      });
      let u = 1, a = 1, m = "<no source>", f = {
        generated: { column: 0, line: 0 },
        original: { column: 0, line: 0 },
        source: ""
      }, g, v;
      this.stringify(this.root, (b, S, x) => {
        if (this.css += b, S && x !== "end" && (f.generated.line = u, f.generated.column = a - 1, S.source && S.source.start ? (f.source = this.sourcePath(S), f.original.line = S.source.start.line, f.original.column = S.source.start.column - 1, this.map.addMapping(f)) : (f.source = m, f.original.line = 1, f.original.column = 0, this.map.addMapping(f))), g = b.match(/\n/g), g ? (u += g.length, v = b.lastIndexOf(`
`), a = b.length - v) : a += b.length, S && x !== "start") {
          let w = S.parent || { raws: {} };
          (!(S.type === "decl" || S.type === "atrule" && !S.nodes) || S !== w.last || w.raws.semicolon) && (S.source && S.source.end ? (f.source = this.sourcePath(S), f.original.line = S.source.end.line, f.original.column = S.source.end.column - 1, f.generated.line = u, f.generated.column = a - 2, this.map.addMapping(f)) : (f.source = m, f.original.line = 1, f.original.column = 0, f.generated.line = u, f.generated.column = a - 1, this.map.addMapping(f)));
        }
      });
    }
    isAnnotation() {
      return this.isInline() ? !0 : typeof this.mapOpts.annotation < "u" ? this.mapOpts.annotation : this.previous().length ? this.previous().some((u) => u.annotation) : !0;
    }
    isInline() {
      if (typeof this.mapOpts.inline < "u")
        return this.mapOpts.inline;
      let u = this.mapOpts.annotation;
      return typeof u < "u" && u !== !0 ? !1 : this.previous().length ? this.previous().some((a) => a.inline) : !0;
    }
    isMap() {
      return typeof this.opts.map < "u" ? !!this.opts.map : this.previous().length > 0;
    }
    isSourcesContent() {
      return typeof this.mapOpts.sourcesContent < "u" ? this.mapOpts.sourcesContent : this.previous().length ? this.previous().some((u) => u.withContent()) : !0;
    }
    outputFile() {
      return this.opts.to ? this.path(this.opts.to) : this.opts.from ? this.path(this.opts.from) : "to.css";
    }
    path(u) {
      if (this.mapOpts.absolute || u.charCodeAt(0) === 60 || /^\w+:\/\//.test(u)) return u;
      let a = this.memoizedPaths.get(u);
      if (a) return a;
      let m = this.opts.to ? n(this.opts.to) : ".";
      typeof this.mapOpts.annotation == "string" && (m = n(r(m, this.mapOpts.annotation)));
      let f = s(m, u);
      return this.memoizedPaths.set(u, f), f;
    }
    previous() {
      if (!this.previousMaps)
        if (this.previousMaps = [], this.root)
          this.root.walk((u) => {
            if (u.source && u.source.input.map) {
              let a = u.source.input.map;
              this.previousMaps.includes(a) || this.previousMaps.push(a);
            }
          });
        else {
          let u = new d(this.originalCSS, this.opts);
          u.map && this.previousMaps.push(u.map);
        }
      return this.previousMaps;
    }
    setSourcesContent() {
      let u = {};
      if (this.root)
        this.root.walk((a) => {
          if (a.source) {
            let m = a.source.input.from;
            if (m && !u[m]) {
              u[m] = !0;
              let f = this.usesFileUrls ? this.toFileUrl(m) : this.toUrl(this.path(m));
              this.map.setSourceContent(f, a.source.input.css);
            }
          }
        });
      else if (this.css) {
        let a = this.opts.from ? this.toUrl(this.path(this.opts.from)) : "<no source>";
        this.map.setSourceContent(a, this.css);
      }
    }
    sourcePath(u) {
      return this.mapOpts.from ? this.toUrl(this.mapOpts.from) : this.usesFileUrls ? this.toFileUrl(u.source.input.from) : this.toUrl(this.path(u.source.input.from));
    }
    toBase64(u) {
      return Buffer ? Buffer.from(u).toString("base64") : window.btoa(unescape(encodeURIComponent(u)));
    }
    toFileUrl(u) {
      let a = this.memoizedFileURLs.get(u);
      if (a) return a;
      if (c) {
        let m = c(u).toString();
        return this.memoizedFileURLs.set(u, m), m;
      } else
        throw new Error(
          "`map.absolute` option is not available in this PostCSS build"
        );
    }
    toUrl(u) {
      let a = this.memoizedURLs.get(u);
      if (a) return a;
      o === "\\" && (u = u.replace(/\\/g, "/"));
      let m = encodeURI(u).replace(/[#?]/g, encodeURIComponent);
      return this.memoizedURLs.set(u, m), m;
    }
  }
  return wr = i, wr;
}
var br, bs;
function At() {
  if (bs) return br;
  bs = 1;
  let e = Ot();
  class t extends e {
    constructor(s) {
      super(s), this.type = "comment";
    }
  }
  return br = t, t.default = t, br;
}
var Sr, Ss;
function Ae() {
  if (Ss) return Sr;
  Ss = 1;
  let { isClean: e, my: t } = hn(), n = Mt(), s = At(), r = Ot(), o, c, d, l;
  function p(u) {
    return u.map((a) => (a.nodes && (a.nodes = p(a.nodes)), delete a.source, a));
  }
  function i(u) {
    if (u[e] = !1, u.proxyOf.nodes)
      for (let a of u.proxyOf.nodes)
        i(a);
  }
  class h extends r {
    append(...a) {
      for (let m of a) {
        let f = this.normalize(m, this.last);
        for (let g of f) this.proxyOf.nodes.push(g);
      }
      return this.markDirty(), this;
    }
    cleanRaws(a) {
      if (super.cleanRaws(a), this.nodes)
        for (let m of this.nodes) m.cleanRaws(a);
    }
    each(a) {
      if (!this.proxyOf.nodes) return;
      let m = this.getIterator(), f, g;
      for (; this.indexes[m] < this.proxyOf.nodes.length && (f = this.indexes[m], g = a(this.proxyOf.nodes[f], f), g !== !1); )
        this.indexes[m] += 1;
      return delete this.indexes[m], g;
    }
    every(a) {
      return this.nodes.every(a);
    }
    getIterator() {
      this.lastEach || (this.lastEach = 0), this.indexes || (this.indexes = {}), this.lastEach += 1;
      let a = this.lastEach;
      return this.indexes[a] = 0, a;
    }
    getProxyProcessor() {
      return {
        get(a, m) {
          return m === "proxyOf" ? a : a[m] ? m === "each" || typeof m == "string" && m.startsWith("walk") ? (...f) => a[m](
            ...f.map((g) => typeof g == "function" ? (v, b) => g(v.toProxy(), b) : g)
          ) : m === "every" || m === "some" ? (f) => a[m](
            (g, ...v) => f(g.toProxy(), ...v)
          ) : m === "root" ? () => a.root().toProxy() : m === "nodes" ? a.nodes.map((f) => f.toProxy()) : m === "first" || m === "last" ? a[m].toProxy() : a[m] : a[m];
        },
        set(a, m, f) {
          return a[m] === f || (a[m] = f, (m === "name" || m === "params" || m === "selector") && a.markDirty()), !0;
        }
      };
    }
    index(a) {
      return typeof a == "number" ? a : (a.proxyOf && (a = a.proxyOf), this.proxyOf.nodes.indexOf(a));
    }
    insertAfter(a, m) {
      let f = this.index(a), g = this.normalize(m, this.proxyOf.nodes[f]).reverse();
      f = this.index(a);
      for (let b of g) this.proxyOf.nodes.splice(f + 1, 0, b);
      let v;
      for (let b in this.indexes)
        v = this.indexes[b], f < v && (this.indexes[b] = v + g.length);
      return this.markDirty(), this;
    }
    insertBefore(a, m) {
      let f = this.index(a), g = f === 0 ? "prepend" : !1, v = this.normalize(m, this.proxyOf.nodes[f], g).reverse();
      f = this.index(a);
      for (let S of v) this.proxyOf.nodes.splice(f, 0, S);
      let b;
      for (let S in this.indexes)
        b = this.indexes[S], f <= b && (this.indexes[S] = b + v.length);
      return this.markDirty(), this;
    }
    normalize(a, m) {
      if (typeof a == "string")
        a = p(o(a).nodes);
      else if (typeof a > "u")
        a = [];
      else if (Array.isArray(a)) {
        a = a.slice(0);
        for (let g of a)
          g.parent && g.parent.removeChild(g, "ignore");
      } else if (a.type === "root" && this.type !== "document") {
        a = a.nodes.slice(0);
        for (let g of a)
          g.parent && g.parent.removeChild(g, "ignore");
      } else if (a.type)
        a = [a];
      else if (a.prop) {
        if (typeof a.value > "u")
          throw new Error("Value field is missed in node creation");
        typeof a.value != "string" && (a.value = String(a.value)), a = [new n(a)];
      } else if (a.selector)
        a = [new c(a)];
      else if (a.name)
        a = [new d(a)];
      else if (a.text)
        a = [new s(a)];
      else
        throw new Error("Unknown node type in node creation");
      return a.map((g) => (g[t] || h.rebuild(g), g = g.proxyOf, g.parent && g.parent.removeChild(g), g[e] && i(g), typeof g.raws.before > "u" && m && typeof m.raws.before < "u" && (g.raws.before = m.raws.before.replace(/\S/g, "")), g.parent = this.proxyOf, g));
    }
    prepend(...a) {
      a = a.reverse();
      for (let m of a) {
        let f = this.normalize(m, this.first, "prepend").reverse();
        for (let g of f) this.proxyOf.nodes.unshift(g);
        for (let g in this.indexes)
          this.indexes[g] = this.indexes[g] + f.length;
      }
      return this.markDirty(), this;
    }
    push(a) {
      return a.parent = this, this.proxyOf.nodes.push(a), this;
    }
    removeAll() {
      for (let a of this.proxyOf.nodes) a.parent = void 0;
      return this.proxyOf.nodes = [], this.markDirty(), this;
    }
    removeChild(a) {
      a = this.index(a), this.proxyOf.nodes[a].parent = void 0, this.proxyOf.nodes.splice(a, 1);
      let m;
      for (let f in this.indexes)
        m = this.indexes[f], m >= a && (this.indexes[f] = m - 1);
      return this.markDirty(), this;
    }
    replaceValues(a, m, f) {
      return f || (f = m, m = {}), this.walkDecls((g) => {
        m.props && !m.props.includes(g.prop) || m.fast && !g.value.includes(m.fast) || (g.value = g.value.replace(a, f));
      }), this.markDirty(), this;
    }
    some(a) {
      return this.nodes.some(a);
    }
    walk(a) {
      return this.each((m, f) => {
        let g;
        try {
          g = a(m, f);
        } catch (v) {
          throw m.addToError(v);
        }
        return g !== !1 && m.walk && (g = m.walk(a)), g;
      });
    }
    walkAtRules(a, m) {
      return m ? a instanceof RegExp ? this.walk((f, g) => {
        if (f.type === "atrule" && a.test(f.name))
          return m(f, g);
      }) : this.walk((f, g) => {
        if (f.type === "atrule" && f.name === a)
          return m(f, g);
      }) : (m = a, this.walk((f, g) => {
        if (f.type === "atrule")
          return m(f, g);
      }));
    }
    walkComments(a) {
      return this.walk((m, f) => {
        if (m.type === "comment")
          return a(m, f);
      });
    }
    walkDecls(a, m) {
      return m ? a instanceof RegExp ? this.walk((f, g) => {
        if (f.type === "decl" && a.test(f.prop))
          return m(f, g);
      }) : this.walk((f, g) => {
        if (f.type === "decl" && f.prop === a)
          return m(f, g);
      }) : (m = a, this.walk((f, g) => {
        if (f.type === "decl")
          return m(f, g);
      }));
    }
    walkRules(a, m) {
      return m ? a instanceof RegExp ? this.walk((f, g) => {
        if (f.type === "rule" && a.test(f.selector))
          return m(f, g);
      }) : this.walk((f, g) => {
        if (f.type === "rule" && f.selector === a)
          return m(f, g);
      }) : (m = a, this.walk((f, g) => {
        if (f.type === "rule")
          return m(f, g);
      }));
    }
    get first() {
      if (this.proxyOf.nodes)
        return this.proxyOf.nodes[0];
    }
    get last() {
      if (this.proxyOf.nodes)
        return this.proxyOf.nodes[this.proxyOf.nodes.length - 1];
    }
  }
  return h.registerParse = (u) => {
    o = u;
  }, h.registerRule = (u) => {
    c = u;
  }, h.registerAtRule = (u) => {
    d = u;
  }, h.registerRoot = (u) => {
    l = u;
  }, Sr = h, h.default = h, h.rebuild = (u) => {
    u.type === "atrule" ? Object.setPrototypeOf(u, d.prototype) : u.type === "rule" ? Object.setPrototypeOf(u, c.prototype) : u.type === "decl" ? Object.setPrototypeOf(u, n.prototype) : u.type === "comment" ? Object.setPrototypeOf(u, s.prototype) : u.type === "root" && Object.setPrototypeOf(u, l.prototype), u[t] = !0, u.nodes && u.nodes.forEach((a) => {
      h.rebuild(a);
    });
  }, Sr;
}
var vr, vs;
function dn() {
  if (vs) return vr;
  vs = 1;
  let e = Ae(), t, n;
  class s extends e {
    constructor(o) {
      super({ type: "document", ...o }), this.nodes || (this.nodes = []);
    }
    toResult(o = {}) {
      return new t(new n(), this, o).stringify();
    }
  }
  return s.registerLazyResult = (r) => {
    t = r;
  }, s.registerProcessor = (r) => {
    n = r;
  }, vr = s, s.default = s, vr;
}
var Cr, Cs;
function Di() {
  if (Cs) return Cr;
  Cs = 1;
  let e = {};
  return Cr = function(n) {
    e[n] || (e[n] = !0, typeof console < "u" && console.warn && console.warn(n));
  }, Cr;
}
var xr, xs;
function Ui() {
  if (xs) return xr;
  xs = 1;
  class e {
    constructor(n, s = {}) {
      if (this.type = "warning", this.text = n, s.node && s.node.source) {
        let r = s.node.rangeBy(s);
        this.line = r.start.line, this.column = r.start.column, this.endLine = r.end.line, this.endColumn = r.end.column;
      }
      for (let r in s) this[r] = s[r];
    }
    toString() {
      return this.node ? this.node.error(this.text, {
        index: this.index,
        plugin: this.plugin,
        word: this.word
      }).message : this.plugin ? this.plugin + ": " + this.text : this.text;
    }
  }
  return xr = e, e.default = e, xr;
}
var Rr, Rs;
function pn() {
  if (Rs) return Rr;
  Rs = 1;
  let e = Ui();
  class t {
    constructor(s, r, o) {
      this.processor = s, this.messages = [], this.root = r, this.opts = o, this.css = void 0, this.map = void 0;
    }
    toString() {
      return this.css;
    }
    warn(s, r = {}) {
      r.plugin || this.lastPlugin && this.lastPlugin.postcssPlugin && (r.plugin = this.lastPlugin.postcssPlugin);
      let o = new e(s, r);
      return this.messages.push(o), o;
    }
    warnings() {
      return this.messages.filter((s) => s.type === "warning");
    }
    get content() {
      return this.css;
    }
  }
  return Rr = t, t.default = t, Rr;
}
var Er, Es;
function Ha() {
  if (Es) return Er;
  Es = 1;
  const e = 39, t = 34, n = 92, s = 47, r = 10, o = 32, c = 12, d = 9, l = 13, p = 91, i = 93, h = 40, u = 41, a = 123, m = 125, f = 59, g = 42, v = 58, b = 64, S = /[\t\n\f\r "#'()/;[\\\]{}]/g, x = /[\t\n\f\r !"#'():;@[\\\]{}]|\/(?=\*)/g, w = /.[\r\n"'(/\\]/, y = /[\da-f]/i;
  return Er = function(E, I = {}) {
    let O = E.css.valueOf(), L = I.ignoreErrors, N, R, oe, te, z, k, T, W, P, U, X = O.length, M = 0, ae = [], K = [];
    function Ee() {
      return M;
    }
    function re(_) {
      throw E.error("Unclosed " + _, M);
    }
    function he() {
      return K.length === 0 && M >= X;
    }
    function Oe(_) {
      if (K.length) return K.pop();
      if (M >= X) return;
      let Q = _ ? _.ignoreUnclosed : !1;
      switch (N = O.charCodeAt(M), N) {
        case r:
        case o:
        case d:
        case l:
        case c: {
          R = M;
          do
            R += 1, N = O.charCodeAt(R);
          while (N === o || N === r || N === d || N === l || N === c);
          U = ["space", O.slice(M, R)], M = R - 1;
          break;
        }
        case p:
        case i:
        case a:
        case m:
        case v:
        case f:
        case u: {
          let j = String.fromCharCode(N);
          U = [j, j, M];
          break;
        }
        case h: {
          if (W = ae.length ? ae.pop()[1] : "", P = O.charCodeAt(M + 1), W === "url" && P !== e && P !== t && P !== o && P !== r && P !== d && P !== c && P !== l) {
            R = M;
            do {
              if (k = !1, R = O.indexOf(")", R + 1), R === -1)
                if (L || Q) {
                  R = M;
                  break;
                } else
                  re("bracket");
              for (T = R; O.charCodeAt(T - 1) === n; )
                T -= 1, k = !k;
            } while (k);
            U = ["brackets", O.slice(M, R + 1), M, R], M = R;
          } else
            R = O.indexOf(")", M + 1), te = O.slice(M, R + 1), R === -1 || w.test(te) ? U = ["(", "(", M] : (U = ["brackets", te, M, R], M = R);
          break;
        }
        case e:
        case t: {
          oe = N === e ? "'" : '"', R = M;
          do {
            if (k = !1, R = O.indexOf(oe, R + 1), R === -1)
              if (L || Q) {
                R = M + 1;
                break;
              } else
                re("string");
            for (T = R; O.charCodeAt(T - 1) === n; )
              T -= 1, k = !k;
          } while (k);
          U = ["string", O.slice(M, R + 1), M, R], M = R;
          break;
        }
        case b: {
          S.lastIndex = M + 1, S.test(O), S.lastIndex === 0 ? R = O.length - 1 : R = S.lastIndex - 2, U = ["at-word", O.slice(M, R + 1), M, R], M = R;
          break;
        }
        case n: {
          for (R = M, z = !0; O.charCodeAt(R + 1) === n; )
            R += 1, z = !z;
          if (N = O.charCodeAt(R + 1), z && N !== s && N !== o && N !== r && N !== d && N !== l && N !== c && (R += 1, y.test(O.charAt(R)))) {
            for (; y.test(O.charAt(R + 1)); )
              R += 1;
            O.charCodeAt(R + 1) === o && (R += 1);
          }
          U = ["word", O.slice(M, R + 1), M, R], M = R;
          break;
        }
        default: {
          N === s && O.charCodeAt(M + 1) === g ? (R = O.indexOf("*/", M + 2) + 1, R === 0 && (L || Q ? R = O.length : re("comment")), U = ["comment", O.slice(M, R + 1), M, R], M = R) : (x.lastIndex = M + 1, x.test(O), x.lastIndex === 0 ? R = O.length - 1 : R = x.lastIndex - 2, U = ["word", O.slice(M, R + 1), M, R], ae.push(U), M = R);
          break;
        }
      }
      return M++, U;
    }
    function Se(_) {
      K.push(_);
    }
    return {
      back: Se,
      endOfFile: he,
      nextToken: Oe,
      position: Ee
    };
  }, Er;
}
var Or, Os;
function mn() {
  if (Os) return Or;
  Os = 1;
  let e = Ae();
  class t extends e {
    constructor(s) {
      super(s), this.type = "atrule";
    }
    append(...s) {
      return this.proxyOf.nodes || (this.nodes = []), super.append(...s);
    }
    prepend(...s) {
      return this.proxyOf.nodes || (this.nodes = []), super.prepend(...s);
    }
  }
  return Or = t, t.default = t, e.registerAtRule(t), Or;
}
var Mr, Ms;
function Ge() {
  if (Ms) return Mr;
  Ms = 1;
  let e = Ae(), t, n;
  class s extends e {
    constructor(o) {
      super(o), this.type = "root", this.nodes || (this.nodes = []);
    }
    normalize(o, c, d) {
      let l = super.normalize(o);
      if (c) {
        if (d === "prepend")
          this.nodes.length > 1 ? c.raws.before = this.nodes[1].raws.before : delete c.raws.before;
        else if (this.first !== c)
          for (let p of l)
            p.raws.before = c.raws.before;
      }
      return l;
    }
    removeChild(o, c) {
      let d = this.index(o);
      return !c && d === 0 && this.nodes.length > 1 && (this.nodes[1].raws.before = this.nodes[d].raws.before), super.removeChild(o);
    }
    toResult(o = {}) {
      return new t(new n(), this, o).stringify();
    }
  }
  return s.registerLazyResult = (r) => {
    t = r;
  }, s.registerProcessor = (r) => {
    n = r;
  }, Mr = s, s.default = s, e.registerRoot(s), Mr;
}
var Ir, Is;
function $i() {
  if (Is) return Ir;
  Is = 1;
  let e = {
    comma(t) {
      return e.split(t, [","], !0);
    },
    space(t) {
      let n = [" ", `
`, "	"];
      return e.split(t, n);
    },
    split(t, n, s) {
      let r = [], o = "", c = !1, d = 0, l = !1, p = "", i = !1;
      for (let h of t)
        i ? i = !1 : h === "\\" ? i = !0 : l ? h === p && (l = !1) : h === '"' || h === "'" ? (l = !0, p = h) : h === "(" ? d += 1 : h === ")" ? d > 0 && (d -= 1) : d === 0 && n.includes(h) && (c = !0), c ? (o !== "" && r.push(o.trim()), o = "", c = !1) : o += h;
      return (s || o !== "") && r.push(o.trim()), r;
    }
  };
  return Ir = e, e.default = e, Ir;
}
var Ar, As;
function gn() {
  if (As) return Ar;
  As = 1;
  let e = Ae(), t = $i();
  class n extends e {
    constructor(r) {
      super(r), this.type = "rule", this.nodes || (this.nodes = []);
    }
    get selectors() {
      return t.comma(this.selector);
    }
    set selectors(r) {
      let o = this.selector ? this.selector.match(/,\s*/) : null, c = o ? o[0] : "," + this.raw("between", "beforeOpen");
      this.selector = r.join(c);
    }
  }
  return Ar = n, n.default = n, e.registerRule(n), Ar;
}
var kr, ks;
function Ga() {
  if (ks) return kr;
  ks = 1;
  let e = Mt(), t = Ha(), n = At(), s = mn(), r = Ge(), o = gn();
  const c = {
    empty: !0,
    space: !0
  };
  function d(p) {
    for (let i = p.length - 1; i >= 0; i--) {
      let h = p[i], u = h[3] || h[2];
      if (u) return u;
    }
  }
  class l {
    constructor(i) {
      this.input = i, this.root = new r(), this.current = this.root, this.spaces = "", this.semicolon = !1, this.createTokenizer(), this.root.source = { input: i, start: { column: 1, line: 1, offset: 0 } };
    }
    atrule(i) {
      let h = new s();
      h.name = i[1].slice(1), h.name === "" && this.unnamedAtrule(h, i), this.init(h, i[2]);
      let u, a, m, f = !1, g = !1, v = [], b = [];
      for (; !this.tokenizer.endOfFile(); ) {
        if (i = this.tokenizer.nextToken(), u = i[0], u === "(" || u === "[" ? b.push(u === "(" ? ")" : "]") : u === "{" && b.length > 0 ? b.push("}") : u === b[b.length - 1] && b.pop(), b.length === 0)
          if (u === ";") {
            h.source.end = this.getPosition(i[2]), h.source.end.offset++, this.semicolon = !0;
            break;
          } else if (u === "{") {
            g = !0;
            break;
          } else if (u === "}") {
            if (v.length > 0) {
              for (m = v.length - 1, a = v[m]; a && a[0] === "space"; )
                a = v[--m];
              a && (h.source.end = this.getPosition(a[3] || a[2]), h.source.end.offset++);
            }
            this.end(i);
            break;
          } else
            v.push(i);
        else
          v.push(i);
        if (this.tokenizer.endOfFile()) {
          f = !0;
          break;
        }
      }
      h.raws.between = this.spacesAndCommentsFromEnd(v), v.length ? (h.raws.afterName = this.spacesAndCommentsFromStart(v), this.raw(h, "params", v), f && (i = v[v.length - 1], h.source.end = this.getPosition(i[3] || i[2]), h.source.end.offset++, this.spaces = h.raws.between, h.raws.between = "")) : (h.raws.afterName = "", h.params = ""), g && (h.nodes = [], this.current = h);
    }
    checkMissedSemicolon(i) {
      let h = this.colon(i);
      if (h === !1) return;
      let u = 0, a;
      for (let m = h - 1; m >= 0 && (a = i[m], !(a[0] !== "space" && (u += 1, u === 2))); m--)
        ;
      throw this.input.error(
        "Missed semicolon",
        a[0] === "word" ? a[3] + 1 : a[2]
      );
    }
    colon(i) {
      let h = 0, u, a, m;
      for (let [f, g] of i.entries()) {
        if (u = g, a = u[0], a === "(" && (h += 1), a === ")" && (h -= 1), h === 0 && a === ":")
          if (!m)
            this.doubleColon(u);
          else {
            if (m[0] === "word" && m[1] === "progid")
              continue;
            return f;
          }
        m = u;
      }
      return !1;
    }
    comment(i) {
      let h = new n();
      this.init(h, i[2]), h.source.end = this.getPosition(i[3] || i[2]), h.source.end.offset++;
      let u = i[1].slice(2, -2);
      if (/^\s*$/.test(u))
        h.text = "", h.raws.left = u, h.raws.right = "";
      else {
        let a = u.match(/^(\s*)([^]*\S)(\s*)$/);
        h.text = a[2], h.raws.left = a[1], h.raws.right = a[3];
      }
    }
    createTokenizer() {
      this.tokenizer = t(this.input);
    }
    decl(i, h) {
      let u = new e();
      this.init(u, i[0][2]);
      let a = i[i.length - 1];
      for (a[0] === ";" && (this.semicolon = !0, i.pop()), u.source.end = this.getPosition(
        a[3] || a[2] || d(i)
      ), u.source.end.offset++; i[0][0] !== "word"; )
        i.length === 1 && this.unknownWord(i), u.raws.before += i.shift()[1];
      for (u.source.start = this.getPosition(i[0][2]), u.prop = ""; i.length; ) {
        let b = i[0][0];
        if (b === ":" || b === "space" || b === "comment")
          break;
        u.prop += i.shift()[1];
      }
      u.raws.between = "";
      let m;
      for (; i.length; )
        if (m = i.shift(), m[0] === ":") {
          u.raws.between += m[1];
          break;
        } else
          m[0] === "word" && /\w/.test(m[1]) && this.unknownWord([m]), u.raws.between += m[1];
      (u.prop[0] === "_" || u.prop[0] === "*") && (u.raws.before += u.prop[0], u.prop = u.prop.slice(1));
      let f = [], g;
      for (; i.length && (g = i[0][0], !(g !== "space" && g !== "comment")); )
        f.push(i.shift());
      this.precheckMissedSemicolon(i);
      for (let b = i.length - 1; b >= 0; b--) {
        if (m = i[b], m[1].toLowerCase() === "!important") {
          u.important = !0;
          let S = this.stringFrom(i, b);
          S = this.spacesFromEnd(i) + S, S !== " !important" && (u.raws.important = S);
          break;
        } else if (m[1].toLowerCase() === "important") {
          let S = i.slice(0), x = "";
          for (let w = b; w > 0; w--) {
            let y = S[w][0];
            if (x.trim().indexOf("!") === 0 && y !== "space")
              break;
            x = S.pop()[1] + x;
          }
          x.trim().indexOf("!") === 0 && (u.important = !0, u.raws.important = x, i = S);
        }
        if (m[0] !== "space" && m[0] !== "comment")
          break;
      }
      i.some((b) => b[0] !== "space" && b[0] !== "comment") && (u.raws.between += f.map((b) => b[1]).join(""), f = []), this.raw(u, "value", f.concat(i), h), u.value.includes(":") && !h && this.checkMissedSemicolon(i);
    }
    doubleColon(i) {
      throw this.input.error(
        "Double colon",
        { offset: i[2] },
        { offset: i[2] + i[1].length }
      );
    }
    emptyRule(i) {
      let h = new o();
      this.init(h, i[2]), h.selector = "", h.raws.between = "", this.current = h;
    }
    end(i) {
      this.current.nodes && this.current.nodes.length && (this.current.raws.semicolon = this.semicolon), this.semicolon = !1, this.current.raws.after = (this.current.raws.after || "") + this.spaces, this.spaces = "", this.current.parent ? (this.current.source.end = this.getPosition(i[2]), this.current.source.end.offset++, this.current = this.current.parent) : this.unexpectedClose(i);
    }
    endFile() {
      this.current.parent && this.unclosedBlock(), this.current.nodes && this.current.nodes.length && (this.current.raws.semicolon = this.semicolon), this.current.raws.after = (this.current.raws.after || "") + this.spaces, this.root.source.end = this.getPosition(this.tokenizer.position());
    }
    freeSemicolon(i) {
      if (this.spaces += i[1], this.current.nodes) {
        let h = this.current.nodes[this.current.nodes.length - 1];
        h && h.type === "rule" && !h.raws.ownSemicolon && (h.raws.ownSemicolon = this.spaces, this.spaces = "");
      }
    }
    // Helpers
    getPosition(i) {
      let h = this.input.fromOffset(i);
      return {
        column: h.col,
        line: h.line,
        offset: i
      };
    }
    init(i, h) {
      this.current.push(i), i.source = {
        input: this.input,
        start: this.getPosition(h)
      }, i.raws.before = this.spaces, this.spaces = "", i.type !== "comment" && (this.semicolon = !1);
    }
    other(i) {
      let h = !1, u = null, a = !1, m = null, f = [], g = i[1].startsWith("--"), v = [], b = i;
      for (; b; ) {
        if (u = b[0], v.push(b), u === "(" || u === "[")
          m || (m = b), f.push(u === "(" ? ")" : "]");
        else if (g && a && u === "{")
          m || (m = b), f.push("}");
        else if (f.length === 0)
          if (u === ";")
            if (a) {
              this.decl(v, g);
              return;
            } else
              break;
          else if (u === "{") {
            this.rule(v);
            return;
          } else if (u === "}") {
            this.tokenizer.back(v.pop()), h = !0;
            break;
          } else u === ":" && (a = !0);
        else u === f[f.length - 1] && (f.pop(), f.length === 0 && (m = null));
        b = this.tokenizer.nextToken();
      }
      if (this.tokenizer.endOfFile() && (h = !0), f.length > 0 && this.unclosedBracket(m), h && a) {
        if (!g)
          for (; v.length && (b = v[v.length - 1][0], !(b !== "space" && b !== "comment")); )
            this.tokenizer.back(v.pop());
        this.decl(v, g);
      } else
        this.unknownWord(v);
    }
    parse() {
      let i;
      for (; !this.tokenizer.endOfFile(); )
        switch (i = this.tokenizer.nextToken(), i[0]) {
          case "space":
            this.spaces += i[1];
            break;
          case ";":
            this.freeSemicolon(i);
            break;
          case "}":
            this.end(i);
            break;
          case "comment":
            this.comment(i);
            break;
          case "at-word":
            this.atrule(i);
            break;
          case "{":
            this.emptyRule(i);
            break;
          default:
            this.other(i);
            break;
        }
      this.endFile();
    }
    precheckMissedSemicolon() {
    }
    raw(i, h, u, a) {
      let m, f, g = u.length, v = "", b = !0, S, x;
      for (let w = 0; w < g; w += 1)
        m = u[w], f = m[0], f === "space" && w === g - 1 && !a ? b = !1 : f === "comment" ? (x = u[w - 1] ? u[w - 1][0] : "empty", S = u[w + 1] ? u[w + 1][0] : "empty", !c[x] && !c[S] ? v.slice(-1) === "," ? b = !1 : v += m[1] : b = !1) : v += m[1];
      if (!b) {
        let w = u.reduce((y, C) => y + C[1], "");
        i.raws[h] = { raw: w, value: v };
      }
      i[h] = v;
    }
    rule(i) {
      i.pop();
      let h = new o();
      this.init(h, i[0][2]), h.raws.between = this.spacesAndCommentsFromEnd(i), this.raw(h, "selector", i), this.current = h;
    }
    spacesAndCommentsFromEnd(i) {
      let h, u = "";
      for (; i.length && (h = i[i.length - 1][0], !(h !== "space" && h !== "comment")); )
        u = i.pop()[1] + u;
      return u;
    }
    // Errors
    spacesAndCommentsFromStart(i) {
      let h, u = "";
      for (; i.length && (h = i[0][0], !(h !== "space" && h !== "comment")); )
        u += i.shift()[1];
      return u;
    }
    spacesFromEnd(i) {
      let h, u = "";
      for (; i.length && (h = i[i.length - 1][0], h === "space"); )
        u = i.pop()[1] + u;
      return u;
    }
    stringFrom(i, h) {
      let u = "";
      for (let a = h; a < i.length; a++)
        u += i[a][1];
      return i.splice(h, i.length - h), u;
    }
    unclosedBlock() {
      let i = this.current.source.start;
      throw this.input.error("Unclosed block", i.line, i.column);
    }
    unclosedBracket(i) {
      throw this.input.error(
        "Unclosed bracket",
        { offset: i[2] },
        { offset: i[2] + 1 }
      );
    }
    unexpectedClose(i) {
      throw this.input.error(
        "Unexpected }",
        { offset: i[2] },
        { offset: i[2] + 1 }
      );
    }
    unknownWord(i) {
      throw this.input.error(
        "Unknown word",
        { offset: i[0][2] },
        { offset: i[0][2] + i[0][1].length }
      );
    }
    unnamedAtrule(i, h) {
      throw this.input.error(
        "At-rule without name",
        { offset: h[2] },
        { offset: h[2] + h[1].length }
      );
    }
  }
  return kr = l, kr;
}
var Nr, Ns;
function yn() {
  if (Ns) return Nr;
  Ns = 1;
  let e = Ae(), t = Ga(), n = It();
  function s(r, o) {
    let c = new n(r, o), d = new t(c);
    try {
      d.parse();
    } catch (l) {
      throw process.env.NODE_ENV !== "production" && l.name === "CssSyntaxError" && o && o.from && (/\.scss$/i.test(o.from) ? l.message += `
You tried to parse SCSS with the standard CSS parser; try again with the postcss-scss parser` : /\.sass/i.test(o.from) ? l.message += `
You tried to parse Sass with the standard CSS parser; try again with the postcss-sass parser` : /\.less$/i.test(o.from) && (l.message += `
You tried to parse Less with the standard CSS parser; try again with the postcss-less parser`)), l;
    }
    return d.root;
  }
  return Nr = s, s.default = s, e.registerParse(s), Nr;
}
var Lr, Ls;
function Fi() {
  if (Ls) return Lr;
  Ls = 1;
  let { isClean: e, my: t } = hn(), n = Pi(), s = Et(), r = Ae(), o = dn(), c = Di(), d = pn(), l = yn(), p = Ge();
  const i = {
    atrule: "AtRule",
    comment: "Comment",
    decl: "Declaration",
    document: "Document",
    root: "Root",
    rule: "Rule"
  }, h = {
    AtRule: !0,
    AtRuleExit: !0,
    Comment: !0,
    CommentExit: !0,
    Declaration: !0,
    DeclarationExit: !0,
    Document: !0,
    DocumentExit: !0,
    Once: !0,
    OnceExit: !0,
    postcssPlugin: !0,
    prepare: !0,
    Root: !0,
    RootExit: !0,
    Rule: !0,
    RuleExit: !0
  }, u = {
    Once: !0,
    postcssPlugin: !0,
    prepare: !0
  }, a = 0;
  function m(x) {
    return typeof x == "object" && typeof x.then == "function";
  }
  function f(x) {
    let w = !1, y = i[x.type];
    return x.type === "decl" ? w = x.prop.toLowerCase() : x.type === "atrule" && (w = x.name.toLowerCase()), w && x.append ? [
      y,
      y + "-" + w,
      a,
      y + "Exit",
      y + "Exit-" + w
    ] : w ? [y, y + "-" + w, y + "Exit", y + "Exit-" + w] : x.append ? [y, a, y + "Exit"] : [y, y + "Exit"];
  }
  function g(x) {
    let w;
    return x.type === "document" ? w = ["Document", a, "DocumentExit"] : x.type === "root" ? w = ["Root", a, "RootExit"] : w = f(x), {
      eventIndex: 0,
      events: w,
      iterator: 0,
      node: x,
      visitorIndex: 0,
      visitors: []
    };
  }
  function v(x) {
    return x[e] = !1, x.nodes && x.nodes.forEach((w) => v(w)), x;
  }
  let b = {};
  class S {
    constructor(w, y, C) {
      this.stringified = !1, this.processed = !1;
      let E;
      if (typeof y == "object" && y !== null && (y.type === "root" || y.type === "document"))
        E = v(y);
      else if (y instanceof S || y instanceof d)
        E = v(y.root), y.map && (typeof C.map > "u" && (C.map = {}), C.map.inline || (C.map.inline = !1), C.map.prev = y.map);
      else {
        let I = l;
        C.syntax && (I = C.syntax.parse), C.parser && (I = C.parser), I.parse && (I = I.parse);
        try {
          E = I(y, C);
        } catch (O) {
          this.processed = !0, this.error = O;
        }
        E && !E[t] && r.rebuild(E);
      }
      this.result = new d(w, E, C), this.helpers = { ...b, postcss: b, result: this.result }, this.plugins = this.processor.plugins.map((I) => typeof I == "object" && I.prepare ? { ...I, ...I.prepare(this.result) } : I);
    }
    async() {
      return this.error ? Promise.reject(this.error) : this.processed ? Promise.resolve(this.result) : (this.processing || (this.processing = this.runAsync()), this.processing);
    }
    catch(w) {
      return this.async().catch(w);
    }
    finally(w) {
      return this.async().then(w, w);
    }
    getAsyncError() {
      throw new Error("Use process(css).then(cb) to work with async plugins");
    }
    handleError(w, y) {
      let C = this.result.lastPlugin;
      try {
        if (y && y.addToError(w), this.error = w, w.name === "CssSyntaxError" && !w.plugin)
          w.plugin = C.postcssPlugin, w.setMessage();
        else if (C.postcssVersion && process.env.NODE_ENV !== "production") {
          let E = C.postcssPlugin, I = C.postcssVersion, O = this.result.processor.version, L = I.split("."), N = O.split(".");
          (L[0] !== N[0] || parseInt(L[1]) > parseInt(N[1])) && console.error(
            "Unknown error from PostCSS plugin. Your current PostCSS version is " + O + ", but " + E + " uses " + I + ". Perhaps this is the source of the error below."
          );
        }
      } catch (E) {
        console && console.error && console.error(E);
      }
      return w;
    }
    prepareVisitors() {
      this.listeners = {};
      let w = (y, C, E) => {
        this.listeners[C] || (this.listeners[C] = []), this.listeners[C].push([y, E]);
      };
      for (let y of this.plugins)
        if (typeof y == "object")
          for (let C in y) {
            if (!h[C] && /^[A-Z]/.test(C))
              throw new Error(
                `Unknown event ${C} in ${y.postcssPlugin}. Try to update PostCSS (${this.processor.version} now).`
              );
            if (!u[C])
              if (typeof y[C] == "object")
                for (let E in y[C])
                  E === "*" ? w(y, C, y[C][E]) : w(
                    y,
                    C + "-" + E.toLowerCase(),
                    y[C][E]
                  );
              else typeof y[C] == "function" && w(y, C, y[C]);
          }
      this.hasListener = Object.keys(this.listeners).length > 0;
    }
    async runAsync() {
      this.plugin = 0;
      for (let w = 0; w < this.plugins.length; w++) {
        let y = this.plugins[w], C = this.runOnRoot(y);
        if (m(C))
          try {
            await C;
          } catch (E) {
            throw this.handleError(E);
          }
      }
      if (this.prepareVisitors(), this.hasListener) {
        let w = this.result.root;
        for (; !w[e]; ) {
          w[e] = !0;
          let y = [g(w)];
          for (; y.length > 0; ) {
            let C = this.visitTick(y);
            if (m(C))
              try {
                await C;
              } catch (E) {
                let I = y[y.length - 1].node;
                throw this.handleError(E, I);
              }
          }
        }
        if (this.listeners.OnceExit)
          for (let [y, C] of this.listeners.OnceExit) {
            this.result.lastPlugin = y;
            try {
              if (w.type === "document") {
                let E = w.nodes.map(
                  (I) => C(I, this.helpers)
                );
                await Promise.all(E);
              } else
                await C(w, this.helpers);
            } catch (E) {
              throw this.handleError(E);
            }
          }
      }
      return this.processed = !0, this.stringify();
    }
    runOnRoot(w) {
      this.result.lastPlugin = w;
      try {
        if (typeof w == "object" && w.Once) {
          if (this.result.root.type === "document") {
            let y = this.result.root.nodes.map(
              (C) => w.Once(C, this.helpers)
            );
            return m(y[0]) ? Promise.all(y) : y;
          }
          return w.Once(this.result.root, this.helpers);
        } else if (typeof w == "function")
          return w(this.result.root, this.result);
      } catch (y) {
        throw this.handleError(y);
      }
    }
    stringify() {
      if (this.error) throw this.error;
      if (this.stringified) return this.result;
      this.stringified = !0, this.sync();
      let w = this.result.opts, y = s;
      w.syntax && (y = w.syntax.stringify), w.stringifier && (y = w.stringifier), y.stringify && (y = y.stringify);
      let E = new n(y, this.result.root, this.result.opts).generate();
      return this.result.css = E[0], this.result.map = E[1], this.result;
    }
    sync() {
      if (this.error) throw this.error;
      if (this.processed) return this.result;
      if (this.processed = !0, this.processing)
        throw this.getAsyncError();
      for (let w of this.plugins) {
        let y = this.runOnRoot(w);
        if (m(y))
          throw this.getAsyncError();
      }
      if (this.prepareVisitors(), this.hasListener) {
        let w = this.result.root;
        for (; !w[e]; )
          w[e] = !0, this.walkSync(w);
        if (this.listeners.OnceExit)
          if (w.type === "document")
            for (let y of w.nodes)
              this.visitSync(this.listeners.OnceExit, y);
          else
            this.visitSync(this.listeners.OnceExit, w);
      }
      return this.result;
    }
    then(w, y) {
      return process.env.NODE_ENV !== "production" && ("from" in this.opts || c(
        "Without `from` option PostCSS could generate wrong source map and will not find Browserslist config. Set it to CSS file path or to `undefined` to prevent this warning."
      )), this.async().then(w, y);
    }
    toString() {
      return this.css;
    }
    visitSync(w, y) {
      for (let [C, E] of w) {
        this.result.lastPlugin = C;
        let I;
        try {
          I = E(y, this.helpers);
        } catch (O) {
          throw this.handleError(O, y.proxyOf);
        }
        if (y.type !== "root" && y.type !== "document" && !y.parent)
          return !0;
        if (m(I))
          throw this.getAsyncError();
      }
    }
    visitTick(w) {
      let y = w[w.length - 1], { node: C, visitors: E } = y;
      if (C.type !== "root" && C.type !== "document" && !C.parent) {
        w.pop();
        return;
      }
      if (E.length > 0 && y.visitorIndex < E.length) {
        let [O, L] = E[y.visitorIndex];
        y.visitorIndex += 1, y.visitorIndex === E.length && (y.visitors = [], y.visitorIndex = 0), this.result.lastPlugin = O;
        try {
          return L(C.toProxy(), this.helpers);
        } catch (N) {
          throw this.handleError(N, C);
        }
      }
      if (y.iterator !== 0) {
        let O = y.iterator, L;
        for (; L = C.nodes[C.indexes[O]]; )
          if (C.indexes[O] += 1, !L[e]) {
            L[e] = !0, w.push(g(L));
            return;
          }
        y.iterator = 0, delete C.indexes[O];
      }
      let I = y.events;
      for (; y.eventIndex < I.length; ) {
        let O = I[y.eventIndex];
        if (y.eventIndex += 1, O === a) {
          C.nodes && C.nodes.length && (C[e] = !0, y.iterator = C.getIterator());
          return;
        } else if (this.listeners[O]) {
          y.visitors = this.listeners[O];
          return;
        }
      }
      w.pop();
    }
    walkSync(w) {
      w[e] = !0;
      let y = f(w);
      for (let C of y)
        if (C === a)
          w.nodes && w.each((E) => {
            E[e] || this.walkSync(E);
          });
        else {
          let E = this.listeners[C];
          if (E && this.visitSync(E, w.toProxy()))
            return;
        }
    }
    warnings() {
      return this.sync().warnings();
    }
    get content() {
      return this.stringify().content;
    }
    get css() {
      return this.stringify().css;
    }
    get map() {
      return this.stringify().map;
    }
    get messages() {
      return this.sync().messages;
    }
    get opts() {
      return this.result.opts;
    }
    get processor() {
      return this.result.processor;
    }
    get root() {
      return this.sync().root;
    }
    get [Symbol.toStringTag]() {
      return "LazyResult";
    }
  }
  return S.registerPostcss = (x) => {
    b = x;
  }, Lr = S, S.default = S, p.registerLazyResult(S), o.registerLazyResult(S), Lr;
}
var Tr, Ts;
function Va() {
  if (Ts) return Tr;
  Ts = 1;
  let e = Pi(), t = Et(), n = Di(), s = yn();
  const r = pn();
  class o {
    constructor(d, l, p) {
      l = l.toString(), this.stringified = !1, this._processor = d, this._css = l, this._opts = p, this._map = void 0;
      let i, h = t;
      this.result = new r(this._processor, i, this._opts), this.result.css = l;
      let u = this;
      Object.defineProperty(this.result, "root", {
        get() {
          return u.root;
        }
      });
      let a = new e(h, i, this._opts, l);
      if (a.isMap()) {
        let [m, f] = a.generate();
        m && (this.result.css = m), f && (this.result.map = f);
      } else
        a.clearAnnotation(), this.result.css = a.css;
    }
    async() {
      return this.error ? Promise.reject(this.error) : Promise.resolve(this.result);
    }
    catch(d) {
      return this.async().catch(d);
    }
    finally(d) {
      return this.async().then(d, d);
    }
    sync() {
      if (this.error) throw this.error;
      return this.result;
    }
    then(d, l) {
      return process.env.NODE_ENV !== "production" && ("from" in this._opts || n(
        "Without `from` option PostCSS could generate wrong source map and will not find Browserslist config. Set it to CSS file path or to `undefined` to prevent this warning."
      )), this.async().then(d, l);
    }
    toString() {
      return this._css;
    }
    warnings() {
      return [];
    }
    get content() {
      return this.result.css;
    }
    get css() {
      return this.result.css;
    }
    get map() {
      return this.result.map;
    }
    get messages() {
      return [];
    }
    get opts() {
      return this.result.opts;
    }
    get processor() {
      return this.result.processor;
    }
    get root() {
      if (this._root)
        return this._root;
      let d, l = s;
      try {
        d = l(this._css, this._opts);
      } catch (p) {
        this.error = p;
      }
      if (this.error)
        throw this.error;
      return this._root = d, d;
    }
    get [Symbol.toStringTag]() {
      return "NoWorkResult";
    }
  }
  return Tr = o, o.default = o, Tr;
}
var _r, _s;
function Ja() {
  if (_s) return _r;
  _s = 1;
  let e = Va(), t = Fi(), n = dn(), s = Ge();
  class r {
    constructor(c = []) {
      this.version = "8.4.38", this.plugins = this.normalize(c);
    }
    normalize(c) {
      let d = [];
      for (let l of c)
        if (l.postcss === !0 ? l = l() : l.postcss && (l = l.postcss), typeof l == "object" && Array.isArray(l.plugins))
          d = d.concat(l.plugins);
        else if (typeof l == "object" && l.postcssPlugin)
          d.push(l);
        else if (typeof l == "function")
          d.push(l);
        else if (typeof l == "object" && (l.parse || l.stringify)) {
          if (process.env.NODE_ENV !== "production")
            throw new Error(
              "PostCSS syntaxes cannot be used as plugins. Instead, please use one of the syntax/parser/stringifier options as outlined in your PostCSS runner documentation."
            );
        } else
          throw new Error(l + " is not a PostCSS plugin");
      return d;
    }
    process(c, d = {}) {
      return !this.plugins.length && !d.parser && !d.stringifier && !d.syntax ? new e(this, c, d) : new t(this, c, d);
    }
    use(c) {
      return this.plugins = this.plugins.concat(this.normalize([c])), this;
    }
  }
  return _r = r, r.default = r, s.registerProcessor(r), n.registerProcessor(r), _r;
}
var Pr, Ps;
function Ya() {
  if (Ps) return Pr;
  Ps = 1;
  let e = Mt(), t = _i(), n = At(), s = mn(), r = It(), o = Ge(), c = gn();
  function d(l, p) {
    if (Array.isArray(l)) return l.map((u) => d(u));
    let { inputs: i, ...h } = l;
    if (i) {
      p = [];
      for (let u of i) {
        let a = { ...u, __proto__: r.prototype };
        a.map && (a.map = {
          ...a.map,
          __proto__: t.prototype
        }), p.push(a);
      }
    }
    if (h.nodes && (h.nodes = l.nodes.map((u) => d(u, p))), h.source) {
      let { inputId: u, ...a } = h.source;
      h.source = a, u != null && (h.source.input = p[u]);
    }
    if (h.type === "root")
      return new o(h);
    if (h.type === "decl")
      return new e(h);
    if (h.type === "rule")
      return new c(h);
    if (h.type === "comment")
      return new n(h);
    if (h.type === "atrule")
      return new s(h);
    throw new Error("Unknown node type: " + l.type);
  }
  return Pr = d, d.default = d, Pr;
}
var Dr, Ds;
function Ka() {
  if (Ds) return Dr;
  Ds = 1;
  let e = fn(), t = Mt(), n = Fi(), s = Ae(), r = Ja(), o = Et(), c = Ya(), d = dn(), l = Ui(), p = At(), i = mn(), h = pn(), u = It(), a = yn(), m = $i(), f = gn(), g = Ge(), v = Ot();
  function b(...S) {
    return S.length === 1 && Array.isArray(S[0]) && (S = S[0]), new r(S);
  }
  return b.plugin = function(x, w) {
    let y = !1;
    function C(...I) {
      console && console.warn && !y && (y = !0, console.warn(
        x + `: postcss.plugin was deprecated. Migration guide:
https://evilmartians.com/chronicles/postcss-8-plugin-migration`
      ), process.env.LANG && process.env.LANG.startsWith("cn") && console.warn(
        x + `: 里面 postcss.plugin 被弃用. 迁移指南:
https://www.w3ctech.com/topic/2226`
      ));
      let O = w(...I);
      return O.postcssPlugin = x, O.postcssVersion = new r().version, O;
    }
    let E;
    return Object.defineProperty(C, "postcss", {
      get() {
        return E || (E = C()), E;
      }
    }), C.process = function(I, O, L) {
      return b([C(L)]).process(I, O);
    }, C;
  }, b.stringify = o, b.parse = a, b.fromJSON = c, b.list = m, b.comment = (S) => new p(S), b.atRule = (S) => new i(S), b.decl = (S) => new t(S), b.rule = (S) => new f(S), b.root = (S) => new g(S), b.document = (S) => new d(S), b.CssSyntaxError = e, b.Declaration = t, b.Container = s, b.Processor = r, b.Document = d, b.Comment = p, b.Warning = l, b.AtRule = i, b.Result = h, b.Input = u, b.Rule = f, b.Root = g, b.Node = v, n.registerPostcss(b), Dr = b, b.default = b, Dr;
}
var Xa = Ka();
const V = /* @__PURE__ */ Fa(Xa);
V.stringify;
V.fromJSON;
V.plugin;
V.parse;
V.list;
V.document;
V.comment;
V.atRule;
V.rule;
V.decl;
V.root;
V.CssSyntaxError;
V.Declaration;
V.Container;
V.Processor;
V.Document;
V.Comment;
V.Warning;
V.AtRule;
V.Result;
V.Input;
V.Rule;
V.Root;
V.Node;
class wn {
  // eslint-disable-next-line @typescript-eslint/no-unused-vars, @typescript-eslint/no-explicit-any
  constructor(...t) {
    fe(this, "parentElement", null), fe(this, "parentNode", null), fe(this, "ownerDocument"), fe(this, "firstChild", null), fe(this, "lastChild", null), fe(this, "previousSibling", null), fe(this, "nextSibling", null), fe(this, "ELEMENT_NODE", 1), fe(this, "TEXT_NODE", 3), fe(this, "nodeType"), fe(this, "nodeName"), fe(this, "RRNodeType");
  }
  get childNodes() {
    const t = [];
    let n = this.firstChild;
    for (; n; )
      t.push(n), n = n.nextSibling;
    return t;
  }
  contains(t) {
    if (t instanceof wn) {
      if (t.ownerDocument !== this.ownerDocument) return !1;
      if (t === this) return !0;
    } else return !1;
    for (; t.parentNode; ) {
      if (t.parentNode === this) return !0;
      t = t.parentNode;
    }
    return !1;
  }
  // eslint-disable-next-line @typescript-eslint/no-unused-vars
  appendChild(t) {
    throw new Error(
      "RRDomException: Failed to execute 'appendChild' on 'RRNode': This RRNode type does not support this method."
    );
  }
  // eslint-disable-next-line @typescript-eslint/no-unused-vars
  insertBefore(t, n) {
    throw new Error(
      "RRDomException: Failed to execute 'insertBefore' on 'RRNode': This RRNode type does not support this method."
    );
  }
  // eslint-disable-next-line @typescript-eslint/no-unused-vars
  removeChild(t) {
    throw new Error(
      "RRDomException: Failed to execute 'removeChild' on 'RRNode': This RRNode type does not support this method."
    );
  }
  toString() {
    return "RRNode";
  }
}
const Us = {
  Node: [
    "childNodes",
    "parentNode",
    "parentElement",
    "textContent",
    "ownerDocument",
    "firstChild",
    "lastChild",
    "nextSibling",
    "previousSibling"
  ],
  ShadowRoot: ["host", "styleSheets"],
  Element: ["shadowRoot", "querySelector", "querySelectorAll"],
  MutationObserver: []
}, $s = {
  Node: ["contains", "getRootNode"],
  ShadowRoot: ["getSelection"],
  Element: [],
  MutationObserver: ["constructor"]
}, rt = {}, Bi = {}, Qa = () => !!globalThis.Zone;
function bn(e) {
  if (rt[e])
    return rt[e];
  const t = globalThis[e], n = t.prototype, s = e in Us ? Us[e] : void 0, r = !!(s && // @ts-expect-error 2345
  s.every(
    (d) => {
      var l, p;
      return !!((p = (l = Object.getOwnPropertyDescriptor(n, d)) == null ? void 0 : l.get) != null && p.toString().includes("[native code]"));
    }
  )), o = e in $s ? $s[e] : void 0, c = !!(o && o.every(
    // @ts-expect-error 2345
    (d) => {
      var l;
      return typeof n[d] == "function" && ((l = n[d]) == null ? void 0 : l.toString().includes("[native code]"));
    }
  ));
  if (r && c && !Qa())
    return rt[e] = t.prototype, t.prototype;
  try {
    const d = document.createElement("iframe");
    d.style.display = "none", document.body.appendChild(d);
    const l = d.contentWindow;
    if (!l) return t.prototype;
    const p = l[e].prototype;
    if (!p)
      return d.remove(), n;
    const i = navigator.userAgent;
    return i.includes("Safari") && !i.includes("Chrome") ? (d.classList.add("rr-block"), d.setAttribute("__rrwebUntaintedMutationObserver", ""), Bi[e] = () => d.remove()) : d.remove(), rt[e] = p;
  } catch {
    return n;
  }
}
const Ur = {};
function ce(e, t, n) {
  var s, r;
  const o = (s = Ur[e]) == null ? void 0 : s[n];
  if (o) return o.call(t);
  const c = bn(e), d = (r = Object.getOwnPropertyDescriptor(
    c,
    n
  )) == null ? void 0 : r.get;
  return d ? ((Ur[e] || (Ur[e] = {}))[n] = d, d.call(t)) : t[n];
}
const $r = {};
function zi(e, t, n) {
  const s = `${e}.${String(n)}`;
  if ($r[s])
    return $r[s].bind(
      t
    );
  const o = bn(e)[n];
  return typeof o != "function" ? t[n] : ($r[s] = o, o.bind(t));
}
function Za(e) {
  return ce("Node", e, "ownerDocument");
}
function el(e) {
  return ce("Node", e, "childNodes");
}
function tl(e) {
  return ce("Node", e, "parentNode");
}
function rl(e) {
  return ce("Node", e, "parentElement");
}
function nl(e) {
  return ce("Node", e, "textContent");
}
function sl(e) {
  return ce("Node", e, "firstChild");
}
function il(e) {
  return ce("Node", e, "lastChild");
}
function ol(e) {
  return ce("Node", e, "nextSibling");
}
function al(e) {
  return ce("Node", e, "previousSibling");
}
function ll(e, t) {
  return zi("Node", e, "contains")(t);
}
function ul(e) {
  return zi("Node", e, "getRootNode")();
}
function cl(e) {
  return !e || !("host" in e) ? null : ce("ShadowRoot", e, "host");
}
function fl(e) {
  return e.styleSheets;
}
function hl(e) {
  return !e || !("shadowRoot" in e) ? null : ce("Element", e, "shadowRoot");
}
function dl(e, t) {
  return ce("Element", e, "querySelector")(t);
}
function pl(e, t) {
  return ce("Element", e, "querySelectorAll")(t);
}
function Wi() {
  return [
    bn("MutationObserver").constructor,
    Bi.MutationObserver ?? (() => {
    })
  ];
}
let je = Date.now;
/* @__PURE__ */ /[1-9][0-9]{12}/.test(Date.now().toString()) || (je = () => (/* @__PURE__ */ new Date()).getTime());
function ke(e, t, n) {
  try {
    if (!(t in e))
      return () => {
      };
    const s = e[t], r = n(s);
    return typeof r == "function" && (r.prototype = r.prototype || {}, Object.defineProperties(r, {
      __rrweb_original__: {
        enumerable: !1,
        value: s
      }
    })), e[t] = r, () => {
      e[t] = s;
    };
  } catch {
    return () => {
    };
  }
}
const D = {
  ownerDocument: Za,
  childNodes: el,
  parentNode: tl,
  parentElement: rl,
  textContent: nl,
  firstChild: sl,
  lastChild: il,
  nextSibling: ol,
  previousSibling: al,
  contains: ll,
  getRootNode: ul,
  host: cl,
  styleSheets: fl,
  shadowRoot: hl,
  querySelector: dl,
  querySelectorAll: pl,
  nowTimestamp: je,
  mutationObserverCtor: Wi,
  patch: ke
};
function ne(e, t, n = document) {
  const s = { capture: !0, passive: !0 };
  return n.addEventListener(e, t, s), () => n.removeEventListener(e, t, s);
}
const Te = `Please stop import mirror directly. Instead of that,\r
now you can use replayer.getMirror() to access the mirror instance of a replayer,\r
or you can use record.mirror to access the mirror instance during recording.`;
let Fs = {
  map: {},
  getId() {
    return console.error(Te), -1;
  },
  getNode() {
    return console.error(Te), null;
  },
  removeNodeFromMap() {
    console.error(Te);
  },
  has() {
    return console.error(Te), !1;
  },
  reset() {
    console.error(Te);
  }
};
typeof window < "u" && window.Proxy && window.Reflect && (Fs = new Proxy(Fs, {
  get(e, t, n) {
    return t === "map" && console.error(Te), Reflect.get(e, t, n);
  }
}));
function qe(e, t, n = {}) {
  let s = null, r = 0;
  return function(...o) {
    const c = Date.now();
    !r && n.leading === !1 && (r = c);
    const d = t - (c - r), l = this;
    d <= 0 || d > t ? (s && (clearTimeout(s), s = null), r = c, e.apply(l, o)) : !s && n.trailing !== !1 && (s = setTimeout(() => {
      r = n.leading === !1 ? 0 : Date.now(), s = null, e.apply(l, o);
    }, d));
  };
}
function kt(e, t, n, s, r = window) {
  const o = r.Object.getOwnPropertyDescriptor(e, t);
  return r.Object.defineProperty(
    e,
    t,
    s ? n : {
      set(c) {
        setTimeout(() => {
          n.set.call(this, c);
        }, 0), o && o.set && o.set.call(this, c);
      }
    }
  ), () => kt(e, t, o || {}, !0);
}
function ji(e) {
  var t, n, s, r;
  const o = e.document;
  return {
    left: o.scrollingElement ? o.scrollingElement.scrollLeft : e.pageXOffset !== void 0 ? e.pageXOffset : o.documentElement.scrollLeft || o?.body && ((t = D.parentElement(o.body)) == null ? void 0 : t.scrollLeft) || ((n = o?.body) == null ? void 0 : n.scrollLeft) || 0,
    top: o.scrollingElement ? o.scrollingElement.scrollTop : e.pageYOffset !== void 0 ? e.pageYOffset : o?.documentElement.scrollTop || o?.body && ((s = D.parentElement(o.body)) == null ? void 0 : s.scrollTop) || ((r = o?.body) == null ? void 0 : r.scrollTop) || 0
  };
}
function qi() {
  return window.innerHeight || document.documentElement && document.documentElement.clientHeight || document.body && document.body.clientHeight;
}
function Hi() {
  return window.innerWidth || document.documentElement && document.documentElement.clientWidth || document.body && document.body.clientWidth;
}
function Gi(e) {
  return e ? e.nodeType === e.ELEMENT_NODE ? e : D.parentElement(e) : null;
}
function se(e, t, n, s) {
  if (!e)
    return !1;
  const r = Gi(e);
  if (!r)
    return !1;
  try {
    if (typeof t == "string") {
      if (r.classList.contains(t) || s && r.closest("." + t) !== null) return !0;
    } else if (pt(r, t, s)) return !0;
  } catch {
  }
  return !!(n && (r.matches(n) || s && r.closest(n) !== null));
}
function ml(e, t) {
  return t.getId(e) !== -1;
}
function Fr(e, t, n) {
  return e.tagName === "TITLE" && n.headTitleMutations ? !0 : t.getId(e) === dt;
}
function Vi(e, t) {
  if (Be(e))
    return !1;
  const n = t.getId(e);
  if (!t.has(n))
    return !0;
  const s = D.parentNode(e);
  return s && s.nodeType === e.DOCUMENT_NODE ? !1 : s ? Vi(s, t) : !0;
}
function Hr(e) {
  return !!e.changedTouches;
}
function gl(e = window) {
  "NodeList" in e && !e.NodeList.prototype.forEach && (e.NodeList.prototype.forEach = Array.prototype.forEach), "DOMTokenList" in e && !e.DOMTokenList.prototype.forEach && (e.DOMTokenList.prototype.forEach = Array.prototype.forEach);
}
function Ji(e, t) {
  return !!(e.nodeName === "IFRAME" && t.getMeta(e));
}
function Yi(e, t) {
  return !!(e.nodeName === "LINK" && e.nodeType === e.ELEMENT_NODE && e.getAttribute && e.getAttribute("rel") === "stylesheet" && t.getMeta(e));
}
function Gr(e) {
  return e ? e instanceof wn && "shadowRoot" in e ? !!e.shadowRoot : !!D.shadowRoot(e) : !1;
}
class yl {
  constructor() {
    A(this, "id", 1), A(this, "styleIDMap", /* @__PURE__ */ new WeakMap()), A(this, "idStyleMap", /* @__PURE__ */ new Map());
  }
  getId(t) {
    return this.styleIDMap.get(t) ?? -1;
  }
  has(t) {
    return this.styleIDMap.has(t);
  }
  /**
   * @returns If the stylesheet is in the mirror, returns the id of the stylesheet. If not, return the new assigned id.
   */
  add(t, n) {
    if (this.has(t)) return this.getId(t);
    let s;
    return n === void 0 ? s = this.id++ : s = n, this.styleIDMap.set(t, s), this.idStyleMap.set(s, t), s;
  }
  getStyle(t) {
    return this.idStyleMap.get(t) || null;
  }
  reset() {
    this.styleIDMap = /* @__PURE__ */ new WeakMap(), this.idStyleMap = /* @__PURE__ */ new Map(), this.id = 1;
  }
  generateId() {
    return this.id++;
  }
}
function Ki(e) {
  var t;
  let n = null;
  return "getRootNode" in e && ((t = D.getRootNode(e)) == null ? void 0 : t.nodeType) === Node.DOCUMENT_FRAGMENT_NODE && D.host(D.getRootNode(e)) && (n = D.host(D.getRootNode(e))), n;
}
function wl(e) {
  let t = e, n;
  for (; n = Ki(t); )
    t = n;
  return t;
}
function bl(e) {
  const t = D.ownerDocument(e);
  if (!t) return !1;
  const n = wl(e);
  return D.contains(t, n);
}
function Xi(e) {
  const t = D.ownerDocument(e);
  return t ? D.contains(t, e) || bl(e) : !1;
}
var B = /* @__PURE__ */ ((e) => (e[e.DomContentLoaded = 0] = "DomContentLoaded", e[e.Load = 1] = "Load", e[e.FullSnapshot = 2] = "FullSnapshot", e[e.IncrementalSnapshot = 3] = "IncrementalSnapshot", e[e.Meta = 4] = "Meta", e[e.Custom = 5] = "Custom", e[e.Plugin = 6] = "Plugin", e[e.Asset = 7] = "Asset", e))(B || {}), $ = /* @__PURE__ */ ((e) => (e[e.Mutation = 0] = "Mutation", e[e.MouseMove = 1] = "MouseMove", e[e.MouseInteraction = 2] = "MouseInteraction", e[e.Scroll = 3] = "Scroll", e[e.ViewportResize = 4] = "ViewportResize", e[e.Input = 5] = "Input", e[e.TouchMove = 6] = "TouchMove", e[e.MediaInteraction = 7] = "MediaInteraction", e[e.StyleSheetRule = 8] = "StyleSheetRule", e[e.CanvasMutation = 9] = "CanvasMutation", e[e.Font = 10] = "Font", e[e.Log = 11] = "Log", e[e.Drag = 12] = "Drag", e[e.StyleDeclaration = 13] = "StyleDeclaration", e[e.Selection = 14] = "Selection", e[e.AdoptedStyleSheet = 15] = "AdoptedStyleSheet", e[e.CustomElement = 16] = "CustomElement", e))($ || {}), ie = /* @__PURE__ */ ((e) => (e[e.MouseUp = 0] = "MouseUp", e[e.MouseDown = 1] = "MouseDown", e[e.Click = 2] = "Click", e[e.ContextMenu = 3] = "ContextMenu", e[e.DblClick = 4] = "DblClick", e[e.Focus = 5] = "Focus", e[e.Blur = 6] = "Blur", e[e.TouchStart = 7] = "TouchStart", e[e.TouchMove_Departed = 8] = "TouchMove_Departed", e[e.TouchEnd = 9] = "TouchEnd", e[e.TouchCancel = 10] = "TouchCancel", e))(ie || {}), we = /* @__PURE__ */ ((e) => (e[e.Mouse = 0] = "Mouse", e[e.Pen = 1] = "Pen", e[e.Touch = 2] = "Touch", e))(we || {}), $e = /* @__PURE__ */ ((e) => (e[e["2D"] = 0] = "2D", e[e.WebGL = 1] = "WebGL", e[e.WebGL2 = 2] = "WebGL2", e))($e || {}), _e = /* @__PURE__ */ ((e) => (e[e.Play = 0] = "Play", e[e.Pause = 1] = "Pause", e[e.Seeked = 2] = "Seeked", e[e.VolumeChange = 3] = "VolumeChange", e[e.RateChange = 4] = "RateChange", e))(_e || {}), Qi = /* @__PURE__ */ ((e) => (e[e.Document = 0] = "Document", e[e.DocumentType = 1] = "DocumentType", e[e.Element = 2] = "Element", e[e.Text = 3] = "Text", e[e.CDATA = 4] = "CDATA", e[e.Comment = 5] = "Comment", e))(Qi || {});
const Bs = (e, t) => `${e}@${t}`;
class Sl {
  constructor() {
    A(this, "frozen", !1), A(this, "locked", !1), A(this, "texts", []), A(this, "attributes", []), A(this, "attributeMap", /* @__PURE__ */ new WeakMap()), A(this, "removes", []), A(this, "mapRemoves", []), A(this, "movedMap", {}), A(this, "addedSet", /* @__PURE__ */ new Set()), A(this, "movedSet", /* @__PURE__ */ new Set()), A(this, "droppedSet", /* @__PURE__ */ new Set()), A(this, "removesSubTreeCache", /* @__PURE__ */ new Set()), A(this, "mutationCb"), A(this, "blockClass"), A(this, "blockSelector"), A(this, "maskTextClass"), A(this, "maskTextSelector"), A(this, "inlineStylesheet"), A(this, "maskInputOptions"), A(this, "maskTextFn"), A(this, "maskInputFn"), A(this, "keepIframeSrcFn"), A(this, "recordCanvas"), A(this, "inlineImages"), A(this, "slimDOMOptions"), A(this, "dataURLOptions"), A(this, "doc"), A(this, "mirror"), A(this, "iframeManager"), A(this, "stylesheetManager"), A(this, "shadowDomManager"), A(this, "canvasManager"), A(this, "processedNodeManager"), A(this, "unattachedDoc"), A(this, "processMutations", (t) => {
      t.forEach(this.processMutation), this.emit();
    }), A(this, "emit", () => {
      if (this.frozen || this.locked)
        return;
      const t = [], n = /* @__PURE__ */ new Set();
      for (; this.mapRemoves.length; )
        this.mirror.removeNodeFromMap(this.mapRemoves.shift());
      for (const u of this.movedSet) {
        const a = D.parentNode(u);
        this.removesSubTreeCache.has(a) && !this.movedSet.has(a) || this.addedSet.add(u);
      }
      let s = null, r = null, o = -1, c = null, d = !1;
      const l = /* @__PURE__ */ new Set(), p = this.addedSet.values();
      let i = p.next();
      for (; this.addedSet.size; ) {
        if (s !== null && this.addedSet.has(D.previousSibling(s)))
          c = s, s = D.previousSibling(s);
        else {
          for (this.addedSet.has(i.value) || (i = p.next()), s = i.value; ; ) {
            if (r = D.parentNode(s), this.addedSet.has(r)) {
              s = r;
              continue;
            }
            break;
          }
          if (l.has(r))
            r = null;
          else if (r) {
            if (Xi(r) ? (d = zs(this.droppedSet, r) || this.removesSubTreeCache.has(r), d && zs(this.movedSet, s) && (d = !1)) : d = !0, this.addedSet.has(D.lastChild(r)))
              s = D.lastChild(r), c = null;
            else
              for (; ; ) {
                if (c = D.nextSibling(s), this.addedSet.has(c)) {
                  s = c;
                  continue;
                }
                break;
              }
            if (o = Be(r) ? this.mirror.getId(Ki(s)) : this.mirror.getId(r), o === -1 && r.nodeType === Node.DOCUMENT_FRAGMENT_NODE) {
              const f = D.host(r);
              o = this.mirror.getId(f);
            }
          }
        }
        if (this.addedSet.delete(s), !r || o === -1) {
          l.add(s);
          continue;
        } else if (d) {
          this.droppedSet.add(s);
          continue;
        }
        let u = !1;
        if (s.nodeType === Node.TEXT_NODE) {
          const f = r.tagName;
          if (f === "TEXTAREA")
            continue;
          f === "STYLE" && n.has(o) && (u = !0);
        }
        let a = c ? this.mirror.getId(c) : null;
        for (; a === dt; )
          c = c && D.nextSibling(c), a = c && this.mirror.getId(c);
        if (a === -1) {
          console.warn(
            "Couldn't record new node. Couldn't find mirror id for nextSibling:",
            c
          ), s = null;
          continue;
        }
        const m = De(s, {
          doc: this.doc,
          mirror: this.mirror,
          blockClass: this.blockClass,
          blockSelector: this.blockSelector,
          maskTextClass: this.maskTextClass,
          maskTextSelector: this.maskTextSelector,
          skipChild: !0,
          newlyAddedElement: !0,
          inlineStylesheet: this.inlineStylesheet,
          maskInputOptions: this.maskInputOptions,
          maskTextFn: this.maskTextFn,
          maskInputFn: this.maskInputFn,
          slimDOMOptions: this.slimDOMOptions,
          dataURLOptions: this.dataURLOptions,
          recordCanvas: this.recordCanvas,
          inlineImages: this.inlineImages,
          onSerialize: (f) => {
            Ji(f, this.mirror) && this.iframeManager.addIframe(f), Yi(f, this.mirror) && this.stylesheetManager.trackLinkElement(
              f
            ), Gr(s) && this.shadowDomManager.addShadowRoot(
              D.shadowRoot(s),
              this.doc
            );
          },
          onIframeLoad: (f, g) => {
            this.iframeManager.attachIframe(f, g), this.shadowDomManager.observeAttachShadow(f);
          },
          onStylesheetLoad: (f, g) => {
            this.stylesheetManager.attachLinkElement(f, g);
          },
          cssCaptured: u
        });
        m && (t.push({
          parentId: o,
          nextId: a,
          node: m
        }), n.add(m.id));
      }
      const h = {
        texts: this.texts.map((u) => {
          const a = u.node, m = D.parentNode(a);
          return m && m.tagName === "TEXTAREA" && this.genTextAreaValueMutation(m), {
            id: this.mirror.getId(a),
            value: u.value
          };
        }).filter((u) => !n.has(u.id)).filter((u) => this.mirror.has(u.id)),
        attributes: this.attributes.map((u) => {
          const { attributes: a } = u;
          if (typeof a.style == "string") {
            const m = JSON.stringify(u.styleDiff), f = JSON.stringify(u._unchangedStyles);
            m.length < a.style.length && (m + f).split("var(").length === a.style.split("var(").length && (a.style = u.styleDiff);
          }
          return {
            id: this.mirror.getId(u.node),
            attributes: a
          };
        }).filter((u) => !n.has(u.id)).filter((u) => this.mirror.has(u.id)),
        removes: this.removes,
        adds: t
      };
      !h.texts.length && !h.attributes.length && !h.removes.length && !h.adds.length || (this.texts = [], this.attributes = [], this.attributeMap = /* @__PURE__ */ new WeakMap(), this.removes = [], this.addedSet = /* @__PURE__ */ new Set(), this.movedSet = /* @__PURE__ */ new Set(), this.droppedSet = /* @__PURE__ */ new Set(), this.removesSubTreeCache = /* @__PURE__ */ new Set(), this.movedMap = {}, this.mutationCb(h));
    }), A(this, "genTextAreaValueMutation", (t) => {
      let n = this.attributeMap.get(t);
      n || (n = {
        node: t,
        attributes: {},
        styleDiff: {},
        _unchangedStyles: {}
      }, this.attributes.push(n), this.attributeMap.set(t, n));
      const s = Array.from(
        D.childNodes(t),
        (r) => D.textContent(r) || ""
      ).join("");
      n.attributes.value = ct({
        element: t,
        maskInputOptions: this.maskInputOptions,
        tagName: t.tagName,
        type: ft(t),
        value: s,
        maskInputFn: this.maskInputFn
      });
    }), A(this, "processMutation", (t) => {
      if (!Fr(t.target, this.mirror, this.slimDOMOptions))
        switch (t.type) {
          case "characterData": {
            const n = D.textContent(t.target);
            !se(t.target, this.blockClass, this.blockSelector, !1) && n !== t.oldValue && this.texts.push({
              value: Ri(
                t.target,
                this.maskTextClass,
                this.maskTextSelector,
                !0
                // checkAncestors
              ) && n ? this.maskTextFn ? this.maskTextFn(n, Gi(t.target)) : n.replace(/[\S]/g, "*") : n,
              node: t.target
            });
            break;
          }
          case "attributes": {
            const n = t.target, s = xe(n.tagName);
            let r = t.attributeName, o = t.target.getAttribute(r);
            if (r === "value") {
              const d = ft(n);
              o = ct({
                element: n,
                maskInputOptions: this.maskInputOptions,
                tagName: n.tagName,
                type: d,
                value: o,
                maskInputFn: this.maskInputFn
              });
            }
            if (se(t.target, this.blockClass, this.blockSelector, !1) || o === t.oldValue)
              return;
            let c = this.attributeMap.get(t.target);
            if (s === "iframe" && r === "src" && !this.keepIframeSrcFn(o))
              if (!n.contentDocument)
                r = "rr_src";
              else
                return;
            if (c || (c = {
              node: t.target,
              attributes: {},
              styleDiff: {},
              _unchangedStyles: {}
            }, this.attributes.push(c), this.attributeMap.set(t.target, c)), r === "type" && s === "input" && (t.oldValue || "").toLowerCase() === "password" && n.setAttribute("data-rr-is-password", "true"), !xi(s, r))
              if (c.attributes[r] = Ci(
                this.doc,
                s,
                xe(r),
                o
              ), r === "style") {
                if (!this.unattachedDoc)
                  try {
                    this.unattachedDoc = document.implementation.createHTMLDocument();
                  } catch {
                    this.unattachedDoc = this.doc;
                  }
                const d = this.unattachedDoc.createElement("span");
                t.oldValue && d.setAttribute("style", t.oldValue);
                for (const l of Array.from(n.style)) {
                  const p = n.style.getPropertyValue(l), i = n.style.getPropertyPriority(l);
                  p !== d.style.getPropertyValue(l) || i !== d.style.getPropertyPriority(l) ? i === "" ? c.styleDiff[l] = p : c.styleDiff[l] = [p, i] : c._unchangedStyles[l] = [p, i];
                }
                for (const l of Array.from(d.style))
                  n.style.getPropertyValue(l) === "" && (c.styleDiff[l] = !1);
              } else r === "open" && n.tagName === "DIALOG" && (n.matches("dialog:modal") ? c.attributes.rr_open_mode = "modal" : c.attributes.rr_open_mode = "non-modal");
            break;
          }
          case "childList": {
            if (se(t.target, this.blockClass, this.blockSelector, !0))
              return;
            if (t.target.tagName === "TEXTAREA") {
              this.genTextAreaValueMutation(t.target);
              return;
            }
            t.addedNodes.forEach((n) => this.genAdds(n, t.target)), t.removedNodes.forEach((n) => {
              const s = this.mirror.getId(n), r = Be(t.target) ? this.mirror.getId(D.host(t.target)) : this.mirror.getId(t.target);
              se(t.target, this.blockClass, this.blockSelector, !1) || Fr(n, this.mirror, this.slimDOMOptions) || !ml(n, this.mirror) || (this.addedSet.has(n) ? (Vr(this.addedSet, n), this.droppedSet.add(n)) : this.addedSet.has(t.target) && s === -1 || Vi(t.target, this.mirror) || (this.movedSet.has(n) && this.movedMap[Bs(s, r)] ? Vr(this.movedSet, n) : (this.removes.push({
                parentId: r,
                id: s,
                isShadow: Be(t.target) && ze(t.target) ? !0 : void 0
              }), vl(n, this.removesSubTreeCache))), this.mapRemoves.push(n));
            });
            break;
          }
        }
    }), A(this, "genAdds", (t, n) => {
      if (!this.processedNodeManager.inOtherBuffer(t, this) && !(this.addedSet.has(t) || this.movedSet.has(t))) {
        if (this.mirror.hasNode(t)) {
          if (Fr(t, this.mirror, this.slimDOMOptions))
            return;
          this.movedSet.add(t);
          let s = null;
          n && this.mirror.hasNode(n) && (s = this.mirror.getId(n)), s && s !== -1 && (this.movedMap[Bs(this.mirror.getId(t), s)] = !0);
        } else
          this.addedSet.add(t), this.droppedSet.delete(t);
        se(t, this.blockClass, this.blockSelector, !1) || (D.childNodes(t).forEach((s) => this.genAdds(s)), Gr(t) && D.childNodes(D.shadowRoot(t)).forEach((s) => {
          this.processedNodeManager.add(s, this), this.genAdds(s, t);
        }));
      }
    });
  }
  init(t) {
    [
      "mutationCb",
      "blockClass",
      "blockSelector",
      "maskTextClass",
      "maskTextSelector",
      "inlineStylesheet",
      "maskInputOptions",
      "maskTextFn",
      "maskInputFn",
      "keepIframeSrcFn",
      "recordCanvas",
      "inlineImages",
      "slimDOMOptions",
      "dataURLOptions",
      "doc",
      "mirror",
      "iframeManager",
      "stylesheetManager",
      "shadowDomManager",
      "canvasManager",
      "processedNodeManager"
    ].forEach((n) => {
      this[n] = t[n];
    });
  }
  freeze() {
    this.frozen = !0, this.canvasManager.freeze();
  }
  unfreeze() {
    this.frozen = !1, this.canvasManager.unfreeze(), this.emit();
  }
  isFrozen() {
    return this.frozen;
  }
  lock() {
    this.locked = !0, this.canvasManager.lock();
  }
  unlock() {
    this.locked = !1, this.canvasManager.unlock(), this.emit();
  }
  reset() {
    this.shadowDomManager.reset(), this.canvasManager.reset();
  }
}
function Vr(e, t) {
  e.delete(t), D.childNodes(t).forEach((n) => Vr(e, n));
}
function vl(e, t) {
  const n = [e];
  for (; n.length; ) {
    const s = n.pop();
    t.has(s) || (t.add(s), D.childNodes(s).forEach((r) => n.push(r)));
  }
}
function zs(e, t) {
  return e.size === 0 ? !1 : Zi(e, t);
}
function Zi(e, t) {
  if (e.has(t))
    return !0;
  const n = D.parentNode(t);
  return n ? Zi(e, n) : !1;
}
let We;
function Cl(e) {
  We = e;
}
function xl() {
  We = void 0;
}
const F = (e) => We ? (...n) => {
  try {
    return e(...n);
  } catch (s) {
    if (We && We(s) === !0)
      return;
    throw s;
  }
} : e, Me = [];
function Ve(e) {
  try {
    if ("composedPath" in e) {
      const t = e.composedPath();
      if (t.length)
        return t[0];
    } else if ("path" in e && e.path.length)
      return e.path[0];
  } catch {
  }
  return e && e.target;
}
function eo(e, t) {
  const n = new Sl();
  Me.push(n), n.init(e);
  const [s, r] = Wi(), o = new s(
    F(n.processMutations.bind(n))
  );
  return o.observe(t, {
    attributes: !0,
    attributeOldValue: !0,
    characterData: !0,
    characterDataOldValue: !0,
    childList: !0,
    subtree: !0
  }), [o, r];
}
function Rl({
  mousemoveCb: e,
  sampling: t,
  doc: n,
  mirror: s
}) {
  if (t.mousemove === !1)
    return () => {
    };
  const r = typeof t.mousemove == "number" ? t.mousemove : 50, o = typeof t.mousemoveCallback == "number" ? t.mousemoveCallback : 500;
  let c = [], d;
  const l = qe(
    F(
      (h) => {
        const u = Date.now() - d;
        e(
          c.map((a) => (a.timeOffset -= u, a)),
          h
        ), c = [], d = null;
      }
    ),
    o
  ), p = F(
    qe(
      F((h) => {
        const u = Ve(h), { clientX: a, clientY: m } = Hr(h) ? h.changedTouches[0] : h;
        d || (d = je()), c.push({
          x: a,
          y: m,
          id: s.getId(u),
          timeOffset: je() - d
        }), l(
          typeof DragEvent < "u" && h instanceof DragEvent ? $.Drag : h instanceof MouseEvent ? $.MouseMove : $.TouchMove
        );
      }),
      r,
      {
        trailing: !1
      }
    )
  ), i = [
    ne("mousemove", p, n),
    ne("touchmove", p, n),
    ne("drag", p, n)
  ];
  return F(() => {
    i.forEach((h) => h());
  });
}
function El({
  mouseInteractionCb: e,
  doc: t,
  mirror: n,
  blockClass: s,
  blockSelector: r,
  sampling: o
}) {
  if (o.mouseInteraction === !1)
    return () => {
    };
  const c = o.mouseInteraction === !0 || o.mouseInteraction === void 0 ? {} : o.mouseInteraction, d = [];
  let l = null;
  const p = (i) => (h) => {
    const u = Ve(h);
    if (se(u, s, r, !0))
      return;
    let a = null, m = i;
    if ("pointerType" in h) {
      switch (h.pointerType) {
        case "mouse":
          a = we.Mouse;
          break;
        case "touch":
          a = we.Touch;
          break;
        case "pen":
          a = we.Pen;
          break;
      }
      a === we.Touch ? ie[i] === ie.MouseDown ? m = "TouchStart" : ie[i] === ie.MouseUp && (m = "TouchEnd") : we.Pen;
    } else Hr(h) && (a = we.Touch);
    a !== null ? (l = a, (m.startsWith("Touch") && a === we.Touch || m.startsWith("Mouse") && a === we.Mouse) && (a = null)) : ie[i] === ie.Click && (a = l, l = null);
    const f = Hr(h) ? h.changedTouches[0] : h;
    if (!f)
      return;
    const g = n.getId(u), { clientX: v, clientY: b } = f;
    F(e)({
      type: ie[m],
      id: g,
      x: v,
      y: b,
      ...a !== null && { pointerType: a }
    });
  };
  return Object.keys(ie).filter(
    (i) => Number.isNaN(Number(i)) && !i.endsWith("_Departed") && c[i] !== !1
  ).forEach((i) => {
    let h = xe(i);
    const u = p(i);
    if (window.PointerEvent)
      switch (ie[i]) {
        case ie.MouseDown:
        case ie.MouseUp:
          h = h.replace(
            "mouse",
            "pointer"
          );
          break;
        case ie.TouchStart:
        case ie.TouchEnd:
          return;
      }
    d.push(ne(h, u, t));
  }), F(() => {
    d.forEach((i) => i());
  });
}
function to({
  scrollCb: e,
  doc: t,
  mirror: n,
  blockClass: s,
  blockSelector: r,
  sampling: o
}) {
  const c = F(
    qe(
      F((d) => {
        const l = Ve(d);
        if (!l || se(l, s, r, !0))
          return;
        const p = n.getId(l);
        if (l === t && t.defaultView) {
          const i = ji(t.defaultView);
          e({
            id: p,
            x: i.left,
            y: i.top
          });
        } else
          e({
            id: p,
            x: l.scrollLeft,
            y: l.scrollTop
          });
      }),
      o.scroll || 100
    )
  );
  return ne("scroll", c, t);
}
function Ol({ viewportResizeCb: e }, { win: t }) {
  let n = -1, s = -1;
  const r = F(
    qe(
      F(() => {
        const o = qi(), c = Hi();
        (n !== o || s !== c) && (e({
          width: Number(c),
          height: Number(o)
        }), n = o, s = c);
      }),
      200
    )
  );
  return ne("resize", r, t);
}
const Ml = ["INPUT", "TEXTAREA", "SELECT"], Ws = /* @__PURE__ */ new WeakMap();
function Il({
  inputCb: e,
  doc: t,
  mirror: n,
  blockClass: s,
  blockSelector: r,
  ignoreClass: o,
  ignoreSelector: c,
  maskInputOptions: d,
  maskInputFn: l,
  sampling: p,
  userTriggeredOnInput: i
}) {
  function h(b) {
    let S = Ve(b);
    const x = b.isTrusted, w = S && S.tagName;
    if (S && w === "OPTION" && (S = D.parentElement(S)), !S || !w || Ml.indexOf(w) < 0 || se(S, s, r, !0) || S.classList.contains(o) || c && S.matches(c))
      return;
    let y = S.value, C = !1;
    const E = ft(S) || "";
    E === "radio" || E === "checkbox" ? C = S.checked : (d[w.toLowerCase()] || d[E]) && (y = ct({
      element: S,
      maskInputOptions: d,
      tagName: w,
      type: E,
      value: y,
      maskInputFn: l
    })), u(
      S,
      i ? { text: y, isChecked: C, userTriggered: x } : { text: y, isChecked: C }
    );
    const I = S.name;
    E === "radio" && I && C && t.querySelectorAll(`input[type="radio"][name="${I}"]`).forEach((O) => {
      if (O !== S) {
        const L = O.value;
        u(
          O,
          i ? { text: L, isChecked: !C, userTriggered: !1 } : { text: L, isChecked: !C }
        );
      }
    });
  }
  function u(b, S) {
    const x = Ws.get(b);
    if (!x || x.text !== S.text || x.isChecked !== S.isChecked) {
      Ws.set(b, S);
      const w = n.getId(b);
      F(e)({
        ...S,
        id: w
      });
    }
  }
  const m = (p.input === "last" ? ["change"] : ["input", "change"]).map(
    (b) => ne(b, F(h), t)
  ), f = t.defaultView;
  if (!f)
    return () => {
      m.forEach((b) => b());
    };
  const g = f.Object.getOwnPropertyDescriptor(
    f.HTMLInputElement.prototype,
    "value"
  ), v = [
    [f.HTMLInputElement.prototype, "value"],
    [f.HTMLInputElement.prototype, "checked"],
    [f.HTMLSelectElement.prototype, "value"],
    [f.HTMLTextAreaElement.prototype, "value"],
    // Some UI library use selectedIndex to set select value
    [f.HTMLSelectElement.prototype, "selectedIndex"],
    [f.HTMLOptionElement.prototype, "selected"]
  ];
  return g && g.set && m.push(
    ...v.map(
      (b) => kt(
        b[0],
        b[1],
        {
          set() {
            F(h)({
              target: this,
              isTrusted: !1
              // userTriggered to false as this could well be programmatic
            });
          }
        },
        !1,
        f
      )
    )
  ), F(() => {
    m.forEach((b) => b());
  });
}
function mt(e) {
  const t = [];
  function n(s, r) {
    if (nt("CSSGroupingRule") && s.parentRule instanceof CSSGroupingRule || nt("CSSMediaRule") && s.parentRule instanceof CSSMediaRule || nt("CSSSupportsRule") && s.parentRule instanceof CSSSupportsRule || nt("CSSConditionRule") && s.parentRule instanceof CSSConditionRule) {
      const c = Array.from(
        s.parentRule.cssRules
      ).indexOf(s);
      return r.unshift(c), n(s.parentRule, r);
    } else if (s.parentStyleSheet) {
      const c = Array.from(s.parentStyleSheet.cssRules).indexOf(s);
      r.unshift(c);
    }
    return r;
  }
  return n(e, t);
}
function ve(e, t, n) {
  let s, r;
  return e ? (e.ownerNode ? s = t.getId(e.ownerNode) : r = n.getId(e), {
    styleId: r,
    id: s
  }) : {};
}
function Al({ styleSheetRuleCb: e, mirror: t, stylesheetManager: n }, { win: s }) {
  if (!s.CSSStyleSheet || !s.CSSStyleSheet.prototype)
    return () => {
    };
  const r = s.CSSStyleSheet.prototype.insertRule;
  s.CSSStyleSheet.prototype.insertRule = new Proxy(r, {
    apply: F(
      (i, h, u) => {
        const [a, m] = u, { id: f, styleId: g } = ve(
          h,
          t,
          n.styleMirror
        );
        return (f && f !== -1 || g && g !== -1) && e({
          id: f,
          styleId: g,
          adds: [{ rule: a, index: m }]
        }), i.apply(h, u);
      }
    )
  }), s.CSSStyleSheet.prototype.addRule = function(i, h, u = this.cssRules.length) {
    const a = `${i} { ${h} }`;
    return s.CSSStyleSheet.prototype.insertRule.apply(this, [a, u]);
  };
  const o = s.CSSStyleSheet.prototype.deleteRule;
  s.CSSStyleSheet.prototype.deleteRule = new Proxy(o, {
    apply: F(
      (i, h, u) => {
        const [a] = u, { id: m, styleId: f } = ve(
          h,
          t,
          n.styleMirror
        );
        return (m && m !== -1 || f && f !== -1) && e({
          id: m,
          styleId: f,
          removes: [{ index: a }]
        }), i.apply(h, u);
      }
    )
  }), s.CSSStyleSheet.prototype.removeRule = function(i) {
    return s.CSSStyleSheet.prototype.deleteRule.apply(this, [i]);
  };
  let c;
  s.CSSStyleSheet.prototype.replace && (c = s.CSSStyleSheet.prototype.replace, s.CSSStyleSheet.prototype.replace = new Proxy(c, {
    apply: F(
      (i, h, u) => {
        const [a] = u, { id: m, styleId: f } = ve(
          h,
          t,
          n.styleMirror
        );
        return (m && m !== -1 || f && f !== -1) && e({
          id: m,
          styleId: f,
          replace: a
        }), i.apply(h, u);
      }
    )
  }));
  let d;
  s.CSSStyleSheet.prototype.replaceSync && (d = s.CSSStyleSheet.prototype.replaceSync, s.CSSStyleSheet.prototype.replaceSync = new Proxy(d, {
    apply: F(
      (i, h, u) => {
        const [a] = u, { id: m, styleId: f } = ve(
          h,
          t,
          n.styleMirror
        );
        return (m && m !== -1 || f && f !== -1) && e({
          id: m,
          styleId: f,
          replaceSync: a
        }), i.apply(h, u);
      }
    )
  }));
  const l = {};
  st("CSSGroupingRule") ? l.CSSGroupingRule = s.CSSGroupingRule : (st("CSSMediaRule") && (l.CSSMediaRule = s.CSSMediaRule), st("CSSConditionRule") && (l.CSSConditionRule = s.CSSConditionRule), st("CSSSupportsRule") && (l.CSSSupportsRule = s.CSSSupportsRule));
  const p = {};
  return Object.entries(l).forEach(([i, h]) => {
    p[i] = {
      // eslint-disable-next-line @typescript-eslint/unbound-method
      insertRule: h.prototype.insertRule,
      // eslint-disable-next-line @typescript-eslint/unbound-method
      deleteRule: h.prototype.deleteRule
    }, h.prototype.insertRule = new Proxy(
      p[i].insertRule,
      {
        apply: F(
          (u, a, m) => {
            const [f, g] = m, { id: v, styleId: b } = ve(
              a.parentStyleSheet,
              t,
              n.styleMirror
            );
            return (v && v !== -1 || b && b !== -1) && e({
              id: v,
              styleId: b,
              adds: [
                {
                  rule: f,
                  index: [
                    ...mt(a),
                    g || 0
                    // defaults to 0
                  ]
                }
              ]
            }), u.apply(a, m);
          }
        )
      }
    ), h.prototype.deleteRule = new Proxy(
      p[i].deleteRule,
      {
        apply: F(
          (u, a, m) => {
            const [f] = m, { id: g, styleId: v } = ve(
              a.parentStyleSheet,
              t,
              n.styleMirror
            );
            return (g && g !== -1 || v && v !== -1) && e({
              id: g,
              styleId: v,
              removes: [
                { index: [...mt(a), f] }
              ]
            }), u.apply(a, m);
          }
        )
      }
    );
  }), F(() => {
    s.CSSStyleSheet.prototype.insertRule = r, s.CSSStyleSheet.prototype.deleteRule = o, c && (s.CSSStyleSheet.prototype.replace = c), d && (s.CSSStyleSheet.prototype.replaceSync = d), Object.entries(l).forEach(([i, h]) => {
      h.prototype.insertRule = p[i].insertRule, h.prototype.deleteRule = p[i].deleteRule;
    });
  });
}
function ro({
  mirror: e,
  stylesheetManager: t
}, n) {
  var s, r, o;
  let c = null;
  n.nodeName === "#document" ? c = e.getId(n) : c = e.getId(D.host(n));
  const d = n.nodeName === "#document" ? (s = n.defaultView) == null ? void 0 : s.Document : (o = (r = n.ownerDocument) == null ? void 0 : r.defaultView) == null ? void 0 : o.ShadowRoot, l = d?.prototype ? Object.getOwnPropertyDescriptor(
    d?.prototype,
    "adoptedStyleSheets"
  ) : void 0;
  return c === null || c === -1 || !d || !l ? () => {
  } : (Object.defineProperty(n, "adoptedStyleSheets", {
    configurable: l.configurable,
    enumerable: l.enumerable,
    get() {
      var p;
      return (p = l.get) == null ? void 0 : p.call(this);
    },
    set(p) {
      var i;
      const h = (i = l.set) == null ? void 0 : i.call(this, p);
      if (c !== null && c !== -1)
        try {
          t.adoptStyleSheets(p, c);
        } catch {
        }
      return h;
    }
  }), F(() => {
    Object.defineProperty(n, "adoptedStyleSheets", {
      configurable: l.configurable,
      enumerable: l.enumerable,
      // eslint-disable-next-line @typescript-eslint/unbound-method
      get: l.get,
      // eslint-disable-next-line @typescript-eslint/unbound-method
      set: l.set
    });
  }));
}
function kl({
  styleDeclarationCb: e,
  mirror: t,
  ignoreCSSAttributes: n,
  stylesheetManager: s
}, { win: r }) {
  const o = r.CSSStyleDeclaration.prototype.setProperty;
  r.CSSStyleDeclaration.prototype.setProperty = new Proxy(o, {
    apply: F(
      (d, l, p) => {
        var i;
        const [h, u, a] = p;
        if (n.has(h))
          return o.apply(l, [h, u, a]);
        const { id: m, styleId: f } = ve(
          (i = l.parentRule) == null ? void 0 : i.parentStyleSheet,
          t,
          s.styleMirror
        );
        return (m && m !== -1 || f && f !== -1) && e({
          id: m,
          styleId: f,
          set: {
            property: h,
            value: u,
            priority: a
          },
          // eslint-disable-next-line @typescript-eslint/no-non-null-assertion
          index: mt(l.parentRule)
        }), d.apply(l, p);
      }
    )
  });
  const c = r.CSSStyleDeclaration.prototype.removeProperty;
  return r.CSSStyleDeclaration.prototype.removeProperty = new Proxy(c, {
    apply: F(
      (d, l, p) => {
        var i;
        const [h] = p;
        if (n.has(h))
          return c.apply(l, [h]);
        const { id: u, styleId: a } = ve(
          (i = l.parentRule) == null ? void 0 : i.parentStyleSheet,
          t,
          s.styleMirror
        );
        return (u && u !== -1 || a && a !== -1) && e({
          id: u,
          styleId: a,
          remove: {
            property: h
          },
          // eslint-disable-next-line @typescript-eslint/no-non-null-assertion
          index: mt(l.parentRule)
        }), d.apply(l, p);
      }
    )
  }), F(() => {
    r.CSSStyleDeclaration.prototype.setProperty = o, r.CSSStyleDeclaration.prototype.removeProperty = c;
  });
}
function Nl({
  mediaInteractionCb: e,
  blockClass: t,
  blockSelector: n,
  mirror: s,
  sampling: r,
  doc: o
}) {
  const c = F(
    (l) => qe(
      F((p) => {
        const i = Ve(p);
        if (!i || se(i, t, n, !0))
          return;
        const { currentTime: h, volume: u, muted: a, playbackRate: m, loop: f } = i;
        e({
          type: l,
          id: s.getId(i),
          currentTime: h,
          volume: u,
          muted: a,
          playbackRate: m,
          loop: f
        });
      }),
      r.media || 500
    )
  ), d = [
    ne("play", c(_e.Play), o),
    ne("pause", c(_e.Pause), o),
    ne("seeked", c(_e.Seeked), o),
    ne("volumechange", c(_e.VolumeChange), o),
    ne("ratechange", c(_e.RateChange), o)
  ];
  return F(() => {
    d.forEach((l) => l());
  });
}
function Ll({ fontCb: e, doc: t }) {
  const n = t.defaultView;
  if (!n)
    return () => {
    };
  const s = [], r = /* @__PURE__ */ new WeakMap(), o = n.FontFace;
  n.FontFace = function(l, p, i) {
    const h = new o(l, p, i);
    return r.set(h, {
      family: l,
      buffer: typeof p != "string",
      descriptors: i,
      fontSource: typeof p == "string" ? p : JSON.stringify(Array.from(new Uint8Array(p)))
    }), h;
  };
  const c = ke(
    t.fonts,
    "add",
    function(d) {
      return function(l) {
        return setTimeout(
          F(() => {
            const p = r.get(l);
            p && (e(p), r.delete(l));
          }),
          0
        ), d.apply(this, [l]);
      };
    }
  );
  return s.push(() => {
    n.FontFace = o;
  }), s.push(c), F(() => {
    s.forEach((d) => d());
  });
}
function Tl(e) {
  const { doc: t, mirror: n, blockClass: s, blockSelector: r, selectionCb: o } = e;
  let c = !0;
  const d = F(() => {
    const l = t.getSelection();
    if (!l || c && l?.isCollapsed) return;
    c = l.isCollapsed || !1;
    const p = [], i = l.rangeCount || 0;
    for (let h = 0; h < i; h++) {
      const u = l.getRangeAt(h), { startContainer: a, startOffset: m, endContainer: f, endOffset: g } = u;
      se(a, s, r, !0) || se(f, s, r, !0) || p.push({
        start: n.getId(a),
        startOffset: m,
        end: n.getId(f),
        endOffset: g
      });
    }
    o({ ranges: p });
  });
  return d(), ne("selectionchange", d);
}
function _l({
  doc: e,
  customElementCb: t
}) {
  const n = e.defaultView;
  return !n || !n.customElements ? () => {
  } : ke(
    n.customElements,
    "define",
    function(r) {
      return function(o, c, d) {
        try {
          t({
            define: {
              name: o
            }
          });
        } catch {
          console.warn(`Custom element callback failed for ${o}`);
        }
        return r.apply(this, [o, c, d]);
      };
    }
  );
}
function Pl(e, t) {
  const {
    mutationCb: n,
    mousemoveCb: s,
    mouseInteractionCb: r,
    scrollCb: o,
    viewportResizeCb: c,
    inputCb: d,
    mediaInteractionCb: l,
    styleSheetRuleCb: p,
    styleDeclarationCb: i,
    canvasMutationCb: h,
    fontCb: u,
    selectionCb: a,
    customElementCb: m
  } = e;
  e.mutationCb = (...f) => {
    t.mutation && t.mutation(...f), n(...f);
  }, e.mousemoveCb = (...f) => {
    t.mousemove && t.mousemove(...f), s(...f);
  }, e.mouseInteractionCb = (...f) => {
    t.mouseInteraction && t.mouseInteraction(...f), r(...f);
  }, e.scrollCb = (...f) => {
    t.scroll && t.scroll(...f), o(...f);
  }, e.viewportResizeCb = (...f) => {
    t.viewportResize && t.viewportResize(...f), c(...f);
  }, e.inputCb = (...f) => {
    t.input && t.input(...f), d(...f);
  }, e.mediaInteractionCb = (...f) => {
    t.mediaInteaction && t.mediaInteaction(...f), l(...f);
  }, e.styleSheetRuleCb = (...f) => {
    t.styleSheetRule && t.styleSheetRule(...f), p(...f);
  }, e.styleDeclarationCb = (...f) => {
    t.styleDeclaration && t.styleDeclaration(...f), i(...f);
  }, e.canvasMutationCb = (...f) => {
    t.canvasMutation && t.canvasMutation(...f), h(...f);
  }, e.fontCb = (...f) => {
    t.font && t.font(...f), u(...f);
  }, e.selectionCb = (...f) => {
    t.selection && t.selection(...f), a(...f);
  }, e.customElementCb = (...f) => {
    t.customElement && t.customElement(...f), m(...f);
  };
}
function Dl(e, t = {}) {
  const n = e.doc.defaultView;
  if (!n)
    return () => {
    };
  Pl(e, t);
  let s, r = () => {
  };
  e.recordDOM && ([s, r] = eo(e, e.doc));
  const o = Rl(e), c = El(e), d = to(e), l = Ol(e, {
    win: n
  }), p = Il(e), i = Nl(e);
  let h = () => {
  }, u = () => {
  }, a = () => {
  }, m = () => {
  };
  e.recordDOM && (h = Al(e, { win: n }), u = ro(e, e.doc), a = kl(e, {
    win: n
  }), e.collectFonts && (m = Ll(e)));
  const f = Tl(e), g = _l(e), v = [];
  for (const b of e.plugins)
    v.push(
      b.observer(b.callback, n, b.options)
    );
  return F(() => {
    Me.forEach((b) => b.reset()), s?.disconnect(), r(), o(), c(), d(), l(), p(), i(), h(), u(), a(), m(), f(), g(), v.forEach((b) => b());
  });
}
function nt(e) {
  return typeof window[e] < "u";
}
function st(e) {
  return !!(typeof window[e] < "u" && // Note: Generally, this check _shouldn't_ be necessary
  // However, in some scenarios (e.g. jsdom) this can sometimes fail, so we check for it here
  window[e].prototype && "insertRule" in window[e].prototype && "deleteRule" in window[e].prototype);
}
class js {
  constructor(t) {
    A(this, "iframeIdToRemoteIdMap", /* @__PURE__ */ new WeakMap()), A(this, "iframeRemoteIdToIdMap", /* @__PURE__ */ new WeakMap()), this.generateIdFn = t;
  }
  getId(t, n, s, r) {
    const o = s || this.getIdToRemoteIdMap(t), c = r || this.getRemoteIdToIdMap(t);
    let d = o.get(n);
    return d || (d = this.generateIdFn(), o.set(n, d), c.set(d, n)), d;
  }
  getIds(t, n) {
    const s = this.getIdToRemoteIdMap(t), r = this.getRemoteIdToIdMap(t);
    return n.map(
      (o) => this.getId(t, o, s, r)
    );
  }
  getRemoteId(t, n, s) {
    const r = s || this.getRemoteIdToIdMap(t);
    if (typeof n != "number") return n;
    const o = r.get(n);
    return o || -1;
  }
  getRemoteIds(t, n) {
    const s = this.getRemoteIdToIdMap(t);
    return n.map((r) => this.getRemoteId(t, r, s));
  }
  reset(t) {
    if (!t) {
      this.iframeIdToRemoteIdMap = /* @__PURE__ */ new WeakMap(), this.iframeRemoteIdToIdMap = /* @__PURE__ */ new WeakMap();
      return;
    }
    this.iframeIdToRemoteIdMap.delete(t), this.iframeRemoteIdToIdMap.delete(t);
  }
  getIdToRemoteIdMap(t) {
    let n = this.iframeIdToRemoteIdMap.get(t);
    return n || (n = /* @__PURE__ */ new Map(), this.iframeIdToRemoteIdMap.set(t, n)), n;
  }
  getRemoteIdToIdMap(t) {
    let n = this.iframeRemoteIdToIdMap.get(t);
    return n || (n = /* @__PURE__ */ new Map(), this.iframeRemoteIdToIdMap.set(t, n)), n;
  }
}
class Ul {
  constructor(t) {
    A(this, "iframes", /* @__PURE__ */ new WeakMap()), A(this, "crossOriginIframeMap", /* @__PURE__ */ new WeakMap()), A(this, "crossOriginIframeMirror", new js(vi)), A(this, "crossOriginIframeStyleMirror"), A(this, "crossOriginIframeRootIdMap", /* @__PURE__ */ new WeakMap()), A(this, "mirror"), A(this, "mutationCb"), A(this, "wrappedEmit"), A(this, "loadListener"), A(this, "stylesheetManager"), A(this, "recordCrossOriginIframes"), this.mutationCb = t.mutationCb, this.wrappedEmit = t.wrappedEmit, this.stylesheetManager = t.stylesheetManager, this.recordCrossOriginIframes = t.recordCrossOriginIframes, this.crossOriginIframeStyleMirror = new js(
      this.stylesheetManager.styleMirror.generateId.bind(
        this.stylesheetManager.styleMirror
      )
    ), this.mirror = t.mirror, this.recordCrossOriginIframes && window.addEventListener("message", this.handleMessage.bind(this));
  }
  addIframe(t) {
    this.iframes.set(t, !0), t.contentWindow && this.crossOriginIframeMap.set(t.contentWindow, t);
  }
  addLoadListener(t) {
    this.loadListener = t;
  }
  attachIframe(t, n) {
    var s, r;
    this.mutationCb({
      adds: [
        {
          parentId: this.mirror.getId(t),
          nextId: null,
          node: n
        }
      ],
      removes: [],
      texts: [],
      attributes: [],
      isAttachIframe: !0
    }), this.recordCrossOriginIframes && ((s = t.contentWindow) == null || s.addEventListener(
      "message",
      this.handleMessage.bind(this)
    )), (r = this.loadListener) == null || r.call(this, t), t.contentDocument && t.contentDocument.adoptedStyleSheets && t.contentDocument.adoptedStyleSheets.length > 0 && this.stylesheetManager.adoptStyleSheets(
      t.contentDocument.adoptedStyleSheets,
      this.mirror.getId(t.contentDocument)
    );
  }
  handleMessage(t) {
    const n = t;
    if (n.data.type !== "rrweb" || // To filter out the rrweb messages which are forwarded by some sites.
    n.origin !== n.data.origin || !t.source) return;
    const r = this.crossOriginIframeMap.get(t.source);
    if (!r) return;
    const o = this.transformCrossOriginEvent(
      r,
      n.data.event
    );
    o && this.wrappedEmit(
      o,
      n.data.isCheckout
    );
  }
  transformCrossOriginEvent(t, n) {
    var s;
    switch (n.type) {
      case B.FullSnapshot: {
        this.crossOriginIframeMirror.reset(t), this.crossOriginIframeStyleMirror.reset(t), this.replaceIdOnNode(n.data.node, t);
        const r = n.data.node.id;
        return this.crossOriginIframeRootIdMap.set(t, r), this.patchRootIdOnNode(n.data.node, r), {
          timestamp: n.timestamp,
          type: B.IncrementalSnapshot,
          data: {
            source: $.Mutation,
            adds: [
              {
                parentId: this.mirror.getId(t),
                nextId: null,
                node: n.data.node
              }
            ],
            removes: [],
            texts: [],
            attributes: [],
            isAttachIframe: !0
          }
        };
      }
      case B.Meta:
      case B.Load:
      case B.DomContentLoaded:
        return !1;
      case B.Plugin:
        return n;
      case B.Custom:
        return this.replaceIds(
          n.data.payload,
          t,
          ["id", "parentId", "previousId", "nextId"]
        ), n;
      case B.IncrementalSnapshot:
        switch (n.data.source) {
          case $.Mutation:
            return n.data.adds.forEach((r) => {
              this.replaceIds(r, t, [
                "parentId",
                "nextId",
                "previousId"
              ]), this.replaceIdOnNode(r.node, t);
              const o = this.crossOriginIframeRootIdMap.get(t);
              o && this.patchRootIdOnNode(r.node, o);
            }), n.data.removes.forEach((r) => {
              this.replaceIds(r, t, ["parentId", "id"]);
            }), n.data.attributes.forEach((r) => {
              this.replaceIds(r, t, ["id"]);
            }), n.data.texts.forEach((r) => {
              this.replaceIds(r, t, ["id"]);
            }), n;
          case $.Drag:
          case $.TouchMove:
          case $.MouseMove:
            return n.data.positions.forEach((r) => {
              this.replaceIds(r, t, ["id"]);
            }), n;
          case $.ViewportResize:
            return !1;
          case $.MediaInteraction:
          case $.MouseInteraction:
          case $.Scroll:
          case $.CanvasMutation:
          case $.Input:
            return this.replaceIds(n.data, t, ["id"]), n;
          case $.StyleSheetRule:
          case $.StyleDeclaration:
            return this.replaceIds(n.data, t, ["id"]), this.replaceStyleIds(n.data, t, ["styleId"]), n;
          case $.Font:
            return n;
          case $.Selection:
            return n.data.ranges.forEach((r) => {
              this.replaceIds(r, t, ["start", "end"]);
            }), n;
          case $.AdoptedStyleSheet:
            return this.replaceIds(n.data, t, ["id"]), this.replaceStyleIds(n.data, t, ["styleIds"]), (s = n.data.styles) == null || s.forEach((r) => {
              this.replaceStyleIds(r, t, ["styleId"]);
            }), n;
        }
    }
    return !1;
  }
  replace(t, n, s, r) {
    for (const o of r)
      !Array.isArray(n[o]) && typeof n[o] != "number" || (Array.isArray(n[o]) ? n[o] = t.getIds(
        s,
        n[o]
      ) : n[o] = t.getId(s, n[o]));
    return n;
  }
  replaceIds(t, n, s) {
    return this.replace(this.crossOriginIframeMirror, t, n, s);
  }
  replaceStyleIds(t, n, s) {
    return this.replace(this.crossOriginIframeStyleMirror, t, n, s);
  }
  replaceIdOnNode(t, n) {
    this.replaceIds(t, n, ["id", "rootId"]), "childNodes" in t && t.childNodes.forEach((s) => {
      this.replaceIdOnNode(s, n);
    });
  }
  patchRootIdOnNode(t, n) {
    t.type !== Qi.Document && !t.rootId && (t.rootId = n), "childNodes" in t && t.childNodes.forEach((s) => {
      this.patchRootIdOnNode(s, n);
    });
  }
}
class $l {
  constructor(t) {
    A(this, "shadowDoms", /* @__PURE__ */ new WeakSet()), A(this, "mutationCb"), A(this, "scrollCb"), A(this, "bypassOptions"), A(this, "mirror"), A(this, "restoreHandlers", []), this.mutationCb = t.mutationCb, this.scrollCb = t.scrollCb, this.bypassOptions = t.bypassOptions, this.mirror = t.mirror, this.init();
  }
  init() {
    this.reset(), this.patchAttachShadow(Element, document);
  }
  addShadowRoot(t, n) {
    if (!ze(t) || this.shadowDoms.has(t)) return;
    this.shadowDoms.add(t);
    const [s] = eo(
      {
        ...this.bypassOptions,
        doc: n,
        mutationCb: this.mutationCb,
        mirror: this.mirror,
        shadowDomManager: this
      },
      t
    );
    this.restoreHandlers.push(() => s.disconnect()), this.restoreHandlers.push(
      to({
        ...this.bypassOptions,
        scrollCb: this.scrollCb,
        // https://gist.github.com/praveenpuglia/0832da687ed5a5d7a0907046c9ef1813
        // scroll is not allowed to pass the boundary, so we need to listen the shadow document
        doc: t,
        mirror: this.mirror
      })
    ), setTimeout(() => {
      t.adoptedStyleSheets && t.adoptedStyleSheets.length > 0 && this.bypassOptions.stylesheetManager.adoptStyleSheets(
        t.adoptedStyleSheets,
        this.mirror.getId(D.host(t))
      ), this.restoreHandlers.push(
        ro(
          {
            mirror: this.mirror,
            stylesheetManager: this.bypassOptions.stylesheetManager
          },
          t
        )
      );
    }, 0);
  }
  /**
   * Monkey patch 'attachShadow' of an IFrameElement to observe newly added shadow doms.
   */
  observeAttachShadow(t) {
    !t.contentWindow || !t.contentDocument || this.patchAttachShadow(
      t.contentWindow.Element,
      t.contentDocument
    );
  }
  /**
   * Patch 'attachShadow' to observe newly added shadow doms.
   */
  patchAttachShadow(t, n) {
    const s = this;
    this.restoreHandlers.push(
      ke(
        t.prototype,
        "attachShadow",
        function(r) {
          return function(o) {
            const c = r.call(this, o), d = D.shadowRoot(this);
            return d && Xi(this) && s.addShadowRoot(d, n), c;
          };
        }
      )
    );
  }
  reset() {
    this.restoreHandlers.forEach((t) => {
      try {
        t();
      } catch {
      }
    }), this.restoreHandlers = [], this.shadowDoms = /* @__PURE__ */ new WeakSet();
  }
}
var Ue = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789+/", Fl = typeof Uint8Array > "u" ? [] : new Uint8Array(256);
for (var it = 0; it < Ue.length; it++)
  Fl[Ue.charCodeAt(it)] = it;
var Bl = function(e) {
  var t = new Uint8Array(e), n, s = t.length, r = "";
  for (n = 0; n < s; n += 3)
    r += Ue[t[n] >> 2], r += Ue[(t[n] & 3) << 4 | t[n + 1] >> 4], r += Ue[(t[n + 1] & 15) << 2 | t[n + 2] >> 6], r += Ue[t[n + 2] & 63];
  return s % 3 === 2 ? r = r.substring(0, r.length - 1) + "=" : s % 3 === 1 && (r = r.substring(0, r.length - 2) + "=="), r;
};
const qs = /* @__PURE__ */ new Map();
function zl(e, t) {
  let n = qs.get(e);
  return n || (n = /* @__PURE__ */ new Map(), qs.set(e, n)), n.has(t) || n.set(t, []), n.get(t);
}
const no = (e, t, n) => {
  if (!e || !(io(e, t) || typeof e == "object"))
    return;
  const s = e.constructor.name, r = zl(n, s);
  let o = r.indexOf(e);
  return o === -1 && (o = r.length, r.push(e)), o;
};
function at(e, t, n) {
  if (e instanceof Array)
    return e.map((s) => at(s, t, n));
  if (e === null)
    return e;
  if (e instanceof Float32Array || e instanceof Float64Array || e instanceof Int32Array || e instanceof Uint32Array || e instanceof Uint8Array || e instanceof Uint16Array || e instanceof Int16Array || e instanceof Int8Array || e instanceof Uint8ClampedArray)
    return {
      rr_type: e.constructor.name,
      args: [Object.values(e)]
    };
  if (
    // SharedArrayBuffer disabled on most browsers due to spectre.
    // More info: https://developer.mozilla.org/en-US/docs/Web/JavaScript/Reference/Global_Objects/SharedArrayBuffer/SharedArrayBuffer
    // value instanceof SharedArrayBuffer ||
    e instanceof ArrayBuffer
  ) {
    const s = e.constructor.name, r = Bl(e);
    return {
      rr_type: s,
      base64: r
    };
  } else {
    if (e instanceof DataView)
      return {
        rr_type: e.constructor.name,
        args: [
          at(e.buffer, t, n),
          e.byteOffset,
          e.byteLength
        ]
      };
    if (e instanceof HTMLImageElement) {
      const s = e.constructor.name, { src: r } = e;
      return {
        rr_type: s,
        src: r
      };
    } else if (e instanceof HTMLCanvasElement) {
      const s = "HTMLImageElement", r = e.toDataURL();
      return {
        rr_type: s,
        src: r
      };
    } else {
      if (e instanceof ImageData)
        return {
          rr_type: e.constructor.name,
          args: [at(e.data, t, n), e.width, e.height]
        };
      if (io(e, t) || typeof e == "object") {
        const s = e.constructor.name, r = no(e, t, n);
        return {
          rr_type: s,
          index: r
        };
      }
    }
  }
  return e;
}
const so = (e, t, n) => e.map((s) => at(s, t, n)), io = (e, t) => !![
  "WebGLActiveInfo",
  "WebGLBuffer",
  "WebGLFramebuffer",
  "WebGLProgram",
  "WebGLRenderbuffer",
  "WebGLShader",
  "WebGLShaderPrecisionFormat",
  "WebGLTexture",
  "WebGLUniformLocation",
  "WebGLVertexArrayObject",
  // In old Chrome versions, value won't be an instanceof WebGLVertexArrayObject.
  "WebGLVertexArrayObjectOES"
].filter(
  (r) => typeof t[r] == "function"
).find(
  (r) => e instanceof t[r]
);
function Wl(e, t, n, s) {
  const r = [], o = Object.getOwnPropertyNames(
    t.CanvasRenderingContext2D.prototype
  );
  for (const c of o)
    try {
      if (typeof t.CanvasRenderingContext2D.prototype[c] != "function")
        continue;
      const d = ke(
        t.CanvasRenderingContext2D.prototype,
        c,
        function(l) {
          return function(...p) {
            return se(this.canvas, n, s, !0) || setTimeout(() => {
              const i = so(p, t, this);
              e(this.canvas, {
                type: $e["2D"],
                property: c,
                args: i
              });
            }, 0), l.apply(this, p);
          };
        }
      );
      r.push(d);
    } catch {
      const d = kt(
        t.CanvasRenderingContext2D.prototype,
        c,
        {
          set(l) {
            e(this.canvas, {
              type: $e["2D"],
              property: c,
              args: [l],
              setter: !0
            });
          }
        }
      );
      r.push(d);
    }
  return () => {
    r.forEach((c) => c());
  };
}
function jl(e) {
  return e === "experimental-webgl" ? "webgl" : e;
}
function Hs(e, t, n, s) {
  const r = [];
  try {
    const o = ke(
      e.HTMLCanvasElement.prototype,
      "getContext",
      function(c) {
        return function(d, ...l) {
          if (!se(this, t, n, !0)) {
            const p = jl(d);
            if ("__context" in this || (this.__context = p), s && ["webgl", "webgl2"].includes(p))
              if (l[0] && typeof l[0] == "object") {
                const i = l[0];
                i.preserveDrawingBuffer || (i.preserveDrawingBuffer = !0);
              } else
                l.splice(0, 1, {
                  preserveDrawingBuffer: !0
                });
          }
          return c.apply(this, [d, ...l]);
        };
      }
    );
    r.push(o);
  } catch {
    console.error("failed to patch HTMLCanvasElement.prototype.getContext");
  }
  return () => {
    r.forEach((o) => o());
  };
}
function Gs(e, t, n, s, r, o) {
  const c = [], d = Object.getOwnPropertyNames(e);
  for (const l of d)
    if (
      //prop.startsWith('get') ||  // e.g. getProgramParameter, but too risky
      ![
        "isContextLost",
        "canvas",
        "drawingBufferWidth",
        "drawingBufferHeight"
      ].includes(l)
    )
      try {
        if (typeof e[l] != "function")
          continue;
        const p = ke(
          e,
          l,
          function(i) {
            return function(...h) {
              const u = i.apply(this, h);
              if (no(u, o, this), "tagName" in this.canvas && !se(this.canvas, s, r, !0)) {
                const a = so(h, o, this), m = {
                  type: t,
                  property: l,
                  args: a
                };
                n(this.canvas, m);
              }
              return u;
            };
          }
        );
        c.push(p);
      } catch {
        const p = kt(e, l, {
          set(i) {
            n(this.canvas, {
              type: t,
              property: l,
              args: [i],
              setter: !0
            });
          }
        });
        c.push(p);
      }
  return c;
}
function ql(e, t, n, s) {
  const r = [];
  return typeof t.WebGLRenderingContext < "u" && r.push(
    ...Gs(
      t.WebGLRenderingContext.prototype,
      $e.WebGL,
      e,
      n,
      s,
      t
    )
  ), typeof t.WebGL2RenderingContext < "u" && r.push(
    ...Gs(
      t.WebGL2RenderingContext.prototype,
      $e.WebGL2,
      e,
      n,
      s,
      t
    )
  ), () => {
    r.forEach((o) => o());
  };
}
const oo = `(function() {
  "use strict";
  var chars = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789+/";
  var lookup = typeof Uint8Array === "undefined" ? [] : new Uint8Array(256);
  for (var i = 0; i < chars.length; i++) {
    lookup[chars.charCodeAt(i)] = i;
  }
  var encode = function(arraybuffer) {
    var bytes = new Uint8Array(arraybuffer), i2, len = bytes.length, base64 = "";
    for (i2 = 0; i2 < len; i2 += 3) {
      base64 += chars[bytes[i2] >> 2];
      base64 += chars[(bytes[i2] & 3) << 4 | bytes[i2 + 1] >> 4];
      base64 += chars[(bytes[i2 + 1] & 15) << 2 | bytes[i2 + 2] >> 6];
      base64 += chars[bytes[i2 + 2] & 63];
    }
    if (len % 3 === 2) {
      base64 = base64.substring(0, base64.length - 1) + "=";
    } else if (len % 3 === 1) {
      base64 = base64.substring(0, base64.length - 2) + "==";
    }
    return base64;
  };
  const lastBlobMap = /* @__PURE__ */ new Map();
  const transparentBlobMap = /* @__PURE__ */ new Map();
  async function getTransparentBlobFor(width, height, dataURLOptions) {
    const id = \`\${width}-\${height}\`;
    if ("OffscreenCanvas" in globalThis) {
      if (transparentBlobMap.has(id)) return transparentBlobMap.get(id);
      const offscreen = new OffscreenCanvas(width, height);
      offscreen.getContext("2d");
      const blob = await offscreen.convertToBlob(dataURLOptions);
      const arrayBuffer = await blob.arrayBuffer();
      const base64 = encode(arrayBuffer);
      transparentBlobMap.set(id, base64);
      return base64;
    } else {
      return "";
    }
  }
  const worker = self;
  worker.onmessage = async function(e) {
    if ("OffscreenCanvas" in globalThis) {
      const { id, bitmap, width, height, dataURLOptions } = e.data;
      const transparentBase64 = getTransparentBlobFor(
        width,
        height,
        dataURLOptions
      );
      const offscreen = new OffscreenCanvas(width, height);
      const ctx = offscreen.getContext("2d");
      ctx.drawImage(bitmap, 0, 0);
      bitmap.close();
      const blob = await offscreen.convertToBlob(dataURLOptions);
      const type = blob.type;
      const arrayBuffer = await blob.arrayBuffer();
      const base64 = encode(arrayBuffer);
      if (!lastBlobMap.has(id) && await transparentBase64 === base64) {
        lastBlobMap.set(id, base64);
        return worker.postMessage({ id });
      }
      if (lastBlobMap.get(id) === base64) return worker.postMessage({ id });
      worker.postMessage({
        id,
        type,
        base64,
        width,
        height
      });
      lastBlobMap.set(id, base64);
    } else {
      return worker.postMessage({ id: e.data.id });
    }
  };
})();
//# sourceMappingURL=image-bitmap-data-url-worker-IJpC7g_b.js.map
`, Vs = typeof self < "u" && self.Blob && new Blob([oo], { type: "text/javascript;charset=utf-8" });
function Hl(e) {
  let t;
  try {
    if (t = Vs && (self.URL || self.webkitURL).createObjectURL(Vs), !t) throw "";
    const n = new Worker(t, {
      name: e?.name
    });
    return n.addEventListener("error", () => {
      (self.URL || self.webkitURL).revokeObjectURL(t);
    }), n;
  } catch {
    return new Worker(
      "data:text/javascript;charset=utf-8," + encodeURIComponent(oo),
      {
        name: e?.name
      }
    );
  } finally {
    t && (self.URL || self.webkitURL).revokeObjectURL(t);
  }
}
class Gl {
  constructor(t) {
    A(this, "pendingCanvasMutations", /* @__PURE__ */ new Map()), A(this, "rafStamps", { latestId: 0, invokeId: null }), A(this, "mirror"), A(this, "mutationCb"), A(this, "resetObservers"), A(this, "frozen", !1), A(this, "locked", !1), A(this, "processMutation", (l, p) => {
      (this.rafStamps.invokeId && this.rafStamps.latestId !== this.rafStamps.invokeId || !this.rafStamps.invokeId) && (this.rafStamps.invokeId = this.rafStamps.latestId), this.pendingCanvasMutations.has(l) || this.pendingCanvasMutations.set(l, []), this.pendingCanvasMutations.get(l).push(p);
    });
    const {
      sampling: n = "all",
      win: s,
      blockClass: r,
      blockSelector: o,
      recordCanvas: c,
      dataURLOptions: d
    } = t;
    this.mutationCb = t.mutationCb, this.mirror = t.mirror, c && n === "all" && this.initCanvasMutationObserver(s, r, o), c && typeof n == "number" && this.initCanvasFPSObserver(n, s, r, o, {
      dataURLOptions: d
    });
  }
  reset() {
    this.pendingCanvasMutations.clear(), this.resetObservers && this.resetObservers();
  }
  freeze() {
    this.frozen = !0;
  }
  unfreeze() {
    this.frozen = !1;
  }
  lock() {
    this.locked = !0;
  }
  unlock() {
    this.locked = !1;
  }
  initCanvasFPSObserver(t, n, s, r, o) {
    const c = Hs(
      n,
      s,
      r,
      !0
    ), d = /* @__PURE__ */ new Map(), l = new Hl();
    l.onmessage = (m) => {
      const { id: f } = m.data;
      if (d.set(f, !1), !("base64" in m.data)) return;
      const { base64: g, type: v, width: b, height: S } = m.data;
      this.mutationCb({
        id: f,
        type: $e["2D"],
        commands: [
          {
            property: "clearRect",
            // wipe canvas
            args: [0, 0, b, S]
          },
          {
            property: "drawImage",
            // draws (semi-transparent) image
            args: [
              {
                rr_type: "ImageBitmap",
                args: [
                  {
                    rr_type: "Blob",
                    data: [{ rr_type: "ArrayBuffer", base64: g }],
                    type: v
                  }
                ]
              },
              0,
              0
            ]
          }
        ]
      });
    };
    const p = 1e3 / t;
    let i = 0, h;
    const u = () => {
      const m = [];
      return n.document.querySelectorAll("canvas").forEach((f) => {
        se(f, s, r, !0) || m.push(f);
      }), m;
    }, a = (m) => {
      if (i && m - i < p) {
        h = requestAnimationFrame(a);
        return;
      }
      i = m, u().forEach(async (f) => {
        var g;
        const v = this.mirror.getId(f);
        if (d.get(v) || f.width === 0 || f.height === 0) return;
        if (d.set(v, !0), ["webgl", "webgl2"].includes(f.__context)) {
          const S = f.getContext(f.__context);
          ((g = S?.getContextAttributes()) == null ? void 0 : g.preserveDrawingBuffer) === !1 && S.clear(S.COLOR_BUFFER_BIT);
        }
        const b = await createImageBitmap(f);
        l.postMessage(
          {
            id: v,
            bitmap: b,
            width: f.width,
            height: f.height,
            dataURLOptions: o.dataURLOptions
          },
          [b]
        );
      }), h = requestAnimationFrame(a);
    };
    h = requestAnimationFrame(a), this.resetObservers = () => {
      c(), cancelAnimationFrame(h);
    };
  }
  initCanvasMutationObserver(t, n, s) {
    this.startRAFTimestamping(), this.startPendingCanvasMutationFlusher();
    const r = Hs(
      t,
      n,
      s,
      !1
    ), o = Wl(
      this.processMutation.bind(this),
      t,
      n,
      s
    ), c = ql(
      this.processMutation.bind(this),
      t,
      n,
      s
    );
    this.resetObservers = () => {
      r(), o(), c();
    };
  }
  startPendingCanvasMutationFlusher() {
    requestAnimationFrame(() => this.flushPendingCanvasMutations());
  }
  startRAFTimestamping() {
    const t = (n) => {
      this.rafStamps.latestId = n, requestAnimationFrame(t);
    };
    requestAnimationFrame(t);
  }
  flushPendingCanvasMutations() {
    this.pendingCanvasMutations.forEach(
      (t, n) => {
        const s = this.mirror.getId(n);
        this.flushPendingCanvasMutationFor(n, s);
      }
    ), requestAnimationFrame(() => this.flushPendingCanvasMutations());
  }
  flushPendingCanvasMutationFor(t, n) {
    if (this.frozen || this.locked)
      return;
    const s = this.pendingCanvasMutations.get(t);
    if (!s || n === -1) return;
    const r = s.map((c) => {
      const { type: d, ...l } = c;
      return l;
    }), { type: o } = s[0];
    this.mutationCb({ id: n, type: o, commands: r }), this.pendingCanvasMutations.delete(t);
  }
}
class Vl {
  constructor(t) {
    A(this, "trackedLinkElements", /* @__PURE__ */ new WeakSet()), A(this, "mutationCb"), A(this, "adoptedStyleSheetCb"), A(this, "styleMirror", new yl()), this.mutationCb = t.mutationCb, this.adoptedStyleSheetCb = t.adoptedStyleSheetCb;
  }
  attachLinkElement(t, n) {
    "_cssText" in n.attributes && this.mutationCb({
      adds: [],
      removes: [],
      texts: [],
      attributes: [
        {
          id: n.id,
          attributes: n.attributes
        }
      ]
    }), this.trackLinkElement(t);
  }
  trackLinkElement(t) {
    this.trackedLinkElements.has(t) || (this.trackedLinkElements.add(t), this.trackStylesheetInLinkElement(t));
  }
  adoptStyleSheets(t, n) {
    if (t.length === 0) return;
    const s = {
      id: n,
      styleIds: []
    }, r = [];
    for (const o of t) {
      let c;
      this.styleMirror.has(o) ? c = this.styleMirror.getId(o) : (c = this.styleMirror.add(o), r.push({
        styleId: c,
        rules: Array.from(o.rules || CSSRule, (d, l) => ({
          rule: yi(d, o.href),
          index: l
        }))
      })), s.styleIds.push(c);
    }
    r.length > 0 && (s.styles = r), this.adoptedStyleSheetCb(s);
  }
  reset() {
    this.styleMirror.reset(), this.trackedLinkElements = /* @__PURE__ */ new WeakSet();
  }
  // TODO: take snapshot on stylesheet reload by applying event listener
  trackStylesheetInLinkElement(t) {
  }
}
class Jl {
  constructor() {
    A(this, "nodeMap", /* @__PURE__ */ new WeakMap()), A(this, "active", !1);
  }
  inOtherBuffer(t, n) {
    const s = this.nodeMap.get(t);
    return s && Array.from(s).some((r) => r !== n);
  }
  add(t, n) {
    this.active || (this.active = !0, requestAnimationFrame(() => {
      this.nodeMap = /* @__PURE__ */ new WeakMap(), this.active = !1;
    })), this.nodeMap.set(t, (this.nodeMap.get(t) || /* @__PURE__ */ new Set()).add(n));
  }
  destroy() {
  }
}
let Y, lt, Br, gt = !1;
try {
  if (Array.from([1], (e) => e * 2)[0] !== 2) {
    const e = document.createElement("iframe");
    document.body.appendChild(e), Array.from = ((On = e.contentWindow) == null ? void 0 : On.Array.from) || Array.from, document.body.removeChild(e);
  }
} catch (e) {
  console.debug("Unable to override Array.from", e);
}
const de = Xo();
function ge(e = {}) {
  const {
    emit: t,
    checkoutEveryNms: n,
    checkoutEveryNth: s,
    blockClass: r = "rr-block",
    blockSelector: o = null,
    ignoreClass: c = "rr-ignore",
    ignoreSelector: d = null,
    maskTextClass: l = "rr-mask",
    maskTextSelector: p = null,
    inlineStylesheet: i = !0,
    maskAllInputs: h,
    maskInputOptions: u,
    slimDOMOptions: a,
    maskInputFn: m,
    maskTextFn: f,
    hooks: g,
    packFn: v,
    sampling: b = {},
    dataURLOptions: S = {},
    mousemoveWait: x,
    recordDOM: w = !0,
    recordCanvas: y = !1,
    recordCrossOriginIframes: C = !1,
    recordAfter: E = e.recordAfter === "DOMContentLoaded" ? e.recordAfter : "load",
    userTriggeredOnInput: I = !1,
    collectFonts: O = !1,
    inlineImages: L = !1,
    plugins: N,
    keepIframeSrcFn: R = () => !1,
    ignoreCSSAttributes: oe = /* @__PURE__ */ new Set([]),
    errorHandler: te
  } = e;
  Cl(te);
  const z = C ? window.parent === window : !0;
  let k = !1;
  if (!z)
    try {
      window.parent.document && (k = !1);
    } catch {
      k = !0;
    }
  if (z && !t)
    throw new Error("emit function is required");
  if (!z && !k)
    return () => {
    };
  x !== void 0 && b.mousemove === void 0 && (b.mousemove = x), de.reset();
  const T = h === !0 ? {
    color: !0,
    date: !0,
    "datetime-local": !0,
    email: !0,
    month: !0,
    number: !0,
    range: !0,
    search: !0,
    tel: !0,
    text: !0,
    time: !0,
    url: !0,
    week: !0,
    textarea: !0,
    select: !0,
    password: !0
  } : u !== void 0 ? u : { password: !0 }, W = Ei(a);
  gl();
  let P, U = 0;
  const X = (_) => {
    for (const Q of N || [])
      Q.eventProcessor && (_ = Q.eventProcessor(_));
    return v && // Disable packing events which will be emitted to parent frames.
    !k && (_ = v(_)), _;
  };
  Y = (_, Q) => {
    var j;
    const J = _;
    if (J.timestamp = je(), (j = Me[0]) != null && j.isFrozen() && J.type !== B.FullSnapshot && !(J.type === B.IncrementalSnapshot && J.data.source === $.Mutation) && Me.forEach((le) => le.unfreeze()), z)
      t?.(X(J), Q);
    else if (k) {
      const le = {
        type: "rrweb",
        event: X(J),
        origin: window.location.origin,
        isCheckout: Q
      };
      window.parent.postMessage(le, "*");
    }
    if (J.type === B.FullSnapshot)
      P = J, U = 0;
    else if (J.type === B.IncrementalSnapshot) {
      if (J.data.source === $.Mutation && J.data.isAttachIframe)
        return;
      U++;
      const le = s && U >= s, q = n && J.timestamp - P.timestamp > n;
      (le || q) && lt(!0);
    }
  };
  const M = (_) => {
    Y({
      type: B.IncrementalSnapshot,
      data: {
        source: $.Mutation,
        ..._
      }
    });
  }, ae = (_) => Y({
    type: B.IncrementalSnapshot,
    data: {
      source: $.Scroll,
      ..._
    }
  }), K = (_) => Y({
    type: B.IncrementalSnapshot,
    data: {
      source: $.CanvasMutation,
      ..._
    }
  }), Ee = (_) => Y({
    type: B.IncrementalSnapshot,
    data: {
      source: $.AdoptedStyleSheet,
      ..._
    }
  }), re = new Vl({
    mutationCb: M,
    adoptedStyleSheetCb: Ee
  }), he = new Ul({
    mirror: de,
    mutationCb: M,
    stylesheetManager: re,
    recordCrossOriginIframes: C,
    wrappedEmit: Y
  });
  for (const _ of N || [])
    _.getMirror && _.getMirror({
      nodeMirror: de,
      crossOriginIframeMirror: he.crossOriginIframeMirror,
      crossOriginIframeStyleMirror: he.crossOriginIframeStyleMirror
    });
  const Oe = new Jl();
  Br = new Gl({
    recordCanvas: y,
    mutationCb: K,
    win: window,
    blockClass: r,
    blockSelector: o,
    mirror: de,
    sampling: b.canvas,
    dataURLOptions: S
  });
  const Se = new $l({
    mutationCb: M,
    scrollCb: ae,
    bypassOptions: {
      blockClass: r,
      blockSelector: o,
      maskTextClass: l,
      maskTextSelector: p,
      inlineStylesheet: i,
      maskInputOptions: T,
      dataURLOptions: S,
      maskTextFn: f,
      maskInputFn: m,
      recordCanvas: y,
      inlineImages: L,
      sampling: b,
      slimDOMOptions: W,
      iframeManager: he,
      stylesheetManager: re,
      canvasManager: Br,
      keepIframeSrcFn: R,
      processedNodeManager: Oe
    },
    mirror: de
  });
  lt = (_ = !1) => {
    if (!w)
      return;
    Y(
      {
        type: B.Meta,
        data: {
          href: window.location.href,
          width: Hi(),
          height: qi()
        }
      },
      _
    ), re.reset(), Se.init(), Me.forEach((j) => j.lock());
    const Q = xa(document, {
      mirror: de,
      blockClass: r,
      blockSelector: o,
      maskTextClass: l,
      maskTextSelector: p,
      inlineStylesheet: i,
      maskAllInputs: T,
      maskTextFn: f,
      maskInputFn: m,
      slimDOM: W,
      dataURLOptions: S,
      recordCanvas: y,
      inlineImages: L,
      onSerialize: (j) => {
        Ji(j, de) && he.addIframe(j), Yi(j, de) && re.trackLinkElement(j), Gr(j) && Se.addShadowRoot(D.shadowRoot(j), document);
      },
      onIframeLoad: (j, J) => {
        he.attachIframe(j, J), Se.observeAttachShadow(j);
      },
      onStylesheetLoad: (j, J) => {
        re.attachLinkElement(j, J);
      },
      keepIframeSrcFn: R
    });
    if (!Q)
      return console.warn("Failed to snapshot the document");
    Y(
      {
        type: B.FullSnapshot,
        data: {
          node: Q,
          initialOffset: ji(window)
        }
      },
      _
    ), Me.forEach((j) => j.unlock()), document.adoptedStyleSheets && document.adoptedStyleSheets.length > 0 && re.adoptStyleSheets(
      document.adoptedStyleSheets,
      de.getId(document)
    );
  };
  try {
    const _ = [], Q = (J) => {
      var le;
      return F(Dl)(
        {
          mutationCb: M,
          mousemoveCb: (q, _t) => Y({
            type: B.IncrementalSnapshot,
            data: {
              source: _t,
              positions: q
            }
          }),
          mouseInteractionCb: (q) => Y({
            type: B.IncrementalSnapshot,
            data: {
              source: $.MouseInteraction,
              ...q
            }
          }),
          scrollCb: ae,
          viewportResizeCb: (q) => Y({
            type: B.IncrementalSnapshot,
            data: {
              source: $.ViewportResize,
              ...q
            }
          }),
          inputCb: (q) => Y({
            type: B.IncrementalSnapshot,
            data: {
              source: $.Input,
              ...q
            }
          }),
          mediaInteractionCb: (q) => Y({
            type: B.IncrementalSnapshot,
            data: {
              source: $.MediaInteraction,
              ...q
            }
          }),
          styleSheetRuleCb: (q) => Y({
            type: B.IncrementalSnapshot,
            data: {
              source: $.StyleSheetRule,
              ...q
            }
          }),
          styleDeclarationCb: (q) => Y({
            type: B.IncrementalSnapshot,
            data: {
              source: $.StyleDeclaration,
              ...q
            }
          }),
          canvasMutationCb: K,
          fontCb: (q) => Y({
            type: B.IncrementalSnapshot,
            data: {
              source: $.Font,
              ...q
            }
          }),
          selectionCb: (q) => {
            Y({
              type: B.IncrementalSnapshot,
              data: {
                source: $.Selection,
                ...q
              }
            });
          },
          customElementCb: (q) => {
            Y({
              type: B.IncrementalSnapshot,
              data: {
                source: $.CustomElement,
                ...q
              }
            });
          },
          blockClass: r,
          ignoreClass: c,
          ignoreSelector: d,
          maskTextClass: l,
          maskTextSelector: p,
          maskInputOptions: T,
          inlineStylesheet: i,
          sampling: b,
          recordDOM: w,
          recordCanvas: y,
          inlineImages: L,
          userTriggeredOnInput: I,
          collectFonts: O,
          doc: J,
          maskInputFn: m,
          maskTextFn: f,
          keepIframeSrcFn: R,
          blockSelector: o,
          slimDOMOptions: W,
          dataURLOptions: S,
          mirror: de,
          iframeManager: he,
          stylesheetManager: re,
          shadowDomManager: Se,
          processedNodeManager: Oe,
          canvasManager: Br,
          ignoreCSSAttributes: oe,
          plugins: ((le = N?.filter((q) => q.observer)) == null ? void 0 : le.map((q) => ({
            observer: q.observer,
            options: q.options,
            callback: (_t) => Y({
              type: B.Plugin,
              data: {
                plugin: q.name,
                payload: _t
              }
            })
          }))) || []
        },
        g
      );
    };
    he.addLoadListener((J) => {
      try {
        _.push(Q(J.contentDocument));
      } catch (le) {
        console.warn(le);
      }
    });
    const j = () => {
      lt(), _.push(Q(document)), gt = !0;
    };
    return ["interactive", "complete"].includes(document.readyState) ? j() : (_.push(
      ne("DOMContentLoaded", () => {
        Y({
          type: B.DomContentLoaded,
          data: {}
        }), E === "DOMContentLoaded" && j();
      })
    ), _.push(
      ne(
        "load",
        () => {
          Y({
            type: B.Load,
            data: {}
          }), E === "load" && j();
        },
        window
      )
    )), () => {
      _.forEach((J) => {
        try {
          J();
        } catch (le) {
          String(le).toLowerCase().includes("cross-origin") || console.warn(le);
        }
      }), Oe.destroy(), gt = !1, xl();
    };
  } catch (_) {
    console.warn(_);
  }
}
ge.addCustomEvent = (e, t) => {
  if (!gt)
    throw new Error("please add custom event after start recording");
  Y({
    type: B.Custom,
    data: {
      tag: e,
      payload: t
    }
  });
};
ge.freezePage = () => {
  Me.forEach((e) => e.freeze());
};
ge.takeFullSnapshot = (e) => {
  if (!gt)
    throw new Error("please take full snapshot after start recording");
  lt(e);
};
ge.mirror = de;
var Js;
(function(e) {
  e[e.NotStarted = 0] = "NotStarted", e[e.Running = 1] = "Running", e[e.Stopped = 2] = "Stopped";
})(Js || (Js = {}));
const { addCustomEvent: zc } = ge, { freezePage: Wc } = ge, { takeFullSnapshot: jc } = ge, Yl = "off";
function Kl(e) {
  const t = {
    "tamp.masking.level": e.maskingLevel,
    "tamp.identity.mode": Yl
  }, n = e.serviceName?.trim(), s = e.environment?.trim(), r = e.version?.trim();
  n && (t["service.name"] = n), s && (t["deployment.environment"] = s), r && (t["service.version"] = r);
  const o = Math.round(e.viewportWidth ?? 0), c = Math.round(e.viewportHeight ?? 0);
  return o > 0 && c > 0 && (t["browser.viewport"] = `${o}x${c}`), t;
}
const Xl = "tamp.console", Ql = "tamp.network";
function Zl(e) {
  return e.replace(/[^/]/g, "*");
}
function Je(e, t, n = !1) {
  try {
    const s = new URL(e, t);
    if (s.protocol !== "http:" && s.protocol !== "https:") return tu(s);
    const r = n ? Zl(s.pathname) : s.pathname;
    return s.origin === t ? r : `${s.origin}${r}`;
  } catch {
    return "(invalid url)";
  }
}
const eu = /^([\w.+-]+\/[\w.+-]+)\s*[;,]/;
function tu(e) {
  if (e.protocol === "data:") {
    const t = eu.exec(e.pathname)?.[1];
    return t ? `data:${t.toLowerCase()}` : "data:";
  }
  return e.origin === "null" ? e.protocol : e.protocol === "blob:" ? `blob:${e.origin}` : e.origin;
}
const ru = ["/ingest/replay", "/ingest/client"];
function nu(e, t, n = []) {
  try {
    const s = new URL(e, t);
    return s.origin === t && ru.some((r) => s.pathname.startsWith(r)) ? !1 : !n.some((r) => {
      try {
        const o = new URL(r, t);
        return s.origin === o.origin && s.pathname.startsWith(o.pathname);
      } catch {
        return !1;
      }
    });
  } catch {
    return !0;
  }
}
function su(e, t) {
  try {
    const n = new URL(e, t);
    return n.origin === t && n.pathname.startsWith("/api/");
  } catch {
    return !1;
  }
}
function Ys(e) {
  return Array.from(e, (t) => t.toString(16).padStart(2, "0")).join("");
}
function iu(e = (t) => crypto.getRandomValues(new Uint8Array(t))) {
  let t = Ys(e(16)), n = Ys(e(8));
  return /^0+$/.test(t) && (t = "0".repeat(31) + "1"), /^0+$/.test(n) && (n = "0".repeat(15) + "1"), { header: `00-${t}-${n}-01`, traceId: t };
}
const ou = /^[\da-f]{2}-([\da-f]{32})-[\da-f]{16}-[\da-f]{2}$/i;
function au(e, t, n) {
  const s = e.fetch, r = n.now ?? (() => performance.now()), o = n.mint ?? (() => iu()), c = async (d, l) => {
    const p = d instanceof Request ? d : new URL(String(d), n.base ?? n.origin), i = new Request(p, l);
    if (!nu(i.url, n.origin, n.unrecorded)) return s(i);
    let h = i.headers.get("traceparent")?.match(ou)?.[1]?.toLowerCase();
    if (!h && su(i.url, n.origin)) {
      const m = o();
      i.headers.set("traceparent", m.header), h = m.traceId;
    }
    const u = { method: i.method.toUpperCase(), url: Je(i.url, n.origin, n.maskPaths), traceId: h }, a = r();
    try {
      const m = await s(i);
      return Ks(t, { ...u, status: m.status, durationMs: Math.max(0, r() - a) }), m;
    } catch (m) {
      throw Ks(t, { ...u, status: 0, durationMs: Math.max(0, r() - a) }), m;
    }
  };
  return e.fetch = c, () => {
    e.fetch === c && (e.fetch = s);
  };
}
function Ks(e, t) {
  try {
    e(t);
  } catch {
  }
}
const lu = ["log", "info", "warn", "error", "debug"], uu = 200, cu = 500, fu = String.raw`[\w.-]*?(?:password|passwd|secret|token|api[_-]?key|authorization|sess(?:ion)?[_-]?id|sid)`, Xs = /^(?:Basic|Bearer|Digest|Negotiate|NTLM)\s+/i, hu = new RegExp(
  String.raw`(?<![\w.-])(["']?)(${fu})\1(\s*[:=]\s*)(?:"((?:[^"\\]|\\.)*)"|'([^']*)'|((?:Basic|Bearer|Digest|Negotiate|NTLM)\s+)?([^\s,;"'&}\]]+))`,
  "gi"
);
function du(e, t, n, s, r, o, c) {
  const d = `${t}${n}${t}${s}`;
  return r !== void 0 ? `${d}"${r.match(Xs)?.[0] ?? ""}[masked]"` : o !== void 0 ? `${d}'${o.match(Xs)?.[0] ?? ""}[masked]'` : `${d}${c ?? ""}[masked]`;
}
const pu = [
  [/\b(https?:\/\/[^\s?#"']+)\?[^\s#"']*/gi, "$1?[query]"],
  [/\bBearer\s+[^\s"']+/gi, "Bearer [token]"],
  [/\beyJ[\w-]+\.[\w-]+\.[\w-]+/g, "[token]"],
  [/[\w.+-]+@[\w-]+(?:\.[\w-]+)+/g, "[email]"],
  [/\b(?:\d[ -]?){12,18}\d\b/g, "[number]"],
  [/[A-Za-z0-9+/_=-]{32,}/g, "[token]"]
];
function Fe(e) {
  let t = e.replace(hu, du);
  for (const [n, s] of pu) t = t.replace(n, s);
  return t;
}
function Qs(e, t) {
  return e.length > t ? e.slice(0, t - 1) + "…" : e;
}
function mu(e) {
  if (typeof e == "string") return e;
  if (e instanceof Error) return e.message || e.name;
  if (e === void 0) return "undefined";
  if (typeof e == "function") return "[function]";
  try {
    return JSON.stringify(e) ?? String(e);
  } catch {
    return String(e);
  }
}
function gu(e) {
  return Qs(e.map((t) => Qs(Fe(mu(t)), uu)).join(" "), cu);
}
function yu(e, t) {
  const n = /* @__PURE__ */ new Map();
  let s = !1;
  for (const r of lu) {
    const o = e[r];
    typeof o == "function" && (n.set(r, o), e[r] = (...c) => {
      if (!s) {
        s = !0;
        try {
          t(r, gu(c));
        } catch {
        } finally {
          s = !1;
        }
      }
      o.apply(e, c);
    });
  }
  return () => {
    for (const [r, o] of n) e[r] = o;
  };
}
const Zs = 'url("data:,")', ei = '"data:,"', wu = /* @__PURE__ */ new Set(["url", "src"]), bu = /* @__PURE__ */ new Set(["image-set", "-webkit-image-set", "image"]), Su = /* @__PURE__ */ new Set(["var", "attr"]);
function Sn(e) {
  return !e.includes("(") && !e.includes("@") ? e : ao(e, !1);
}
function ao(e, t) {
  const n = e.length;
  let s = "", r = 0, o = 0;
  const c = (d, l, p) => {
    s += e.slice(r, d) + p, r = l;
  };
  for (; o < n; ) {
    const d = e[o];
    if (d === '"' || d === "'") {
      const l = Jr(e, o);
      t && c(o, l, ei), o = l;
    } else if (d === "/" && e[o + 1] === "*") {
      const l = e.indexOf("*/", o + 2);
      o = l < 0 ? n : l + 2;
    } else if (d === "@") {
      const [l, p] = yt(e, o + 1);
      if (o = p, wt(l).toLowerCase() === "import") {
        const i = Yr(e, o);
        (e[i] === '"' || e[i] === "'") && (o = Jr(e, i), c(i, o, Zs));
      }
    } else if (Cn(e, o)) {
      const l = o, [p, i] = yt(e, o);
      if (o = i, e[o] !== "(") continue;
      const h = wt(p).toLowerCase(), u = wu.has(h) ? Zs : t && Su.has(h) ? ei : null;
      if (u === null && !bu.has(h)) continue;
      const a = lo(e, o + 1), m = a < 0 ? n : a;
      if (u !== null)
        c(l, m, u);
      else {
        const f = e.slice(o + 1, a < 0 ? n : a - 1);
        c(o + 1, m, ao(f, !0) + (a < 0 ? "" : ")"));
      }
      o = m;
    } else
      o++;
  }
  return r === 0 ? e : s + e.slice(r);
}
function Jr(e, t) {
  return vn(e, t).end;
}
function vn(e, t) {
  const n = e[t];
  let s = "", r = t + 1;
  for (; r < e.length; ) {
    const o = e[r];
    if (o === n) return { end: r + 1, value: s, closed: !0 };
    if (o === `
` || o === "\r" || o === "\f") return { end: r, value: s, closed: !1 };
    if (o !== "\\") {
      s += o, r++;
      continue;
    }
    const c = e[r + 1];
    if (c === void 0)
      r++;
    else if (c === `
` || c === "\f" || c === "\r")
      r += c === "\r" && e[r + 2] === `
` ? 3 : 2;
    else {
      const d = /^[\da-fA-F]{1,6}/.exec(e.slice(r + 1, r + 7));
      if (d) {
        const l = parseInt(d[0], 16);
        s += l === 0 || l > 1114111 || l >= 55296 && l <= 57343 ? "�" : String.fromCodePoint(l), r += 1 + d[0].length, e[r] === "\r" && e[r + 1] === `
` ? r += 2 : uo(e.charCodeAt(r)) && r++;
      } else
        s += c, r += 2;
    }
  }
  return { end: e.length, value: s, closed: !0 };
}
function lo(e, t) {
  let n = 1, s = t;
  for (; s < e.length; ) {
    const r = e[s];
    if (r === '"' || r === "'") {
      s = Jr(e, s);
      continue;
    }
    if (r === "\\") s++;
    else if (r === "(") n++;
    else if (r === ")" && --n === 0) return s + 1;
    s++;
  }
  return -1;
}
function Yr(e, t) {
  let n = t;
  for (; ; ) {
    for (; n < e.length && uo(e.charCodeAt(n)); ) n++;
    if (e[n] !== "/" || e[n + 1] !== "*") return n;
    const s = e.indexOf("*/", n + 2);
    n = s < 0 ? e.length : s + 2;
  }
}
const uo = (e) => e === 32 || e === 9 || e === 10 || e === 12 || e === 13, co = (e) => e >= 65 && e <= 90 || e >= 97 && e <= 122 || e === 95 || e >= 128, vu = (e) => co(e) || e === 45 || e >= 48 && e <= 57, fo = (e, t) => e[t] === "\\" && t + 1 < e.length && e[t + 1] !== `
`;
function Cn(e, t) {
  const n = e.charCodeAt(t);
  return co(n) || n === 45 || fo(e, t);
}
function yt(e, t) {
  let n = t;
  for (; n < e.length; )
    if (vu(e.charCodeAt(n)))
      n++;
    else if (fo(e, n)) {
      const s = /^[\da-fA-F]{1,6}\s?/.exec(e.slice(n + 1, n + 8));
      n += 1 + (s ? s[0].length : 1);
    } else
      break;
  return [e.slice(t, n), n];
}
function wt(e) {
  return e.includes("\\") ? e.replace(/\\([\da-fA-F]{1,6})\s?|\\([\s\S])/g, (t, n, s) => {
    if (n === void 0) return s;
    const r = parseInt(n, 16);
    return r === 0 || r > 1114111 || r >= 55296 && r <= 57343 ? "�" : String.fromCodePoint(r);
  }) : e;
}
const Cu = /* @__PURE__ */ new Set([
  "font",
  "font-family",
  "src",
  "font-feature-settings",
  "font-variation-settings",
  "font-language-override",
  "grid",
  "grid-template",
  "grid-template-areas",
  "animation",
  "animation-name",
  "syntax"
]), xu = /* @__PURE__ */ new Set(["url", "src", "image-set", "-webkit-image-set", "image"]);
function ho(e) {
  return e.startsWith("--") ? !1 : Cu.has(e.toLowerCase().replace(/^-(?:webkit|moz|ms|o)-/, ""));
}
function Ru(e) {
  if (!e.includes('"') && !e.includes("'")) return e;
  const t = e.length;
  let n = "", s = 0, r = 0;
  for (; r < t && (r = Yr(e, r), !(r >= t)); ) {
    const o = e[r];
    if (o === "{" || o === "}" || o === ";") {
      r++;
      continue;
    }
    let c = null, d = r;
    if (Cn(e, r)) {
      const [p, i] = yt(e, r), h = Yr(e, i);
      e[h] === ":" && (c = wt(p), d = h + 1);
    }
    const l = Ou(e, d, c?.startsWith("--") ?? !1);
    if (c !== null && e[l] !== "{" && !ho(c)) {
      const p = e.slice(d, l), i = po(p);
      i !== p && (n += e.slice(s, d) + i, s = l);
    }
    r = l;
  }
  return s === 0 ? e : n + e.slice(s);
}
function Eu(e, t) {
  return ho(e) ? t : po(t);
}
function Ou(e, t, n) {
  let s = 0, r = t;
  for (; r < e.length; ) {
    const o = e[r];
    if (o === '"' || o === "'") {
      r = vn(e, r).end;
      continue;
    }
    if (o === "/" && e[r + 1] === "*") {
      const c = e.indexOf("*/", r + 2);
      r = c < 0 ? e.length : c + 2;
      continue;
    }
    if (o === "\\") {
      r += 2;
      continue;
    }
    if (o === "(" || o === "[" || n && o === "{") s++;
    else if (o === ")" || o === "]" || n && o === "}" && s > 0) s = Math.max(0, s - 1);
    else if (s === 0 && (o === ";" || o === "}" || o === "{")) return r;
    r++;
  }
  return e.length;
}
function po(e) {
  const t = e.length;
  let n = "", s = 0, r = 0;
  for (; r < t; ) {
    const o = e[r];
    if (o === '"' || o === "'") {
      const c = vn(e, r);
      n += e.slice(s, r) + Mu(o, c.value, c.closed), s = c.end, r = c.end;
    } else if (o === "/" && e[r + 1] === "*") {
      const c = e.indexOf("*/", r + 2);
      r = c < 0 ? t : c + 2;
    } else if (Cn(e, r)) {
      const [c, d] = yt(e, r);
      if (r = d, e[r] === "(" && xu.has(wt(c).toLowerCase())) {
        const l = lo(e, r + 1);
        r = l < 0 ? t : l;
      }
    } else
      r++;
  }
  return s === 0 ? e : n + e.slice(s);
}
function Mu(e, t, n) {
  let s = "";
  for (const r of t) s += r === `
` || r === "\r" || r === "\f" ? "\\a " : /\s/.test(r) ? r : "*";
  return e + s + (n ? e : "");
}
const Iu = 15e3, Au = 12e4, ku = 16 * 1024;
function Nu(e) {
  const t = Iu + Math.ceil(Math.max(0, e) * 1e3 / ku);
  return Math.min(Au, t);
}
function xn(e) {
  const t = new AbortController();
  let n = !1;
  const s = globalThis.setTimeout(() => {
    n = !0, t.abort(new DOMException("The upload deadline passed", "TimeoutError"));
  }, Nu(e));
  return {
    signal: t.signal,
    expired: () => n,
    clear: () => globalThis.clearTimeout(s)
  };
}
const Lu = 64 * 1024, mo = 48 * 1024, Tu = Lu - mo, _u = new TextEncoder();
function be(e) {
  return _u.encode(e).length;
}
function Pu(e, t, n, s) {
  const r = JSON.stringify(e).slice(0, -1), o = `${r}${r.length > 1 ? "," : ""}"events":[`, c = [];
  let d = be(o) + be("]}");
  for (const l of t) {
    if (c.length >= n) break;
    const p = JSON.stringify(l) ?? "null", i = d + be(p) + (c.length > 0 ? 1 : 0);
    if (i > s) break;
    c.push(p), d = i;
  }
  return { take: c.length, body: `${o}${c.join(",")}]}`, bytes: d };
}
const Kr = ["inputs", "default", "strict"], Rn = "default", Du = "tamp-mask", Uu = "tamp-ignore", $u = /^(?:tamp|rr)-mask$/, Fu = /^(?:tamp|rr)-block$/, Bu = `.${Du}, .rr-mask`, zu = "img, picture, video, audio, canvas, svg, iframe, object, embed";
function go(e) {
  if (typeof e != "string") return null;
  const t = e.trim().toLowerCase();
  return Kr.includes(t) ? t : null;
}
function Wu(e, t) {
  return Kr.indexOf(e) >= Kr.indexOf(t) ? e : t;
}
function Re(e) {
  return e.replace(/\S/g, "*");
}
function ju(e) {
  try {
    return !!e?.closest?.(Bu);
  } catch {
    return !1;
  }
}
const qu = (e, t) => ju(t) ? Re(e) : Fe(e);
function Hu(e) {
  const t = {
    maskAllInputs: !0,
    maskTextClass: $u,
    blockClass: Fu,
    ignoreClass: Uu,
    ignoreSelector: ".rr-ignore",
    recordCanvas: !1,
    inlineImages: !1,
    collectFonts: !1
  };
  switch (e) {
    case "strict":
      return { ...t, maskTextSelector: "*", maskTextFn: (n) => Re(n), blockSelector: zu };
    case "default":
      return { ...t, maskTextSelector: "*", maskTextFn: qu };
    case "inputs":
      return t;
  }
}
const Gu = /* @__PURE__ */ new Set([
  "title",
  "alt",
  "placeholder",
  "label",
  "aria-label",
  "aria-description",
  "aria-placeholder",
  "aria-roledescription",
  "aria-valuetext"
]), Nt = 2, Lt = 3, Tt = 0, Vu = 8, Ju = 10, Yu = 13, Ku = 15, yo = 2, wo = 3, Xu = 5;
function bo(e, t, n) {
  let s = null;
  for (const [r, o] of Object.entries(e))
    typeof o == "string" && t.has(r.toLowerCase()) && (s ?? (s = { ...e }), s[r] = n(o));
  return s ?? e;
}
function Xr(e, t, n) {
  if (!e || typeof e != "object") return e;
  const s = e.type === yo && e.attributes ? bo(e.attributes, t, n) : e.attributes, r = Array.isArray(e.childNodes) ? e.childNodes.map((o) => Xr(o, t, n)) : e.childNodes;
  return s === e.attributes && r === e.childNodes ? e : { ...e, attributes: s, childNodes: r };
}
function Qu(e) {
  const t = Gu, n = Fe;
  if (e.type === Nt && e.data.node)
    return { ...e, data: { ...e.data, node: Xr(e.data.node, t, n) } };
  if (e.type === Lt && e.data.source === Tt) {
    const s = { ...e.data };
    return Array.isArray(s.adds) && (s.adds = s.adds.map((r) => ({ ...r, node: Xr(r.node, t, n) }))), Array.isArray(s.attributes) && (s.attributes = s.attributes.map(
      (r) => r.attributes ? { ...r, attributes: bo(r.attributes, t, n) } : r
    )), { ...e, data: s };
  }
  return e;
}
const Ye = (e) => typeof e == "number" || typeof e == "boolean" ? e : void 0, ti = (e) => typeof e == "string" ? e : Ye(e), ye = (e) => (t) => typeof t == "string" ? e.test(t) ? t : Re(t) : Ye(t), Zu = (e) => typeof e == "string" ? "" : Ye(e);
function En(e) {
  return Ru(Sn(e));
}
function Qr(e, t) {
  return Eu(e, Sn(t));
}
const ri = (e) => typeof e == "string" ? En(e) : !e || typeof e != "object" || Array.isArray(e) ? Ye(e) : Object.fromEntries(
  Object.entries(e).map(([t, n]) => [
    t,
    typeof n == "string" ? Qr(t, n) : Array.isArray(n) ? [Qr(t, String(n[0] ?? "")), n[1]] : n
  ])
), ni = /^[+-]?(?:\d+(?:\.\d*)?|\.\d+)(?:px|%|\*)?$/i, zr = /^[a-z][\w+./ -]{0,127}$/i, ec = /^(?:true|false|mixed|undefined|page|step|location|date|time|grammar|spelling)$/i, tc = [
  // The page's selectors match on these, so its stylesheets lay the replay out as they laid out the page.
  ["class", ti],
  ["id", ti],
  // Inline style and recorded stylesheet text, URLs neutralized and drawable strings masked.
  ["style", ri],
  ["_cssText", ri],
  // Keywords that change how an element renders: input and list types, link relations, ARIA roles (selectors).
  ["rel", ye(zr)],
  ["type", ye(zr)],
  ["role", ye(zr)],
  // Sizes and table structure.
  ...["width", "height", "colspan", "rowspan", "span", "cols", "rows", "size", "tabindex"].map((e) => [e, ye(ni)]),
  // Text direction and language change layout (bidi, hyphenation, :lang() selectors).
  ["dir", ye(/^(?:ltr|rtl|auto)$/i)],
  ["lang", ye(/^[a-z]{1,8}(?:-[a-z\d]{1,8})*$/i)],
  // Boolean state: what is shown, open, checked or disabled.
  ...["hidden", "disabled", "checked", "selected", "open", "multiple", "readonly"].map((e) => [e, Zu]),
  // ARIA state from a closed vocabulary: menus and tabs are commonly shown and hidden by selectors on these.
  ...["expanded", "hidden", "selected", "checked", "pressed", "current", "disabled", "invalid", "busy", "modal", "readonly", "required"].map(
    (e) => [`aria-${e}`, ye(ec)]
  ),
  // rrweb's replay internals: a blocked element's placeholder size, scroll positions, a dialog's modality.
  ...["rr_width", "rr_height", "rr_scrollLeft", "rr_scrollTop"].map((e) => [e, ye(ni)]),
  ["rr_open_mode", ye(/^(?:modal|non-modal)$/)]
], si = new Map(tc.map(([e, t]) => [e.toLowerCase(), t])), rc = /* @__PURE__ */ new Set([
  "src",
  "srcset",
  "imagesrcset",
  "action",
  "formaction",
  "poster",
  "background",
  "data",
  "cite",
  "ping",
  "longdesc",
  "manifest",
  "codebase",
  "archive",
  "classid",
  "profile",
  "usemap",
  "lowsrc",
  "dynsrc",
  "xlink:href",
  "srcdoc",
  "itemid"
]);
function nc(e) {
  if (typeof e != "string") return;
  const t = e.trim();
  if (t === "") return "";
  try {
    const n = new URL(t);
    return n.origin === "null" ? n.protocol : `${n.origin}/`;
  } catch {
    return;
  }
}
function So(e, t = !1) {
  const n = {};
  for (const [s, r] of Object.entries(e)) {
    const o = s.toLowerCase();
    let c;
    r === null ? c = null : si.has(o) ? c = si.get(o)(r) : o === "href" ? c = t ? void 0 : nc(r) : rc.has(o) || o.startsWith("rr_") || o.startsWith("on") ? c = void 0 : c = typeof r == "string" ? Re(r) : Ye(r), c !== void 0 && (n[s] = c);
  }
  return n;
}
function Zr(e, t) {
  if (!e || typeof e != "object") return e;
  const n = { ...e };
  if (e.type === yo && e.attributes) {
    const s = String(e.tagName ?? "").toLowerCase() === "link";
    s && typeof e.id == "number" && t.links.add(e.id), n.attributes = So(e.attributes, s);
  } else e.type === wo && typeof e.textContent == "string" && (n.textContent = En(e.textContent));
  return Array.isArray(e.childNodes) && (n.childNodes = e.childNodes.map((s) => Zr(s, t))), n;
}
const ut = (e) => typeof e == "string" ? En(e) : e, ii = (e) => e && typeof e == "object" ? { ...e, rule: ut(e.rule) } : e;
function Le(e, t, n) {
  Array.isArray(e[t]) && (e[t] = e[t].map(n));
}
function sc(e, t) {
  if (e.type === Nt && e.data.node)
    return { ...e, data: { ...e.data, node: Zr(e.data.node, t) } };
  if (e.type !== Lt) return e;
  const n = { ...e.data };
  switch (n.source) {
    case Tt:
      Le(n, "adds", (s) => ({ ...s, node: Zr(s.node, t) })), Le(
        n,
        "attributes",
        (s) => s.attributes ? { ...s, attributes: So(s.attributes, t.links.has(s.id)) } : s
      ), Le(n, "texts", (s) => ({ ...s, value: ut(s.value) }));
      break;
    case Vu:
      Le(n, "adds", ii), "replace" in n && (n.replace = ut(n.replace)), "replaceSync" in n && (n.replaceSync = ut(n.replaceSync));
      break;
    case Yu:
      if (n.set && typeof n.set == "object") {
        const s = n.set, r = typeof s.value == "string" ? Qr(String(s.property ?? ""), s.value) : s.value;
        n.set = { ...s, value: r };
      }
      break;
    case Ku:
      Le(n, "styles", (s) => {
        const r = { ...s };
        return Le(r, "rules", ii), r;
      });
      break;
    case Ju:
      typeof n.fontSource == "string" && (n.fontSource = Sn(n.fontSource));
      break;
    default:
      return e;
  }
  return { ...e, data: n };
}
function oi(e) {
  const t = e;
  return t && typeof t == "object" && t.data ? t : null;
}
function ai(e, t) {
  const n = /* @__PURE__ */ new Set(), s = (r, o) => {
    if (!r || typeof r != "object") return r;
    if (r.type === wo && typeof r.id == "number")
      return r.isShadow !== !0 ? (n.delete(r.id), r) : (n.add(r.id), o && typeof r.textContent == "string" && r.textContent ? { ...r, textContent: e(r.textContent) } : r);
    if (!Array.isArray(r.childNodes)) return r;
    const c = r.childNodes.map((d) => s(d, o));
    return c.some((d, l) => d !== r.childNodes[l]) ? { ...r, childNodes: c } : r;
  };
  return (r) => {
    if (r.type === Nt && r.data.node) {
      const d = s(r.data.node, t);
      return d === r.data.node ? r : { ...r, data: { ...r.data, node: d } };
    }
    if (r.type !== Lt || r.data.source !== Tt) return r;
    if (Array.isArray(r.data.removes))
      for (const d of r.data.removes) typeof d?.id == "number" && n.delete(d.id);
    const o = bt(r.data.adds, (d) => {
      const l = s(d?.node, !0);
      return l === d?.node ? d : { ...d, node: l };
    }), c = bt(
      r.data.texts,
      (d) => typeof d?.id == "number" && n.has(d.id) && typeof d.value == "string" && d.value ? { ...d, value: e(d.value) } : d
    );
    return o === r.data.adds && c === r.data.texts ? r : { ...r, data: { ...r.data, adds: o, texts: c } };
  };
}
function bt(e, t) {
  if (!Array.isArray(e)) return e;
  const n = e.map(t);
  return n.some((s, r) => s !== e[r]) ? n : e;
}
function ic() {
  const e = /* @__PURE__ */ new Set(), t = (n) => {
    if (!n || typeof n != "object") return n;
    if (n.type === Xu)
      return typeof n.id == "number" && e.add(n.id), typeof n.textContent == "string" && n.textContent ? { ...n, textContent: Re(n.textContent) } : n;
    if (!Array.isArray(n.childNodes)) return n;
    const s = n.childNodes.map(t);
    return s.some((r, o) => r !== n.childNodes[o]) ? { ...n, childNodes: s } : n;
  };
  return (n) => {
    if (n.type === Nt && n.data.node) {
      const o = t(n.data.node);
      return o === n.data.node ? n : { ...n, data: { ...n.data, node: o } };
    }
    if (n.type !== Lt || n.data.source !== Tt) return n;
    if (Array.isArray(n.data.removes))
      for (const o of n.data.removes) typeof o?.id == "number" && e.delete(o.id);
    const s = bt(n.data.adds, (o) => {
      const c = t(o?.node);
      return c === o?.node ? o : { ...o, node: c };
    }), r = bt(
      n.data.texts,
      (o) => typeof o?.id == "number" && e.has(o.id) && typeof o.value == "string" && o.value ? { ...o, value: Re(o.value) } : o
    );
    return s === n.data.adds && r === n.data.texts ? n : { ...n, data: { ...n.data, adds: s, texts: r } };
  };
}
function oc(e) {
  if (e === "inputs") return (r) => r;
  const t = ic();
  if (e === "default") {
    const r = ai(Fe, !1);
    return (o) => {
      const c = oi(o);
      return c ? r(t(Qu(c))) : o;
    };
  }
  const n = { links: /* @__PURE__ */ new Set() }, s = ai(Re, !0);
  return (r) => {
    const o = oi(r);
    return o ? s(t(sc(o, n))) : r;
  };
}
function ac(e, t) {
  return t === "strict" ? Re(e) : e;
}
async function lc(e, t, n, s = (...r) => fetch(...r)) {
  if (e === "strict") return "strict";
  const r = xn(0);
  try {
    const o = await s(t, { headers: { "X-Tamp-Project-Key": n }, signal: r.signal });
    if (!o.ok) return "strict";
    const c = await o.json(), d = go(c?.minimumMaskingLevel);
    return d ? Wu(e, d) : "strict";
  } catch {
    return "strict";
  } finally {
    r.clear();
  }
}
const uc = "/ingest/replay", cc = 5e3, fc = 24, hc = 1e3, li = 6e4, dc = 3, pc = mo;
function ui(e) {
  return JSON.stringify(e) ?? "null";
}
function mc(e) {
  const t = e?.status ?? 202;
  return t >= 200 && t < 300 ? { kind: "sent" } : t === 403 ? { kind: "refused" } : t === 408 || t === 429 || t >= 500 ? { kind: "retry", afterMs: gc(e) } : { kind: "dropped" };
}
function gc(e) {
  const t = e?.headers?.get("Retry-After")?.trim();
  if (!t) return 0;
  if (/^\d+$/.test(t)) return Number(t) * 1e3;
  const n = Date.parse(t);
  return Number.isNaN(n) ? 0 : Math.max(0, n - Date.now());
}
function yc(e, t = 0) {
  const n = Math.min(li, hc * 2 ** Math.min(e - 1, 30)), s = n / 2 + Math.random() * (n / 2);
  return Math.max(s, Math.min(t, li));
}
const wc = 4;
function bc(e, t) {
  const n = e;
  return n?.type === wc && typeof n.data?.href == "string" ? { ...n, data: { ...n.data, href: Je(n.data.href, location.origin, t) } } : e;
}
function Sc(e, t = {}, n = {}) {
  const s = n.sessionId ?? crypto.randomUUID(), r = n.ingestUrl ?? uc, o = n.policyUrl ?? `${r}/policy`;
  let c = [], d = [], l = !1, p = 0, i = null, h = 0;
  const u = /* @__PURE__ */ new WeakMap();
  let a = 0, m = !1, f = !1, g = {}, v = !1, b = !1, S = null;
  function x(k) {
    return `${JSON.stringify({
      sessionId: s,
      startUrl: Je(location.href, location.origin, v),
      userAgent: navigator.userAgent,
      attributes: g
    }).slice(0, -1)},"events":[${k.join(",")}]}`;
  }
  function w(k) {
    return a + k <= pc;
  }
  async function y(k, T = be(k), W = !0) {
    const P = W && w(T);
    P && (a += T);
    const U = xn(T);
    try {
      const X = await fetch(r, {
        method: "POST",
        headers: { "Content-Type": "application/json", "X-Tamp-Project-Key": e },
        body: k,
        keepalive: P,
        signal: U.signal
      });
      return P ? m = !1 : m && (f = !0), mc(X);
    } catch {
      return U.expired() ? { kind: "retry", afterMs: 0, timedOut: !0 } : (P && (m = !0), { kind: "retry", afterMs: 0 });
    } finally {
      U.clear(), P && (a -= T);
    }
  }
  function C(k) {
    return x(k.map(ui));
  }
  function E() {
    for (c.length > 0 && (d.push(c), c = []); d.length > fc; )
      d.shift(), h += 1;
  }
  function I() {
    i !== null && window.clearTimeout(i), i = null;
  }
  function O(k, T) {
    if (T.kind === "sent")
      return p = 0, !0;
    if (T.kind === "dropped")
      return h += 1, !0;
    if (T.kind === "refused")
      return oe(), !1;
    if (S === null) return !1;
    const W = T.timedOut ? (u.get(k) ?? 0) + 1 : 0;
    return W >= dc ? (u.delete(k), h += 1) : (W > 0 && u.set(k, W), d.unshift(k)), E(), p += 1, i === null && (i = window.setTimeout(() => {
      i = null, L();
    }, yc(p, T.afterMs))), !1;
  }
  async function L() {
    if (E(), !(l || i !== null)) {
      l = !0;
      try {
        for (; d.length > 0 && S !== null && i === null; ) {
          const k = d.shift(), T = C(k);
          if (!O(k, await y(T, be(T), !m && !f))) return;
        }
      } finally {
        l = !1;
      }
    }
  }
  function N() {
    if (S !== null)
      for (E(); d.length > 0; ) {
        const k = d[0], T = k.map(ui);
        let W = be(x([])), P = 0;
        for (; P < T.length; ) {
          const X = W + be(T[P]) + (P > 0 ? 1 : 0);
          if (!w(X)) break;
          W = X, P += 1;
        }
        if (P === 0) return;
        const U = P === k.length ? k : k.slice(0, P);
        if (P === k.length ? d.shift() : d[0] = k.slice(P), y(x(T.slice(0, P)), W).then((X) => O(U, X)).catch(() => {
        }), P < k.length) return;
      }
  }
  function R() {
    E();
    const k = d.flat();
    if (d = [], k.length === 0) return;
    const T = C(k);
    y(T, be(T), !f).catch(() => {
    });
  }
  function oe() {
    S?.(), S = null, c = [], d = [];
  }
  function te(k) {
    g = Kl({
      ...t,
      maskingLevel: k,
      viewportWidth: window.innerWidth,
      viewportHeight: window.innerHeight
    }), v = k === "strict";
    const T = oc(k), W = ge({
      emit(K) {
        c.push(T(bc(K, v)));
      },
      ...Hu(k)
    }), P = [
      au(globalThis, (K) => ge.addCustomEvent(Ql, K), {
        origin: location.origin,
        base: location.href,
        unrecorded: [r, ...n.unrecorded ?? []],
        maskPaths: v
      }),
      yu(
        console,
        (K, Ee) => ge.addCustomEvent(Xl, { level: K, message: ac(Ee, k) })
      )
    ], U = window.setInterval(() => void L(), cc), X = globalThis.document, M = () => N(), ae = () => {
      X?.visibilityState === "hidden" && N();
    };
    window.addEventListener("pagehide", M), X?.addEventListener("visibilitychange", ae), S = () => {
      window.clearInterval(U), I(), window.removeEventListener("pagehide", M), X?.removeEventListener("visibilitychange", ae);
      for (const K of P) K();
      W?.();
    };
  }
  const z = lc(n.maskingLevel ?? Rn, o, e).then((k) => b ? null : (te(k), k));
  return {
    sessionId: s,
    ready: z,
    get droppedChunks() {
      return h;
    },
    stop() {
      b = !0, S?.(), S = null, R();
    }
  };
}
const vc = 5e3, ot = 25, Wr = 100, Cc = 1e3, xc = 8e3, Rc = 2048;
function ci(e, t) {
  return e.length > t ? e.slice(0, t - 1) + "…" : e;
}
function en(e) {
  if (e instanceof Error) return e.message || e.name;
  if (typeof e == "string") return e;
  if (e === void 0) return "undefined";
  try {
    return JSON.stringify(e) ?? String(e);
  } catch {
    return String(e);
  }
}
function Ec(e, t, n) {
  const s = {
    kind: e.kind?.trim() || "script",
    level: e.level === "warn" ? "warn" : "error",
    message: ci(Fe(e.message || "Unknown error"), Cc),
    atUnixMs: n
  };
  e.stack && (s.stack = ci(Fe(e.stack), xc)), e.url && (s.url = Je(e.url, t));
  const r = typeof e.type == "string" ? e.type.trim() : "";
  return r && r.length <= Rc && (s.exceptionType = r), s;
}
function Oc(e, t) {
  const n = e.target;
  if (n && n !== t) {
    const r = typeof n.src == "string" && n.src ? n.src : typeof n.href == "string" && n.href ? n.href : null;
    if (r)
      return { kind: "script", message: `Failed to load ${typeof n.tagName == "string" ? n.tagName.toLowerCase() : "resource"}`, url: r };
  }
  if (e.error === void 0 && !e.message) return null;
  const s = e.error;
  return {
    kind: "script",
    message: s instanceof Error ? en(s) : e.message || en(s),
    stack: s instanceof Error ? s.stack ?? null : null,
    url: e.filename || null
  };
}
function Mc(e) {
  return { kind: "unhandled", message: en(e), stack: e instanceof Error ? e.stack ?? null : null };
}
function Ic(e) {
  const t = e.now ?? (() => Date.now()), n = e.send ?? ((g, v) => globalThis.fetch(g, v));
  let s = [], r = !1, o = 0;
  const c = {};
  e.serviceName && (c.serviceName = e.serviceName), e.serviceVersion && (c.serviceVersion = e.serviceVersion), e.environment && (c.deploymentEnvironment = e.environment);
  function d(g) {
    if (!r) {
      try {
        const v = Ec(g, e.origin, t());
        s.push(v.url && g.url ? { event: v, maskedUrl: Je(g.url, e.origin, !0) } : { event: v });
      } catch {
        return;
      }
      s.length > Wr && (s = s.slice(-Wr)), s.length >= ot && l();
    }
  }
  async function l(g = !1) {
    if (s.length === 0) return;
    const v = e.maskingLevel ? (e.maskingLevel() ?? "strict") === "strict" : !1, b = (O) => v && O.maskedUrl !== void 0 ? { ...O.event, url: O.maskedUrl } : O.event, S = { sessionId: e.sessionId(), userAgent: e.userAgent, ...c }, x = s.slice(0, ot).map(b), w = g ? Pu(S, x, ot, Tu - o) : void 0;
    if (w?.take === 0) return;
    const y = s.slice(0, w?.take ?? ot);
    s = s.slice(y.length);
    const C = w?.body ?? JSON.stringify({ ...S, events: x }), E = w?.bytes ?? be(C), I = xn(E);
    g && (o += E);
    try {
      await n(e.ingestUrl, {
        method: "POST",
        headers: { "Content-Type": "application/json", "X-Tamp-Project-Key": e.projectKey },
        body: C,
        keepalive: g,
        signal: I.signal
      });
    } catch {
      s = y.concat(s).slice(0, Wr);
    } finally {
      I.clear(), g && (o -= E);
    }
  }
  const p = (g) => {
    const v = Oc(g, e.target);
    v && d(v);
  }, i = (g) => d(Mc(g.reason)), h = () => void l(!0), u = () => {
    e.doc?.visibilityState === "hidden" && l(!0);
  };
  e.target.addEventListener("error", p, !0), e.target.addEventListener("unhandledrejection", i), e.target.addEventListener("pagehide", h), e.doc?.addEventListener("visibilitychange", u);
  const a = e.setInterval ?? ((g, v) => globalThis.setInterval(g, v)), m = e.clearInterval ?? ((g) => globalThis.clearInterval(g)), f = a(() => void l(), vc);
  return {
    report: d,
    flush: l,
    pending: () => s.length,
    stop() {
      r || (r = !0, m(f), e.target.removeEventListener("error", p, !0), e.target.removeEventListener("unhandledrejection", i), e.target.removeEventListener("pagehide", h), e.doc?.removeEventListener("visibilitychange", u), l(!0));
    }
  };
}
const Ac = "tamp_session_id", fi = "tamp.observer.session", kc = /^[A-Za-z0-9._-]{8,128}$/;
function Nc(e) {
  return typeof e == "string" && kc.test(e);
}
function Lc(e, t = () => crypto.randomUUID()) {
  try {
    const s = e?.getItem(fi);
    if (Nc(s)) return s;
  } catch {
  }
  const n = t();
  try {
    e?.setItem(fi, n);
  } catch {
  }
  return n;
}
function Tc(e, t) {
  return `${Ac}=${encodeURIComponent(e)}; Path=/; SameSite=Lax${t ? "; Secure" : ""}`;
}
function hi(e, t, n) {
  try {
    e.cookie = Tc(t, n);
  } catch {
  }
}
const jr = Symbol.for("tamp.observer.browser");
function Ce() {
  const e = globalThis;
  return e[jr] ?? (e[jr] = { sessionId: null, recording: null, maskingLevel: null, errors: null, unlisten: null });
}
function _c(e) {
  if (!e || typeof e != "object") return null;
  const t = e, n = typeof t.projectKey == "string" ? t.projectKey.trim() : "";
  if (!n || typeof t.endpoint != "string") return null;
  const s = (r) => typeof r == "string" && r.trim() ? r.trim() : null;
  return {
    projectKey: n,
    endpoint: t.endpoint.trim().replace(/\/+$/, ""),
    serviceName: s(t.serviceName),
    environment: s(t.environment),
    version: s(t.version),
    replay: t.replay !== !1,
    errors: t.errors !== !1,
    // Absent means the default; a value that is present but unknown fails closed rather than open.
    maskingLevel: t.maskingLevel === void 0 || t.maskingLevel === null ? Rn : go(t.maskingLevel) ?? "strict"
  };
}
function Pc() {
  try {
    return globalThis.sessionStorage ?? null;
  } catch {
    return null;
  }
}
function vo(e) {
  const t = Ce();
  if (t.sessionId) return t.sessionId;
  const n = _c(e);
  if (!n) return null;
  const s = Lc(Pc()), r = location.protocol === "https:";
  hi(document, s, r);
  const o = () => {
    document.visibilityState !== "hidden" && hi(document, s, r);
  };
  document.addEventListener("visibilitychange", o), window.addEventListener("focus", o);
  const c = `${n.endpoint}/ingest/replay`, d = `${n.endpoint}/ingest/client`;
  if (t.sessionId = s, t.maskingLevel = n.replay ? null : n.maskingLevel ?? Rn, t.unlisten = () => {
    document.removeEventListener("visibilitychange", o), window.removeEventListener("focus", o);
  }, n.errors && (t.errors = Ic({
    target: window,
    doc: document,
    ingestUrl: d,
    projectKey: n.projectKey,
    sessionId: () => Ce().sessionId,
    origin: location.origin,
    userAgent: navigator.userAgent,
    serviceName: n.serviceName,
    serviceVersion: n.version,
    environment: n.environment,
    maskingLevel: () => Ce().maskingLevel
  })), n.replay) {
    t.recording = Sc(
      n.projectKey,
      { serviceName: n.serviceName, environment: n.environment, version: n.version },
      { sessionId: s, ingestUrl: c, unrecorded: [d], maskingLevel: n.maskingLevel }
    );
    const l = t.recording;
    l.ready.then(
      (p) => {
        p && Ce().recording === l && (Ce().maskingLevel = p);
      },
      () => {
      }
      // Recording failed to start: the level stays unknown, so error paths stay masked.
    );
  }
  return s;
}
function Dc() {
  const e = Ce();
  e.recording?.stop(), e.errors?.stop(), e.unlisten?.(), e.recording = null, e.maskingLevel = null, e.errors = null, e.unlisten = null, e.sessionId = null;
}
function Uc() {
  return Ce().sessionId;
}
function $c(e) {
  !e || typeof e.message != "string" || Ce().errors?.report(e);
}
const Fc = "tamp-observer-config";
function Bc(e) {
  const n = e.getElementById(Fc)?.textContent?.trim();
  if (!n) return null;
  try {
    return JSON.parse(n);
  } catch {
    return null;
  }
}
function Co(e = document) {
  try {
    return vo(Bc(e));
  } catch {
    return null;
  }
}
function qc() {
  Co();
}
function Hc() {
  Co();
}
globalThis.TampObserver = { start: vo, stop: Dc, sessionId: Uc, reportError: $c };
export {
  Fc as CONFIG_ELEMENT_ID,
  Co as autoStart,
  Hc as beforeStart,
  qc as beforeWebStart,
  Bc as readConfig,
  $c as reportError,
  Uc as sessionId,
  vo as start,
  Dc as stop
};
