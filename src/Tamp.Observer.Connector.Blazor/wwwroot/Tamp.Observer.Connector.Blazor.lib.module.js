var mo = Object.defineProperty;
var go = (e, t, r) => t in e ? mo(e, t, { enumerable: !0, configurable: !0, writable: !0, value: r }) : e[t] = r;
var Oe = (e, t, r) => go(e, typeof t != "symbol" ? t + "" : t, r);
var yo = Object.defineProperty, wo = (e, t, r) => t in e ? yo(e, t, { enumerable: !0, configurable: !0, writable: !0, value: r }) : e[t] = r, A = (e, t, r) => wo(e, typeof t != "symbol" ? t + "" : t, r), ws, bo = Object.defineProperty, So = (e, t, r) => t in e ? bo(e, t, { enumerable: !0, configurable: !0, writable: !0, value: r }) : e[t] = r, bs = (e, t, r) => So(e, typeof t != "symbol" ? t + "" : t, r), ee = /* @__PURE__ */ ((e) => (e[e.Document = 0] = "Document", e[e.DocumentType = 1] = "DocumentType", e[e.Element = 2] = "Element", e[e.Text = 3] = "Text", e[e.CDATA = 4] = "CDATA", e[e.Comment = 5] = "Comment", e))(ee || {});
const Ss = {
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
}, vs = {
  Node: ["contains", "getRootNode"],
  ShadowRoot: ["getSelection"],
  Element: [],
  MutationObserver: ["constructor"]
}, et = {}, li = {}, vo = () => !!globalThis.Zone;
function Kr(e) {
  if (et[e])
    return et[e];
  const t = globalThis[e], r = t.prototype, n = e in Ss ? Ss[e] : void 0, s = !!(n && // @ts-expect-error 2345
  n.every(
    (d) => {
      var l, p;
      return !!((p = (l = Object.getOwnPropertyDescriptor(r, d)) == null ? void 0 : l.get) != null && p.toString().includes("[native code]"));
    }
  )), a = e in vs ? vs[e] : void 0, f = !!(a && a.every(
    // @ts-expect-error 2345
    (d) => {
      var l;
      return typeof r[d] == "function" && ((l = r[d]) == null ? void 0 : l.toString().includes("[native code]"));
    }
  ));
  if (s && f && !vo())
    return et[e] = t.prototype, t.prototype;
  try {
    const d = document.createElement("iframe");
    d.style.display = "none", document.body.appendChild(d);
    const l = d.contentWindow;
    if (!l) return t.prototype;
    const p = l[e].prototype;
    if (!p)
      return d.remove(), r;
    const i = navigator.userAgent;
    return i.includes("Safari") && !i.includes("Chrome") ? (d.classList.add("rr-block"), d.setAttribute("__rrwebUntaintedMutationObserver", ""), li[e] = () => d.remove()) : d.remove(), et[e] = p;
  } catch {
    return r;
  }
}
const Lt = {};
function fe(e, t, r) {
  var n, s;
  const a = (n = Lt[e]) == null ? void 0 : n[r];
  if (a) return a.call(t);
  const f = Kr(e), d = (s = Object.getOwnPropertyDescriptor(
    f,
    r
  )) == null ? void 0 : s.get;
  return d ? ((Lt[e] || (Lt[e] = {}))[r] = d, d.call(t)) : t[r];
}
const Tt = {};
function ui(e, t, r) {
  const n = `${e}.${String(r)}`;
  if (Tt[n])
    return Tt[n].bind(
      t
    );
  const a = Kr(e)[r];
  return typeof a != "function" ? t[r] : (Tt[n] = a, a.bind(t));
}
function Co(e) {
  return fe("Node", e, "ownerDocument");
}
function Ro(e) {
  return fe("Node", e, "childNodes");
}
function xo(e) {
  return fe("Node", e, "parentNode");
}
function Eo(e) {
  return fe("Node", e, "parentElement");
}
function Oo(e) {
  return fe("Node", e, "textContent");
}
function Mo(e) {
  return fe("Node", e, "firstChild");
}
function Io(e) {
  return fe("Node", e, "lastChild");
}
function Ao(e) {
  return fe("Node", e, "nextSibling");
}
function ko(e) {
  return fe("Node", e, "previousSibling");
}
function No(e, t) {
  return ui("Node", e, "contains")(t);
}
function Lo(e) {
  return ui("Node", e, "getRootNode")();
}
function To(e) {
  return !e || !("host" in e) ? null : fe("ShadowRoot", e, "host");
}
function _o(e) {
  return e.styleSheets;
}
function Po(e) {
  return !e || !("shadowRoot" in e) ? null : fe("Element", e, "shadowRoot");
}
function Do(e, t) {
  return fe("Element", e, "querySelector")(t);
}
function Uo(e, t) {
  return fe("Element", e, "querySelectorAll")(t);
}
function $o() {
  return [
    Kr("MutationObserver").constructor,
    li.MutationObserver ?? (() => {
    })
  ];
}
let ci = Date.now;
/* @__PURE__ */ /[1-9][0-9]{12}/.test(Date.now().toString()) || (ci = () => (/* @__PURE__ */ new Date()).getTime());
function Fo(e, t, r) {
  try {
    if (!(t in e))
      return () => {
      };
    const n = e[t], s = r(n);
    return typeof s == "function" && (s.prototype = s.prototype || {}, Object.defineProperties(s, {
      __rrweb_original__: {
        enumerable: !1,
        value: n
      }
    })), e[t] = s, () => {
      e[t] = n;
    };
  } catch {
    return () => {
    };
  }
}
const ne = {
  ownerDocument: Co,
  childNodes: Ro,
  parentNode: xo,
  parentElement: Eo,
  textContent: Oo,
  firstChild: Mo,
  lastChild: Io,
  nextSibling: Ao,
  previousSibling: ko,
  contains: No,
  getRootNode: Lo,
  host: To,
  styleSheets: _o,
  shadowRoot: Po,
  querySelector: Do,
  querySelectorAll: Uo,
  nowTimestamp: ci,
  mutationObserverCtor: $o,
  patch: Fo
};
function fi(e) {
  return e.nodeType === e.ELEMENT_NODE;
}
function qe(e) {
  const t = (
    // anchor and textarea elements also have a `host` property
    // but only shadow roots have a `mode` property
    e && "host" in e && "mode" in e && ne.host(e) || null
  );
  return !!(t && "shadowRoot" in t && ne.shadowRoot(t) === e);
}
function je(e) {
  return Object.prototype.toString.call(e) === "[object ShadowRoot]";
}
function Bo(e) {
  return e.includes(" background-clip: text;") && !e.includes(" -webkit-background-clip: text;") && (e = e.replace(
    /\sbackground-clip:\s*text;/g,
    " -webkit-background-clip: text; background-clip: text;"
  )), e;
}
function zo(e) {
  const { cssText: t } = e;
  if (t.split('"').length < 3) return t;
  const r = ["@import", `url(${JSON.stringify(e.href)})`];
  return e.layerName === "" ? r.push("layer") : e.layerName && r.push(`layer(${e.layerName})`), e.supportsText && r.push(`supports(${e.supportsText})`), e.media.length && r.push(e.media.mediaText), r.join(" ") + ";";
}
function zr(e) {
  try {
    const t = e.rules || e.cssRules;
    if (!t)
      return null;
    let r = e.href;
    !r && e.ownerNode && (r = e.ownerNode.baseURI);
    const n = Array.from(
      t,
      (s) => hi(s, r)
    ).join("");
    return Bo(n);
  } catch {
    return null;
  }
}
function hi(e, t) {
  if (qo(e)) {
    let r;
    try {
      r = // for same-origin stylesheets,
      // we can access the imported stylesheet rules directly
      zr(e.styleSheet) || // work around browser issues with the raw string `@import url(...)` statement
      zo(e);
    } catch {
      r = e.cssText;
    }
    return e.styleSheet.href ? mt(r, e.styleSheet.href) : r;
  } else {
    let r = e.cssText;
    return jo(e) && e.selectorText.includes(":") && (r = Wo(r)), t ? mt(r, t) : r;
  }
}
function Wo(e) {
  const t = /(\[(?:[\w-]+)[^\\])(:(?:[\w-]+)\])/gm;
  return e.replace(t, "$1\\$2");
}
function qo(e) {
  return "styleSheet" in e;
}
function jo(e) {
  return "selectorText" in e;
}
class di {
  constructor() {
    bs(this, "idNodeMap", /* @__PURE__ */ new Map()), bs(this, "nodeMetaMap", /* @__PURE__ */ new WeakMap());
  }
  getId(t) {
    var r;
    return t ? ((r = this.getMeta(t)) == null ? void 0 : r.id) ?? -1 : -1;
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
    const r = this.getId(t);
    this.idNodeMap.delete(r), t.childNodes && t.childNodes.forEach(
      (n) => this.removeNodeFromMap(n)
    );
  }
  has(t) {
    return this.idNodeMap.has(t);
  }
  hasNode(t) {
    return this.nodeMetaMap.has(t);
  }
  add(t, r) {
    const n = r.id;
    this.idNodeMap.set(n, t), this.nodeMetaMap.set(t, r);
  }
  replace(t, r) {
    const n = this.getNode(t);
    if (n) {
      const s = this.nodeMetaMap.get(n);
      s && this.nodeMetaMap.set(r, s);
    }
    this.idNodeMap.set(t, r);
  }
  reset() {
    this.idNodeMap = /* @__PURE__ */ new Map(), this.nodeMetaMap = /* @__PURE__ */ new WeakMap();
  }
}
function Ho() {
  return new di();
}
function dt({
  element: e,
  maskInputOptions: t,
  tagName: r,
  type: n,
  value: s,
  maskInputFn: a
}) {
  let f = s || "";
  const d = n && xe(n);
  return (t[r.toLowerCase()] || d && t[d]) && (a ? f = a(f, e) : f = "*".repeat(f.length)), f;
}
function xe(e) {
  return e.toLowerCase();
}
const Cs = "__rrweb_original__";
function Go(e) {
  const t = e.getContext("2d");
  if (!t) return !0;
  const r = 50;
  for (let n = 0; n < e.width; n += r)
    for (let s = 0; s < e.height; s += r) {
      const a = t.getImageData, f = Cs in a ? a[Cs] : a;
      if (new Uint32Array(
        // eslint-disable-next-line @typescript-eslint/no-unsafe-argument, @typescript-eslint/no-unsafe-member-access
        f.call(
          t,
          n,
          s,
          Math.min(r, e.width - n),
          Math.min(r, e.height - s)
        ).data.buffer
      ).some((l) => l !== 0)) return !1;
    }
  return !0;
}
function pt(e) {
  const t = e.type;
  return e.hasAttribute("data-rr-is-password") ? "password" : t ? (
    // eslint-disable-next-line @typescript-eslint/no-unnecessary-type-assertion
    xe(t)
  ) : null;
}
function pi(e, t) {
  let r;
  try {
    r = new URL(e, t ?? window.location.href);
  } catch {
    return null;
  }
  const n = /\.([0-9a-z]+)(?:$)/i, s = r.pathname.match(n);
  return s?.[1] ?? null;
}
function Vo(e) {
  let t = "";
  return e.indexOf("//") > -1 ? t = e.split("/").slice(0, 3).join("/") : t = e.split("/")[0], t = t.split("?")[0], t;
}
const Jo = /url\((?:(')([^']*)'|(")(.*?)"|([^)]*))\)/gm, Yo = /^(?:[a-z+]+:)?\/\//i, Ko = /^www\..*/i, Xo = /^(data:)([^,]*),(.*)/i;
function mt(e, t) {
  return (e || "").replace(
    Jo,
    (r, n, s, a, f, d) => {
      const l = s || f || d, p = n || a || "";
      if (!l)
        return r;
      if (Yo.test(l) || Ko.test(l))
        return `url(${p}${l}${p})`;
      if (Xo.test(l))
        return `url(${p}${l}${p})`;
      if (l[0] === "/")
        return `url(${p}${Vo(t) + l}${p})`;
      const i = l.split("#")[0], h = l.substring(i.length), u = t.split("#")[0].split("/"), o = i.split("/");
      u.pop();
      for (const m of o)
        m !== "." && (m === ".." ? u.pop() : u.push(m));
      return `url(${p}${u.join("/")}${h}${p})`;
    }
  );
}
const mi = "(?:/\\*[^*]*\\*/)|[\\s;]", Qo = new RegExp(`${mi}|\\b(0)px?`, "g"), Zo = new RegExp(mi, "g");
function tt(e, t = !1) {
  return t ? e.replace(Zo, "") : e.replace(Qo, "$1");
}
function ea(e, t, r = !1) {
  const n = Array.from(t.childNodes), s = [];
  let a = 0;
  if (n.length > 1 && e && typeof e == "string") {
    let f = tt(e, r);
    const d = f.length / e.length;
    for (let l = 1; l < n.length; l++)
      if (n[l].textContent && typeof n[l].textContent == "string") {
        const p = tt(
          n[l].textContent,
          r
        ), i = 100;
        let h = 3;
        for (; h < p.length && // keep consuming css identifiers (to get a decent chunk more quickly)
        (p[h].match(/[a-zA-Z0-9]/) || // substring needs to be unique to this section
        p.indexOf(p.substring(0, h), 1) !== -1); h++)
          ;
        for (; h < p.length; h++) {
          let u = p.substring(0, h), o = f.split(u), m = -1;
          if (o.length === 2)
            m = o[0].length;
          else if (o.length > 2 && o[0] === "" && n[l - 1].textContent !== "")
            m = f.indexOf(u, 1);
          else if (o.length === 1) {
            if (u = u.substring(
              0,
              u.length - 1
            ), o = f.split(u), o.length <= 1)
              return s.push(e), s;
            h = i + 1;
          } else h === p.length - 1 && (m = f.indexOf(u));
          if (o.length >= 2 && h > i) {
            const c = n[l - 1].textContent;
            if (c && typeof c == "string") {
              const g = tt(c).length;
              m = f.indexOf(u, g);
            }
            m === -1 && (m = o[0].length);
          }
          if (m !== -1) {
            let c = Math.floor(m / d);
            for (; c > 0 && c < e.length; ) {
              if (a += 1, a > 50 * n.length)
                return s.push(e), s;
              const g = tt(
                e.substring(0, c),
                r
              );
              if (g.length === m) {
                s.push(e.substring(0, c)), e = e.substring(c), f = f.substring(m);
                break;
              } else g.length < m ? c += Math.max(
                1,
                Math.floor((m - g.length) / d)
              ) : c -= Math.max(
                1,
                Math.floor((g.length - m) * d)
              );
            }
            break;
          }
        }
      }
  }
  return s.push(e), s;
}
function ta(e, t) {
  return ea(e, t).join("/* rr_split */");
}
let ra = 1;
const sa = new RegExp("[^a-z0-9-_:]"), gt = -2;
function gi() {
  return ra++;
}
function na(e) {
  if (e instanceof HTMLFormElement)
    return "form";
  const t = xe(e.tagName);
  return sa.test(t) ? "div" : t;
}
let Te, Rs;
const ia = /^[^ \t\n\r\u000c]+/, oa = /^[, \t\n\r\u000c]+/;
function aa(e, t) {
  if (t.trim() === "")
    return t;
  let r = 0;
  function n(a) {
    let f;
    const d = a.exec(t.substring(r));
    return d ? (f = d[0], r += f.length, f) : "";
  }
  const s = [];
  for (; n(oa), !(r >= t.length); ) {
    let a = n(ia);
    if (a.slice(-1) === ",")
      a = $e(e, a.substring(0, a.length - 1)), s.push(a);
    else {
      let f = "";
      a = $e(e, a);
      let d = !1;
      for (; ; ) {
        const l = t.charAt(r);
        if (l === "") {
          s.push((a + f).trim());
          break;
        } else if (d)
          l === ")" && (d = !1);
        else if (l === ",") {
          r += 1, s.push((a + f).trim());
          break;
        } else l === "(" && (d = !0);
        f += l, r += 1;
      }
    }
  }
  return s.join(", ");
}
const xs = /* @__PURE__ */ new WeakMap();
function $e(e, t) {
  return !t || t.trim() === "" ? t : Xr(e, t);
}
function la(e) {
  return !!(e.tagName === "svg" || e.ownerSVGElement);
}
function Xr(e, t) {
  let r = xs.get(e);
  if (r || (r = e.createElement("a"), xs.set(e, r)), !t)
    t = "";
  else if (t.startsWith("blob:") || t.startsWith("data:"))
    return t;
  return r.setAttribute("href", t), r.href;
}
function yi(e, t, r, n) {
  return n && (r === "src" || r === "href" && !(t === "use" && n[0] === "#") || r === "xlink:href" && n[0] !== "#" || r === "background" && ["table", "td", "th"].includes(t) ? $e(e, n) : r === "srcset" ? aa(e, n) : r === "style" ? mt(n, Xr(e)) : t === "object" && r === "data" ? $e(e, n) : n);
}
function wi(e, t, r) {
  return ["video", "audio"].includes(e) && xe(t) === "autoplay";
}
function ua(e, t, r) {
  try {
    if (typeof t == "string") {
      if (e.classList.contains(t))
        return !0;
    } else
      for (let n = e.classList.length; n--; ) {
        const s = e.classList[n];
        if (t.test(s))
          return !0;
      }
    if (r)
      return e.matches(r);
  } catch {
  }
  return !1;
}
function yt(e, t, r) {
  if (!e) return !1;
  if (e.nodeType !== e.ELEMENT_NODE)
    return r ? yt(ne.parentNode(e), t, r) : !1;
  for (let n = e.classList.length; n--; ) {
    const s = e.classList[n];
    if (t.test(s))
      return !0;
  }
  return r ? yt(ne.parentNode(e), t, r) : !1;
}
function bi(e, t, r, n) {
  let s;
  if (fi(e)) {
    if (s = e, !ne.childNodes(s).length)
      return !1;
  } else {
    if (ne.parentElement(e) === null)
      return !1;
    s = ne.parentElement(e);
  }
  try {
    if (typeof t == "string") {
      if (n) {
        if (s.closest(`.${t}`)) return !0;
      } else if (s.classList.contains(t)) return !0;
    } else if (yt(s, t, n)) return !0;
    if (r) {
      if (n) {
        if (s.closest(r)) return !0;
      } else if (s.matches(r)) return !0;
    }
  } catch {
  }
  return !1;
}
function ca(e, t, r) {
  const n = e.contentWindow;
  if (!n)
    return;
  let s = !1, a;
  try {
    a = n.document.readyState;
  } catch {
    return;
  }
  if (a !== "complete") {
    const d = setTimeout(() => {
      s || (t(), s = !0);
    }, r);
    e.addEventListener("load", () => {
      clearTimeout(d), s = !0, t();
    });
    return;
  }
  const f = "about:blank";
  if (n.location.href !== f || e.src === f || e.src === "")
    return setTimeout(t, 0), e.addEventListener("load", t);
  e.addEventListener("load", t);
}
function fa(e, t, r) {
  let n = !1, s;
  try {
    s = e.sheet;
  } catch {
    return;
  }
  if (s) return;
  const a = setTimeout(() => {
    n || (t(), n = !0);
  }, r);
  e.addEventListener("load", () => {
    clearTimeout(a), n = !0, t();
  });
}
function ha(e, t) {
  const {
    doc: r,
    mirror: n,
    blockClass: s,
    blockSelector: a,
    needsMask: f,
    inlineStylesheet: d,
    maskInputOptions: l = {},
    maskTextFn: p,
    maskInputFn: i,
    dataURLOptions: h = {},
    inlineImages: u,
    recordCanvas: o,
    keepIframeSrcFn: m,
    newlyAddedElement: c = !1,
    cssCaptured: g = !1
  } = t, v = da(r, n);
  switch (e.nodeType) {
    case e.DOCUMENT_NODE:
      return e.compatMode !== "CSS1Compat" ? {
        type: ee.Document,
        childNodes: [],
        compatMode: e.compatMode
        // probably "BackCompat"
      } : {
        type: ee.Document,
        childNodes: []
      };
    case e.DOCUMENT_TYPE_NODE:
      return {
        type: ee.DocumentType,
        name: e.name,
        publicId: e.publicId,
        systemId: e.systemId,
        rootId: v
      };
    case e.ELEMENT_NODE:
      return ma(e, {
        doc: r,
        blockClass: s,
        blockSelector: a,
        inlineStylesheet: d,
        maskInputOptions: l,
        maskInputFn: i,
        dataURLOptions: h,
        inlineImages: u,
        recordCanvas: o,
        keepIframeSrcFn: m,
        newlyAddedElement: c,
        rootId: v
      });
    case e.TEXT_NODE:
      return pa(e, {
        doc: r,
        needsMask: f,
        maskTextFn: p,
        rootId: v,
        cssCaptured: g
      });
    case e.CDATA_SECTION_NODE:
      return {
        type: ee.CDATA,
        textContent: "",
        rootId: v
      };
    case e.COMMENT_NODE:
      return {
        type: ee.Comment,
        textContent: ne.textContent(e) || "",
        rootId: v
      };
    default:
      return !1;
  }
}
function da(e, t) {
  if (!t.hasNode(e)) return;
  const r = t.getId(e);
  return r === 1 ? void 0 : r;
}
function pa(e, t) {
  const { needsMask: r, maskTextFn: n, rootId: s, cssCaptured: a } = t, f = ne.parentNode(e), d = f && f.tagName;
  let l = "";
  const p = d === "STYLE" ? !0 : void 0, i = d === "SCRIPT" ? !0 : void 0;
  return i ? l = "SCRIPT_PLACEHOLDER" : a || (l = ne.textContent(e), p && l && (l = mt(l, Xr(t.doc)))), !p && !i && l && r && (l = n ? n(l, ne.parentElement(e)) : l.replace(/[\S]/g, "*")), {
    type: ee.Text,
    textContent: l || "",
    rootId: s
  };
}
function ma(e, t) {
  const {
    doc: r,
    blockClass: n,
    blockSelector: s,
    inlineStylesheet: a,
    maskInputOptions: f = {},
    maskInputFn: d,
    dataURLOptions: l = {},
    inlineImages: p,
    recordCanvas: i,
    keepIframeSrcFn: h,
    newlyAddedElement: u = !1,
    rootId: o
  } = t, m = ua(e, n, s), c = na(e);
  let g = {};
  const v = e.attributes.length;
  for (let S = 0; S < v; S++) {
    const R = e.attributes[S];
    wi(c, R.name, R.value) || (g[R.name] = yi(
      r,
      c,
      xe(R.name),
      R.value
    ));
  }
  if (c === "link" && a) {
    const S = Array.from(r.styleSheets).find((w) => w.href === e.href);
    let R = null;
    S && (R = zr(S)), R && (delete g.rel, delete g.href, g._cssText = R);
  }
  if (c === "style" && e.sheet) {
    let S = zr(
      e.sheet
    );
    S && (e.childNodes.length > 1 && (S = ta(S, e)), g._cssText = S);
  }
  if (["input", "textarea", "select"].includes(c)) {
    const S = e.value, R = e.checked;
    g.type !== "radio" && g.type !== "checkbox" && g.type !== "submit" && g.type !== "button" && S ? g.value = dt({
      element: e,
      type: pt(e),
      tagName: c,
      value: S,
      maskInputOptions: f,
      maskInputFn: d
    }) : R && (g.checked = R);
  }
  if (c === "option" && (e.selected && !f.select ? g.selected = !0 : delete g.selected), c === "dialog" && e.open && (g.rr_open_mode = e.matches("dialog:modal") ? "modal" : "non-modal"), c === "canvas" && i) {
    if (e.__context === "2d")
      Go(e) || (g.rr_dataURL = e.toDataURL(
        l.type,
        l.quality
      ));
    else if (!("__context" in e)) {
      const S = e.toDataURL(
        l.type,
        l.quality
      ), R = r.createElement("canvas");
      R.width = e.width, R.height = e.height;
      const w = R.toDataURL(
        l.type,
        l.quality
      );
      S !== w && (g.rr_dataURL = S);
    }
  }
  if (c === "img" && p) {
    Te || (Te = r.createElement("canvas"), Rs = Te.getContext("2d"));
    const S = e, R = S.currentSrc || S.getAttribute("src") || "<unknown-src>", w = S.crossOrigin, y = () => {
      S.removeEventListener("load", y);
      try {
        Te.width = S.naturalWidth, Te.height = S.naturalHeight, Rs.drawImage(S, 0, 0), g.rr_dataURL = Te.toDataURL(
          l.type,
          l.quality
        );
      } catch (C) {
        if (S.crossOrigin !== "anonymous") {
          S.crossOrigin = "anonymous", S.complete && S.naturalWidth !== 0 ? y() : S.addEventListener("load", y);
          return;
        } else
          console.warn(
            `Cannot inline img src=${R}! Error: ${C}`
          );
      }
      S.crossOrigin === "anonymous" && (w ? g.crossOrigin = w : S.removeAttribute("crossorigin"));
    };
    S.complete && S.naturalWidth !== 0 ? y() : S.addEventListener("load", y);
  }
  if (["audio", "video"].includes(c)) {
    const S = g;
    S.rr_mediaState = e.paused ? "paused" : "played", S.rr_mediaCurrentTime = e.currentTime, S.rr_mediaPlaybackRate = e.playbackRate, S.rr_mediaMuted = e.muted, S.rr_mediaLoop = e.loop, S.rr_mediaVolume = e.volume;
  }
  if (u || (e.scrollLeft && (g.rr_scrollLeft = e.scrollLeft), e.scrollTop && (g.rr_scrollTop = e.scrollTop)), m) {
    const { width: S, height: R } = e.getBoundingClientRect();
    g = {
      class: g.class,
      rr_width: `${S}px`,
      rr_height: `${R}px`
    };
  }
  c === "iframe" && !h(g.src) && (e.contentDocument || (g.rr_src = g.src), delete g.src);
  let b;
  try {
    customElements.get(c) && (b = !0);
  } catch {
  }
  return {
    type: ee.Element,
    tagName: c,
    attributes: g,
    childNodes: [],
    isSVG: la(e) || void 0,
    needBlock: m,
    rootId: o,
    isCustom: b
  };
}
function H(e) {
  return e == null ? "" : e.toLowerCase();
}
function Si(e) {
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
function ga(e, t) {
  if (t.comment && e.type === ee.Comment)
    return !0;
  if (e.type === ee.Element) {
    if (t.script && // script tag
    (e.tagName === "script" || // (module)preload link
    e.tagName === "link" && (e.attributes.rel === "preload" && e.attributes.as === "script" || e.attributes.rel === "modulepreload") || // prefetch link
    e.tagName === "link" && e.attributes.rel === "prefetch" && typeof e.attributes.href == "string" && pi(e.attributes.href) === "js"))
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
function Fe(e, t) {
  const {
    doc: r,
    mirror: n,
    blockClass: s,
    blockSelector: a,
    maskTextClass: f,
    maskTextSelector: d,
    skipChild: l = !1,
    inlineStylesheet: p = !0,
    maskInputOptions: i = {},
    maskTextFn: h,
    maskInputFn: u,
    slimDOMOptions: o,
    dataURLOptions: m = {},
    inlineImages: c = !1,
    recordCanvas: g = !1,
    onSerialize: v,
    onIframeLoad: b,
    iframeLoadTimeout: S = 5e3,
    onStylesheetLoad: R,
    stylesheetLoadTimeout: w = 5e3,
    keepIframeSrcFn: y = () => !1,
    newlyAddedElement: C = !1,
    cssCaptured: E = !1
  } = t;
  let { needsMask: I } = t, { preserveWhiteSpace: O = !0 } = t;
  I || (I = bi(
    e,
    f,
    d,
    I === void 0
  ));
  const T = ha(e, {
    doc: r,
    mirror: n,
    blockClass: s,
    blockSelector: a,
    needsMask: I,
    inlineStylesheet: p,
    maskInputOptions: i,
    maskTextFn: h,
    maskInputFn: u,
    dataURLOptions: m,
    inlineImages: c,
    recordCanvas: g,
    keepIframeSrcFn: y,
    newlyAddedElement: C,
    cssCaptured: E
  });
  if (!T)
    return console.warn(e, "not serialized"), null;
  let N;
  n.hasNode(e) ? N = n.getId(e) : ga(T, o) || !O && T.type === ee.Text && !T.textContent.replace(/^\s+|\s+$/gm, "").length ? N = gt : N = gi();
  const x = Object.assign(T, { id: N });
  if (n.add(e, x), N === gt)
    return null;
  v && v(e);
  let ae = !l;
  if (x.type === ee.Element) {
    ae = ae && !x.needBlock, delete x.needBlock;
    const F = ne.shadowRoot(e);
    F && je(F) && (x.isShadowHost = !0);
  }
  if ((x.type === ee.Document || x.type === ee.Element) && ae) {
    o.headWhitespace && x.type === ee.Element && x.tagName === "head" && (O = !1);
    const F = {
      doc: r,
      mirror: n,
      blockClass: s,
      blockSelector: a,
      needsMask: I,
      maskTextClass: f,
      maskTextSelector: d,
      skipChild: l,
      inlineStylesheet: p,
      maskInputOptions: i,
      maskTextFn: h,
      maskInputFn: u,
      slimDOMOptions: o,
      dataURLOptions: m,
      inlineImages: c,
      recordCanvas: g,
      preserveWhiteSpace: O,
      onSerialize: v,
      onIframeLoad: b,
      iframeLoadTimeout: S,
      onStylesheetLoad: R,
      stylesheetLoadTimeout: w,
      keepIframeSrcFn: y,
      cssCaptured: !1
    };
    if (!(x.type === ee.Element && x.tagName === "textarea" && x.attributes.value !== void 0)) {
      x.type === ee.Element && x.attributes._cssText !== void 0 && typeof x.attributes._cssText == "string" && (F.cssCaptured = !0);
      for (const J of Array.from(ne.childNodes(e))) {
        const te = Fe(J, F);
        te && x.childNodes.push(te);
      }
    }
    let B = null;
    if (fi(e) && (B = ne.shadowRoot(e)))
      for (const J of Array.from(ne.childNodes(B))) {
        const te = Fe(J, F);
        te && (je(B) && (te.isShadow = !0), x.childNodes.push(te));
      }
  }
  const se = ne.parentNode(e);
  return se && qe(se) && je(se) && (x.isShadow = !0), x.type === ee.Element && x.tagName === "iframe" && ca(
    e,
    () => {
      const F = e.contentDocument;
      if (F && b) {
        const B = Fe(F, {
          doc: F,
          mirror: n,
          blockClass: s,
          blockSelector: a,
          needsMask: I,
          maskTextClass: f,
          maskTextSelector: d,
          skipChild: !1,
          inlineStylesheet: p,
          maskInputOptions: i,
          maskTextFn: h,
          maskInputFn: u,
          slimDOMOptions: o,
          dataURLOptions: m,
          inlineImages: c,
          recordCanvas: g,
          preserveWhiteSpace: O,
          onSerialize: v,
          onIframeLoad: b,
          iframeLoadTimeout: S,
          onStylesheetLoad: R,
          stylesheetLoadTimeout: w,
          keepIframeSrcFn: y
        });
        B && b(
          e,
          B
        );
      }
    },
    S
  ), x.type === ee.Element && x.tagName === "link" && typeof x.attributes.rel == "string" && (x.attributes.rel === "stylesheet" || x.attributes.rel === "preload" && typeof x.attributes.href == "string" && pi(x.attributes.href) === "css") && fa(
    e,
    () => {
      if (R) {
        const F = Fe(e, {
          doc: r,
          mirror: n,
          blockClass: s,
          blockSelector: a,
          needsMask: I,
          maskTextClass: f,
          maskTextSelector: d,
          skipChild: !1,
          inlineStylesheet: p,
          maskInputOptions: i,
          maskTextFn: h,
          maskInputFn: u,
          slimDOMOptions: o,
          dataURLOptions: m,
          inlineImages: c,
          recordCanvas: g,
          preserveWhiteSpace: O,
          onSerialize: v,
          onIframeLoad: b,
          iframeLoadTimeout: S,
          onStylesheetLoad: R,
          stylesheetLoadTimeout: w,
          keepIframeSrcFn: y
        });
        F && R(
          e,
          F
        );
      }
    },
    w
  ), x;
}
function ya(e, t) {
  const {
    mirror: r = new di(),
    blockClass: n = "rr-block",
    blockSelector: s = null,
    maskTextClass: a = "rr-mask",
    maskTextSelector: f = null,
    inlineStylesheet: d = !0,
    inlineImages: l = !1,
    recordCanvas: p = !1,
    maskAllInputs: i = !1,
    maskTextFn: h,
    maskInputFn: u,
    slimDOM: o = !1,
    dataURLOptions: m,
    preserveWhiteSpace: c,
    onSerialize: g,
    onIframeLoad: v,
    iframeLoadTimeout: b,
    onStylesheetLoad: S,
    stylesheetLoadTimeout: R,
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
  } : i, C = Si(o);
  return Fe(e, {
    doc: e,
    mirror: r,
    blockClass: n,
    blockSelector: s,
    maskTextClass: a,
    maskTextSelector: f,
    skipChild: !1,
    inlineStylesheet: d,
    maskInputOptions: y,
    maskTextFn: h,
    maskInputFn: u,
    slimDOMOptions: C,
    dataURLOptions: m,
    inlineImages: l,
    recordCanvas: p,
    preserveWhiteSpace: c,
    onSerialize: g,
    onIframeLoad: v,
    iframeLoadTimeout: b,
    onStylesheetLoad: S,
    stylesheetLoadTimeout: R,
    keepIframeSrcFn: w,
    newlyAddedElement: !1
  });
}
function wa(e) {
  return e && e.__esModule && Object.prototype.hasOwnProperty.call(e, "default") ? e.default : e;
}
function ba(e) {
  if (e.__esModule) return e;
  var t = e.default;
  if (typeof t == "function") {
    var r = function n() {
      return this instanceof n ? Reflect.construct(t, arguments, this.constructor) : t.apply(this, arguments);
    };
    r.prototype = t.prototype;
  } else r = {};
  return Object.defineProperty(r, "__esModule", { value: !0 }), Object.keys(e).forEach(function(n) {
    var s = Object.getOwnPropertyDescriptor(e, n);
    Object.defineProperty(r, n, s.get ? s : {
      enumerable: !0,
      get: function() {
        return e[n];
      }
    });
  }), r;
}
var rt = { exports: {} }, Es;
function Sa() {
  if (Es) return rt.exports;
  Es = 1;
  var e = String, t = function() {
    return { isColorSupported: !1, reset: e, bold: e, dim: e, italic: e, underline: e, inverse: e, hidden: e, strikethrough: e, black: e, red: e, green: e, yellow: e, blue: e, magenta: e, cyan: e, white: e, gray: e, bgBlack: e, bgRed: e, bgGreen: e, bgYellow: e, bgBlue: e, bgMagenta: e, bgCyan: e, bgWhite: e };
  };
  return rt.exports = t(), rt.exports.createColors = t, rt.exports;
}
const va = {}, Ca = /* @__PURE__ */ Object.freeze(/* @__PURE__ */ Object.defineProperty({
  __proto__: null,
  default: va
}, Symbol.toStringTag, { value: "Module" })), ge = /* @__PURE__ */ ba(Ca);
var _t, Os;
function Qr() {
  if (Os) return _t;
  Os = 1;
  let e = /* @__PURE__ */ Sa(), t = ge;
  class r extends Error {
    constructor(s, a, f, d, l, p) {
      super(s), this.name = "CssSyntaxError", this.reason = s, l && (this.file = l), d && (this.source = d), p && (this.plugin = p), typeof a < "u" && typeof f < "u" && (typeof a == "number" ? (this.line = a, this.column = f) : (this.line = a.line, this.column = a.column, this.endLine = f.line, this.endColumn = f.column)), this.setMessage(), Error.captureStackTrace && Error.captureStackTrace(this, r);
    }
    setMessage() {
      this.message = this.plugin ? this.plugin + ": " : "", this.message += this.file ? this.file : "<css input>", typeof this.line < "u" && (this.message += ":" + this.line + ":" + this.column), this.message += ": " + this.reason;
    }
    showSourceCode(s) {
      if (!this.source) return "";
      let a = this.source;
      s == null && (s = e.isColorSupported), t && s && (a = t(a));
      let f = a.split(/\r?\n/), d = Math.max(this.line - 3, 0), l = Math.min(this.line + 2, f.length), p = String(l).length, i, h;
      if (s) {
        let { bold: u, gray: o, red: m } = e.createColors(!0);
        i = (c) => u(m(c)), h = (c) => o(c);
      } else
        i = h = (u) => u;
      return f.slice(d, l).map((u, o) => {
        let m = d + 1 + o, c = " " + (" " + m).slice(-p) + " | ";
        if (m === this.line) {
          let g = h(c.replace(/\d/g, " ")) + u.slice(0, this.column - 1).replace(/[^\t]/g, " ");
          return i(">") + h(c) + u + `
 ` + g + i("^");
        }
        return " " + h(c) + u;
      }).join(`
`);
    }
    toString() {
      let s = this.showSourceCode();
      return s && (s = `

` + s + `
`), this.name + ": " + this.message + s;
    }
  }
  return _t = r, r.default = r, _t;
}
var st = {}, Ms;
function Zr() {
  return Ms || (Ms = 1, st.isClean = Symbol("isClean"), st.my = Symbol("my")), st;
}
var Pt, Is;
function vi() {
  if (Is) return Pt;
  Is = 1;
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
  function t(n) {
    return n[0].toUpperCase() + n.slice(1);
  }
  class r {
    constructor(s) {
      this.builder = s;
    }
    atrule(s, a) {
      let f = "@" + s.name, d = s.params ? this.rawValue(s, "params") : "";
      if (typeof s.raws.afterName < "u" ? f += s.raws.afterName : d && (f += " "), s.nodes)
        this.block(s, f + d);
      else {
        let l = (s.raws.between || "") + (a ? ";" : "");
        this.builder(f + d + l, s);
      }
    }
    beforeAfter(s, a) {
      let f;
      s.type === "decl" ? f = this.raw(s, null, "beforeDecl") : s.type === "comment" ? f = this.raw(s, null, "beforeComment") : a === "before" ? f = this.raw(s, null, "beforeRule") : f = this.raw(s, null, "beforeClose");
      let d = s.parent, l = 0;
      for (; d && d.type !== "root"; )
        l += 1, d = d.parent;
      if (f.includes(`
`)) {
        let p = this.raw(s, null, "indent");
        if (p.length)
          for (let i = 0; i < l; i++) f += p;
      }
      return f;
    }
    block(s, a) {
      let f = this.raw(s, "between", "beforeOpen");
      this.builder(a + f + "{", s, "start");
      let d;
      s.nodes && s.nodes.length ? (this.body(s), d = this.raw(s, "after")) : d = this.raw(s, "after", "emptyBody"), d && this.builder(d), this.builder("}", s, "end");
    }
    body(s) {
      let a = s.nodes.length - 1;
      for (; a > 0 && s.nodes[a].type === "comment"; )
        a -= 1;
      let f = this.raw(s, "semicolon");
      for (let d = 0; d < s.nodes.length; d++) {
        let l = s.nodes[d], p = this.raw(l, "before");
        p && this.builder(p), this.stringify(l, a !== d || f);
      }
    }
    comment(s) {
      let a = this.raw(s, "left", "commentLeft"), f = this.raw(s, "right", "commentRight");
      this.builder("/*" + a + s.text + f + "*/", s);
    }
    decl(s, a) {
      let f = this.raw(s, "between", "colon"), d = s.prop + f + this.rawValue(s, "value");
      s.important && (d += s.raws.important || " !important"), a && (d += ";"), this.builder(d, s);
    }
    document(s) {
      this.body(s);
    }
    raw(s, a, f) {
      let d;
      if (f || (f = a), a && (d = s.raws[a], typeof d < "u"))
        return d;
      let l = s.parent;
      if (f === "before" && (!l || l.type === "root" && l.first === s || l && l.type === "document"))
        return "";
      if (!l) return e[f];
      let p = s.root();
      if (p.rawCache || (p.rawCache = {}), typeof p.rawCache[f] < "u")
        return p.rawCache[f];
      if (f === "before" || f === "after")
        return this.beforeAfter(s, f);
      {
        let i = "raw" + t(f);
        this[i] ? d = this[i](p, s) : p.walk((h) => {
          if (d = h.raws[a], typeof d < "u") return !1;
        });
      }
      return typeof d > "u" && (d = e[f]), p.rawCache[f] = d, d;
    }
    rawBeforeClose(s) {
      let a;
      return s.walk((f) => {
        if (f.nodes && f.nodes.length > 0 && typeof f.raws.after < "u")
          return a = f.raws.after, a.includes(`
`) && (a = a.replace(/[^\n]+$/, "")), !1;
      }), a && (a = a.replace(/\S/g, "")), a;
    }
    rawBeforeComment(s, a) {
      let f;
      return s.walkComments((d) => {
        if (typeof d.raws.before < "u")
          return f = d.raws.before, f.includes(`
`) && (f = f.replace(/[^\n]+$/, "")), !1;
      }), typeof f > "u" ? f = this.raw(a, null, "beforeDecl") : f && (f = f.replace(/\S/g, "")), f;
    }
    rawBeforeDecl(s, a) {
      let f;
      return s.walkDecls((d) => {
        if (typeof d.raws.before < "u")
          return f = d.raws.before, f.includes(`
`) && (f = f.replace(/[^\n]+$/, "")), !1;
      }), typeof f > "u" ? f = this.raw(a, null, "beforeRule") : f && (f = f.replace(/\S/g, "")), f;
    }
    rawBeforeOpen(s) {
      let a;
      return s.walk((f) => {
        if (f.type !== "decl" && (a = f.raws.between, typeof a < "u"))
          return !1;
      }), a;
    }
    rawBeforeRule(s) {
      let a;
      return s.walk((f) => {
        if (f.nodes && (f.parent !== s || s.first !== f) && typeof f.raws.before < "u")
          return a = f.raws.before, a.includes(`
`) && (a = a.replace(/[^\n]+$/, "")), !1;
      }), a && (a = a.replace(/\S/g, "")), a;
    }
    rawColon(s) {
      let a;
      return s.walkDecls((f) => {
        if (typeof f.raws.between < "u")
          return a = f.raws.between.replace(/[^\s:]/g, ""), !1;
      }), a;
    }
    rawEmptyBody(s) {
      let a;
      return s.walk((f) => {
        if (f.nodes && f.nodes.length === 0 && (a = f.raws.after, typeof a < "u"))
          return !1;
      }), a;
    }
    rawIndent(s) {
      if (s.raws.indent) return s.raws.indent;
      let a;
      return s.walk((f) => {
        let d = f.parent;
        if (d && d !== s && d.parent && d.parent === s && typeof f.raws.before < "u") {
          let l = f.raws.before.split(`
`);
          return a = l[l.length - 1], a = a.replace(/\S/g, ""), !1;
        }
      }), a;
    }
    rawSemicolon(s) {
      let a;
      return s.walk((f) => {
        if (f.nodes && f.nodes.length && f.last.type === "decl" && (a = f.raws.semicolon, typeof a < "u"))
          return !1;
      }), a;
    }
    rawValue(s, a) {
      let f = s[a], d = s.raws[a];
      return d && d.value === f ? d.raw : f;
    }
    root(s) {
      this.body(s), s.raws.after && this.builder(s.raws.after);
    }
    rule(s) {
      this.block(s, this.rawValue(s, "selector")), s.raws.ownSemicolon && this.builder(s.raws.ownSemicolon, s, "end");
    }
    stringify(s, a) {
      if (!this[s.type])
        throw new Error(
          "Unknown AST node type " + s.type + ". Maybe you need to change PostCSS stringifier."
        );
      this[s.type](s, a);
    }
  }
  return Pt = r, r.default = r, Pt;
}
var Dt, As;
function vt() {
  if (As) return Dt;
  As = 1;
  let e = vi();
  function t(r, n) {
    new e(n).stringify(r);
  }
  return Dt = t, t.default = t, Dt;
}
var Ut, ks;
function Ct() {
  if (ks) return Ut;
  ks = 1;
  let { isClean: e, my: t } = Zr(), r = Qr(), n = vi(), s = vt();
  function a(d, l) {
    let p = new d.constructor();
    for (let i in d) {
      if (!Object.prototype.hasOwnProperty.call(d, i) || i === "proxyCache") continue;
      let h = d[i], u = typeof h;
      i === "parent" && u === "object" ? l && (p[i] = l) : i === "source" ? p[i] = h : Array.isArray(h) ? p[i] = h.map((o) => a(o, p)) : (u === "object" && h !== null && (h = a(h)), p[i] = h);
    }
    return p;
  }
  class f {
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
      let p = a(this);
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
      return new r(l);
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
      for (let o = 0; o < l; o++)
        i[o] === `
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
      return new n().raw(this, l, p);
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
      for (let o in this) {
        if (!Object.prototype.hasOwnProperty.call(this, o) || o === "parent" || o === "proxyCache") continue;
        let m = this[o];
        if (Array.isArray(m))
          i[o] = m.map((c) => typeof c == "object" && c.toJSON ? c.toJSON(null, p) : c);
        else if (typeof m == "object" && m.toJSON)
          i[o] = m.toJSON(null, p);
        else if (o === "source") {
          let c = p.get(m.input);
          c == null && (c = u, p.set(m.input, u), u++), i[o] = {
            end: m.end,
            inputId: c,
            start: m.start
          };
        } else
          i[o] = m;
      }
      return h && (i.inputs = [...p.keys()].map((o) => o.toJSON())), i;
    }
    toProxy() {
      return this.proxyCache || (this.proxyCache = new Proxy(this, this.getProxyProcessor())), this.proxyCache;
    }
    toString(l = s) {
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
  return Ut = f, f.default = f, Ut;
}
var $t, Ns;
function Rt() {
  if (Ns) return $t;
  Ns = 1;
  let e = Ct();
  class t extends e {
    constructor(n) {
      n && typeof n.value < "u" && typeof n.value != "string" && (n = { ...n, value: String(n.value) }), super(n), this.type = "decl";
    }
    get variable() {
      return this.prop.startsWith("--") || this.prop[0] === "$";
    }
  }
  return $t = t, t.default = t, $t;
}
var Ft, Ls;
function Ra() {
  if (Ls) return Ft;
  Ls = 1;
  let e = "useandom-26T198340PX75pxJACKVERYMINDBUSHWOLF_GQZbfghjklqvwyzrict";
  return Ft = { nanoid: (n = 21) => {
    let s = "", a = n;
    for (; a--; )
      s += e[Math.random() * 64 | 0];
    return s;
  }, customAlphabet: (n, s = 21) => (a = s) => {
    let f = "", d = a;
    for (; d--; )
      f += n[Math.random() * n.length | 0];
    return f;
  } }, Ft;
}
var Bt, Ts;
function Ci() {
  if (Ts) return Bt;
  Ts = 1;
  let { SourceMapConsumer: e, SourceMapGenerator: t } = ge, { existsSync: r, readFileSync: n } = ge, { dirname: s, join: a } = ge;
  function f(l) {
    return Buffer ? Buffer.from(l, "base64").toString() : window.atob(l);
  }
  class d {
    constructor(p, i) {
      if (i.map === !1) return;
      this.loadAnnotation(p), this.inline = this.startWith(this.annotation, "data:");
      let h = i.map ? i.map.prev : void 0, u = this.loadMap(i.from, h);
      !this.mapFile && i.from && (this.mapFile = i.from), this.mapFile && (this.root = s(this.mapFile)), u && (this.text = u);
    }
    consumer() {
      return this.consumerCache || (this.consumerCache = new e(this.text)), this.consumerCache;
    }
    decodeInline(p) {
      let i = /^data:application\/json;charset=utf-?8;base64,/, h = /^data:application\/json;base64,/, u = /^data:application\/json;charset=utf-?8,/, o = /^data:application\/json,/;
      if (u.test(p) || o.test(p))
        return decodeURIComponent(p.substr(RegExp.lastMatch.length));
      if (i.test(p) || h.test(p))
        return f(p.substr(RegExp.lastMatch.length));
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
      if (this.root = s(p), r(p))
        return this.mapFile = p, n(p, "utf-8").toString().trim();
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
          return p && (h = a(s(p), h)), this.loadFile(h);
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
  return Bt = d, d.default = d, Bt;
}
var zt, _s;
function xt() {
  if (_s) return zt;
  _s = 1;
  let { SourceMapConsumer: e, SourceMapGenerator: t } = ge, { fileURLToPath: r, pathToFileURL: n } = ge, { isAbsolute: s, resolve: a } = ge, { nanoid: f } = /* @__PURE__ */ Ra(), d = ge, l = Qr(), p = Ci(), i = Symbol("fromOffsetCache"), h = !!(e && t), u = !!(a && s);
  class o {
    constructor(c, g = {}) {
      if (c === null || typeof c > "u" || typeof c == "object" && !c.toString)
        throw new Error(`PostCSS received ${c} instead of CSS string`);
      if (this.css = c.toString(), this.css[0] === "\uFEFF" || this.css[0] === "￾" ? (this.hasBOM = !0, this.css = this.css.slice(1)) : this.hasBOM = !1, g.from && (!u || /^\w+:\/\//.test(g.from) || s(g.from) ? this.file = g.from : this.file = a(g.from)), u && h) {
        let v = new p(this.css, g);
        if (v.text) {
          this.map = v;
          let b = v.consumer().file;
          !this.file && b && (this.file = this.mapResolve(b));
        }
      }
      this.file || (this.id = "<input css " + f(6) + ">"), this.map && (this.map.file = this.from);
    }
    error(c, g, v, b = {}) {
      let S, R, w;
      if (g && typeof g == "object") {
        let C = g, E = v;
        if (typeof C.offset == "number") {
          let I = this.fromOffset(C.offset);
          g = I.line, v = I.col;
        } else
          g = C.line, v = C.column;
        if (typeof E.offset == "number") {
          let I = this.fromOffset(E.offset);
          R = I.line, w = I.col;
        } else
          R = E.line, w = E.column;
      } else if (!v) {
        let C = this.fromOffset(g);
        g = C.line, v = C.col;
      }
      let y = this.origin(g, v, R, w);
      return y ? S = new l(
        c,
        y.endLine === void 0 ? y.line : { column: y.column, line: y.line },
        y.endLine === void 0 ? y.column : { column: y.endColumn, line: y.endLine },
        y.source,
        y.file,
        b.plugin
      ) : S = new l(
        c,
        R === void 0 ? g : { column: v, line: g },
        R === void 0 ? v : { column: w, line: R },
        this.css,
        this.file,
        b.plugin
      ), S.input = { column: v, endColumn: w, endLine: R, line: g, source: this.css }, this.file && (n && (S.input.url = n(this.file).toString()), S.input.file = this.file), S;
    }
    fromOffset(c) {
      let g, v;
      if (this[i])
        v = this[i];
      else {
        let S = this.css.split(`
`);
        v = new Array(S.length);
        let R = 0;
        for (let w = 0, y = S.length; w < y; w++)
          v[w] = R, R += S[w].length + 1;
        this[i] = v;
      }
      g = v[v.length - 1];
      let b = 0;
      if (c >= g)
        b = v.length - 1;
      else {
        let S = v.length - 2, R;
        for (; b < S; )
          if (R = b + (S - b >> 1), c < v[R])
            S = R - 1;
          else if (c >= v[R + 1])
            b = R + 1;
          else {
            b = R;
            break;
          }
      }
      return {
        col: c - v[b] + 1,
        line: b + 1
      };
    }
    mapResolve(c) {
      return /^\w+:\/\//.test(c) ? c : a(this.map.consumer().sourceRoot || this.map.root || ".", c);
    }
    origin(c, g, v, b) {
      if (!this.map) return !1;
      let S = this.map.consumer(), R = S.originalPositionFor({ column: g, line: c });
      if (!R.source) return !1;
      let w;
      typeof v == "number" && (w = S.originalPositionFor({ column: b, line: v }));
      let y;
      s(R.source) ? y = n(R.source) : y = new URL(
        R.source,
        this.map.consumer().sourceRoot || n(this.map.mapFile)
      );
      let C = {
        column: R.column,
        endColumn: w && w.column,
        endLine: w && w.line,
        line: R.line,
        url: y.toString()
      };
      if (y.protocol === "file:")
        if (r)
          C.file = r(y);
        else
          throw new Error("file: protocol is not available in this PostCSS build");
      let E = S.sourceContentFor(R.source);
      return E && (C.source = E), C;
    }
    toJSON() {
      let c = {};
      for (let g of ["hasBOM", "css", "file", "id"])
        this[g] != null && (c[g] = this[g]);
      return this.map && (c.map = { ...this.map }, c.map.consumerCache && (c.map.consumerCache = void 0)), c;
    }
    get from() {
      return this.file || this.id;
    }
  }
  return zt = o, o.default = o, d && d.registerInput && d.registerInput(o), zt;
}
var Wt, Ps;
function Ri() {
  if (Ps) return Wt;
  Ps = 1;
  let { SourceMapConsumer: e, SourceMapGenerator: t } = ge, { dirname: r, relative: n, resolve: s, sep: a } = ge, { pathToFileURL: f } = ge, d = xt(), l = !!(e && t), p = !!(r && s && n && a);
  class i {
    constructor(u, o, m, c) {
      this.stringify = u, this.mapOpts = m.map || {}, this.root = o, this.opts = m, this.css = c, this.originalCSS = c, this.usesFileUrls = !this.mapOpts.from && this.mapOpts.absolute, this.memoizedFileURLs = /* @__PURE__ */ new Map(), this.memoizedPaths = /* @__PURE__ */ new Map(), this.memoizedURLs = /* @__PURE__ */ new Map();
    }
    addAnnotation() {
      let u;
      this.isInline() ? u = "data:application/json;base64," + this.toBase64(this.map.toString()) : typeof this.mapOpts.annotation == "string" ? u = this.mapOpts.annotation : typeof this.mapOpts.annotation == "function" ? u = this.mapOpts.annotation(this.opts.to, this.root) : u = this.outputFile() + ".map";
      let o = `
`;
      this.css.includes(`\r
`) && (o = `\r
`), this.css += o + "/*# sourceMappingURL=" + u + " */";
    }
    applyPrevMaps() {
      for (let u of this.previous()) {
        let o = this.toUrl(this.path(u.file)), m = u.root || r(u.file), c;
        this.mapOpts.sourcesContent === !1 ? (c = new e(u.text), c.sourcesContent && (c.sourcesContent = null)) : c = u.consumer(), this.map.applySourceMap(c, o, this.toUrl(this.path(m)));
      }
    }
    clearAnnotation() {
      if (this.mapOpts.annotation !== !1)
        if (this.root) {
          let u;
          for (let o = this.root.nodes.length - 1; o >= 0; o--)
            u = this.root.nodes[o], u.type === "comment" && u.text.indexOf("# sourceMappingURL=") === 0 && this.root.removeChild(o);
        } else this.css && (this.css = this.css.replace(/\n*?\/\*#[\S\s]*?\*\/$/gm, ""));
    }
    generate() {
      if (this.clearAnnotation(), p && l && this.isMap())
        return this.generateMap();
      {
        let u = "";
        return this.stringify(this.root, (o) => {
          u += o;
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
      let u = 1, o = 1, m = "<no source>", c = {
        generated: { column: 0, line: 0 },
        original: { column: 0, line: 0 },
        source: ""
      }, g, v;
      this.stringify(this.root, (b, S, R) => {
        if (this.css += b, S && R !== "end" && (c.generated.line = u, c.generated.column = o - 1, S.source && S.source.start ? (c.source = this.sourcePath(S), c.original.line = S.source.start.line, c.original.column = S.source.start.column - 1, this.map.addMapping(c)) : (c.source = m, c.original.line = 1, c.original.column = 0, this.map.addMapping(c))), g = b.match(/\n/g), g ? (u += g.length, v = b.lastIndexOf(`
`), o = b.length - v) : o += b.length, S && R !== "start") {
          let w = S.parent || { raws: {} };
          (!(S.type === "decl" || S.type === "atrule" && !S.nodes) || S !== w.last || w.raws.semicolon) && (S.source && S.source.end ? (c.source = this.sourcePath(S), c.original.line = S.source.end.line, c.original.column = S.source.end.column - 1, c.generated.line = u, c.generated.column = o - 2, this.map.addMapping(c)) : (c.source = m, c.original.line = 1, c.original.column = 0, c.generated.line = u, c.generated.column = o - 1, this.map.addMapping(c)));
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
      return typeof u < "u" && u !== !0 ? !1 : this.previous().length ? this.previous().some((o) => o.inline) : !0;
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
      let o = this.memoizedPaths.get(u);
      if (o) return o;
      let m = this.opts.to ? r(this.opts.to) : ".";
      typeof this.mapOpts.annotation == "string" && (m = r(s(m, this.mapOpts.annotation)));
      let c = n(m, u);
      return this.memoizedPaths.set(u, c), c;
    }
    previous() {
      if (!this.previousMaps)
        if (this.previousMaps = [], this.root)
          this.root.walk((u) => {
            if (u.source && u.source.input.map) {
              let o = u.source.input.map;
              this.previousMaps.includes(o) || this.previousMaps.push(o);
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
        this.root.walk((o) => {
          if (o.source) {
            let m = o.source.input.from;
            if (m && !u[m]) {
              u[m] = !0;
              let c = this.usesFileUrls ? this.toFileUrl(m) : this.toUrl(this.path(m));
              this.map.setSourceContent(c, o.source.input.css);
            }
          }
        });
      else if (this.css) {
        let o = this.opts.from ? this.toUrl(this.path(this.opts.from)) : "<no source>";
        this.map.setSourceContent(o, this.css);
      }
    }
    sourcePath(u) {
      return this.mapOpts.from ? this.toUrl(this.mapOpts.from) : this.usesFileUrls ? this.toFileUrl(u.source.input.from) : this.toUrl(this.path(u.source.input.from));
    }
    toBase64(u) {
      return Buffer ? Buffer.from(u).toString("base64") : window.btoa(unescape(encodeURIComponent(u)));
    }
    toFileUrl(u) {
      let o = this.memoizedFileURLs.get(u);
      if (o) return o;
      if (f) {
        let m = f(u).toString();
        return this.memoizedFileURLs.set(u, m), m;
      } else
        throw new Error(
          "`map.absolute` option is not available in this PostCSS build"
        );
    }
    toUrl(u) {
      let o = this.memoizedURLs.get(u);
      if (o) return o;
      a === "\\" && (u = u.replace(/\\/g, "/"));
      let m = encodeURI(u).replace(/[#?]/g, encodeURIComponent);
      return this.memoizedURLs.set(u, m), m;
    }
  }
  return Wt = i, Wt;
}
var qt, Ds;
function Et() {
  if (Ds) return qt;
  Ds = 1;
  let e = Ct();
  class t extends e {
    constructor(n) {
      super(n), this.type = "comment";
    }
  }
  return qt = t, t.default = t, qt;
}
var jt, Us;
function Ie() {
  if (Us) return jt;
  Us = 1;
  let { isClean: e, my: t } = Zr(), r = Rt(), n = Et(), s = Ct(), a, f, d, l;
  function p(u) {
    return u.map((o) => (o.nodes && (o.nodes = p(o.nodes)), delete o.source, o));
  }
  function i(u) {
    if (u[e] = !1, u.proxyOf.nodes)
      for (let o of u.proxyOf.nodes)
        i(o);
  }
  class h extends s {
    append(...o) {
      for (let m of o) {
        let c = this.normalize(m, this.last);
        for (let g of c) this.proxyOf.nodes.push(g);
      }
      return this.markDirty(), this;
    }
    cleanRaws(o) {
      if (super.cleanRaws(o), this.nodes)
        for (let m of this.nodes) m.cleanRaws(o);
    }
    each(o) {
      if (!this.proxyOf.nodes) return;
      let m = this.getIterator(), c, g;
      for (; this.indexes[m] < this.proxyOf.nodes.length && (c = this.indexes[m], g = o(this.proxyOf.nodes[c], c), g !== !1); )
        this.indexes[m] += 1;
      return delete this.indexes[m], g;
    }
    every(o) {
      return this.nodes.every(o);
    }
    getIterator() {
      this.lastEach || (this.lastEach = 0), this.indexes || (this.indexes = {}), this.lastEach += 1;
      let o = this.lastEach;
      return this.indexes[o] = 0, o;
    }
    getProxyProcessor() {
      return {
        get(o, m) {
          return m === "proxyOf" ? o : o[m] ? m === "each" || typeof m == "string" && m.startsWith("walk") ? (...c) => o[m](
            ...c.map((g) => typeof g == "function" ? (v, b) => g(v.toProxy(), b) : g)
          ) : m === "every" || m === "some" ? (c) => o[m](
            (g, ...v) => c(g.toProxy(), ...v)
          ) : m === "root" ? () => o.root().toProxy() : m === "nodes" ? o.nodes.map((c) => c.toProxy()) : m === "first" || m === "last" ? o[m].toProxy() : o[m] : o[m];
        },
        set(o, m, c) {
          return o[m] === c || (o[m] = c, (m === "name" || m === "params" || m === "selector") && o.markDirty()), !0;
        }
      };
    }
    index(o) {
      return typeof o == "number" ? o : (o.proxyOf && (o = o.proxyOf), this.proxyOf.nodes.indexOf(o));
    }
    insertAfter(o, m) {
      let c = this.index(o), g = this.normalize(m, this.proxyOf.nodes[c]).reverse();
      c = this.index(o);
      for (let b of g) this.proxyOf.nodes.splice(c + 1, 0, b);
      let v;
      for (let b in this.indexes)
        v = this.indexes[b], c < v && (this.indexes[b] = v + g.length);
      return this.markDirty(), this;
    }
    insertBefore(o, m) {
      let c = this.index(o), g = c === 0 ? "prepend" : !1, v = this.normalize(m, this.proxyOf.nodes[c], g).reverse();
      c = this.index(o);
      for (let S of v) this.proxyOf.nodes.splice(c, 0, S);
      let b;
      for (let S in this.indexes)
        b = this.indexes[S], c <= b && (this.indexes[S] = b + v.length);
      return this.markDirty(), this;
    }
    normalize(o, m) {
      if (typeof o == "string")
        o = p(a(o).nodes);
      else if (typeof o > "u")
        o = [];
      else if (Array.isArray(o)) {
        o = o.slice(0);
        for (let g of o)
          g.parent && g.parent.removeChild(g, "ignore");
      } else if (o.type === "root" && this.type !== "document") {
        o = o.nodes.slice(0);
        for (let g of o)
          g.parent && g.parent.removeChild(g, "ignore");
      } else if (o.type)
        o = [o];
      else if (o.prop) {
        if (typeof o.value > "u")
          throw new Error("Value field is missed in node creation");
        typeof o.value != "string" && (o.value = String(o.value)), o = [new r(o)];
      } else if (o.selector)
        o = [new f(o)];
      else if (o.name)
        o = [new d(o)];
      else if (o.text)
        o = [new n(o)];
      else
        throw new Error("Unknown node type in node creation");
      return o.map((g) => (g[t] || h.rebuild(g), g = g.proxyOf, g.parent && g.parent.removeChild(g), g[e] && i(g), typeof g.raws.before > "u" && m && typeof m.raws.before < "u" && (g.raws.before = m.raws.before.replace(/\S/g, "")), g.parent = this.proxyOf, g));
    }
    prepend(...o) {
      o = o.reverse();
      for (let m of o) {
        let c = this.normalize(m, this.first, "prepend").reverse();
        for (let g of c) this.proxyOf.nodes.unshift(g);
        for (let g in this.indexes)
          this.indexes[g] = this.indexes[g] + c.length;
      }
      return this.markDirty(), this;
    }
    push(o) {
      return o.parent = this, this.proxyOf.nodes.push(o), this;
    }
    removeAll() {
      for (let o of this.proxyOf.nodes) o.parent = void 0;
      return this.proxyOf.nodes = [], this.markDirty(), this;
    }
    removeChild(o) {
      o = this.index(o), this.proxyOf.nodes[o].parent = void 0, this.proxyOf.nodes.splice(o, 1);
      let m;
      for (let c in this.indexes)
        m = this.indexes[c], m >= o && (this.indexes[c] = m - 1);
      return this.markDirty(), this;
    }
    replaceValues(o, m, c) {
      return c || (c = m, m = {}), this.walkDecls((g) => {
        m.props && !m.props.includes(g.prop) || m.fast && !g.value.includes(m.fast) || (g.value = g.value.replace(o, c));
      }), this.markDirty(), this;
    }
    some(o) {
      return this.nodes.some(o);
    }
    walk(o) {
      return this.each((m, c) => {
        let g;
        try {
          g = o(m, c);
        } catch (v) {
          throw m.addToError(v);
        }
        return g !== !1 && m.walk && (g = m.walk(o)), g;
      });
    }
    walkAtRules(o, m) {
      return m ? o instanceof RegExp ? this.walk((c, g) => {
        if (c.type === "atrule" && o.test(c.name))
          return m(c, g);
      }) : this.walk((c, g) => {
        if (c.type === "atrule" && c.name === o)
          return m(c, g);
      }) : (m = o, this.walk((c, g) => {
        if (c.type === "atrule")
          return m(c, g);
      }));
    }
    walkComments(o) {
      return this.walk((m, c) => {
        if (m.type === "comment")
          return o(m, c);
      });
    }
    walkDecls(o, m) {
      return m ? o instanceof RegExp ? this.walk((c, g) => {
        if (c.type === "decl" && o.test(c.prop))
          return m(c, g);
      }) : this.walk((c, g) => {
        if (c.type === "decl" && c.prop === o)
          return m(c, g);
      }) : (m = o, this.walk((c, g) => {
        if (c.type === "decl")
          return m(c, g);
      }));
    }
    walkRules(o, m) {
      return m ? o instanceof RegExp ? this.walk((c, g) => {
        if (c.type === "rule" && o.test(c.selector))
          return m(c, g);
      }) : this.walk((c, g) => {
        if (c.type === "rule" && c.selector === o)
          return m(c, g);
      }) : (m = o, this.walk((c, g) => {
        if (c.type === "rule")
          return m(c, g);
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
    a = u;
  }, h.registerRule = (u) => {
    f = u;
  }, h.registerAtRule = (u) => {
    d = u;
  }, h.registerRoot = (u) => {
    l = u;
  }, jt = h, h.default = h, h.rebuild = (u) => {
    u.type === "atrule" ? Object.setPrototypeOf(u, d.prototype) : u.type === "rule" ? Object.setPrototypeOf(u, f.prototype) : u.type === "decl" ? Object.setPrototypeOf(u, r.prototype) : u.type === "comment" ? Object.setPrototypeOf(u, n.prototype) : u.type === "root" && Object.setPrototypeOf(u, l.prototype), u[t] = !0, u.nodes && u.nodes.forEach((o) => {
      h.rebuild(o);
    });
  }, jt;
}
var Ht, $s;
function es() {
  if ($s) return Ht;
  $s = 1;
  let e = Ie(), t, r;
  class n extends e {
    constructor(a) {
      super({ type: "document", ...a }), this.nodes || (this.nodes = []);
    }
    toResult(a = {}) {
      return new t(new r(), this, a).stringify();
    }
  }
  return n.registerLazyResult = (s) => {
    t = s;
  }, n.registerProcessor = (s) => {
    r = s;
  }, Ht = n, n.default = n, Ht;
}
var Gt, Fs;
function xi() {
  if (Fs) return Gt;
  Fs = 1;
  let e = {};
  return Gt = function(r) {
    e[r] || (e[r] = !0, typeof console < "u" && console.warn && console.warn(r));
  }, Gt;
}
var Vt, Bs;
function Ei() {
  if (Bs) return Vt;
  Bs = 1;
  class e {
    constructor(r, n = {}) {
      if (this.type = "warning", this.text = r, n.node && n.node.source) {
        let s = n.node.rangeBy(n);
        this.line = s.start.line, this.column = s.start.column, this.endLine = s.end.line, this.endColumn = s.end.column;
      }
      for (let s in n) this[s] = n[s];
    }
    toString() {
      return this.node ? this.node.error(this.text, {
        index: this.index,
        plugin: this.plugin,
        word: this.word
      }).message : this.plugin ? this.plugin + ": " + this.text : this.text;
    }
  }
  return Vt = e, e.default = e, Vt;
}
var Jt, zs;
function ts() {
  if (zs) return Jt;
  zs = 1;
  let e = Ei();
  class t {
    constructor(n, s, a) {
      this.processor = n, this.messages = [], this.root = s, this.opts = a, this.css = void 0, this.map = void 0;
    }
    toString() {
      return this.css;
    }
    warn(n, s = {}) {
      s.plugin || this.lastPlugin && this.lastPlugin.postcssPlugin && (s.plugin = this.lastPlugin.postcssPlugin);
      let a = new e(n, s);
      return this.messages.push(a), a;
    }
    warnings() {
      return this.messages.filter((n) => n.type === "warning");
    }
    get content() {
      return this.css;
    }
  }
  return Jt = t, t.default = t, Jt;
}
var Yt, Ws;
function xa() {
  if (Ws) return Yt;
  Ws = 1;
  const e = 39, t = 34, r = 92, n = 47, s = 10, a = 32, f = 12, d = 9, l = 13, p = 91, i = 93, h = 40, u = 41, o = 123, m = 125, c = 59, g = 42, v = 58, b = 64, S = /[\t\n\f\r "#'()/;[\\\]{}]/g, R = /[\t\n\f\r !"#'():;@[\\\]{}]|\/(?=\*)/g, w = /.[\r\n"'(/\\]/, y = /[\da-f]/i;
  return Yt = function(E, I = {}) {
    let O = E.css.valueOf(), T = I.ignoreErrors, N, x, ae, se, F, B, J, te, X, W, be = O.length, M = 0, de = [], le = [];
    function Ee() {
      return M;
    }
    function k(L) {
      throw E.error("Unclosed " + L, M);
    }
    function P() {
      return le.length === 0 && M >= be;
    }
    function j(L) {
      if (le.length) return le.pop();
      if (M >= be) return;
      let G = L ? L.ignoreUnclosed : !1;
      switch (N = O.charCodeAt(M), N) {
        case s:
        case a:
        case d:
        case l:
        case f: {
          x = M;
          do
            x += 1, N = O.charCodeAt(x);
          while (N === a || N === s || N === d || N === l || N === f);
          W = ["space", O.slice(M, x)], M = x - 1;
          break;
        }
        case p:
        case i:
        case o:
        case m:
        case v:
        case c:
        case u: {
          let q = String.fromCharCode(N);
          W = [q, q, M];
          break;
        }
        case h: {
          if (te = de.length ? de.pop()[1] : "", X = O.charCodeAt(M + 1), te === "url" && X !== e && X !== t && X !== a && X !== s && X !== d && X !== f && X !== l) {
            x = M;
            do {
              if (B = !1, x = O.indexOf(")", x + 1), x === -1)
                if (T || G) {
                  x = M;
                  break;
                } else
                  k("bracket");
              for (J = x; O.charCodeAt(J - 1) === r; )
                J -= 1, B = !B;
            } while (B);
            W = ["brackets", O.slice(M, x + 1), M, x], M = x;
          } else
            x = O.indexOf(")", M + 1), se = O.slice(M, x + 1), x === -1 || w.test(se) ? W = ["(", "(", M] : (W = ["brackets", se, M, x], M = x);
          break;
        }
        case e:
        case t: {
          ae = N === e ? "'" : '"', x = M;
          do {
            if (B = !1, x = O.indexOf(ae, x + 1), x === -1)
              if (T || G) {
                x = M + 1;
                break;
              } else
                k("string");
            for (J = x; O.charCodeAt(J - 1) === r; )
              J -= 1, B = !B;
          } while (B);
          W = ["string", O.slice(M, x + 1), M, x], M = x;
          break;
        }
        case b: {
          S.lastIndex = M + 1, S.test(O), S.lastIndex === 0 ? x = O.length - 1 : x = S.lastIndex - 2, W = ["at-word", O.slice(M, x + 1), M, x], M = x;
          break;
        }
        case r: {
          for (x = M, F = !0; O.charCodeAt(x + 1) === r; )
            x += 1, F = !F;
          if (N = O.charCodeAt(x + 1), F && N !== n && N !== a && N !== s && N !== d && N !== l && N !== f && (x += 1, y.test(O.charAt(x)))) {
            for (; y.test(O.charAt(x + 1)); )
              x += 1;
            O.charCodeAt(x + 1) === a && (x += 1);
          }
          W = ["word", O.slice(M, x + 1), M, x], M = x;
          break;
        }
        default: {
          N === n && O.charCodeAt(M + 1) === g ? (x = O.indexOf("*/", M + 2) + 1, x === 0 && (T || G ? x = O.length : k("comment")), W = ["comment", O.slice(M, x + 1), M, x], M = x) : (R.lastIndex = M + 1, R.test(O), R.lastIndex === 0 ? x = O.length - 1 : x = R.lastIndex - 2, W = ["word", O.slice(M, x + 1), M, x], de.push(W), M = x);
          break;
        }
      }
      return M++, W;
    }
    function re(L) {
      le.push(L);
    }
    return {
      back: re,
      endOfFile: P,
      nextToken: j,
      position: Ee
    };
  }, Yt;
}
var Kt, qs;
function rs() {
  if (qs) return Kt;
  qs = 1;
  let e = Ie();
  class t extends e {
    constructor(n) {
      super(n), this.type = "atrule";
    }
    append(...n) {
      return this.proxyOf.nodes || (this.nodes = []), super.append(...n);
    }
    prepend(...n) {
      return this.proxyOf.nodes || (this.nodes = []), super.prepend(...n);
    }
  }
  return Kt = t, t.default = t, e.registerAtRule(t), Kt;
}
var Xt, js;
function Ye() {
  if (js) return Xt;
  js = 1;
  let e = Ie(), t, r;
  class n extends e {
    constructor(a) {
      super(a), this.type = "root", this.nodes || (this.nodes = []);
    }
    normalize(a, f, d) {
      let l = super.normalize(a);
      if (f) {
        if (d === "prepend")
          this.nodes.length > 1 ? f.raws.before = this.nodes[1].raws.before : delete f.raws.before;
        else if (this.first !== f)
          for (let p of l)
            p.raws.before = f.raws.before;
      }
      return l;
    }
    removeChild(a, f) {
      let d = this.index(a);
      return !f && d === 0 && this.nodes.length > 1 && (this.nodes[1].raws.before = this.nodes[d].raws.before), super.removeChild(a);
    }
    toResult(a = {}) {
      return new t(new r(), this, a).stringify();
    }
  }
  return n.registerLazyResult = (s) => {
    t = s;
  }, n.registerProcessor = (s) => {
    r = s;
  }, Xt = n, n.default = n, e.registerRoot(n), Xt;
}
var Qt, Hs;
function Oi() {
  if (Hs) return Qt;
  Hs = 1;
  let e = {
    comma(t) {
      return e.split(t, [","], !0);
    },
    space(t) {
      let r = [" ", `
`, "	"];
      return e.split(t, r);
    },
    split(t, r, n) {
      let s = [], a = "", f = !1, d = 0, l = !1, p = "", i = !1;
      for (let h of t)
        i ? i = !1 : h === "\\" ? i = !0 : l ? h === p && (l = !1) : h === '"' || h === "'" ? (l = !0, p = h) : h === "(" ? d += 1 : h === ")" ? d > 0 && (d -= 1) : d === 0 && r.includes(h) && (f = !0), f ? (a !== "" && s.push(a.trim()), a = "", f = !1) : a += h;
      return (n || a !== "") && s.push(a.trim()), s;
    }
  };
  return Qt = e, e.default = e, Qt;
}
var Zt, Gs;
function ss() {
  if (Gs) return Zt;
  Gs = 1;
  let e = Ie(), t = Oi();
  class r extends e {
    constructor(s) {
      super(s), this.type = "rule", this.nodes || (this.nodes = []);
    }
    get selectors() {
      return t.comma(this.selector);
    }
    set selectors(s) {
      let a = this.selector ? this.selector.match(/,\s*/) : null, f = a ? a[0] : "," + this.raw("between", "beforeOpen");
      this.selector = s.join(f);
    }
  }
  return Zt = r, r.default = r, e.registerRule(r), Zt;
}
var er, Vs;
function Ea() {
  if (Vs) return er;
  Vs = 1;
  let e = Rt(), t = xa(), r = Et(), n = rs(), s = Ye(), a = ss();
  const f = {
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
      this.input = i, this.root = new s(), this.current = this.root, this.spaces = "", this.semicolon = !1, this.createTokenizer(), this.root.source = { input: i, start: { column: 1, line: 1, offset: 0 } };
    }
    atrule(i) {
      let h = new n();
      h.name = i[1].slice(1), h.name === "" && this.unnamedAtrule(h, i), this.init(h, i[2]);
      let u, o, m, c = !1, g = !1, v = [], b = [];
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
              for (m = v.length - 1, o = v[m]; o && o[0] === "space"; )
                o = v[--m];
              o && (h.source.end = this.getPosition(o[3] || o[2]), h.source.end.offset++);
            }
            this.end(i);
            break;
          } else
            v.push(i);
        else
          v.push(i);
        if (this.tokenizer.endOfFile()) {
          c = !0;
          break;
        }
      }
      h.raws.between = this.spacesAndCommentsFromEnd(v), v.length ? (h.raws.afterName = this.spacesAndCommentsFromStart(v), this.raw(h, "params", v), c && (i = v[v.length - 1], h.source.end = this.getPosition(i[3] || i[2]), h.source.end.offset++, this.spaces = h.raws.between, h.raws.between = "")) : (h.raws.afterName = "", h.params = ""), g && (h.nodes = [], this.current = h);
    }
    checkMissedSemicolon(i) {
      let h = this.colon(i);
      if (h === !1) return;
      let u = 0, o;
      for (let m = h - 1; m >= 0 && (o = i[m], !(o[0] !== "space" && (u += 1, u === 2))); m--)
        ;
      throw this.input.error(
        "Missed semicolon",
        o[0] === "word" ? o[3] + 1 : o[2]
      );
    }
    colon(i) {
      let h = 0, u, o, m;
      for (let [c, g] of i.entries()) {
        if (u = g, o = u[0], o === "(" && (h += 1), o === ")" && (h -= 1), h === 0 && o === ":")
          if (!m)
            this.doubleColon(u);
          else {
            if (m[0] === "word" && m[1] === "progid")
              continue;
            return c;
          }
        m = u;
      }
      return !1;
    }
    comment(i) {
      let h = new r();
      this.init(h, i[2]), h.source.end = this.getPosition(i[3] || i[2]), h.source.end.offset++;
      let u = i[1].slice(2, -2);
      if (/^\s*$/.test(u))
        h.text = "", h.raws.left = u, h.raws.right = "";
      else {
        let o = u.match(/^(\s*)([^]*\S)(\s*)$/);
        h.text = o[2], h.raws.left = o[1], h.raws.right = o[3];
      }
    }
    createTokenizer() {
      this.tokenizer = t(this.input);
    }
    decl(i, h) {
      let u = new e();
      this.init(u, i[0][2]);
      let o = i[i.length - 1];
      for (o[0] === ";" && (this.semicolon = !0, i.pop()), u.source.end = this.getPosition(
        o[3] || o[2] || d(i)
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
      let c = [], g;
      for (; i.length && (g = i[0][0], !(g !== "space" && g !== "comment")); )
        c.push(i.shift());
      this.precheckMissedSemicolon(i);
      for (let b = i.length - 1; b >= 0; b--) {
        if (m = i[b], m[1].toLowerCase() === "!important") {
          u.important = !0;
          let S = this.stringFrom(i, b);
          S = this.spacesFromEnd(i) + S, S !== " !important" && (u.raws.important = S);
          break;
        } else if (m[1].toLowerCase() === "important") {
          let S = i.slice(0), R = "";
          for (let w = b; w > 0; w--) {
            let y = S[w][0];
            if (R.trim().indexOf("!") === 0 && y !== "space")
              break;
            R = S.pop()[1] + R;
          }
          R.trim().indexOf("!") === 0 && (u.important = !0, u.raws.important = R, i = S);
        }
        if (m[0] !== "space" && m[0] !== "comment")
          break;
      }
      i.some((b) => b[0] !== "space" && b[0] !== "comment") && (u.raws.between += c.map((b) => b[1]).join(""), c = []), this.raw(u, "value", c.concat(i), h), u.value.includes(":") && !h && this.checkMissedSemicolon(i);
    }
    doubleColon(i) {
      throw this.input.error(
        "Double colon",
        { offset: i[2] },
        { offset: i[2] + i[1].length }
      );
    }
    emptyRule(i) {
      let h = new a();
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
      let h = !1, u = null, o = !1, m = null, c = [], g = i[1].startsWith("--"), v = [], b = i;
      for (; b; ) {
        if (u = b[0], v.push(b), u === "(" || u === "[")
          m || (m = b), c.push(u === "(" ? ")" : "]");
        else if (g && o && u === "{")
          m || (m = b), c.push("}");
        else if (c.length === 0)
          if (u === ";")
            if (o) {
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
          } else u === ":" && (o = !0);
        else u === c[c.length - 1] && (c.pop(), c.length === 0 && (m = null));
        b = this.tokenizer.nextToken();
      }
      if (this.tokenizer.endOfFile() && (h = !0), c.length > 0 && this.unclosedBracket(m), h && o) {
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
    raw(i, h, u, o) {
      let m, c, g = u.length, v = "", b = !0, S, R;
      for (let w = 0; w < g; w += 1)
        m = u[w], c = m[0], c === "space" && w === g - 1 && !o ? b = !1 : c === "comment" ? (R = u[w - 1] ? u[w - 1][0] : "empty", S = u[w + 1] ? u[w + 1][0] : "empty", !f[R] && !f[S] ? v.slice(-1) === "," ? b = !1 : v += m[1] : b = !1) : v += m[1];
      if (!b) {
        let w = u.reduce((y, C) => y + C[1], "");
        i.raws[h] = { raw: w, value: v };
      }
      i[h] = v;
    }
    rule(i) {
      i.pop();
      let h = new a();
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
      for (let o = h; o < i.length; o++)
        u += i[o][1];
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
  return er = l, er;
}
var tr, Js;
function ns() {
  if (Js) return tr;
  Js = 1;
  let e = Ie(), t = Ea(), r = xt();
  function n(s, a) {
    let f = new r(s, a), d = new t(f);
    try {
      d.parse();
    } catch (l) {
      throw process.env.NODE_ENV !== "production" && l.name === "CssSyntaxError" && a && a.from && (/\.scss$/i.test(a.from) ? l.message += `
You tried to parse SCSS with the standard CSS parser; try again with the postcss-scss parser` : /\.sass/i.test(a.from) ? l.message += `
You tried to parse Sass with the standard CSS parser; try again with the postcss-sass parser` : /\.less$/i.test(a.from) && (l.message += `
You tried to parse Less with the standard CSS parser; try again with the postcss-less parser`)), l;
    }
    return d.root;
  }
  return tr = n, n.default = n, e.registerParse(n), tr;
}
var rr, Ys;
function Mi() {
  if (Ys) return rr;
  Ys = 1;
  let { isClean: e, my: t } = Zr(), r = Ri(), n = vt(), s = Ie(), a = es(), f = xi(), d = ts(), l = ns(), p = Ye();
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
  }, o = 0;
  function m(R) {
    return typeof R == "object" && typeof R.then == "function";
  }
  function c(R) {
    let w = !1, y = i[R.type];
    return R.type === "decl" ? w = R.prop.toLowerCase() : R.type === "atrule" && (w = R.name.toLowerCase()), w && R.append ? [
      y,
      y + "-" + w,
      o,
      y + "Exit",
      y + "Exit-" + w
    ] : w ? [y, y + "-" + w, y + "Exit", y + "Exit-" + w] : R.append ? [y, o, y + "Exit"] : [y, y + "Exit"];
  }
  function g(R) {
    let w;
    return R.type === "document" ? w = ["Document", o, "DocumentExit"] : R.type === "root" ? w = ["Root", o, "RootExit"] : w = c(R), {
      eventIndex: 0,
      events: w,
      iterator: 0,
      node: R,
      visitorIndex: 0,
      visitors: []
    };
  }
  function v(R) {
    return R[e] = !1, R.nodes && R.nodes.forEach((w) => v(w)), R;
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
        E && !E[t] && s.rebuild(E);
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
          let E = C.postcssPlugin, I = C.postcssVersion, O = this.result.processor.version, T = I.split("."), N = O.split(".");
          (T[0] !== N[0] || parseInt(T[1]) > parseInt(N[1])) && console.error(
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
      let w = this.result.opts, y = n;
      w.syntax && (y = w.syntax.stringify), w.stringifier && (y = w.stringifier), y.stringify && (y = y.stringify);
      let E = new r(y, this.result.root, this.result.opts).generate();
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
      return process.env.NODE_ENV !== "production" && ("from" in this.opts || f(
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
        let [O, T] = E[y.visitorIndex];
        y.visitorIndex += 1, y.visitorIndex === E.length && (y.visitors = [], y.visitorIndex = 0), this.result.lastPlugin = O;
        try {
          return T(C.toProxy(), this.helpers);
        } catch (N) {
          throw this.handleError(N, C);
        }
      }
      if (y.iterator !== 0) {
        let O = y.iterator, T;
        for (; T = C.nodes[C.indexes[O]]; )
          if (C.indexes[O] += 1, !T[e]) {
            T[e] = !0, w.push(g(T));
            return;
          }
        y.iterator = 0, delete C.indexes[O];
      }
      let I = y.events;
      for (; y.eventIndex < I.length; ) {
        let O = I[y.eventIndex];
        if (y.eventIndex += 1, O === o) {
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
      let y = c(w);
      for (let C of y)
        if (C === o)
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
  return S.registerPostcss = (R) => {
    b = R;
  }, rr = S, S.default = S, p.registerLazyResult(S), a.registerLazyResult(S), rr;
}
var sr, Ks;
function Oa() {
  if (Ks) return sr;
  Ks = 1;
  let e = Ri(), t = vt(), r = xi(), n = ns();
  const s = ts();
  class a {
    constructor(d, l, p) {
      l = l.toString(), this.stringified = !1, this._processor = d, this._css = l, this._opts = p, this._map = void 0;
      let i, h = t;
      this.result = new s(this._processor, i, this._opts), this.result.css = l;
      let u = this;
      Object.defineProperty(this.result, "root", {
        get() {
          return u.root;
        }
      });
      let o = new e(h, i, this._opts, l);
      if (o.isMap()) {
        let [m, c] = o.generate();
        m && (this.result.css = m), c && (this.result.map = c);
      } else
        o.clearAnnotation(), this.result.css = o.css;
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
      return process.env.NODE_ENV !== "production" && ("from" in this._opts || r(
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
      let d, l = n;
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
  return sr = a, a.default = a, sr;
}
var nr, Xs;
function Ma() {
  if (Xs) return nr;
  Xs = 1;
  let e = Oa(), t = Mi(), r = es(), n = Ye();
  class s {
    constructor(f = []) {
      this.version = "8.4.38", this.plugins = this.normalize(f);
    }
    normalize(f) {
      let d = [];
      for (let l of f)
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
    process(f, d = {}) {
      return !this.plugins.length && !d.parser && !d.stringifier && !d.syntax ? new e(this, f, d) : new t(this, f, d);
    }
    use(f) {
      return this.plugins = this.plugins.concat(this.normalize([f])), this;
    }
  }
  return nr = s, s.default = s, n.registerProcessor(s), r.registerProcessor(s), nr;
}
var ir, Qs;
function Ia() {
  if (Qs) return ir;
  Qs = 1;
  let e = Rt(), t = Ci(), r = Et(), n = rs(), s = xt(), a = Ye(), f = ss();
  function d(l, p) {
    if (Array.isArray(l)) return l.map((u) => d(u));
    let { inputs: i, ...h } = l;
    if (i) {
      p = [];
      for (let u of i) {
        let o = { ...u, __proto__: s.prototype };
        o.map && (o.map = {
          ...o.map,
          __proto__: t.prototype
        }), p.push(o);
      }
    }
    if (h.nodes && (h.nodes = l.nodes.map((u) => d(u, p))), h.source) {
      let { inputId: u, ...o } = h.source;
      h.source = o, u != null && (h.source.input = p[u]);
    }
    if (h.type === "root")
      return new a(h);
    if (h.type === "decl")
      return new e(h);
    if (h.type === "rule")
      return new f(h);
    if (h.type === "comment")
      return new r(h);
    if (h.type === "atrule")
      return new n(h);
    throw new Error("Unknown node type: " + l.type);
  }
  return ir = d, d.default = d, ir;
}
var or, Zs;
function Aa() {
  if (Zs) return or;
  Zs = 1;
  let e = Qr(), t = Rt(), r = Mi(), n = Ie(), s = Ma(), a = vt(), f = Ia(), d = es(), l = Ei(), p = Et(), i = rs(), h = ts(), u = xt(), o = ns(), m = Oi(), c = ss(), g = Ye(), v = Ct();
  function b(...S) {
    return S.length === 1 && Array.isArray(S[0]) && (S = S[0]), new s(S);
  }
  return b.plugin = function(R, w) {
    let y = !1;
    function C(...I) {
      console && console.warn && !y && (y = !0, console.warn(
        R + `: postcss.plugin was deprecated. Migration guide:
https://evilmartians.com/chronicles/postcss-8-plugin-migration`
      ), process.env.LANG && process.env.LANG.startsWith("cn") && console.warn(
        R + `: 里面 postcss.plugin 被弃用. 迁移指南:
https://www.w3ctech.com/topic/2226`
      ));
      let O = w(...I);
      return O.postcssPlugin = R, O.postcssVersion = new s().version, O;
    }
    let E;
    return Object.defineProperty(C, "postcss", {
      get() {
        return E || (E = C()), E;
      }
    }), C.process = function(I, O, T) {
      return b([C(T)]).process(I, O);
    }, C;
  }, b.stringify = a, b.parse = o, b.fromJSON = f, b.list = m, b.comment = (S) => new p(S), b.atRule = (S) => new i(S), b.decl = (S) => new t(S), b.rule = (S) => new c(S), b.root = (S) => new g(S), b.document = (S) => new d(S), b.CssSyntaxError = e, b.Declaration = t, b.Container = n, b.Processor = s, b.Document = d, b.Comment = p, b.Warning = l, b.AtRule = i, b.Result = h, b.Input = u, b.Rule = c, b.Root = g, b.Node = v, r.registerPostcss(b), or = b, b.default = b, or;
}
var ka = Aa();
const Y = /* @__PURE__ */ wa(ka);
Y.stringify;
Y.fromJSON;
Y.plugin;
Y.parse;
Y.list;
Y.document;
Y.comment;
Y.atRule;
Y.rule;
Y.decl;
Y.root;
Y.CssSyntaxError;
Y.Declaration;
Y.Container;
Y.Processor;
Y.Document;
Y.Comment;
Y.Warning;
Y.AtRule;
Y.Result;
Y.Input;
Y.Rule;
Y.Root;
Y.Node;
var Na = Object.defineProperty, La = (e, t, r) => t in e ? Na(e, t, { enumerable: !0, configurable: !0, writable: !0, value: r }) : e[t] = r, pe = (e, t, r) => La(e, typeof t != "symbol" ? t + "" : t, r);
Date.now().toString();
function Ta(e) {
  return e && e.__esModule && Object.prototype.hasOwnProperty.call(e, "default") ? e.default : e;
}
function _a(e) {
  if (e.__esModule) return e;
  var t = e.default;
  if (typeof t == "function") {
    var r = function n() {
      return this instanceof n ? Reflect.construct(t, arguments, this.constructor) : t.apply(this, arguments);
    };
    r.prototype = t.prototype;
  } else r = {};
  return Object.defineProperty(r, "__esModule", { value: !0 }), Object.keys(e).forEach(function(n) {
    var s = Object.getOwnPropertyDescriptor(e, n);
    Object.defineProperty(r, n, s.get ? s : {
      enumerable: !0,
      get: function() {
        return e[n];
      }
    });
  }), r;
}
var nt = { exports: {} }, en;
function Pa() {
  if (en) return nt.exports;
  en = 1;
  var e = String, t = function() {
    return { isColorSupported: !1, reset: e, bold: e, dim: e, italic: e, underline: e, inverse: e, hidden: e, strikethrough: e, black: e, red: e, green: e, yellow: e, blue: e, magenta: e, cyan: e, white: e, gray: e, bgBlack: e, bgRed: e, bgGreen: e, bgYellow: e, bgBlue: e, bgMagenta: e, bgCyan: e, bgWhite: e };
  };
  return nt.exports = t(), nt.exports.createColors = t, nt.exports;
}
const Da = {}, Ua = /* @__PURE__ */ Object.freeze(/* @__PURE__ */ Object.defineProperty({
  __proto__: null,
  default: Da
}, Symbol.toStringTag, { value: "Module" })), ye = /* @__PURE__ */ _a(Ua);
var ar, tn;
function is() {
  if (tn) return ar;
  tn = 1;
  let e = /* @__PURE__ */ Pa(), t = ye;
  class r extends Error {
    constructor(s, a, f, d, l, p) {
      super(s), this.name = "CssSyntaxError", this.reason = s, l && (this.file = l), d && (this.source = d), p && (this.plugin = p), typeof a < "u" && typeof f < "u" && (typeof a == "number" ? (this.line = a, this.column = f) : (this.line = a.line, this.column = a.column, this.endLine = f.line, this.endColumn = f.column)), this.setMessage(), Error.captureStackTrace && Error.captureStackTrace(this, r);
    }
    setMessage() {
      this.message = this.plugin ? this.plugin + ": " : "", this.message += this.file ? this.file : "<css input>", typeof this.line < "u" && (this.message += ":" + this.line + ":" + this.column), this.message += ": " + this.reason;
    }
    showSourceCode(s) {
      if (!this.source) return "";
      let a = this.source;
      s == null && (s = e.isColorSupported), t && s && (a = t(a));
      let f = a.split(/\r?\n/), d = Math.max(this.line - 3, 0), l = Math.min(this.line + 2, f.length), p = String(l).length, i, h;
      if (s) {
        let { bold: u, gray: o, red: m } = e.createColors(!0);
        i = (c) => u(m(c)), h = (c) => o(c);
      } else
        i = h = (u) => u;
      return f.slice(d, l).map((u, o) => {
        let m = d + 1 + o, c = " " + (" " + m).slice(-p) + " | ";
        if (m === this.line) {
          let g = h(c.replace(/\d/g, " ")) + u.slice(0, this.column - 1).replace(/[^\t]/g, " ");
          return i(">") + h(c) + u + `
 ` + g + i("^");
        }
        return " " + h(c) + u;
      }).join(`
`);
    }
    toString() {
      let s = this.showSourceCode();
      return s && (s = `

` + s + `
`), this.name + ": " + this.message + s;
    }
  }
  return ar = r, r.default = r, ar;
}
var it = {}, rn;
function os() {
  return rn || (rn = 1, it.isClean = Symbol("isClean"), it.my = Symbol("my")), it;
}
var lr, sn;
function Ii() {
  if (sn) return lr;
  sn = 1;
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
  function t(n) {
    return n[0].toUpperCase() + n.slice(1);
  }
  class r {
    constructor(s) {
      this.builder = s;
    }
    atrule(s, a) {
      let f = "@" + s.name, d = s.params ? this.rawValue(s, "params") : "";
      if (typeof s.raws.afterName < "u" ? f += s.raws.afterName : d && (f += " "), s.nodes)
        this.block(s, f + d);
      else {
        let l = (s.raws.between || "") + (a ? ";" : "");
        this.builder(f + d + l, s);
      }
    }
    beforeAfter(s, a) {
      let f;
      s.type === "decl" ? f = this.raw(s, null, "beforeDecl") : s.type === "comment" ? f = this.raw(s, null, "beforeComment") : a === "before" ? f = this.raw(s, null, "beforeRule") : f = this.raw(s, null, "beforeClose");
      let d = s.parent, l = 0;
      for (; d && d.type !== "root"; )
        l += 1, d = d.parent;
      if (f.includes(`
`)) {
        let p = this.raw(s, null, "indent");
        if (p.length)
          for (let i = 0; i < l; i++) f += p;
      }
      return f;
    }
    block(s, a) {
      let f = this.raw(s, "between", "beforeOpen");
      this.builder(a + f + "{", s, "start");
      let d;
      s.nodes && s.nodes.length ? (this.body(s), d = this.raw(s, "after")) : d = this.raw(s, "after", "emptyBody"), d && this.builder(d), this.builder("}", s, "end");
    }
    body(s) {
      let a = s.nodes.length - 1;
      for (; a > 0 && s.nodes[a].type === "comment"; )
        a -= 1;
      let f = this.raw(s, "semicolon");
      for (let d = 0; d < s.nodes.length; d++) {
        let l = s.nodes[d], p = this.raw(l, "before");
        p && this.builder(p), this.stringify(l, a !== d || f);
      }
    }
    comment(s) {
      let a = this.raw(s, "left", "commentLeft"), f = this.raw(s, "right", "commentRight");
      this.builder("/*" + a + s.text + f + "*/", s);
    }
    decl(s, a) {
      let f = this.raw(s, "between", "colon"), d = s.prop + f + this.rawValue(s, "value");
      s.important && (d += s.raws.important || " !important"), a && (d += ";"), this.builder(d, s);
    }
    document(s) {
      this.body(s);
    }
    raw(s, a, f) {
      let d;
      if (f || (f = a), a && (d = s.raws[a], typeof d < "u"))
        return d;
      let l = s.parent;
      if (f === "before" && (!l || l.type === "root" && l.first === s || l && l.type === "document"))
        return "";
      if (!l) return e[f];
      let p = s.root();
      if (p.rawCache || (p.rawCache = {}), typeof p.rawCache[f] < "u")
        return p.rawCache[f];
      if (f === "before" || f === "after")
        return this.beforeAfter(s, f);
      {
        let i = "raw" + t(f);
        this[i] ? d = this[i](p, s) : p.walk((h) => {
          if (d = h.raws[a], typeof d < "u") return !1;
        });
      }
      return typeof d > "u" && (d = e[f]), p.rawCache[f] = d, d;
    }
    rawBeforeClose(s) {
      let a;
      return s.walk((f) => {
        if (f.nodes && f.nodes.length > 0 && typeof f.raws.after < "u")
          return a = f.raws.after, a.includes(`
`) && (a = a.replace(/[^\n]+$/, "")), !1;
      }), a && (a = a.replace(/\S/g, "")), a;
    }
    rawBeforeComment(s, a) {
      let f;
      return s.walkComments((d) => {
        if (typeof d.raws.before < "u")
          return f = d.raws.before, f.includes(`
`) && (f = f.replace(/[^\n]+$/, "")), !1;
      }), typeof f > "u" ? f = this.raw(a, null, "beforeDecl") : f && (f = f.replace(/\S/g, "")), f;
    }
    rawBeforeDecl(s, a) {
      let f;
      return s.walkDecls((d) => {
        if (typeof d.raws.before < "u")
          return f = d.raws.before, f.includes(`
`) && (f = f.replace(/[^\n]+$/, "")), !1;
      }), typeof f > "u" ? f = this.raw(a, null, "beforeRule") : f && (f = f.replace(/\S/g, "")), f;
    }
    rawBeforeOpen(s) {
      let a;
      return s.walk((f) => {
        if (f.type !== "decl" && (a = f.raws.between, typeof a < "u"))
          return !1;
      }), a;
    }
    rawBeforeRule(s) {
      let a;
      return s.walk((f) => {
        if (f.nodes && (f.parent !== s || s.first !== f) && typeof f.raws.before < "u")
          return a = f.raws.before, a.includes(`
`) && (a = a.replace(/[^\n]+$/, "")), !1;
      }), a && (a = a.replace(/\S/g, "")), a;
    }
    rawColon(s) {
      let a;
      return s.walkDecls((f) => {
        if (typeof f.raws.between < "u")
          return a = f.raws.between.replace(/[^\s:]/g, ""), !1;
      }), a;
    }
    rawEmptyBody(s) {
      let a;
      return s.walk((f) => {
        if (f.nodes && f.nodes.length === 0 && (a = f.raws.after, typeof a < "u"))
          return !1;
      }), a;
    }
    rawIndent(s) {
      if (s.raws.indent) return s.raws.indent;
      let a;
      return s.walk((f) => {
        let d = f.parent;
        if (d && d !== s && d.parent && d.parent === s && typeof f.raws.before < "u") {
          let l = f.raws.before.split(`
`);
          return a = l[l.length - 1], a = a.replace(/\S/g, ""), !1;
        }
      }), a;
    }
    rawSemicolon(s) {
      let a;
      return s.walk((f) => {
        if (f.nodes && f.nodes.length && f.last.type === "decl" && (a = f.raws.semicolon, typeof a < "u"))
          return !1;
      }), a;
    }
    rawValue(s, a) {
      let f = s[a], d = s.raws[a];
      return d && d.value === f ? d.raw : f;
    }
    root(s) {
      this.body(s), s.raws.after && this.builder(s.raws.after);
    }
    rule(s) {
      this.block(s, this.rawValue(s, "selector")), s.raws.ownSemicolon && this.builder(s.raws.ownSemicolon, s, "end");
    }
    stringify(s, a) {
      if (!this[s.type])
        throw new Error(
          "Unknown AST node type " + s.type + ". Maybe you need to change PostCSS stringifier."
        );
      this[s.type](s, a);
    }
  }
  return lr = r, r.default = r, lr;
}
var ur, nn;
function Ot() {
  if (nn) return ur;
  nn = 1;
  let e = Ii();
  function t(r, n) {
    new e(n).stringify(r);
  }
  return ur = t, t.default = t, ur;
}
var cr, on;
function Mt() {
  if (on) return cr;
  on = 1;
  let { isClean: e, my: t } = os(), r = is(), n = Ii(), s = Ot();
  function a(d, l) {
    let p = new d.constructor();
    for (let i in d) {
      if (!Object.prototype.hasOwnProperty.call(d, i) || i === "proxyCache") continue;
      let h = d[i], u = typeof h;
      i === "parent" && u === "object" ? l && (p[i] = l) : i === "source" ? p[i] = h : Array.isArray(h) ? p[i] = h.map((o) => a(o, p)) : (u === "object" && h !== null && (h = a(h)), p[i] = h);
    }
    return p;
  }
  class f {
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
      let p = a(this);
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
      return new r(l);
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
      for (let o = 0; o < l; o++)
        i[o] === `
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
      return new n().raw(this, l, p);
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
      for (let o in this) {
        if (!Object.prototype.hasOwnProperty.call(this, o) || o === "parent" || o === "proxyCache") continue;
        let m = this[o];
        if (Array.isArray(m))
          i[o] = m.map((c) => typeof c == "object" && c.toJSON ? c.toJSON(null, p) : c);
        else if (typeof m == "object" && m.toJSON)
          i[o] = m.toJSON(null, p);
        else if (o === "source") {
          let c = p.get(m.input);
          c == null && (c = u, p.set(m.input, u), u++), i[o] = {
            end: m.end,
            inputId: c,
            start: m.start
          };
        } else
          i[o] = m;
      }
      return h && (i.inputs = [...p.keys()].map((o) => o.toJSON())), i;
    }
    toProxy() {
      return this.proxyCache || (this.proxyCache = new Proxy(this, this.getProxyProcessor())), this.proxyCache;
    }
    toString(l = s) {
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
  return cr = f, f.default = f, cr;
}
var fr, an;
function It() {
  if (an) return fr;
  an = 1;
  let e = Mt();
  class t extends e {
    constructor(n) {
      n && typeof n.value < "u" && typeof n.value != "string" && (n = { ...n, value: String(n.value) }), super(n), this.type = "decl";
    }
    get variable() {
      return this.prop.startsWith("--") || this.prop[0] === "$";
    }
  }
  return fr = t, t.default = t, fr;
}
var hr, ln;
function $a() {
  if (ln) return hr;
  ln = 1;
  let e = "useandom-26T198340PX75pxJACKVERYMINDBUSHWOLF_GQZbfghjklqvwyzrict";
  return hr = { nanoid: (n = 21) => {
    let s = "", a = n;
    for (; a--; )
      s += e[Math.random() * 64 | 0];
    return s;
  }, customAlphabet: (n, s = 21) => (a = s) => {
    let f = "", d = a;
    for (; d--; )
      f += n[Math.random() * n.length | 0];
    return f;
  } }, hr;
}
var dr, un;
function Ai() {
  if (un) return dr;
  un = 1;
  let { SourceMapConsumer: e, SourceMapGenerator: t } = ye, { existsSync: r, readFileSync: n } = ye, { dirname: s, join: a } = ye;
  function f(l) {
    return Buffer ? Buffer.from(l, "base64").toString() : window.atob(l);
  }
  class d {
    constructor(p, i) {
      if (i.map === !1) return;
      this.loadAnnotation(p), this.inline = this.startWith(this.annotation, "data:");
      let h = i.map ? i.map.prev : void 0, u = this.loadMap(i.from, h);
      !this.mapFile && i.from && (this.mapFile = i.from), this.mapFile && (this.root = s(this.mapFile)), u && (this.text = u);
    }
    consumer() {
      return this.consumerCache || (this.consumerCache = new e(this.text)), this.consumerCache;
    }
    decodeInline(p) {
      let i = /^data:application\/json;charset=utf-?8;base64,/, h = /^data:application\/json;base64,/, u = /^data:application\/json;charset=utf-?8,/, o = /^data:application\/json,/;
      if (u.test(p) || o.test(p))
        return decodeURIComponent(p.substr(RegExp.lastMatch.length));
      if (i.test(p) || h.test(p))
        return f(p.substr(RegExp.lastMatch.length));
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
      if (this.root = s(p), r(p))
        return this.mapFile = p, n(p, "utf-8").toString().trim();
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
          return p && (h = a(s(p), h)), this.loadFile(h);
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
  return dr = d, d.default = d, dr;
}
var pr, cn;
function At() {
  if (cn) return pr;
  cn = 1;
  let { SourceMapConsumer: e, SourceMapGenerator: t } = ye, { fileURLToPath: r, pathToFileURL: n } = ye, { isAbsolute: s, resolve: a } = ye, { nanoid: f } = /* @__PURE__ */ $a(), d = ye, l = is(), p = Ai(), i = Symbol("fromOffsetCache"), h = !!(e && t), u = !!(a && s);
  class o {
    constructor(c, g = {}) {
      if (c === null || typeof c > "u" || typeof c == "object" && !c.toString)
        throw new Error(`PostCSS received ${c} instead of CSS string`);
      if (this.css = c.toString(), this.css[0] === "\uFEFF" || this.css[0] === "￾" ? (this.hasBOM = !0, this.css = this.css.slice(1)) : this.hasBOM = !1, g.from && (!u || /^\w+:\/\//.test(g.from) || s(g.from) ? this.file = g.from : this.file = a(g.from)), u && h) {
        let v = new p(this.css, g);
        if (v.text) {
          this.map = v;
          let b = v.consumer().file;
          !this.file && b && (this.file = this.mapResolve(b));
        }
      }
      this.file || (this.id = "<input css " + f(6) + ">"), this.map && (this.map.file = this.from);
    }
    error(c, g, v, b = {}) {
      let S, R, w;
      if (g && typeof g == "object") {
        let C = g, E = v;
        if (typeof C.offset == "number") {
          let I = this.fromOffset(C.offset);
          g = I.line, v = I.col;
        } else
          g = C.line, v = C.column;
        if (typeof E.offset == "number") {
          let I = this.fromOffset(E.offset);
          R = I.line, w = I.col;
        } else
          R = E.line, w = E.column;
      } else if (!v) {
        let C = this.fromOffset(g);
        g = C.line, v = C.col;
      }
      let y = this.origin(g, v, R, w);
      return y ? S = new l(
        c,
        y.endLine === void 0 ? y.line : { column: y.column, line: y.line },
        y.endLine === void 0 ? y.column : { column: y.endColumn, line: y.endLine },
        y.source,
        y.file,
        b.plugin
      ) : S = new l(
        c,
        R === void 0 ? g : { column: v, line: g },
        R === void 0 ? v : { column: w, line: R },
        this.css,
        this.file,
        b.plugin
      ), S.input = { column: v, endColumn: w, endLine: R, line: g, source: this.css }, this.file && (n && (S.input.url = n(this.file).toString()), S.input.file = this.file), S;
    }
    fromOffset(c) {
      let g, v;
      if (this[i])
        v = this[i];
      else {
        let S = this.css.split(`
`);
        v = new Array(S.length);
        let R = 0;
        for (let w = 0, y = S.length; w < y; w++)
          v[w] = R, R += S[w].length + 1;
        this[i] = v;
      }
      g = v[v.length - 1];
      let b = 0;
      if (c >= g)
        b = v.length - 1;
      else {
        let S = v.length - 2, R;
        for (; b < S; )
          if (R = b + (S - b >> 1), c < v[R])
            S = R - 1;
          else if (c >= v[R + 1])
            b = R + 1;
          else {
            b = R;
            break;
          }
      }
      return {
        col: c - v[b] + 1,
        line: b + 1
      };
    }
    mapResolve(c) {
      return /^\w+:\/\//.test(c) ? c : a(this.map.consumer().sourceRoot || this.map.root || ".", c);
    }
    origin(c, g, v, b) {
      if (!this.map) return !1;
      let S = this.map.consumer(), R = S.originalPositionFor({ column: g, line: c });
      if (!R.source) return !1;
      let w;
      typeof v == "number" && (w = S.originalPositionFor({ column: b, line: v }));
      let y;
      s(R.source) ? y = n(R.source) : y = new URL(
        R.source,
        this.map.consumer().sourceRoot || n(this.map.mapFile)
      );
      let C = {
        column: R.column,
        endColumn: w && w.column,
        endLine: w && w.line,
        line: R.line,
        url: y.toString()
      };
      if (y.protocol === "file:")
        if (r)
          C.file = r(y);
        else
          throw new Error("file: protocol is not available in this PostCSS build");
      let E = S.sourceContentFor(R.source);
      return E && (C.source = E), C;
    }
    toJSON() {
      let c = {};
      for (let g of ["hasBOM", "css", "file", "id"])
        this[g] != null && (c[g] = this[g]);
      return this.map && (c.map = { ...this.map }, c.map.consumerCache && (c.map.consumerCache = void 0)), c;
    }
    get from() {
      return this.file || this.id;
    }
  }
  return pr = o, o.default = o, d && d.registerInput && d.registerInput(o), pr;
}
var mr, fn;
function ki() {
  if (fn) return mr;
  fn = 1;
  let { SourceMapConsumer: e, SourceMapGenerator: t } = ye, { dirname: r, relative: n, resolve: s, sep: a } = ye, { pathToFileURL: f } = ye, d = At(), l = !!(e && t), p = !!(r && s && n && a);
  class i {
    constructor(u, o, m, c) {
      this.stringify = u, this.mapOpts = m.map || {}, this.root = o, this.opts = m, this.css = c, this.originalCSS = c, this.usesFileUrls = !this.mapOpts.from && this.mapOpts.absolute, this.memoizedFileURLs = /* @__PURE__ */ new Map(), this.memoizedPaths = /* @__PURE__ */ new Map(), this.memoizedURLs = /* @__PURE__ */ new Map();
    }
    addAnnotation() {
      let u;
      this.isInline() ? u = "data:application/json;base64," + this.toBase64(this.map.toString()) : typeof this.mapOpts.annotation == "string" ? u = this.mapOpts.annotation : typeof this.mapOpts.annotation == "function" ? u = this.mapOpts.annotation(this.opts.to, this.root) : u = this.outputFile() + ".map";
      let o = `
`;
      this.css.includes(`\r
`) && (o = `\r
`), this.css += o + "/*# sourceMappingURL=" + u + " */";
    }
    applyPrevMaps() {
      for (let u of this.previous()) {
        let o = this.toUrl(this.path(u.file)), m = u.root || r(u.file), c;
        this.mapOpts.sourcesContent === !1 ? (c = new e(u.text), c.sourcesContent && (c.sourcesContent = null)) : c = u.consumer(), this.map.applySourceMap(c, o, this.toUrl(this.path(m)));
      }
    }
    clearAnnotation() {
      if (this.mapOpts.annotation !== !1)
        if (this.root) {
          let u;
          for (let o = this.root.nodes.length - 1; o >= 0; o--)
            u = this.root.nodes[o], u.type === "comment" && u.text.indexOf("# sourceMappingURL=") === 0 && this.root.removeChild(o);
        } else this.css && (this.css = this.css.replace(/\n*?\/\*#[\S\s]*?\*\/$/gm, ""));
    }
    generate() {
      if (this.clearAnnotation(), p && l && this.isMap())
        return this.generateMap();
      {
        let u = "";
        return this.stringify(this.root, (o) => {
          u += o;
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
      let u = 1, o = 1, m = "<no source>", c = {
        generated: { column: 0, line: 0 },
        original: { column: 0, line: 0 },
        source: ""
      }, g, v;
      this.stringify(this.root, (b, S, R) => {
        if (this.css += b, S && R !== "end" && (c.generated.line = u, c.generated.column = o - 1, S.source && S.source.start ? (c.source = this.sourcePath(S), c.original.line = S.source.start.line, c.original.column = S.source.start.column - 1, this.map.addMapping(c)) : (c.source = m, c.original.line = 1, c.original.column = 0, this.map.addMapping(c))), g = b.match(/\n/g), g ? (u += g.length, v = b.lastIndexOf(`
`), o = b.length - v) : o += b.length, S && R !== "start") {
          let w = S.parent || { raws: {} };
          (!(S.type === "decl" || S.type === "atrule" && !S.nodes) || S !== w.last || w.raws.semicolon) && (S.source && S.source.end ? (c.source = this.sourcePath(S), c.original.line = S.source.end.line, c.original.column = S.source.end.column - 1, c.generated.line = u, c.generated.column = o - 2, this.map.addMapping(c)) : (c.source = m, c.original.line = 1, c.original.column = 0, c.generated.line = u, c.generated.column = o - 1, this.map.addMapping(c)));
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
      return typeof u < "u" && u !== !0 ? !1 : this.previous().length ? this.previous().some((o) => o.inline) : !0;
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
      let o = this.memoizedPaths.get(u);
      if (o) return o;
      let m = this.opts.to ? r(this.opts.to) : ".";
      typeof this.mapOpts.annotation == "string" && (m = r(s(m, this.mapOpts.annotation)));
      let c = n(m, u);
      return this.memoizedPaths.set(u, c), c;
    }
    previous() {
      if (!this.previousMaps)
        if (this.previousMaps = [], this.root)
          this.root.walk((u) => {
            if (u.source && u.source.input.map) {
              let o = u.source.input.map;
              this.previousMaps.includes(o) || this.previousMaps.push(o);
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
        this.root.walk((o) => {
          if (o.source) {
            let m = o.source.input.from;
            if (m && !u[m]) {
              u[m] = !0;
              let c = this.usesFileUrls ? this.toFileUrl(m) : this.toUrl(this.path(m));
              this.map.setSourceContent(c, o.source.input.css);
            }
          }
        });
      else if (this.css) {
        let o = this.opts.from ? this.toUrl(this.path(this.opts.from)) : "<no source>";
        this.map.setSourceContent(o, this.css);
      }
    }
    sourcePath(u) {
      return this.mapOpts.from ? this.toUrl(this.mapOpts.from) : this.usesFileUrls ? this.toFileUrl(u.source.input.from) : this.toUrl(this.path(u.source.input.from));
    }
    toBase64(u) {
      return Buffer ? Buffer.from(u).toString("base64") : window.btoa(unescape(encodeURIComponent(u)));
    }
    toFileUrl(u) {
      let o = this.memoizedFileURLs.get(u);
      if (o) return o;
      if (f) {
        let m = f(u).toString();
        return this.memoizedFileURLs.set(u, m), m;
      } else
        throw new Error(
          "`map.absolute` option is not available in this PostCSS build"
        );
    }
    toUrl(u) {
      let o = this.memoizedURLs.get(u);
      if (o) return o;
      a === "\\" && (u = u.replace(/\\/g, "/"));
      let m = encodeURI(u).replace(/[#?]/g, encodeURIComponent);
      return this.memoizedURLs.set(u, m), m;
    }
  }
  return mr = i, mr;
}
var gr, hn;
function kt() {
  if (hn) return gr;
  hn = 1;
  let e = Mt();
  class t extends e {
    constructor(n) {
      super(n), this.type = "comment";
    }
  }
  return gr = t, t.default = t, gr;
}
var yr, dn;
function Ae() {
  if (dn) return yr;
  dn = 1;
  let { isClean: e, my: t } = os(), r = It(), n = kt(), s = Mt(), a, f, d, l;
  function p(u) {
    return u.map((o) => (o.nodes && (o.nodes = p(o.nodes)), delete o.source, o));
  }
  function i(u) {
    if (u[e] = !1, u.proxyOf.nodes)
      for (let o of u.proxyOf.nodes)
        i(o);
  }
  class h extends s {
    append(...o) {
      for (let m of o) {
        let c = this.normalize(m, this.last);
        for (let g of c) this.proxyOf.nodes.push(g);
      }
      return this.markDirty(), this;
    }
    cleanRaws(o) {
      if (super.cleanRaws(o), this.nodes)
        for (let m of this.nodes) m.cleanRaws(o);
    }
    each(o) {
      if (!this.proxyOf.nodes) return;
      let m = this.getIterator(), c, g;
      for (; this.indexes[m] < this.proxyOf.nodes.length && (c = this.indexes[m], g = o(this.proxyOf.nodes[c], c), g !== !1); )
        this.indexes[m] += 1;
      return delete this.indexes[m], g;
    }
    every(o) {
      return this.nodes.every(o);
    }
    getIterator() {
      this.lastEach || (this.lastEach = 0), this.indexes || (this.indexes = {}), this.lastEach += 1;
      let o = this.lastEach;
      return this.indexes[o] = 0, o;
    }
    getProxyProcessor() {
      return {
        get(o, m) {
          return m === "proxyOf" ? o : o[m] ? m === "each" || typeof m == "string" && m.startsWith("walk") ? (...c) => o[m](
            ...c.map((g) => typeof g == "function" ? (v, b) => g(v.toProxy(), b) : g)
          ) : m === "every" || m === "some" ? (c) => o[m](
            (g, ...v) => c(g.toProxy(), ...v)
          ) : m === "root" ? () => o.root().toProxy() : m === "nodes" ? o.nodes.map((c) => c.toProxy()) : m === "first" || m === "last" ? o[m].toProxy() : o[m] : o[m];
        },
        set(o, m, c) {
          return o[m] === c || (o[m] = c, (m === "name" || m === "params" || m === "selector") && o.markDirty()), !0;
        }
      };
    }
    index(o) {
      return typeof o == "number" ? o : (o.proxyOf && (o = o.proxyOf), this.proxyOf.nodes.indexOf(o));
    }
    insertAfter(o, m) {
      let c = this.index(o), g = this.normalize(m, this.proxyOf.nodes[c]).reverse();
      c = this.index(o);
      for (let b of g) this.proxyOf.nodes.splice(c + 1, 0, b);
      let v;
      for (let b in this.indexes)
        v = this.indexes[b], c < v && (this.indexes[b] = v + g.length);
      return this.markDirty(), this;
    }
    insertBefore(o, m) {
      let c = this.index(o), g = c === 0 ? "prepend" : !1, v = this.normalize(m, this.proxyOf.nodes[c], g).reverse();
      c = this.index(o);
      for (let S of v) this.proxyOf.nodes.splice(c, 0, S);
      let b;
      for (let S in this.indexes)
        b = this.indexes[S], c <= b && (this.indexes[S] = b + v.length);
      return this.markDirty(), this;
    }
    normalize(o, m) {
      if (typeof o == "string")
        o = p(a(o).nodes);
      else if (typeof o > "u")
        o = [];
      else if (Array.isArray(o)) {
        o = o.slice(0);
        for (let g of o)
          g.parent && g.parent.removeChild(g, "ignore");
      } else if (o.type === "root" && this.type !== "document") {
        o = o.nodes.slice(0);
        for (let g of o)
          g.parent && g.parent.removeChild(g, "ignore");
      } else if (o.type)
        o = [o];
      else if (o.prop) {
        if (typeof o.value > "u")
          throw new Error("Value field is missed in node creation");
        typeof o.value != "string" && (o.value = String(o.value)), o = [new r(o)];
      } else if (o.selector)
        o = [new f(o)];
      else if (o.name)
        o = [new d(o)];
      else if (o.text)
        o = [new n(o)];
      else
        throw new Error("Unknown node type in node creation");
      return o.map((g) => (g[t] || h.rebuild(g), g = g.proxyOf, g.parent && g.parent.removeChild(g), g[e] && i(g), typeof g.raws.before > "u" && m && typeof m.raws.before < "u" && (g.raws.before = m.raws.before.replace(/\S/g, "")), g.parent = this.proxyOf, g));
    }
    prepend(...o) {
      o = o.reverse();
      for (let m of o) {
        let c = this.normalize(m, this.first, "prepend").reverse();
        for (let g of c) this.proxyOf.nodes.unshift(g);
        for (let g in this.indexes)
          this.indexes[g] = this.indexes[g] + c.length;
      }
      return this.markDirty(), this;
    }
    push(o) {
      return o.parent = this, this.proxyOf.nodes.push(o), this;
    }
    removeAll() {
      for (let o of this.proxyOf.nodes) o.parent = void 0;
      return this.proxyOf.nodes = [], this.markDirty(), this;
    }
    removeChild(o) {
      o = this.index(o), this.proxyOf.nodes[o].parent = void 0, this.proxyOf.nodes.splice(o, 1);
      let m;
      for (let c in this.indexes)
        m = this.indexes[c], m >= o && (this.indexes[c] = m - 1);
      return this.markDirty(), this;
    }
    replaceValues(o, m, c) {
      return c || (c = m, m = {}), this.walkDecls((g) => {
        m.props && !m.props.includes(g.prop) || m.fast && !g.value.includes(m.fast) || (g.value = g.value.replace(o, c));
      }), this.markDirty(), this;
    }
    some(o) {
      return this.nodes.some(o);
    }
    walk(o) {
      return this.each((m, c) => {
        let g;
        try {
          g = o(m, c);
        } catch (v) {
          throw m.addToError(v);
        }
        return g !== !1 && m.walk && (g = m.walk(o)), g;
      });
    }
    walkAtRules(o, m) {
      return m ? o instanceof RegExp ? this.walk((c, g) => {
        if (c.type === "atrule" && o.test(c.name))
          return m(c, g);
      }) : this.walk((c, g) => {
        if (c.type === "atrule" && c.name === o)
          return m(c, g);
      }) : (m = o, this.walk((c, g) => {
        if (c.type === "atrule")
          return m(c, g);
      }));
    }
    walkComments(o) {
      return this.walk((m, c) => {
        if (m.type === "comment")
          return o(m, c);
      });
    }
    walkDecls(o, m) {
      return m ? o instanceof RegExp ? this.walk((c, g) => {
        if (c.type === "decl" && o.test(c.prop))
          return m(c, g);
      }) : this.walk((c, g) => {
        if (c.type === "decl" && c.prop === o)
          return m(c, g);
      }) : (m = o, this.walk((c, g) => {
        if (c.type === "decl")
          return m(c, g);
      }));
    }
    walkRules(o, m) {
      return m ? o instanceof RegExp ? this.walk((c, g) => {
        if (c.type === "rule" && o.test(c.selector))
          return m(c, g);
      }) : this.walk((c, g) => {
        if (c.type === "rule" && c.selector === o)
          return m(c, g);
      }) : (m = o, this.walk((c, g) => {
        if (c.type === "rule")
          return m(c, g);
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
    a = u;
  }, h.registerRule = (u) => {
    f = u;
  }, h.registerAtRule = (u) => {
    d = u;
  }, h.registerRoot = (u) => {
    l = u;
  }, yr = h, h.default = h, h.rebuild = (u) => {
    u.type === "atrule" ? Object.setPrototypeOf(u, d.prototype) : u.type === "rule" ? Object.setPrototypeOf(u, f.prototype) : u.type === "decl" ? Object.setPrototypeOf(u, r.prototype) : u.type === "comment" ? Object.setPrototypeOf(u, n.prototype) : u.type === "root" && Object.setPrototypeOf(u, l.prototype), u[t] = !0, u.nodes && u.nodes.forEach((o) => {
      h.rebuild(o);
    });
  }, yr;
}
var wr, pn;
function as() {
  if (pn) return wr;
  pn = 1;
  let e = Ae(), t, r;
  class n extends e {
    constructor(a) {
      super({ type: "document", ...a }), this.nodes || (this.nodes = []);
    }
    toResult(a = {}) {
      return new t(new r(), this, a).stringify();
    }
  }
  return n.registerLazyResult = (s) => {
    t = s;
  }, n.registerProcessor = (s) => {
    r = s;
  }, wr = n, n.default = n, wr;
}
var br, mn;
function Ni() {
  if (mn) return br;
  mn = 1;
  let e = {};
  return br = function(r) {
    e[r] || (e[r] = !0, typeof console < "u" && console.warn && console.warn(r));
  }, br;
}
var Sr, gn;
function Li() {
  if (gn) return Sr;
  gn = 1;
  class e {
    constructor(r, n = {}) {
      if (this.type = "warning", this.text = r, n.node && n.node.source) {
        let s = n.node.rangeBy(n);
        this.line = s.start.line, this.column = s.start.column, this.endLine = s.end.line, this.endColumn = s.end.column;
      }
      for (let s in n) this[s] = n[s];
    }
    toString() {
      return this.node ? this.node.error(this.text, {
        index: this.index,
        plugin: this.plugin,
        word: this.word
      }).message : this.plugin ? this.plugin + ": " + this.text : this.text;
    }
  }
  return Sr = e, e.default = e, Sr;
}
var vr, yn;
function ls() {
  if (yn) return vr;
  yn = 1;
  let e = Li();
  class t {
    constructor(n, s, a) {
      this.processor = n, this.messages = [], this.root = s, this.opts = a, this.css = void 0, this.map = void 0;
    }
    toString() {
      return this.css;
    }
    warn(n, s = {}) {
      s.plugin || this.lastPlugin && this.lastPlugin.postcssPlugin && (s.plugin = this.lastPlugin.postcssPlugin);
      let a = new e(n, s);
      return this.messages.push(a), a;
    }
    warnings() {
      return this.messages.filter((n) => n.type === "warning");
    }
    get content() {
      return this.css;
    }
  }
  return vr = t, t.default = t, vr;
}
var Cr, wn;
function Fa() {
  if (wn) return Cr;
  wn = 1;
  const e = 39, t = 34, r = 92, n = 47, s = 10, a = 32, f = 12, d = 9, l = 13, p = 91, i = 93, h = 40, u = 41, o = 123, m = 125, c = 59, g = 42, v = 58, b = 64, S = /[\t\n\f\r "#'()/;[\\\]{}]/g, R = /[\t\n\f\r !"#'():;@[\\\]{}]|\/(?=\*)/g, w = /.[\r\n"'(/\\]/, y = /[\da-f]/i;
  return Cr = function(E, I = {}) {
    let O = E.css.valueOf(), T = I.ignoreErrors, N, x, ae, se, F, B, J, te, X, W, be = O.length, M = 0, de = [], le = [];
    function Ee() {
      return M;
    }
    function k(L) {
      throw E.error("Unclosed " + L, M);
    }
    function P() {
      return le.length === 0 && M >= be;
    }
    function j(L) {
      if (le.length) return le.pop();
      if (M >= be) return;
      let G = L ? L.ignoreUnclosed : !1;
      switch (N = O.charCodeAt(M), N) {
        case s:
        case a:
        case d:
        case l:
        case f: {
          x = M;
          do
            x += 1, N = O.charCodeAt(x);
          while (N === a || N === s || N === d || N === l || N === f);
          W = ["space", O.slice(M, x)], M = x - 1;
          break;
        }
        case p:
        case i:
        case o:
        case m:
        case v:
        case c:
        case u: {
          let q = String.fromCharCode(N);
          W = [q, q, M];
          break;
        }
        case h: {
          if (te = de.length ? de.pop()[1] : "", X = O.charCodeAt(M + 1), te === "url" && X !== e && X !== t && X !== a && X !== s && X !== d && X !== f && X !== l) {
            x = M;
            do {
              if (B = !1, x = O.indexOf(")", x + 1), x === -1)
                if (T || G) {
                  x = M;
                  break;
                } else
                  k("bracket");
              for (J = x; O.charCodeAt(J - 1) === r; )
                J -= 1, B = !B;
            } while (B);
            W = ["brackets", O.slice(M, x + 1), M, x], M = x;
          } else
            x = O.indexOf(")", M + 1), se = O.slice(M, x + 1), x === -1 || w.test(se) ? W = ["(", "(", M] : (W = ["brackets", se, M, x], M = x);
          break;
        }
        case e:
        case t: {
          ae = N === e ? "'" : '"', x = M;
          do {
            if (B = !1, x = O.indexOf(ae, x + 1), x === -1)
              if (T || G) {
                x = M + 1;
                break;
              } else
                k("string");
            for (J = x; O.charCodeAt(J - 1) === r; )
              J -= 1, B = !B;
          } while (B);
          W = ["string", O.slice(M, x + 1), M, x], M = x;
          break;
        }
        case b: {
          S.lastIndex = M + 1, S.test(O), S.lastIndex === 0 ? x = O.length - 1 : x = S.lastIndex - 2, W = ["at-word", O.slice(M, x + 1), M, x], M = x;
          break;
        }
        case r: {
          for (x = M, F = !0; O.charCodeAt(x + 1) === r; )
            x += 1, F = !F;
          if (N = O.charCodeAt(x + 1), F && N !== n && N !== a && N !== s && N !== d && N !== l && N !== f && (x += 1, y.test(O.charAt(x)))) {
            for (; y.test(O.charAt(x + 1)); )
              x += 1;
            O.charCodeAt(x + 1) === a && (x += 1);
          }
          W = ["word", O.slice(M, x + 1), M, x], M = x;
          break;
        }
        default: {
          N === n && O.charCodeAt(M + 1) === g ? (x = O.indexOf("*/", M + 2) + 1, x === 0 && (T || G ? x = O.length : k("comment")), W = ["comment", O.slice(M, x + 1), M, x], M = x) : (R.lastIndex = M + 1, R.test(O), R.lastIndex === 0 ? x = O.length - 1 : x = R.lastIndex - 2, W = ["word", O.slice(M, x + 1), M, x], de.push(W), M = x);
          break;
        }
      }
      return M++, W;
    }
    function re(L) {
      le.push(L);
    }
    return {
      back: re,
      endOfFile: P,
      nextToken: j,
      position: Ee
    };
  }, Cr;
}
var Rr, bn;
function us() {
  if (bn) return Rr;
  bn = 1;
  let e = Ae();
  class t extends e {
    constructor(n) {
      super(n), this.type = "atrule";
    }
    append(...n) {
      return this.proxyOf.nodes || (this.nodes = []), super.append(...n);
    }
    prepend(...n) {
      return this.proxyOf.nodes || (this.nodes = []), super.prepend(...n);
    }
  }
  return Rr = t, t.default = t, e.registerAtRule(t), Rr;
}
var xr, Sn;
function Ke() {
  if (Sn) return xr;
  Sn = 1;
  let e = Ae(), t, r;
  class n extends e {
    constructor(a) {
      super(a), this.type = "root", this.nodes || (this.nodes = []);
    }
    normalize(a, f, d) {
      let l = super.normalize(a);
      if (f) {
        if (d === "prepend")
          this.nodes.length > 1 ? f.raws.before = this.nodes[1].raws.before : delete f.raws.before;
        else if (this.first !== f)
          for (let p of l)
            p.raws.before = f.raws.before;
      }
      return l;
    }
    removeChild(a, f) {
      let d = this.index(a);
      return !f && d === 0 && this.nodes.length > 1 && (this.nodes[1].raws.before = this.nodes[d].raws.before), super.removeChild(a);
    }
    toResult(a = {}) {
      return new t(new r(), this, a).stringify();
    }
  }
  return n.registerLazyResult = (s) => {
    t = s;
  }, n.registerProcessor = (s) => {
    r = s;
  }, xr = n, n.default = n, e.registerRoot(n), xr;
}
var Er, vn;
function Ti() {
  if (vn) return Er;
  vn = 1;
  let e = {
    comma(t) {
      return e.split(t, [","], !0);
    },
    space(t) {
      let r = [" ", `
`, "	"];
      return e.split(t, r);
    },
    split(t, r, n) {
      let s = [], a = "", f = !1, d = 0, l = !1, p = "", i = !1;
      for (let h of t)
        i ? i = !1 : h === "\\" ? i = !0 : l ? h === p && (l = !1) : h === '"' || h === "'" ? (l = !0, p = h) : h === "(" ? d += 1 : h === ")" ? d > 0 && (d -= 1) : d === 0 && r.includes(h) && (f = !0), f ? (a !== "" && s.push(a.trim()), a = "", f = !1) : a += h;
      return (n || a !== "") && s.push(a.trim()), s;
    }
  };
  return Er = e, e.default = e, Er;
}
var Or, Cn;
function cs() {
  if (Cn) return Or;
  Cn = 1;
  let e = Ae(), t = Ti();
  class r extends e {
    constructor(s) {
      super(s), this.type = "rule", this.nodes || (this.nodes = []);
    }
    get selectors() {
      return t.comma(this.selector);
    }
    set selectors(s) {
      let a = this.selector ? this.selector.match(/,\s*/) : null, f = a ? a[0] : "," + this.raw("between", "beforeOpen");
      this.selector = s.join(f);
    }
  }
  return Or = r, r.default = r, e.registerRule(r), Or;
}
var Mr, Rn;
function Ba() {
  if (Rn) return Mr;
  Rn = 1;
  let e = It(), t = Fa(), r = kt(), n = us(), s = Ke(), a = cs();
  const f = {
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
      this.input = i, this.root = new s(), this.current = this.root, this.spaces = "", this.semicolon = !1, this.createTokenizer(), this.root.source = { input: i, start: { column: 1, line: 1, offset: 0 } };
    }
    atrule(i) {
      let h = new n();
      h.name = i[1].slice(1), h.name === "" && this.unnamedAtrule(h, i), this.init(h, i[2]);
      let u, o, m, c = !1, g = !1, v = [], b = [];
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
              for (m = v.length - 1, o = v[m]; o && o[0] === "space"; )
                o = v[--m];
              o && (h.source.end = this.getPosition(o[3] || o[2]), h.source.end.offset++);
            }
            this.end(i);
            break;
          } else
            v.push(i);
        else
          v.push(i);
        if (this.tokenizer.endOfFile()) {
          c = !0;
          break;
        }
      }
      h.raws.between = this.spacesAndCommentsFromEnd(v), v.length ? (h.raws.afterName = this.spacesAndCommentsFromStart(v), this.raw(h, "params", v), c && (i = v[v.length - 1], h.source.end = this.getPosition(i[3] || i[2]), h.source.end.offset++, this.spaces = h.raws.between, h.raws.between = "")) : (h.raws.afterName = "", h.params = ""), g && (h.nodes = [], this.current = h);
    }
    checkMissedSemicolon(i) {
      let h = this.colon(i);
      if (h === !1) return;
      let u = 0, o;
      for (let m = h - 1; m >= 0 && (o = i[m], !(o[0] !== "space" && (u += 1, u === 2))); m--)
        ;
      throw this.input.error(
        "Missed semicolon",
        o[0] === "word" ? o[3] + 1 : o[2]
      );
    }
    colon(i) {
      let h = 0, u, o, m;
      for (let [c, g] of i.entries()) {
        if (u = g, o = u[0], o === "(" && (h += 1), o === ")" && (h -= 1), h === 0 && o === ":")
          if (!m)
            this.doubleColon(u);
          else {
            if (m[0] === "word" && m[1] === "progid")
              continue;
            return c;
          }
        m = u;
      }
      return !1;
    }
    comment(i) {
      let h = new r();
      this.init(h, i[2]), h.source.end = this.getPosition(i[3] || i[2]), h.source.end.offset++;
      let u = i[1].slice(2, -2);
      if (/^\s*$/.test(u))
        h.text = "", h.raws.left = u, h.raws.right = "";
      else {
        let o = u.match(/^(\s*)([^]*\S)(\s*)$/);
        h.text = o[2], h.raws.left = o[1], h.raws.right = o[3];
      }
    }
    createTokenizer() {
      this.tokenizer = t(this.input);
    }
    decl(i, h) {
      let u = new e();
      this.init(u, i[0][2]);
      let o = i[i.length - 1];
      for (o[0] === ";" && (this.semicolon = !0, i.pop()), u.source.end = this.getPosition(
        o[3] || o[2] || d(i)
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
      let c = [], g;
      for (; i.length && (g = i[0][0], !(g !== "space" && g !== "comment")); )
        c.push(i.shift());
      this.precheckMissedSemicolon(i);
      for (let b = i.length - 1; b >= 0; b--) {
        if (m = i[b], m[1].toLowerCase() === "!important") {
          u.important = !0;
          let S = this.stringFrom(i, b);
          S = this.spacesFromEnd(i) + S, S !== " !important" && (u.raws.important = S);
          break;
        } else if (m[1].toLowerCase() === "important") {
          let S = i.slice(0), R = "";
          for (let w = b; w > 0; w--) {
            let y = S[w][0];
            if (R.trim().indexOf("!") === 0 && y !== "space")
              break;
            R = S.pop()[1] + R;
          }
          R.trim().indexOf("!") === 0 && (u.important = !0, u.raws.important = R, i = S);
        }
        if (m[0] !== "space" && m[0] !== "comment")
          break;
      }
      i.some((b) => b[0] !== "space" && b[0] !== "comment") && (u.raws.between += c.map((b) => b[1]).join(""), c = []), this.raw(u, "value", c.concat(i), h), u.value.includes(":") && !h && this.checkMissedSemicolon(i);
    }
    doubleColon(i) {
      throw this.input.error(
        "Double colon",
        { offset: i[2] },
        { offset: i[2] + i[1].length }
      );
    }
    emptyRule(i) {
      let h = new a();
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
      let h = !1, u = null, o = !1, m = null, c = [], g = i[1].startsWith("--"), v = [], b = i;
      for (; b; ) {
        if (u = b[0], v.push(b), u === "(" || u === "[")
          m || (m = b), c.push(u === "(" ? ")" : "]");
        else if (g && o && u === "{")
          m || (m = b), c.push("}");
        else if (c.length === 0)
          if (u === ";")
            if (o) {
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
          } else u === ":" && (o = !0);
        else u === c[c.length - 1] && (c.pop(), c.length === 0 && (m = null));
        b = this.tokenizer.nextToken();
      }
      if (this.tokenizer.endOfFile() && (h = !0), c.length > 0 && this.unclosedBracket(m), h && o) {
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
    raw(i, h, u, o) {
      let m, c, g = u.length, v = "", b = !0, S, R;
      for (let w = 0; w < g; w += 1)
        m = u[w], c = m[0], c === "space" && w === g - 1 && !o ? b = !1 : c === "comment" ? (R = u[w - 1] ? u[w - 1][0] : "empty", S = u[w + 1] ? u[w + 1][0] : "empty", !f[R] && !f[S] ? v.slice(-1) === "," ? b = !1 : v += m[1] : b = !1) : v += m[1];
      if (!b) {
        let w = u.reduce((y, C) => y + C[1], "");
        i.raws[h] = { raw: w, value: v };
      }
      i[h] = v;
    }
    rule(i) {
      i.pop();
      let h = new a();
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
      for (let o = h; o < i.length; o++)
        u += i[o][1];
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
  return Mr = l, Mr;
}
var Ir, xn;
function fs() {
  if (xn) return Ir;
  xn = 1;
  let e = Ae(), t = Ba(), r = At();
  function n(s, a) {
    let f = new r(s, a), d = new t(f);
    try {
      d.parse();
    } catch (l) {
      throw process.env.NODE_ENV !== "production" && l.name === "CssSyntaxError" && a && a.from && (/\.scss$/i.test(a.from) ? l.message += `
You tried to parse SCSS with the standard CSS parser; try again with the postcss-scss parser` : /\.sass/i.test(a.from) ? l.message += `
You tried to parse Sass with the standard CSS parser; try again with the postcss-sass parser` : /\.less$/i.test(a.from) && (l.message += `
You tried to parse Less with the standard CSS parser; try again with the postcss-less parser`)), l;
    }
    return d.root;
  }
  return Ir = n, n.default = n, e.registerParse(n), Ir;
}
var Ar, En;
function _i() {
  if (En) return Ar;
  En = 1;
  let { isClean: e, my: t } = os(), r = ki(), n = Ot(), s = Ae(), a = as(), f = Ni(), d = ls(), l = fs(), p = Ke();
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
  }, o = 0;
  function m(R) {
    return typeof R == "object" && typeof R.then == "function";
  }
  function c(R) {
    let w = !1, y = i[R.type];
    return R.type === "decl" ? w = R.prop.toLowerCase() : R.type === "atrule" && (w = R.name.toLowerCase()), w && R.append ? [
      y,
      y + "-" + w,
      o,
      y + "Exit",
      y + "Exit-" + w
    ] : w ? [y, y + "-" + w, y + "Exit", y + "Exit-" + w] : R.append ? [y, o, y + "Exit"] : [y, y + "Exit"];
  }
  function g(R) {
    let w;
    return R.type === "document" ? w = ["Document", o, "DocumentExit"] : R.type === "root" ? w = ["Root", o, "RootExit"] : w = c(R), {
      eventIndex: 0,
      events: w,
      iterator: 0,
      node: R,
      visitorIndex: 0,
      visitors: []
    };
  }
  function v(R) {
    return R[e] = !1, R.nodes && R.nodes.forEach((w) => v(w)), R;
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
        E && !E[t] && s.rebuild(E);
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
          let E = C.postcssPlugin, I = C.postcssVersion, O = this.result.processor.version, T = I.split("."), N = O.split(".");
          (T[0] !== N[0] || parseInt(T[1]) > parseInt(N[1])) && console.error(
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
      let w = this.result.opts, y = n;
      w.syntax && (y = w.syntax.stringify), w.stringifier && (y = w.stringifier), y.stringify && (y = y.stringify);
      let E = new r(y, this.result.root, this.result.opts).generate();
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
      return process.env.NODE_ENV !== "production" && ("from" in this.opts || f(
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
        let [O, T] = E[y.visitorIndex];
        y.visitorIndex += 1, y.visitorIndex === E.length && (y.visitors = [], y.visitorIndex = 0), this.result.lastPlugin = O;
        try {
          return T(C.toProxy(), this.helpers);
        } catch (N) {
          throw this.handleError(N, C);
        }
      }
      if (y.iterator !== 0) {
        let O = y.iterator, T;
        for (; T = C.nodes[C.indexes[O]]; )
          if (C.indexes[O] += 1, !T[e]) {
            T[e] = !0, w.push(g(T));
            return;
          }
        y.iterator = 0, delete C.indexes[O];
      }
      let I = y.events;
      for (; y.eventIndex < I.length; ) {
        let O = I[y.eventIndex];
        if (y.eventIndex += 1, O === o) {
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
      let y = c(w);
      for (let C of y)
        if (C === o)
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
  return S.registerPostcss = (R) => {
    b = R;
  }, Ar = S, S.default = S, p.registerLazyResult(S), a.registerLazyResult(S), Ar;
}
var kr, On;
function za() {
  if (On) return kr;
  On = 1;
  let e = ki(), t = Ot(), r = Ni(), n = fs();
  const s = ls();
  class a {
    constructor(d, l, p) {
      l = l.toString(), this.stringified = !1, this._processor = d, this._css = l, this._opts = p, this._map = void 0;
      let i, h = t;
      this.result = new s(this._processor, i, this._opts), this.result.css = l;
      let u = this;
      Object.defineProperty(this.result, "root", {
        get() {
          return u.root;
        }
      });
      let o = new e(h, i, this._opts, l);
      if (o.isMap()) {
        let [m, c] = o.generate();
        m && (this.result.css = m), c && (this.result.map = c);
      } else
        o.clearAnnotation(), this.result.css = o.css;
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
      return process.env.NODE_ENV !== "production" && ("from" in this._opts || r(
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
      let d, l = n;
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
  return kr = a, a.default = a, kr;
}
var Nr, Mn;
function Wa() {
  if (Mn) return Nr;
  Mn = 1;
  let e = za(), t = _i(), r = as(), n = Ke();
  class s {
    constructor(f = []) {
      this.version = "8.4.38", this.plugins = this.normalize(f);
    }
    normalize(f) {
      let d = [];
      for (let l of f)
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
    process(f, d = {}) {
      return !this.plugins.length && !d.parser && !d.stringifier && !d.syntax ? new e(this, f, d) : new t(this, f, d);
    }
    use(f) {
      return this.plugins = this.plugins.concat(this.normalize([f])), this;
    }
  }
  return Nr = s, s.default = s, n.registerProcessor(s), r.registerProcessor(s), Nr;
}
var Lr, In;
function qa() {
  if (In) return Lr;
  In = 1;
  let e = It(), t = Ai(), r = kt(), n = us(), s = At(), a = Ke(), f = cs();
  function d(l, p) {
    if (Array.isArray(l)) return l.map((u) => d(u));
    let { inputs: i, ...h } = l;
    if (i) {
      p = [];
      for (let u of i) {
        let o = { ...u, __proto__: s.prototype };
        o.map && (o.map = {
          ...o.map,
          __proto__: t.prototype
        }), p.push(o);
      }
    }
    if (h.nodes && (h.nodes = l.nodes.map((u) => d(u, p))), h.source) {
      let { inputId: u, ...o } = h.source;
      h.source = o, u != null && (h.source.input = p[u]);
    }
    if (h.type === "root")
      return new a(h);
    if (h.type === "decl")
      return new e(h);
    if (h.type === "rule")
      return new f(h);
    if (h.type === "comment")
      return new r(h);
    if (h.type === "atrule")
      return new n(h);
    throw new Error("Unknown node type: " + l.type);
  }
  return Lr = d, d.default = d, Lr;
}
var Tr, An;
function ja() {
  if (An) return Tr;
  An = 1;
  let e = is(), t = It(), r = _i(), n = Ae(), s = Wa(), a = Ot(), f = qa(), d = as(), l = Li(), p = kt(), i = us(), h = ls(), u = At(), o = fs(), m = Ti(), c = cs(), g = Ke(), v = Mt();
  function b(...S) {
    return S.length === 1 && Array.isArray(S[0]) && (S = S[0]), new s(S);
  }
  return b.plugin = function(R, w) {
    let y = !1;
    function C(...I) {
      console && console.warn && !y && (y = !0, console.warn(
        R + `: postcss.plugin was deprecated. Migration guide:
https://evilmartians.com/chronicles/postcss-8-plugin-migration`
      ), process.env.LANG && process.env.LANG.startsWith("cn") && console.warn(
        R + `: 里面 postcss.plugin 被弃用. 迁移指南:
https://www.w3ctech.com/topic/2226`
      ));
      let O = w(...I);
      return O.postcssPlugin = R, O.postcssVersion = new s().version, O;
    }
    let E;
    return Object.defineProperty(C, "postcss", {
      get() {
        return E || (E = C()), E;
      }
    }), C.process = function(I, O, T) {
      return b([C(T)]).process(I, O);
    }, C;
  }, b.stringify = a, b.parse = o, b.fromJSON = f, b.list = m, b.comment = (S) => new p(S), b.atRule = (S) => new i(S), b.decl = (S) => new t(S), b.rule = (S) => new c(S), b.root = (S) => new g(S), b.document = (S) => new d(S), b.CssSyntaxError = e, b.Declaration = t, b.Container = n, b.Processor = s, b.Document = d, b.Comment = p, b.Warning = l, b.AtRule = i, b.Result = h, b.Input = u, b.Rule = c, b.Root = g, b.Node = v, r.registerPostcss(b), Tr = b, b.default = b, Tr;
}
var Ha = ja();
const K = /* @__PURE__ */ Ta(Ha);
K.stringify;
K.fromJSON;
K.plugin;
K.parse;
K.list;
K.document;
K.comment;
K.atRule;
K.rule;
K.decl;
K.root;
K.CssSyntaxError;
K.Declaration;
K.Container;
K.Processor;
K.Document;
K.Comment;
K.Warning;
K.AtRule;
K.Result;
K.Input;
K.Rule;
K.Root;
K.Node;
class hs {
  // eslint-disable-next-line @typescript-eslint/no-unused-vars, @typescript-eslint/no-explicit-any
  constructor(...t) {
    pe(this, "parentElement", null), pe(this, "parentNode", null), pe(this, "ownerDocument"), pe(this, "firstChild", null), pe(this, "lastChild", null), pe(this, "previousSibling", null), pe(this, "nextSibling", null), pe(this, "ELEMENT_NODE", 1), pe(this, "TEXT_NODE", 3), pe(this, "nodeType"), pe(this, "nodeName"), pe(this, "RRNodeType");
  }
  get childNodes() {
    const t = [];
    let r = this.firstChild;
    for (; r; )
      t.push(r), r = r.nextSibling;
    return t;
  }
  contains(t) {
    if (t instanceof hs) {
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
  insertBefore(t, r) {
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
const kn = {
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
}, Nn = {
  Node: ["contains", "getRootNode"],
  ShadowRoot: ["getSelection"],
  Element: [],
  MutationObserver: ["constructor"]
}, ot = {}, Pi = {}, Ga = () => !!globalThis.Zone;
function ds(e) {
  if (ot[e])
    return ot[e];
  const t = globalThis[e], r = t.prototype, n = e in kn ? kn[e] : void 0, s = !!(n && // @ts-expect-error 2345
  n.every(
    (d) => {
      var l, p;
      return !!((p = (l = Object.getOwnPropertyDescriptor(r, d)) == null ? void 0 : l.get) != null && p.toString().includes("[native code]"));
    }
  )), a = e in Nn ? Nn[e] : void 0, f = !!(a && a.every(
    // @ts-expect-error 2345
    (d) => {
      var l;
      return typeof r[d] == "function" && ((l = r[d]) == null ? void 0 : l.toString().includes("[native code]"));
    }
  ));
  if (s && f && !Ga())
    return ot[e] = t.prototype, t.prototype;
  try {
    const d = document.createElement("iframe");
    d.style.display = "none", document.body.appendChild(d);
    const l = d.contentWindow;
    if (!l) return t.prototype;
    const p = l[e].prototype;
    if (!p)
      return d.remove(), r;
    const i = navigator.userAgent;
    return i.includes("Safari") && !i.includes("Chrome") ? (d.classList.add("rr-block"), d.setAttribute("__rrwebUntaintedMutationObserver", ""), Pi[e] = () => d.remove()) : d.remove(), ot[e] = p;
  } catch {
    return r;
  }
}
const _r = {};
function he(e, t, r) {
  var n, s;
  const a = (n = _r[e]) == null ? void 0 : n[r];
  if (a) return a.call(t);
  const f = ds(e), d = (s = Object.getOwnPropertyDescriptor(
    f,
    r
  )) == null ? void 0 : s.get;
  return d ? ((_r[e] || (_r[e] = {}))[r] = d, d.call(t)) : t[r];
}
const Pr = {};
function Di(e, t, r) {
  const n = `${e}.${String(r)}`;
  if (Pr[n])
    return Pr[n].bind(
      t
    );
  const a = ds(e)[r];
  return typeof a != "function" ? t[r] : (Pr[n] = a, a.bind(t));
}
function Va(e) {
  return he("Node", e, "ownerDocument");
}
function Ja(e) {
  return he("Node", e, "childNodes");
}
function Ya(e) {
  return he("Node", e, "parentNode");
}
function Ka(e) {
  return he("Node", e, "parentElement");
}
function Xa(e) {
  return he("Node", e, "textContent");
}
function Qa(e) {
  return he("Node", e, "firstChild");
}
function Za(e) {
  return he("Node", e, "lastChild");
}
function el(e) {
  return he("Node", e, "nextSibling");
}
function tl(e) {
  return he("Node", e, "previousSibling");
}
function rl(e, t) {
  return Di("Node", e, "contains")(t);
}
function sl(e) {
  return Di("Node", e, "getRootNode")();
}
function nl(e) {
  return !e || !("host" in e) ? null : he("ShadowRoot", e, "host");
}
function il(e) {
  return e.styleSheets;
}
function ol(e) {
  return !e || !("shadowRoot" in e) ? null : he("Element", e, "shadowRoot");
}
function al(e, t) {
  return he("Element", e, "querySelector")(t);
}
function ll(e, t) {
  return he("Element", e, "querySelectorAll")(t);
}
function Ui() {
  return [
    ds("MutationObserver").constructor,
    Pi.MutationObserver ?? (() => {
    })
  ];
}
let Ve = Date.now;
/* @__PURE__ */ /[1-9][0-9]{12}/.test(Date.now().toString()) || (Ve = () => (/* @__PURE__ */ new Date()).getTime());
function ke(e, t, r) {
  try {
    if (!(t in e))
      return () => {
      };
    const n = e[t], s = r(n);
    return typeof s == "function" && (s.prototype = s.prototype || {}, Object.defineProperties(s, {
      __rrweb_original__: {
        enumerable: !1,
        value: n
      }
    })), e[t] = s, () => {
      e[t] = n;
    };
  } catch {
    return () => {
    };
  }
}
const _ = {
  ownerDocument: Va,
  childNodes: Ja,
  parentNode: Ya,
  parentElement: Ka,
  textContent: Xa,
  firstChild: Qa,
  lastChild: Za,
  nextSibling: el,
  previousSibling: tl,
  contains: rl,
  getRootNode: sl,
  host: nl,
  styleSheets: il,
  shadowRoot: ol,
  querySelector: al,
  querySelectorAll: ll,
  nowTimestamp: Ve,
  mutationObserverCtor: Ui,
  patch: ke
};
function ie(e, t, r = document) {
  const n = { capture: !0, passive: !0 };
  return r.addEventListener(e, t, n), () => r.removeEventListener(e, t, n);
}
const Pe = `Please stop import mirror directly. Instead of that,\r
now you can use replayer.getMirror() to access the mirror instance of a replayer,\r
or you can use record.mirror to access the mirror instance during recording.`;
let Ln = {
  map: {},
  getId() {
    return console.error(Pe), -1;
  },
  getNode() {
    return console.error(Pe), null;
  },
  removeNodeFromMap() {
    console.error(Pe);
  },
  has() {
    return console.error(Pe), !1;
  },
  reset() {
    console.error(Pe);
  }
};
typeof window < "u" && window.Proxy && window.Reflect && (Ln = new Proxy(Ln, {
  get(e, t, r) {
    return t === "map" && console.error(Pe), Reflect.get(e, t, r);
  }
}));
function Je(e, t, r = {}) {
  let n = null, s = 0;
  return function(...a) {
    const f = Date.now();
    !s && r.leading === !1 && (s = f);
    const d = t - (f - s), l = this;
    d <= 0 || d > t ? (n && (clearTimeout(n), n = null), s = f, e.apply(l, a)) : !n && r.trailing !== !1 && (n = setTimeout(() => {
      s = r.leading === !1 ? 0 : Date.now(), n = null, e.apply(l, a);
    }, d));
  };
}
function Nt(e, t, r, n, s = window) {
  const a = s.Object.getOwnPropertyDescriptor(e, t);
  return s.Object.defineProperty(
    e,
    t,
    n ? r : {
      set(f) {
        setTimeout(() => {
          r.set.call(this, f);
        }, 0), a && a.set && a.set.call(this, f);
      }
    }
  ), () => Nt(e, t, a || {}, !0);
}
function $i(e) {
  var t, r, n, s;
  const a = e.document;
  return {
    left: a.scrollingElement ? a.scrollingElement.scrollLeft : e.pageXOffset !== void 0 ? e.pageXOffset : a.documentElement.scrollLeft || a?.body && ((t = _.parentElement(a.body)) == null ? void 0 : t.scrollLeft) || ((r = a?.body) == null ? void 0 : r.scrollLeft) || 0,
    top: a.scrollingElement ? a.scrollingElement.scrollTop : e.pageYOffset !== void 0 ? e.pageYOffset : a?.documentElement.scrollTop || a?.body && ((n = _.parentElement(a.body)) == null ? void 0 : n.scrollTop) || ((s = a?.body) == null ? void 0 : s.scrollTop) || 0
  };
}
function Fi() {
  return window.innerHeight || document.documentElement && document.documentElement.clientHeight || document.body && document.body.clientHeight;
}
function Bi() {
  return window.innerWidth || document.documentElement && document.documentElement.clientWidth || document.body && document.body.clientWidth;
}
function zi(e) {
  return e ? e.nodeType === e.ELEMENT_NODE ? e : _.parentElement(e) : null;
}
function oe(e, t, r, n) {
  if (!e)
    return !1;
  const s = zi(e);
  if (!s)
    return !1;
  try {
    if (typeof t == "string") {
      if (s.classList.contains(t) || n && s.closest("." + t) !== null) return !0;
    } else if (yt(s, t, n)) return !0;
  } catch {
  }
  return !!(r && (s.matches(r) || n && s.closest(r) !== null));
}
function ul(e, t) {
  return t.getId(e) !== -1;
}
function Dr(e, t, r) {
  return e.tagName === "TITLE" && r.headTitleMutations ? !0 : t.getId(e) === gt;
}
function Wi(e, t) {
  if (qe(e))
    return !1;
  const r = t.getId(e);
  if (!t.has(r))
    return !0;
  const n = _.parentNode(e);
  return n && n.nodeType === e.DOCUMENT_NODE ? !1 : n ? Wi(n, t) : !0;
}
function Wr(e) {
  return !!e.changedTouches;
}
function cl(e = window) {
  "NodeList" in e && !e.NodeList.prototype.forEach && (e.NodeList.prototype.forEach = Array.prototype.forEach), "DOMTokenList" in e && !e.DOMTokenList.prototype.forEach && (e.DOMTokenList.prototype.forEach = Array.prototype.forEach);
}
function qi(e, t) {
  return !!(e.nodeName === "IFRAME" && t.getMeta(e));
}
function ji(e, t) {
  return !!(e.nodeName === "LINK" && e.nodeType === e.ELEMENT_NODE && e.getAttribute && e.getAttribute("rel") === "stylesheet" && t.getMeta(e));
}
function qr(e) {
  return e ? e instanceof hs && "shadowRoot" in e ? !!e.shadowRoot : !!_.shadowRoot(e) : !1;
}
class fl {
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
  add(t, r) {
    if (this.has(t)) return this.getId(t);
    let n;
    return r === void 0 ? n = this.id++ : n = r, this.styleIDMap.set(t, n), this.idStyleMap.set(n, t), n;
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
function Hi(e) {
  var t;
  let r = null;
  return "getRootNode" in e && ((t = _.getRootNode(e)) == null ? void 0 : t.nodeType) === Node.DOCUMENT_FRAGMENT_NODE && _.host(_.getRootNode(e)) && (r = _.host(_.getRootNode(e))), r;
}
function hl(e) {
  let t = e, r;
  for (; r = Hi(t); )
    t = r;
  return t;
}
function dl(e) {
  const t = _.ownerDocument(e);
  if (!t) return !1;
  const r = hl(e);
  return _.contains(t, r);
}
function Gi(e) {
  const t = _.ownerDocument(e);
  return t ? _.contains(t, e) || dl(e) : !1;
}
var $ = /* @__PURE__ */ ((e) => (e[e.DomContentLoaded = 0] = "DomContentLoaded", e[e.Load = 1] = "Load", e[e.FullSnapshot = 2] = "FullSnapshot", e[e.IncrementalSnapshot = 3] = "IncrementalSnapshot", e[e.Meta = 4] = "Meta", e[e.Custom = 5] = "Custom", e[e.Plugin = 6] = "Plugin", e[e.Asset = 7] = "Asset", e))($ || {}), D = /* @__PURE__ */ ((e) => (e[e.Mutation = 0] = "Mutation", e[e.MouseMove = 1] = "MouseMove", e[e.MouseInteraction = 2] = "MouseInteraction", e[e.Scroll = 3] = "Scroll", e[e.ViewportResize = 4] = "ViewportResize", e[e.Input = 5] = "Input", e[e.TouchMove = 6] = "TouchMove", e[e.MediaInteraction = 7] = "MediaInteraction", e[e.StyleSheetRule = 8] = "StyleSheetRule", e[e.CanvasMutation = 9] = "CanvasMutation", e[e.Font = 10] = "Font", e[e.Log = 11] = "Log", e[e.Drag = 12] = "Drag", e[e.StyleDeclaration = 13] = "StyleDeclaration", e[e.Selection = 14] = "Selection", e[e.AdoptedStyleSheet = 15] = "AdoptedStyleSheet", e[e.CustomElement = 16] = "CustomElement", e))(D || {}), ue = /* @__PURE__ */ ((e) => (e[e.MouseUp = 0] = "MouseUp", e[e.MouseDown = 1] = "MouseDown", e[e.Click = 2] = "Click", e[e.ContextMenu = 3] = "ContextMenu", e[e.DblClick = 4] = "DblClick", e[e.Focus = 5] = "Focus", e[e.Blur = 6] = "Blur", e[e.TouchStart = 7] = "TouchStart", e[e.TouchMove_Departed = 8] = "TouchMove_Departed", e[e.TouchEnd = 9] = "TouchEnd", e[e.TouchCancel = 10] = "TouchCancel", e))(ue || {}), Ce = /* @__PURE__ */ ((e) => (e[e.Mouse = 0] = "Mouse", e[e.Pen = 1] = "Pen", e[e.Touch = 2] = "Touch", e))(Ce || {}), ze = /* @__PURE__ */ ((e) => (e[e["2D"] = 0] = "2D", e[e.WebGL = 1] = "WebGL", e[e.WebGL2 = 2] = "WebGL2", e))(ze || {}), De = /* @__PURE__ */ ((e) => (e[e.Play = 0] = "Play", e[e.Pause = 1] = "Pause", e[e.Seeked = 2] = "Seeked", e[e.VolumeChange = 3] = "VolumeChange", e[e.RateChange = 4] = "RateChange", e))(De || {}), Vi = /* @__PURE__ */ ((e) => (e[e.Document = 0] = "Document", e[e.DocumentType = 1] = "DocumentType", e[e.Element = 2] = "Element", e[e.Text = 3] = "Text", e[e.CDATA = 4] = "CDATA", e[e.Comment = 5] = "Comment", e))(Vi || {});
const Tn = (e, t) => `${e}@${t}`;
class pl {
  constructor() {
    A(this, "frozen", !1), A(this, "locked", !1), A(this, "texts", []), A(this, "attributes", []), A(this, "attributeMap", /* @__PURE__ */ new WeakMap()), A(this, "removes", []), A(this, "mapRemoves", []), A(this, "movedMap", {}), A(this, "addedSet", /* @__PURE__ */ new Set()), A(this, "movedSet", /* @__PURE__ */ new Set()), A(this, "droppedSet", /* @__PURE__ */ new Set()), A(this, "removesSubTreeCache", /* @__PURE__ */ new Set()), A(this, "mutationCb"), A(this, "blockClass"), A(this, "blockSelector"), A(this, "maskTextClass"), A(this, "maskTextSelector"), A(this, "inlineStylesheet"), A(this, "maskInputOptions"), A(this, "maskTextFn"), A(this, "maskInputFn"), A(this, "keepIframeSrcFn"), A(this, "recordCanvas"), A(this, "inlineImages"), A(this, "slimDOMOptions"), A(this, "dataURLOptions"), A(this, "doc"), A(this, "mirror"), A(this, "iframeManager"), A(this, "stylesheetManager"), A(this, "shadowDomManager"), A(this, "canvasManager"), A(this, "processedNodeManager"), A(this, "unattachedDoc"), A(this, "processMutations", (t) => {
      t.forEach(this.processMutation), this.emit();
    }), A(this, "emit", () => {
      if (this.frozen || this.locked)
        return;
      const t = [], r = /* @__PURE__ */ new Set();
      for (; this.mapRemoves.length; )
        this.mirror.removeNodeFromMap(this.mapRemoves.shift());
      for (const u of this.movedSet) {
        const o = _.parentNode(u);
        this.removesSubTreeCache.has(o) && !this.movedSet.has(o) || this.addedSet.add(u);
      }
      let n = null, s = null, a = -1, f = null, d = !1;
      const l = /* @__PURE__ */ new Set(), p = this.addedSet.values();
      let i = p.next();
      for (; this.addedSet.size; ) {
        if (n !== null && this.addedSet.has(_.previousSibling(n)))
          f = n, n = _.previousSibling(n);
        else {
          for (this.addedSet.has(i.value) || (i = p.next()), n = i.value; ; ) {
            if (s = _.parentNode(n), this.addedSet.has(s)) {
              n = s;
              continue;
            }
            break;
          }
          if (l.has(s))
            s = null;
          else if (s) {
            if (Gi(s) ? (d = _n(this.droppedSet, s) || this.removesSubTreeCache.has(s), d && _n(this.movedSet, n) && (d = !1)) : d = !0, this.addedSet.has(_.lastChild(s)))
              n = _.lastChild(s), f = null;
            else
              for (; ; ) {
                if (f = _.nextSibling(n), this.addedSet.has(f)) {
                  n = f;
                  continue;
                }
                break;
              }
            if (a = qe(s) ? this.mirror.getId(Hi(n)) : this.mirror.getId(s), a === -1 && s.nodeType === Node.DOCUMENT_FRAGMENT_NODE) {
              const c = _.host(s);
              a = this.mirror.getId(c);
            }
          }
        }
        if (this.addedSet.delete(n), !s || a === -1) {
          l.add(n);
          continue;
        } else if (d) {
          this.droppedSet.add(n);
          continue;
        }
        let u = !1;
        if (n.nodeType === Node.TEXT_NODE) {
          const c = s.tagName;
          if (c === "TEXTAREA")
            continue;
          c === "STYLE" && r.has(a) && (u = !0);
        }
        let o = f ? this.mirror.getId(f) : null;
        for (; o === gt; )
          f = f && _.nextSibling(f), o = f && this.mirror.getId(f);
        if (o === -1) {
          console.warn(
            "Couldn't record new node. Couldn't find mirror id for nextSibling:",
            f
          ), n = null;
          continue;
        }
        const m = Fe(n, {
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
          onSerialize: (c) => {
            qi(c, this.mirror) && this.iframeManager.addIframe(c), ji(c, this.mirror) && this.stylesheetManager.trackLinkElement(
              c
            ), qr(n) && this.shadowDomManager.addShadowRoot(
              _.shadowRoot(n),
              this.doc
            );
          },
          onIframeLoad: (c, g) => {
            this.iframeManager.attachIframe(c, g), this.shadowDomManager.observeAttachShadow(c);
          },
          onStylesheetLoad: (c, g) => {
            this.stylesheetManager.attachLinkElement(c, g);
          },
          cssCaptured: u
        });
        m && (t.push({
          parentId: a,
          nextId: o,
          node: m
        }), r.add(m.id));
      }
      const h = {
        texts: this.texts.map((u) => {
          const o = u.node, m = _.parentNode(o);
          return m && m.tagName === "TEXTAREA" && this.genTextAreaValueMutation(m), {
            id: this.mirror.getId(o),
            value: u.value
          };
        }).filter((u) => !r.has(u.id)).filter((u) => this.mirror.has(u.id)),
        attributes: this.attributes.map((u) => {
          const { attributes: o } = u;
          if (typeof o.style == "string") {
            const m = JSON.stringify(u.styleDiff), c = JSON.stringify(u._unchangedStyles);
            m.length < o.style.length && (m + c).split("var(").length === o.style.split("var(").length && (o.style = u.styleDiff);
          }
          return {
            id: this.mirror.getId(u.node),
            attributes: o
          };
        }).filter((u) => !r.has(u.id)).filter((u) => this.mirror.has(u.id)),
        removes: this.removes,
        adds: t
      };
      !h.texts.length && !h.attributes.length && !h.removes.length && !h.adds.length || (this.texts = [], this.attributes = [], this.attributeMap = /* @__PURE__ */ new WeakMap(), this.removes = [], this.addedSet = /* @__PURE__ */ new Set(), this.movedSet = /* @__PURE__ */ new Set(), this.droppedSet = /* @__PURE__ */ new Set(), this.removesSubTreeCache = /* @__PURE__ */ new Set(), this.movedMap = {}, this.mutationCb(h));
    }), A(this, "genTextAreaValueMutation", (t) => {
      let r = this.attributeMap.get(t);
      r || (r = {
        node: t,
        attributes: {},
        styleDiff: {},
        _unchangedStyles: {}
      }, this.attributes.push(r), this.attributeMap.set(t, r));
      const n = Array.from(
        _.childNodes(t),
        (s) => _.textContent(s) || ""
      ).join("");
      r.attributes.value = dt({
        element: t,
        maskInputOptions: this.maskInputOptions,
        tagName: t.tagName,
        type: pt(t),
        value: n,
        maskInputFn: this.maskInputFn
      });
    }), A(this, "processMutation", (t) => {
      if (!Dr(t.target, this.mirror, this.slimDOMOptions))
        switch (t.type) {
          case "characterData": {
            const r = _.textContent(t.target);
            !oe(t.target, this.blockClass, this.blockSelector, !1) && r !== t.oldValue && this.texts.push({
              value: bi(
                t.target,
                this.maskTextClass,
                this.maskTextSelector,
                !0
                // checkAncestors
              ) && r ? this.maskTextFn ? this.maskTextFn(r, zi(t.target)) : r.replace(/[\S]/g, "*") : r,
              node: t.target
            });
            break;
          }
          case "attributes": {
            const r = t.target, n = xe(r.tagName);
            let s = t.attributeName, a = t.target.getAttribute(s);
            if (s === "value") {
              const d = pt(r);
              a = dt({
                element: r,
                maskInputOptions: this.maskInputOptions,
                tagName: r.tagName,
                type: d,
                value: a,
                maskInputFn: this.maskInputFn
              });
            }
            if (oe(t.target, this.blockClass, this.blockSelector, !1) || a === t.oldValue)
              return;
            let f = this.attributeMap.get(t.target);
            if (n === "iframe" && s === "src" && !this.keepIframeSrcFn(a))
              if (!r.contentDocument)
                s = "rr_src";
              else
                return;
            if (f || (f = {
              node: t.target,
              attributes: {},
              styleDiff: {},
              _unchangedStyles: {}
            }, this.attributes.push(f), this.attributeMap.set(t.target, f)), s === "type" && n === "input" && (t.oldValue || "").toLowerCase() === "password" && r.setAttribute("data-rr-is-password", "true"), !wi(n, s))
              if (f.attributes[s] = yi(
                this.doc,
                n,
                xe(s),
                a
              ), s === "style") {
                if (!this.unattachedDoc)
                  try {
                    this.unattachedDoc = document.implementation.createHTMLDocument();
                  } catch {
                    this.unattachedDoc = this.doc;
                  }
                const d = this.unattachedDoc.createElement("span");
                t.oldValue && d.setAttribute("style", t.oldValue);
                for (const l of Array.from(r.style)) {
                  const p = r.style.getPropertyValue(l), i = r.style.getPropertyPriority(l);
                  p !== d.style.getPropertyValue(l) || i !== d.style.getPropertyPriority(l) ? i === "" ? f.styleDiff[l] = p : f.styleDiff[l] = [p, i] : f._unchangedStyles[l] = [p, i];
                }
                for (const l of Array.from(d.style))
                  r.style.getPropertyValue(l) === "" && (f.styleDiff[l] = !1);
              } else s === "open" && r.tagName === "DIALOG" && (r.matches("dialog:modal") ? f.attributes.rr_open_mode = "modal" : f.attributes.rr_open_mode = "non-modal");
            break;
          }
          case "childList": {
            if (oe(t.target, this.blockClass, this.blockSelector, !0))
              return;
            if (t.target.tagName === "TEXTAREA") {
              this.genTextAreaValueMutation(t.target);
              return;
            }
            t.addedNodes.forEach((r) => this.genAdds(r, t.target)), t.removedNodes.forEach((r) => {
              const n = this.mirror.getId(r), s = qe(t.target) ? this.mirror.getId(_.host(t.target)) : this.mirror.getId(t.target);
              oe(t.target, this.blockClass, this.blockSelector, !1) || Dr(r, this.mirror, this.slimDOMOptions) || !ul(r, this.mirror) || (this.addedSet.has(r) ? (jr(this.addedSet, r), this.droppedSet.add(r)) : this.addedSet.has(t.target) && n === -1 || Wi(t.target, this.mirror) || (this.movedSet.has(r) && this.movedMap[Tn(n, s)] ? jr(this.movedSet, r) : (this.removes.push({
                parentId: s,
                id: n,
                isShadow: qe(t.target) && je(t.target) ? !0 : void 0
              }), ml(r, this.removesSubTreeCache))), this.mapRemoves.push(r));
            });
            break;
          }
        }
    }), A(this, "genAdds", (t, r) => {
      if (!this.processedNodeManager.inOtherBuffer(t, this) && !(this.addedSet.has(t) || this.movedSet.has(t))) {
        if (this.mirror.hasNode(t)) {
          if (Dr(t, this.mirror, this.slimDOMOptions))
            return;
          this.movedSet.add(t);
          let n = null;
          r && this.mirror.hasNode(r) && (n = this.mirror.getId(r)), n && n !== -1 && (this.movedMap[Tn(this.mirror.getId(t), n)] = !0);
        } else
          this.addedSet.add(t), this.droppedSet.delete(t);
        oe(t, this.blockClass, this.blockSelector, !1) || (_.childNodes(t).forEach((n) => this.genAdds(n)), qr(t) && _.childNodes(_.shadowRoot(t)).forEach((n) => {
          this.processedNodeManager.add(n, this), this.genAdds(n, t);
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
    ].forEach((r) => {
      this[r] = t[r];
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
function jr(e, t) {
  e.delete(t), _.childNodes(t).forEach((r) => jr(e, r));
}
function ml(e, t) {
  const r = [e];
  for (; r.length; ) {
    const n = r.pop();
    t.has(n) || (t.add(n), _.childNodes(n).forEach((s) => r.push(s)));
  }
}
function _n(e, t) {
  return e.size === 0 ? !1 : Ji(e, t);
}
function Ji(e, t) {
  if (e.has(t))
    return !0;
  const r = _.parentNode(t);
  return r ? Ji(e, r) : !1;
}
let He;
function gl(e) {
  He = e;
}
function yl() {
  He = void 0;
}
const U = (e) => He ? (...r) => {
  try {
    return e(...r);
  } catch (n) {
    if (He && He(n) === !0)
      return;
    throw n;
  }
} : e, Me = [];
function Xe(e) {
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
function Yi(e, t) {
  const r = new pl();
  Me.push(r), r.init(e);
  const [n, s] = Ui(), a = new n(
    U(r.processMutations.bind(r))
  );
  return a.observe(t, {
    attributes: !0,
    attributeOldValue: !0,
    characterData: !0,
    characterDataOldValue: !0,
    childList: !0,
    subtree: !0
  }), [a, s];
}
function wl({
  mousemoveCb: e,
  sampling: t,
  doc: r,
  mirror: n
}) {
  if (t.mousemove === !1)
    return () => {
    };
  const s = typeof t.mousemove == "number" ? t.mousemove : 50, a = typeof t.mousemoveCallback == "number" ? t.mousemoveCallback : 500;
  let f = [], d;
  const l = Je(
    U(
      (h) => {
        const u = Date.now() - d;
        e(
          f.map((o) => (o.timeOffset -= u, o)),
          h
        ), f = [], d = null;
      }
    ),
    a
  ), p = U(
    Je(
      U((h) => {
        const u = Xe(h), { clientX: o, clientY: m } = Wr(h) ? h.changedTouches[0] : h;
        d || (d = Ve()), f.push({
          x: o,
          y: m,
          id: n.getId(u),
          timeOffset: Ve() - d
        }), l(
          typeof DragEvent < "u" && h instanceof DragEvent ? D.Drag : h instanceof MouseEvent ? D.MouseMove : D.TouchMove
        );
      }),
      s,
      {
        trailing: !1
      }
    )
  ), i = [
    ie("mousemove", p, r),
    ie("touchmove", p, r),
    ie("drag", p, r)
  ];
  return U(() => {
    i.forEach((h) => h());
  });
}
function bl({
  mouseInteractionCb: e,
  doc: t,
  mirror: r,
  blockClass: n,
  blockSelector: s,
  sampling: a
}) {
  if (a.mouseInteraction === !1)
    return () => {
    };
  const f = a.mouseInteraction === !0 || a.mouseInteraction === void 0 ? {} : a.mouseInteraction, d = [];
  let l = null;
  const p = (i) => (h) => {
    const u = Xe(h);
    if (oe(u, n, s, !0))
      return;
    let o = null, m = i;
    if ("pointerType" in h) {
      switch (h.pointerType) {
        case "mouse":
          o = Ce.Mouse;
          break;
        case "touch":
          o = Ce.Touch;
          break;
        case "pen":
          o = Ce.Pen;
          break;
      }
      o === Ce.Touch ? ue[i] === ue.MouseDown ? m = "TouchStart" : ue[i] === ue.MouseUp && (m = "TouchEnd") : Ce.Pen;
    } else Wr(h) && (o = Ce.Touch);
    o !== null ? (l = o, (m.startsWith("Touch") && o === Ce.Touch || m.startsWith("Mouse") && o === Ce.Mouse) && (o = null)) : ue[i] === ue.Click && (o = l, l = null);
    const c = Wr(h) ? h.changedTouches[0] : h;
    if (!c)
      return;
    const g = r.getId(u), { clientX: v, clientY: b } = c;
    U(e)({
      type: ue[m],
      id: g,
      x: v,
      y: b,
      ...o !== null && { pointerType: o }
    });
  };
  return Object.keys(ue).filter(
    (i) => Number.isNaN(Number(i)) && !i.endsWith("_Departed") && f[i] !== !1
  ).forEach((i) => {
    let h = xe(i);
    const u = p(i);
    if (window.PointerEvent)
      switch (ue[i]) {
        case ue.MouseDown:
        case ue.MouseUp:
          h = h.replace(
            "mouse",
            "pointer"
          );
          break;
        case ue.TouchStart:
        case ue.TouchEnd:
          return;
      }
    d.push(ie(h, u, t));
  }), U(() => {
    d.forEach((i) => i());
  });
}
function Ki({
  scrollCb: e,
  doc: t,
  mirror: r,
  blockClass: n,
  blockSelector: s,
  sampling: a
}) {
  const f = U(
    Je(
      U((d) => {
        const l = Xe(d);
        if (!l || oe(l, n, s, !0))
          return;
        const p = r.getId(l);
        if (l === t && t.defaultView) {
          const i = $i(t.defaultView);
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
      a.scroll || 100
    )
  );
  return ie("scroll", f, t);
}
function Sl({ viewportResizeCb: e }, { win: t }) {
  let r = -1, n = -1;
  const s = U(
    Je(
      U(() => {
        const a = Fi(), f = Bi();
        (r !== a || n !== f) && (e({
          width: Number(f),
          height: Number(a)
        }), r = a, n = f);
      }),
      200
    )
  );
  return ie("resize", s, t);
}
const vl = ["INPUT", "TEXTAREA", "SELECT"], Pn = /* @__PURE__ */ new WeakMap();
function Cl({
  inputCb: e,
  doc: t,
  mirror: r,
  blockClass: n,
  blockSelector: s,
  ignoreClass: a,
  ignoreSelector: f,
  maskInputOptions: d,
  maskInputFn: l,
  sampling: p,
  userTriggeredOnInput: i
}) {
  function h(b) {
    let S = Xe(b);
    const R = b.isTrusted, w = S && S.tagName;
    if (S && w === "OPTION" && (S = _.parentElement(S)), !S || !w || vl.indexOf(w) < 0 || oe(S, n, s, !0) || S.classList.contains(a) || f && S.matches(f))
      return;
    let y = S.value, C = !1;
    const E = pt(S) || "";
    E === "radio" || E === "checkbox" ? C = S.checked : (d[w.toLowerCase()] || d[E]) && (y = dt({
      element: S,
      maskInputOptions: d,
      tagName: w,
      type: E,
      value: y,
      maskInputFn: l
    })), u(
      S,
      i ? { text: y, isChecked: C, userTriggered: R } : { text: y, isChecked: C }
    );
    const I = S.name;
    E === "radio" && I && C && t.querySelectorAll(`input[type="radio"][name="${I}"]`).forEach((O) => {
      if (O !== S) {
        const T = O.value;
        u(
          O,
          i ? { text: T, isChecked: !C, userTriggered: !1 } : { text: T, isChecked: !C }
        );
      }
    });
  }
  function u(b, S) {
    const R = Pn.get(b);
    if (!R || R.text !== S.text || R.isChecked !== S.isChecked) {
      Pn.set(b, S);
      const w = r.getId(b);
      U(e)({
        ...S,
        id: w
      });
    }
  }
  const m = (p.input === "last" ? ["change"] : ["input", "change"]).map(
    (b) => ie(b, U(h), t)
  ), c = t.defaultView;
  if (!c)
    return () => {
      m.forEach((b) => b());
    };
  const g = c.Object.getOwnPropertyDescriptor(
    c.HTMLInputElement.prototype,
    "value"
  ), v = [
    [c.HTMLInputElement.prototype, "value"],
    [c.HTMLInputElement.prototype, "checked"],
    [c.HTMLSelectElement.prototype, "value"],
    [c.HTMLTextAreaElement.prototype, "value"],
    // Some UI library use selectedIndex to set select value
    [c.HTMLSelectElement.prototype, "selectedIndex"],
    [c.HTMLOptionElement.prototype, "selected"]
  ];
  return g && g.set && m.push(
    ...v.map(
      (b) => Nt(
        b[0],
        b[1],
        {
          set() {
            U(h)({
              target: this,
              isTrusted: !1
              // userTriggered to false as this could well be programmatic
            });
          }
        },
        !1,
        c
      )
    )
  ), U(() => {
    m.forEach((b) => b());
  });
}
function wt(e) {
  const t = [];
  function r(n, s) {
    if (at("CSSGroupingRule") && n.parentRule instanceof CSSGroupingRule || at("CSSMediaRule") && n.parentRule instanceof CSSMediaRule || at("CSSSupportsRule") && n.parentRule instanceof CSSSupportsRule || at("CSSConditionRule") && n.parentRule instanceof CSSConditionRule) {
      const f = Array.from(
        n.parentRule.cssRules
      ).indexOf(n);
      return s.unshift(f), r(n.parentRule, s);
    } else if (n.parentStyleSheet) {
      const f = Array.from(n.parentStyleSheet.cssRules).indexOf(n);
      s.unshift(f);
    }
    return s;
  }
  return r(e, t);
}
function Re(e, t, r) {
  let n, s;
  return e ? (e.ownerNode ? n = t.getId(e.ownerNode) : s = r.getId(e), {
    styleId: s,
    id: n
  }) : {};
}
function Rl({ styleSheetRuleCb: e, mirror: t, stylesheetManager: r }, { win: n }) {
  if (!n.CSSStyleSheet || !n.CSSStyleSheet.prototype)
    return () => {
    };
  const s = n.CSSStyleSheet.prototype.insertRule;
  n.CSSStyleSheet.prototype.insertRule = new Proxy(s, {
    apply: U(
      (i, h, u) => {
        const [o, m] = u, { id: c, styleId: g } = Re(
          h,
          t,
          r.styleMirror
        );
        return (c && c !== -1 || g && g !== -1) && e({
          id: c,
          styleId: g,
          adds: [{ rule: o, index: m }]
        }), i.apply(h, u);
      }
    )
  }), n.CSSStyleSheet.prototype.addRule = function(i, h, u = this.cssRules.length) {
    const o = `${i} { ${h} }`;
    return n.CSSStyleSheet.prototype.insertRule.apply(this, [o, u]);
  };
  const a = n.CSSStyleSheet.prototype.deleteRule;
  n.CSSStyleSheet.prototype.deleteRule = new Proxy(a, {
    apply: U(
      (i, h, u) => {
        const [o] = u, { id: m, styleId: c } = Re(
          h,
          t,
          r.styleMirror
        );
        return (m && m !== -1 || c && c !== -1) && e({
          id: m,
          styleId: c,
          removes: [{ index: o }]
        }), i.apply(h, u);
      }
    )
  }), n.CSSStyleSheet.prototype.removeRule = function(i) {
    return n.CSSStyleSheet.prototype.deleteRule.apply(this, [i]);
  };
  let f;
  n.CSSStyleSheet.prototype.replace && (f = n.CSSStyleSheet.prototype.replace, n.CSSStyleSheet.prototype.replace = new Proxy(f, {
    apply: U(
      (i, h, u) => {
        const [o] = u, { id: m, styleId: c } = Re(
          h,
          t,
          r.styleMirror
        );
        return (m && m !== -1 || c && c !== -1) && e({
          id: m,
          styleId: c,
          replace: o
        }), i.apply(h, u);
      }
    )
  }));
  let d;
  n.CSSStyleSheet.prototype.replaceSync && (d = n.CSSStyleSheet.prototype.replaceSync, n.CSSStyleSheet.prototype.replaceSync = new Proxy(d, {
    apply: U(
      (i, h, u) => {
        const [o] = u, { id: m, styleId: c } = Re(
          h,
          t,
          r.styleMirror
        );
        return (m && m !== -1 || c && c !== -1) && e({
          id: m,
          styleId: c,
          replaceSync: o
        }), i.apply(h, u);
      }
    )
  }));
  const l = {};
  lt("CSSGroupingRule") ? l.CSSGroupingRule = n.CSSGroupingRule : (lt("CSSMediaRule") && (l.CSSMediaRule = n.CSSMediaRule), lt("CSSConditionRule") && (l.CSSConditionRule = n.CSSConditionRule), lt("CSSSupportsRule") && (l.CSSSupportsRule = n.CSSSupportsRule));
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
        apply: U(
          (u, o, m) => {
            const [c, g] = m, { id: v, styleId: b } = Re(
              o.parentStyleSheet,
              t,
              r.styleMirror
            );
            return (v && v !== -1 || b && b !== -1) && e({
              id: v,
              styleId: b,
              adds: [
                {
                  rule: c,
                  index: [
                    ...wt(o),
                    g || 0
                    // defaults to 0
                  ]
                }
              ]
            }), u.apply(o, m);
          }
        )
      }
    ), h.prototype.deleteRule = new Proxy(
      p[i].deleteRule,
      {
        apply: U(
          (u, o, m) => {
            const [c] = m, { id: g, styleId: v } = Re(
              o.parentStyleSheet,
              t,
              r.styleMirror
            );
            return (g && g !== -1 || v && v !== -1) && e({
              id: g,
              styleId: v,
              removes: [
                { index: [...wt(o), c] }
              ]
            }), u.apply(o, m);
          }
        )
      }
    );
  }), U(() => {
    n.CSSStyleSheet.prototype.insertRule = s, n.CSSStyleSheet.prototype.deleteRule = a, f && (n.CSSStyleSheet.prototype.replace = f), d && (n.CSSStyleSheet.prototype.replaceSync = d), Object.entries(l).forEach(([i, h]) => {
      h.prototype.insertRule = p[i].insertRule, h.prototype.deleteRule = p[i].deleteRule;
    });
  });
}
function Xi({
  mirror: e,
  stylesheetManager: t
}, r) {
  var n, s, a;
  let f = null;
  r.nodeName === "#document" ? f = e.getId(r) : f = e.getId(_.host(r));
  const d = r.nodeName === "#document" ? (n = r.defaultView) == null ? void 0 : n.Document : (a = (s = r.ownerDocument) == null ? void 0 : s.defaultView) == null ? void 0 : a.ShadowRoot, l = d?.prototype ? Object.getOwnPropertyDescriptor(
    d?.prototype,
    "adoptedStyleSheets"
  ) : void 0;
  return f === null || f === -1 || !d || !l ? () => {
  } : (Object.defineProperty(r, "adoptedStyleSheets", {
    configurable: l.configurable,
    enumerable: l.enumerable,
    get() {
      var p;
      return (p = l.get) == null ? void 0 : p.call(this);
    },
    set(p) {
      var i;
      const h = (i = l.set) == null ? void 0 : i.call(this, p);
      if (f !== null && f !== -1)
        try {
          t.adoptStyleSheets(p, f);
        } catch {
        }
      return h;
    }
  }), U(() => {
    Object.defineProperty(r, "adoptedStyleSheets", {
      configurable: l.configurable,
      enumerable: l.enumerable,
      // eslint-disable-next-line @typescript-eslint/unbound-method
      get: l.get,
      // eslint-disable-next-line @typescript-eslint/unbound-method
      set: l.set
    });
  }));
}
function xl({
  styleDeclarationCb: e,
  mirror: t,
  ignoreCSSAttributes: r,
  stylesheetManager: n
}, { win: s }) {
  const a = s.CSSStyleDeclaration.prototype.setProperty;
  s.CSSStyleDeclaration.prototype.setProperty = new Proxy(a, {
    apply: U(
      (d, l, p) => {
        var i;
        const [h, u, o] = p;
        if (r.has(h))
          return a.apply(l, [h, u, o]);
        const { id: m, styleId: c } = Re(
          (i = l.parentRule) == null ? void 0 : i.parentStyleSheet,
          t,
          n.styleMirror
        );
        return (m && m !== -1 || c && c !== -1) && e({
          id: m,
          styleId: c,
          set: {
            property: h,
            value: u,
            priority: o
          },
          // eslint-disable-next-line @typescript-eslint/no-non-null-assertion
          index: wt(l.parentRule)
        }), d.apply(l, p);
      }
    )
  });
  const f = s.CSSStyleDeclaration.prototype.removeProperty;
  return s.CSSStyleDeclaration.prototype.removeProperty = new Proxy(f, {
    apply: U(
      (d, l, p) => {
        var i;
        const [h] = p;
        if (r.has(h))
          return f.apply(l, [h]);
        const { id: u, styleId: o } = Re(
          (i = l.parentRule) == null ? void 0 : i.parentStyleSheet,
          t,
          n.styleMirror
        );
        return (u && u !== -1 || o && o !== -1) && e({
          id: u,
          styleId: o,
          remove: {
            property: h
          },
          // eslint-disable-next-line @typescript-eslint/no-non-null-assertion
          index: wt(l.parentRule)
        }), d.apply(l, p);
      }
    )
  }), U(() => {
    s.CSSStyleDeclaration.prototype.setProperty = a, s.CSSStyleDeclaration.prototype.removeProperty = f;
  });
}
function El({
  mediaInteractionCb: e,
  blockClass: t,
  blockSelector: r,
  mirror: n,
  sampling: s,
  doc: a
}) {
  const f = U(
    (l) => Je(
      U((p) => {
        const i = Xe(p);
        if (!i || oe(i, t, r, !0))
          return;
        const { currentTime: h, volume: u, muted: o, playbackRate: m, loop: c } = i;
        e({
          type: l,
          id: n.getId(i),
          currentTime: h,
          volume: u,
          muted: o,
          playbackRate: m,
          loop: c
        });
      }),
      s.media || 500
    )
  ), d = [
    ie("play", f(De.Play), a),
    ie("pause", f(De.Pause), a),
    ie("seeked", f(De.Seeked), a),
    ie("volumechange", f(De.VolumeChange), a),
    ie("ratechange", f(De.RateChange), a)
  ];
  return U(() => {
    d.forEach((l) => l());
  });
}
function Ol({ fontCb: e, doc: t }) {
  const r = t.defaultView;
  if (!r)
    return () => {
    };
  const n = [], s = /* @__PURE__ */ new WeakMap(), a = r.FontFace;
  r.FontFace = function(l, p, i) {
    const h = new a(l, p, i);
    return s.set(h, {
      family: l,
      buffer: typeof p != "string",
      descriptors: i,
      fontSource: typeof p == "string" ? p : JSON.stringify(Array.from(new Uint8Array(p)))
    }), h;
  };
  const f = ke(
    t.fonts,
    "add",
    function(d) {
      return function(l) {
        return setTimeout(
          U(() => {
            const p = s.get(l);
            p && (e(p), s.delete(l));
          }),
          0
        ), d.apply(this, [l]);
      };
    }
  );
  return n.push(() => {
    r.FontFace = a;
  }), n.push(f), U(() => {
    n.forEach((d) => d());
  });
}
function Ml(e) {
  const { doc: t, mirror: r, blockClass: n, blockSelector: s, selectionCb: a } = e;
  let f = !0;
  const d = U(() => {
    const l = t.getSelection();
    if (!l || f && l?.isCollapsed) return;
    f = l.isCollapsed || !1;
    const p = [], i = l.rangeCount || 0;
    for (let h = 0; h < i; h++) {
      const u = l.getRangeAt(h), { startContainer: o, startOffset: m, endContainer: c, endOffset: g } = u;
      oe(o, n, s, !0) || oe(c, n, s, !0) || p.push({
        start: r.getId(o),
        startOffset: m,
        end: r.getId(c),
        endOffset: g
      });
    }
    a({ ranges: p });
  });
  return d(), ie("selectionchange", d);
}
function Il({
  doc: e,
  customElementCb: t
}) {
  const r = e.defaultView;
  return !r || !r.customElements ? () => {
  } : ke(
    r.customElements,
    "define",
    function(s) {
      return function(a, f, d) {
        try {
          t({
            define: {
              name: a
            }
          });
        } catch {
          console.warn(`Custom element callback failed for ${a}`);
        }
        return s.apply(this, [a, f, d]);
      };
    }
  );
}
function Al(e, t) {
  const {
    mutationCb: r,
    mousemoveCb: n,
    mouseInteractionCb: s,
    scrollCb: a,
    viewportResizeCb: f,
    inputCb: d,
    mediaInteractionCb: l,
    styleSheetRuleCb: p,
    styleDeclarationCb: i,
    canvasMutationCb: h,
    fontCb: u,
    selectionCb: o,
    customElementCb: m
  } = e;
  e.mutationCb = (...c) => {
    t.mutation && t.mutation(...c), r(...c);
  }, e.mousemoveCb = (...c) => {
    t.mousemove && t.mousemove(...c), n(...c);
  }, e.mouseInteractionCb = (...c) => {
    t.mouseInteraction && t.mouseInteraction(...c), s(...c);
  }, e.scrollCb = (...c) => {
    t.scroll && t.scroll(...c), a(...c);
  }, e.viewportResizeCb = (...c) => {
    t.viewportResize && t.viewportResize(...c), f(...c);
  }, e.inputCb = (...c) => {
    t.input && t.input(...c), d(...c);
  }, e.mediaInteractionCb = (...c) => {
    t.mediaInteaction && t.mediaInteaction(...c), l(...c);
  }, e.styleSheetRuleCb = (...c) => {
    t.styleSheetRule && t.styleSheetRule(...c), p(...c);
  }, e.styleDeclarationCb = (...c) => {
    t.styleDeclaration && t.styleDeclaration(...c), i(...c);
  }, e.canvasMutationCb = (...c) => {
    t.canvasMutation && t.canvasMutation(...c), h(...c);
  }, e.fontCb = (...c) => {
    t.font && t.font(...c), u(...c);
  }, e.selectionCb = (...c) => {
    t.selection && t.selection(...c), o(...c);
  }, e.customElementCb = (...c) => {
    t.customElement && t.customElement(...c), m(...c);
  };
}
function kl(e, t = {}) {
  const r = e.doc.defaultView;
  if (!r)
    return () => {
    };
  Al(e, t);
  let n, s = () => {
  };
  e.recordDOM && ([n, s] = Yi(e, e.doc));
  const a = wl(e), f = bl(e), d = Ki(e), l = Sl(e, {
    win: r
  }), p = Cl(e), i = El(e);
  let h = () => {
  }, u = () => {
  }, o = () => {
  }, m = () => {
  };
  e.recordDOM && (h = Rl(e, { win: r }), u = Xi(e, e.doc), o = xl(e, {
    win: r
  }), e.collectFonts && (m = Ol(e)));
  const c = Ml(e), g = Il(e), v = [];
  for (const b of e.plugins)
    v.push(
      b.observer(b.callback, r, b.options)
    );
  return U(() => {
    Me.forEach((b) => b.reset()), n?.disconnect(), s(), a(), f(), d(), l(), p(), i(), h(), u(), o(), m(), c(), g(), v.forEach((b) => b());
  });
}
function at(e) {
  return typeof window[e] < "u";
}
function lt(e) {
  return !!(typeof window[e] < "u" && // Note: Generally, this check _shouldn't_ be necessary
  // However, in some scenarios (e.g. jsdom) this can sometimes fail, so we check for it here
  window[e].prototype && "insertRule" in window[e].prototype && "deleteRule" in window[e].prototype);
}
class Dn {
  constructor(t) {
    A(this, "iframeIdToRemoteIdMap", /* @__PURE__ */ new WeakMap()), A(this, "iframeRemoteIdToIdMap", /* @__PURE__ */ new WeakMap()), this.generateIdFn = t;
  }
  getId(t, r, n, s) {
    const a = n || this.getIdToRemoteIdMap(t), f = s || this.getRemoteIdToIdMap(t);
    let d = a.get(r);
    return d || (d = this.generateIdFn(), a.set(r, d), f.set(d, r)), d;
  }
  getIds(t, r) {
    const n = this.getIdToRemoteIdMap(t), s = this.getRemoteIdToIdMap(t);
    return r.map(
      (a) => this.getId(t, a, n, s)
    );
  }
  getRemoteId(t, r, n) {
    const s = n || this.getRemoteIdToIdMap(t);
    if (typeof r != "number") return r;
    const a = s.get(r);
    return a || -1;
  }
  getRemoteIds(t, r) {
    const n = this.getRemoteIdToIdMap(t);
    return r.map((s) => this.getRemoteId(t, s, n));
  }
  reset(t) {
    if (!t) {
      this.iframeIdToRemoteIdMap = /* @__PURE__ */ new WeakMap(), this.iframeRemoteIdToIdMap = /* @__PURE__ */ new WeakMap();
      return;
    }
    this.iframeIdToRemoteIdMap.delete(t), this.iframeRemoteIdToIdMap.delete(t);
  }
  getIdToRemoteIdMap(t) {
    let r = this.iframeIdToRemoteIdMap.get(t);
    return r || (r = /* @__PURE__ */ new Map(), this.iframeIdToRemoteIdMap.set(t, r)), r;
  }
  getRemoteIdToIdMap(t) {
    let r = this.iframeRemoteIdToIdMap.get(t);
    return r || (r = /* @__PURE__ */ new Map(), this.iframeRemoteIdToIdMap.set(t, r)), r;
  }
}
class Nl {
  constructor(t) {
    A(this, "iframes", /* @__PURE__ */ new WeakMap()), A(this, "crossOriginIframeMap", /* @__PURE__ */ new WeakMap()), A(this, "crossOriginIframeMirror", new Dn(gi)), A(this, "crossOriginIframeStyleMirror"), A(this, "crossOriginIframeRootIdMap", /* @__PURE__ */ new WeakMap()), A(this, "mirror"), A(this, "mutationCb"), A(this, "wrappedEmit"), A(this, "loadListener"), A(this, "stylesheetManager"), A(this, "recordCrossOriginIframes"), this.mutationCb = t.mutationCb, this.wrappedEmit = t.wrappedEmit, this.stylesheetManager = t.stylesheetManager, this.recordCrossOriginIframes = t.recordCrossOriginIframes, this.crossOriginIframeStyleMirror = new Dn(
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
  attachIframe(t, r) {
    var n, s;
    this.mutationCb({
      adds: [
        {
          parentId: this.mirror.getId(t),
          nextId: null,
          node: r
        }
      ],
      removes: [],
      texts: [],
      attributes: [],
      isAttachIframe: !0
    }), this.recordCrossOriginIframes && ((n = t.contentWindow) == null || n.addEventListener(
      "message",
      this.handleMessage.bind(this)
    )), (s = this.loadListener) == null || s.call(this, t), t.contentDocument && t.contentDocument.adoptedStyleSheets && t.contentDocument.adoptedStyleSheets.length > 0 && this.stylesheetManager.adoptStyleSheets(
      t.contentDocument.adoptedStyleSheets,
      this.mirror.getId(t.contentDocument)
    );
  }
  handleMessage(t) {
    const r = t;
    if (r.data.type !== "rrweb" || // To filter out the rrweb messages which are forwarded by some sites.
    r.origin !== r.data.origin || !t.source) return;
    const s = this.crossOriginIframeMap.get(t.source);
    if (!s) return;
    const a = this.transformCrossOriginEvent(
      s,
      r.data.event
    );
    a && this.wrappedEmit(
      a,
      r.data.isCheckout
    );
  }
  transformCrossOriginEvent(t, r) {
    var n;
    switch (r.type) {
      case $.FullSnapshot: {
        this.crossOriginIframeMirror.reset(t), this.crossOriginIframeStyleMirror.reset(t), this.replaceIdOnNode(r.data.node, t);
        const s = r.data.node.id;
        return this.crossOriginIframeRootIdMap.set(t, s), this.patchRootIdOnNode(r.data.node, s), {
          timestamp: r.timestamp,
          type: $.IncrementalSnapshot,
          data: {
            source: D.Mutation,
            adds: [
              {
                parentId: this.mirror.getId(t),
                nextId: null,
                node: r.data.node
              }
            ],
            removes: [],
            texts: [],
            attributes: [],
            isAttachIframe: !0
          }
        };
      }
      case $.Meta:
      case $.Load:
      case $.DomContentLoaded:
        return !1;
      case $.Plugin:
        return r;
      case $.Custom:
        return this.replaceIds(
          r.data.payload,
          t,
          ["id", "parentId", "previousId", "nextId"]
        ), r;
      case $.IncrementalSnapshot:
        switch (r.data.source) {
          case D.Mutation:
            return r.data.adds.forEach((s) => {
              this.replaceIds(s, t, [
                "parentId",
                "nextId",
                "previousId"
              ]), this.replaceIdOnNode(s.node, t);
              const a = this.crossOriginIframeRootIdMap.get(t);
              a && this.patchRootIdOnNode(s.node, a);
            }), r.data.removes.forEach((s) => {
              this.replaceIds(s, t, ["parentId", "id"]);
            }), r.data.attributes.forEach((s) => {
              this.replaceIds(s, t, ["id"]);
            }), r.data.texts.forEach((s) => {
              this.replaceIds(s, t, ["id"]);
            }), r;
          case D.Drag:
          case D.TouchMove:
          case D.MouseMove:
            return r.data.positions.forEach((s) => {
              this.replaceIds(s, t, ["id"]);
            }), r;
          case D.ViewportResize:
            return !1;
          case D.MediaInteraction:
          case D.MouseInteraction:
          case D.Scroll:
          case D.CanvasMutation:
          case D.Input:
            return this.replaceIds(r.data, t, ["id"]), r;
          case D.StyleSheetRule:
          case D.StyleDeclaration:
            return this.replaceIds(r.data, t, ["id"]), this.replaceStyleIds(r.data, t, ["styleId"]), r;
          case D.Font:
            return r;
          case D.Selection:
            return r.data.ranges.forEach((s) => {
              this.replaceIds(s, t, ["start", "end"]);
            }), r;
          case D.AdoptedStyleSheet:
            return this.replaceIds(r.data, t, ["id"]), this.replaceStyleIds(r.data, t, ["styleIds"]), (n = r.data.styles) == null || n.forEach((s) => {
              this.replaceStyleIds(s, t, ["styleId"]);
            }), r;
        }
    }
    return !1;
  }
  replace(t, r, n, s) {
    for (const a of s)
      !Array.isArray(r[a]) && typeof r[a] != "number" || (Array.isArray(r[a]) ? r[a] = t.getIds(
        n,
        r[a]
      ) : r[a] = t.getId(n, r[a]));
    return r;
  }
  replaceIds(t, r, n) {
    return this.replace(this.crossOriginIframeMirror, t, r, n);
  }
  replaceStyleIds(t, r, n) {
    return this.replace(this.crossOriginIframeStyleMirror, t, r, n);
  }
  replaceIdOnNode(t, r) {
    this.replaceIds(t, r, ["id", "rootId"]), "childNodes" in t && t.childNodes.forEach((n) => {
      this.replaceIdOnNode(n, r);
    });
  }
  patchRootIdOnNode(t, r) {
    t.type !== Vi.Document && !t.rootId && (t.rootId = r), "childNodes" in t && t.childNodes.forEach((n) => {
      this.patchRootIdOnNode(n, r);
    });
  }
}
class Ll {
  constructor(t) {
    A(this, "shadowDoms", /* @__PURE__ */ new WeakSet()), A(this, "mutationCb"), A(this, "scrollCb"), A(this, "bypassOptions"), A(this, "mirror"), A(this, "restoreHandlers", []), this.mutationCb = t.mutationCb, this.scrollCb = t.scrollCb, this.bypassOptions = t.bypassOptions, this.mirror = t.mirror, this.init();
  }
  init() {
    this.reset(), this.patchAttachShadow(Element, document);
  }
  addShadowRoot(t, r) {
    if (!je(t) || this.shadowDoms.has(t)) return;
    this.shadowDoms.add(t);
    const [n] = Yi(
      {
        ...this.bypassOptions,
        doc: r,
        mutationCb: this.mutationCb,
        mirror: this.mirror,
        shadowDomManager: this
      },
      t
    );
    this.restoreHandlers.push(() => n.disconnect()), this.restoreHandlers.push(
      Ki({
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
        this.mirror.getId(_.host(t))
      ), this.restoreHandlers.push(
        Xi(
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
  patchAttachShadow(t, r) {
    const n = this;
    this.restoreHandlers.push(
      ke(
        t.prototype,
        "attachShadow",
        function(s) {
          return function(a) {
            const f = s.call(this, a), d = _.shadowRoot(this);
            return d && Gi(this) && n.addShadowRoot(d, r), f;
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
var Be = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789+/", Tl = typeof Uint8Array > "u" ? [] : new Uint8Array(256);
for (var ut = 0; ut < Be.length; ut++)
  Tl[Be.charCodeAt(ut)] = ut;
var _l = function(e) {
  var t = new Uint8Array(e), r, n = t.length, s = "";
  for (r = 0; r < n; r += 3)
    s += Be[t[r] >> 2], s += Be[(t[r] & 3) << 4 | t[r + 1] >> 4], s += Be[(t[r + 1] & 15) << 2 | t[r + 2] >> 6], s += Be[t[r + 2] & 63];
  return n % 3 === 2 ? s = s.substring(0, s.length - 1) + "=" : n % 3 === 1 && (s = s.substring(0, s.length - 2) + "=="), s;
};
const Un = /* @__PURE__ */ new Map();
function Pl(e, t) {
  let r = Un.get(e);
  return r || (r = /* @__PURE__ */ new Map(), Un.set(e, r)), r.has(t) || r.set(t, []), r.get(t);
}
const Qi = (e, t, r) => {
  if (!e || !(eo(e, t) || typeof e == "object"))
    return;
  const n = e.constructor.name, s = Pl(r, n);
  let a = s.indexOf(e);
  return a === -1 && (a = s.length, s.push(e)), a;
};
function ft(e, t, r) {
  if (e instanceof Array)
    return e.map((n) => ft(n, t, r));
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
    const n = e.constructor.name, s = _l(e);
    return {
      rr_type: n,
      base64: s
    };
  } else {
    if (e instanceof DataView)
      return {
        rr_type: e.constructor.name,
        args: [
          ft(e.buffer, t, r),
          e.byteOffset,
          e.byteLength
        ]
      };
    if (e instanceof HTMLImageElement) {
      const n = e.constructor.name, { src: s } = e;
      return {
        rr_type: n,
        src: s
      };
    } else if (e instanceof HTMLCanvasElement) {
      const n = "HTMLImageElement", s = e.toDataURL();
      return {
        rr_type: n,
        src: s
      };
    } else {
      if (e instanceof ImageData)
        return {
          rr_type: e.constructor.name,
          args: [ft(e.data, t, r), e.width, e.height]
        };
      if (eo(e, t) || typeof e == "object") {
        const n = e.constructor.name, s = Qi(e, t, r);
        return {
          rr_type: n,
          index: s
        };
      }
    }
  }
  return e;
}
const Zi = (e, t, r) => e.map((n) => ft(n, t, r)), eo = (e, t) => !![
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
  (s) => typeof t[s] == "function"
).find(
  (s) => e instanceof t[s]
);
function Dl(e, t, r, n) {
  const s = [], a = Object.getOwnPropertyNames(
    t.CanvasRenderingContext2D.prototype
  );
  for (const f of a)
    try {
      if (typeof t.CanvasRenderingContext2D.prototype[f] != "function")
        continue;
      const d = ke(
        t.CanvasRenderingContext2D.prototype,
        f,
        function(l) {
          return function(...p) {
            return oe(this.canvas, r, n, !0) || setTimeout(() => {
              const i = Zi(p, t, this);
              e(this.canvas, {
                type: ze["2D"],
                property: f,
                args: i
              });
            }, 0), l.apply(this, p);
          };
        }
      );
      s.push(d);
    } catch {
      const d = Nt(
        t.CanvasRenderingContext2D.prototype,
        f,
        {
          set(l) {
            e(this.canvas, {
              type: ze["2D"],
              property: f,
              args: [l],
              setter: !0
            });
          }
        }
      );
      s.push(d);
    }
  return () => {
    s.forEach((f) => f());
  };
}
function Ul(e) {
  return e === "experimental-webgl" ? "webgl" : e;
}
function $n(e, t, r, n) {
  const s = [];
  try {
    const a = ke(
      e.HTMLCanvasElement.prototype,
      "getContext",
      function(f) {
        return function(d, ...l) {
          if (!oe(this, t, r, !0)) {
            const p = Ul(d);
            if ("__context" in this || (this.__context = p), n && ["webgl", "webgl2"].includes(p))
              if (l[0] && typeof l[0] == "object") {
                const i = l[0];
                i.preserveDrawingBuffer || (i.preserveDrawingBuffer = !0);
              } else
                l.splice(0, 1, {
                  preserveDrawingBuffer: !0
                });
          }
          return f.apply(this, [d, ...l]);
        };
      }
    );
    s.push(a);
  } catch {
    console.error("failed to patch HTMLCanvasElement.prototype.getContext");
  }
  return () => {
    s.forEach((a) => a());
  };
}
function Fn(e, t, r, n, s, a) {
  const f = [], d = Object.getOwnPropertyNames(e);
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
              if (Qi(u, a, this), "tagName" in this.canvas && !oe(this.canvas, n, s, !0)) {
                const o = Zi(h, a, this), m = {
                  type: t,
                  property: l,
                  args: o
                };
                r(this.canvas, m);
              }
              return u;
            };
          }
        );
        f.push(p);
      } catch {
        const p = Nt(e, l, {
          set(i) {
            r(this.canvas, {
              type: t,
              property: l,
              args: [i],
              setter: !0
            });
          }
        });
        f.push(p);
      }
  return f;
}
function $l(e, t, r, n) {
  const s = [];
  return typeof t.WebGLRenderingContext < "u" && s.push(
    ...Fn(
      t.WebGLRenderingContext.prototype,
      ze.WebGL,
      e,
      r,
      n,
      t
    )
  ), typeof t.WebGL2RenderingContext < "u" && s.push(
    ...Fn(
      t.WebGL2RenderingContext.prototype,
      ze.WebGL2,
      e,
      r,
      n,
      t
    )
  ), () => {
    s.forEach((a) => a());
  };
}
const to = `(function() {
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
`, Bn = typeof self < "u" && self.Blob && new Blob([to], { type: "text/javascript;charset=utf-8" });
function Fl(e) {
  let t;
  try {
    if (t = Bn && (self.URL || self.webkitURL).createObjectURL(Bn), !t) throw "";
    const r = new Worker(t, {
      name: e?.name
    });
    return r.addEventListener("error", () => {
      (self.URL || self.webkitURL).revokeObjectURL(t);
    }), r;
  } catch {
    return new Worker(
      "data:text/javascript;charset=utf-8," + encodeURIComponent(to),
      {
        name: e?.name
      }
    );
  } finally {
    t && (self.URL || self.webkitURL).revokeObjectURL(t);
  }
}
class Bl {
  constructor(t) {
    A(this, "pendingCanvasMutations", /* @__PURE__ */ new Map()), A(this, "rafStamps", { latestId: 0, invokeId: null }), A(this, "mirror"), A(this, "mutationCb"), A(this, "resetObservers"), A(this, "frozen", !1), A(this, "locked", !1), A(this, "processMutation", (l, p) => {
      (this.rafStamps.invokeId && this.rafStamps.latestId !== this.rafStamps.invokeId || !this.rafStamps.invokeId) && (this.rafStamps.invokeId = this.rafStamps.latestId), this.pendingCanvasMutations.has(l) || this.pendingCanvasMutations.set(l, []), this.pendingCanvasMutations.get(l).push(p);
    });
    const {
      sampling: r = "all",
      win: n,
      blockClass: s,
      blockSelector: a,
      recordCanvas: f,
      dataURLOptions: d
    } = t;
    this.mutationCb = t.mutationCb, this.mirror = t.mirror, f && r === "all" && this.initCanvasMutationObserver(n, s, a), f && typeof r == "number" && this.initCanvasFPSObserver(r, n, s, a, {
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
  initCanvasFPSObserver(t, r, n, s, a) {
    const f = $n(
      r,
      n,
      s,
      !0
    ), d = /* @__PURE__ */ new Map(), l = new Fl();
    l.onmessage = (m) => {
      const { id: c } = m.data;
      if (d.set(c, !1), !("base64" in m.data)) return;
      const { base64: g, type: v, width: b, height: S } = m.data;
      this.mutationCb({
        id: c,
        type: ze["2D"],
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
      return r.document.querySelectorAll("canvas").forEach((c) => {
        oe(c, n, s, !0) || m.push(c);
      }), m;
    }, o = (m) => {
      if (i && m - i < p) {
        h = requestAnimationFrame(o);
        return;
      }
      i = m, u().forEach(async (c) => {
        var g;
        const v = this.mirror.getId(c);
        if (d.get(v) || c.width === 0 || c.height === 0) return;
        if (d.set(v, !0), ["webgl", "webgl2"].includes(c.__context)) {
          const S = c.getContext(c.__context);
          ((g = S?.getContextAttributes()) == null ? void 0 : g.preserveDrawingBuffer) === !1 && S.clear(S.COLOR_BUFFER_BIT);
        }
        const b = await createImageBitmap(c);
        l.postMessage(
          {
            id: v,
            bitmap: b,
            width: c.width,
            height: c.height,
            dataURLOptions: a.dataURLOptions
          },
          [b]
        );
      }), h = requestAnimationFrame(o);
    };
    h = requestAnimationFrame(o), this.resetObservers = () => {
      f(), cancelAnimationFrame(h);
    };
  }
  initCanvasMutationObserver(t, r, n) {
    this.startRAFTimestamping(), this.startPendingCanvasMutationFlusher();
    const s = $n(
      t,
      r,
      n,
      !1
    ), a = Dl(
      this.processMutation.bind(this),
      t,
      r,
      n
    ), f = $l(
      this.processMutation.bind(this),
      t,
      r,
      n
    );
    this.resetObservers = () => {
      s(), a(), f();
    };
  }
  startPendingCanvasMutationFlusher() {
    requestAnimationFrame(() => this.flushPendingCanvasMutations());
  }
  startRAFTimestamping() {
    const t = (r) => {
      this.rafStamps.latestId = r, requestAnimationFrame(t);
    };
    requestAnimationFrame(t);
  }
  flushPendingCanvasMutations() {
    this.pendingCanvasMutations.forEach(
      (t, r) => {
        const n = this.mirror.getId(r);
        this.flushPendingCanvasMutationFor(r, n);
      }
    ), requestAnimationFrame(() => this.flushPendingCanvasMutations());
  }
  flushPendingCanvasMutationFor(t, r) {
    if (this.frozen || this.locked)
      return;
    const n = this.pendingCanvasMutations.get(t);
    if (!n || r === -1) return;
    const s = n.map((f) => {
      const { type: d, ...l } = f;
      return l;
    }), { type: a } = n[0];
    this.mutationCb({ id: r, type: a, commands: s }), this.pendingCanvasMutations.delete(t);
  }
}
class zl {
  constructor(t) {
    A(this, "trackedLinkElements", /* @__PURE__ */ new WeakSet()), A(this, "mutationCb"), A(this, "adoptedStyleSheetCb"), A(this, "styleMirror", new fl()), this.mutationCb = t.mutationCb, this.adoptedStyleSheetCb = t.adoptedStyleSheetCb;
  }
  attachLinkElement(t, r) {
    "_cssText" in r.attributes && this.mutationCb({
      adds: [],
      removes: [],
      texts: [],
      attributes: [
        {
          id: r.id,
          attributes: r.attributes
        }
      ]
    }), this.trackLinkElement(t);
  }
  trackLinkElement(t) {
    this.trackedLinkElements.has(t) || (this.trackedLinkElements.add(t), this.trackStylesheetInLinkElement(t));
  }
  adoptStyleSheets(t, r) {
    if (t.length === 0) return;
    const n = {
      id: r,
      styleIds: []
    }, s = [];
    for (const a of t) {
      let f;
      this.styleMirror.has(a) ? f = this.styleMirror.getId(a) : (f = this.styleMirror.add(a), s.push({
        styleId: f,
        rules: Array.from(a.rules || CSSRule, (d, l) => ({
          rule: hi(d, a.href),
          index: l
        }))
      })), n.styleIds.push(f);
    }
    s.length > 0 && (n.styles = s), this.adoptedStyleSheetCb(n);
  }
  reset() {
    this.styleMirror.reset(), this.trackedLinkElements = /* @__PURE__ */ new WeakSet();
  }
  // TODO: take snapshot on stylesheet reload by applying event listener
  trackStylesheetInLinkElement(t) {
  }
}
class Wl {
  constructor() {
    A(this, "nodeMap", /* @__PURE__ */ new WeakMap()), A(this, "active", !1);
  }
  inOtherBuffer(t, r) {
    const n = this.nodeMap.get(t);
    return n && Array.from(n).some((s) => s !== r);
  }
  add(t, r) {
    this.active || (this.active = !0, requestAnimationFrame(() => {
      this.nodeMap = /* @__PURE__ */ new WeakMap(), this.active = !1;
    })), this.nodeMap.set(t, (this.nodeMap.get(t) || /* @__PURE__ */ new Set()).add(r));
  }
  destroy() {
  }
}
let Q, ht, Ur, bt = !1;
try {
  if (Array.from([1], (e) => e * 2)[0] !== 2) {
    const e = document.createElement("iframe");
    document.body.appendChild(e), Array.from = ((ws = e.contentWindow) == null ? void 0 : ws.Array.from) || Array.from, document.body.removeChild(e);
  }
} catch (e) {
  console.debug("Unable to override Array.from", e);
}
const me = Ho();
function we(e = {}) {
  const {
    emit: t,
    checkoutEveryNms: r,
    checkoutEveryNth: n,
    blockClass: s = "rr-block",
    blockSelector: a = null,
    ignoreClass: f = "rr-ignore",
    ignoreSelector: d = null,
    maskTextClass: l = "rr-mask",
    maskTextSelector: p = null,
    inlineStylesheet: i = !0,
    maskAllInputs: h,
    maskInputOptions: u,
    slimDOMOptions: o,
    maskInputFn: m,
    maskTextFn: c,
    hooks: g,
    packFn: v,
    sampling: b = {},
    dataURLOptions: S = {},
    mousemoveWait: R,
    recordDOM: w = !0,
    recordCanvas: y = !1,
    recordCrossOriginIframes: C = !1,
    recordAfter: E = e.recordAfter === "DOMContentLoaded" ? e.recordAfter : "load",
    userTriggeredOnInput: I = !1,
    collectFonts: O = !1,
    inlineImages: T = !1,
    plugins: N,
    keepIframeSrcFn: x = () => !1,
    ignoreCSSAttributes: ae = /* @__PURE__ */ new Set([]),
    errorHandler: se
  } = e;
  gl(se);
  const F = C ? window.parent === window : !0;
  let B = !1;
  if (!F)
    try {
      window.parent.document && (B = !1);
    } catch {
      B = !0;
    }
  if (F && !t)
    throw new Error("emit function is required");
  if (!F && !B)
    return () => {
    };
  R !== void 0 && b.mousemove === void 0 && (b.mousemove = R), me.reset();
  const J = h === !0 ? {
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
  } : u !== void 0 ? u : { password: !0 }, te = Si(o);
  cl();
  let X, W = 0;
  const be = (L) => {
    for (const G of N || [])
      G.eventProcessor && (L = G.eventProcessor(L));
    return v && // Disable packing events which will be emitted to parent frames.
    !B && (L = v(L)), L;
  };
  Q = (L, G) => {
    var q;
    const V = L;
    if (V.timestamp = Ve(), (q = Me[0]) != null && q.isFrozen() && V.type !== $.FullSnapshot && !(V.type === $.IncrementalSnapshot && V.data.source === D.Mutation) && Me.forEach((Z) => Z.unfreeze()), F)
      t?.(be(V), G);
    else if (B) {
      const Z = {
        type: "rrweb",
        event: be(V),
        origin: window.location.origin,
        isCheckout: G
      };
      window.parent.postMessage(Z, "*");
    }
    if (V.type === $.FullSnapshot)
      X = V, W = 0;
    else if (V.type === $.IncrementalSnapshot) {
      if (V.data.source === D.Mutation && V.data.isAttachIframe)
        return;
      W++;
      const Z = n && W >= n, z = r && V.timestamp - X.timestamp > r;
      (Z || z) && ht(!0);
    }
  };
  const M = (L) => {
    Q({
      type: $.IncrementalSnapshot,
      data: {
        source: D.Mutation,
        ...L
      }
    });
  }, de = (L) => Q({
    type: $.IncrementalSnapshot,
    data: {
      source: D.Scroll,
      ...L
    }
  }), le = (L) => Q({
    type: $.IncrementalSnapshot,
    data: {
      source: D.CanvasMutation,
      ...L
    }
  }), Ee = (L) => Q({
    type: $.IncrementalSnapshot,
    data: {
      source: D.AdoptedStyleSheet,
      ...L
    }
  }), k = new zl({
    mutationCb: M,
    adoptedStyleSheetCb: Ee
  }), P = new Nl({
    mirror: me,
    mutationCb: M,
    stylesheetManager: k,
    recordCrossOriginIframes: C,
    wrappedEmit: Q
  });
  for (const L of N || [])
    L.getMirror && L.getMirror({
      nodeMirror: me,
      crossOriginIframeMirror: P.crossOriginIframeMirror,
      crossOriginIframeStyleMirror: P.crossOriginIframeStyleMirror
    });
  const j = new Wl();
  Ur = new Bl({
    recordCanvas: y,
    mutationCb: le,
    win: window,
    blockClass: s,
    blockSelector: a,
    mirror: me,
    sampling: b.canvas,
    dataURLOptions: S
  });
  const re = new Ll({
    mutationCb: M,
    scrollCb: de,
    bypassOptions: {
      blockClass: s,
      blockSelector: a,
      maskTextClass: l,
      maskTextSelector: p,
      inlineStylesheet: i,
      maskInputOptions: J,
      dataURLOptions: S,
      maskTextFn: c,
      maskInputFn: m,
      recordCanvas: y,
      inlineImages: T,
      sampling: b,
      slimDOMOptions: te,
      iframeManager: P,
      stylesheetManager: k,
      canvasManager: Ur,
      keepIframeSrcFn: x,
      processedNodeManager: j
    },
    mirror: me
  });
  ht = (L = !1) => {
    if (!w)
      return;
    Q(
      {
        type: $.Meta,
        data: {
          href: window.location.href,
          width: Bi(),
          height: Fi()
        }
      },
      L
    ), k.reset(), re.init(), Me.forEach((q) => q.lock());
    const G = ya(document, {
      mirror: me,
      blockClass: s,
      blockSelector: a,
      maskTextClass: l,
      maskTextSelector: p,
      inlineStylesheet: i,
      maskAllInputs: J,
      maskTextFn: c,
      maskInputFn: m,
      slimDOM: te,
      dataURLOptions: S,
      recordCanvas: y,
      inlineImages: T,
      onSerialize: (q) => {
        qi(q, me) && P.addIframe(q), ji(q, me) && k.trackLinkElement(q), qr(q) && re.addShadowRoot(_.shadowRoot(q), document);
      },
      onIframeLoad: (q, V) => {
        P.attachIframe(q, V), re.observeAttachShadow(q);
      },
      onStylesheetLoad: (q, V) => {
        k.attachLinkElement(q, V);
      },
      keepIframeSrcFn: x
    });
    if (!G)
      return console.warn("Failed to snapshot the document");
    Q(
      {
        type: $.FullSnapshot,
        data: {
          node: G,
          initialOffset: $i(window)
        }
      },
      L
    ), Me.forEach((q) => q.unlock()), document.adoptedStyleSheets && document.adoptedStyleSheets.length > 0 && k.adoptStyleSheets(
      document.adoptedStyleSheets,
      me.getId(document)
    );
  };
  try {
    const L = [], G = (V) => {
      var Z;
      return U(kl)(
        {
          mutationCb: M,
          mousemoveCb: (z, Le) => Q({
            type: $.IncrementalSnapshot,
            data: {
              source: Le,
              positions: z
            }
          }),
          mouseInteractionCb: (z) => Q({
            type: $.IncrementalSnapshot,
            data: {
              source: D.MouseInteraction,
              ...z
            }
          }),
          scrollCb: de,
          viewportResizeCb: (z) => Q({
            type: $.IncrementalSnapshot,
            data: {
              source: D.ViewportResize,
              ...z
            }
          }),
          inputCb: (z) => Q({
            type: $.IncrementalSnapshot,
            data: {
              source: D.Input,
              ...z
            }
          }),
          mediaInteractionCb: (z) => Q({
            type: $.IncrementalSnapshot,
            data: {
              source: D.MediaInteraction,
              ...z
            }
          }),
          styleSheetRuleCb: (z) => Q({
            type: $.IncrementalSnapshot,
            data: {
              source: D.StyleSheetRule,
              ...z
            }
          }),
          styleDeclarationCb: (z) => Q({
            type: $.IncrementalSnapshot,
            data: {
              source: D.StyleDeclaration,
              ...z
            }
          }),
          canvasMutationCb: le,
          fontCb: (z) => Q({
            type: $.IncrementalSnapshot,
            data: {
              source: D.Font,
              ...z
            }
          }),
          selectionCb: (z) => {
            Q({
              type: $.IncrementalSnapshot,
              data: {
                source: D.Selection,
                ...z
              }
            });
          },
          customElementCb: (z) => {
            Q({
              type: $.IncrementalSnapshot,
              data: {
                source: D.CustomElement,
                ...z
              }
            });
          },
          blockClass: s,
          ignoreClass: f,
          ignoreSelector: d,
          maskTextClass: l,
          maskTextSelector: p,
          maskInputOptions: J,
          inlineStylesheet: i,
          sampling: b,
          recordDOM: w,
          recordCanvas: y,
          inlineImages: T,
          userTriggeredOnInput: I,
          collectFonts: O,
          doc: V,
          maskInputFn: m,
          maskTextFn: c,
          keepIframeSrcFn: x,
          blockSelector: a,
          slimDOMOptions: te,
          dataURLOptions: S,
          mirror: me,
          iframeManager: P,
          stylesheetManager: k,
          shadowDomManager: re,
          processedNodeManager: j,
          canvasManager: Ur,
          ignoreCSSAttributes: ae,
          plugins: ((Z = N?.filter((z) => z.observer)) == null ? void 0 : Z.map((z) => ({
            observer: z.observer,
            options: z.options,
            callback: (Le) => Q({
              type: $.Plugin,
              data: {
                plugin: z.name,
                payload: Le
              }
            })
          }))) || []
        },
        g
      );
    };
    P.addLoadListener((V) => {
      try {
        L.push(G(V.contentDocument));
      } catch (Z) {
        console.warn(Z);
      }
    });
    const q = () => {
      ht(), L.push(G(document)), bt = !0;
    };
    return ["interactive", "complete"].includes(document.readyState) ? q() : (L.push(
      ie("DOMContentLoaded", () => {
        Q({
          type: $.DomContentLoaded,
          data: {}
        }), E === "DOMContentLoaded" && q();
      })
    ), L.push(
      ie(
        "load",
        () => {
          Q({
            type: $.Load,
            data: {}
          }), E === "load" && q();
        },
        window
      )
    )), () => {
      L.forEach((V) => {
        try {
          V();
        } catch (Z) {
          String(Z).toLowerCase().includes("cross-origin") || console.warn(Z);
        }
      }), j.destroy(), bt = !1, yl();
    };
  } catch (L) {
    console.warn(L);
  }
}
we.addCustomEvent = (e, t) => {
  if (!bt)
    throw new Error("please add custom event after start recording");
  Q({
    type: $.Custom,
    data: {
      tag: e,
      payload: t
    }
  });
};
we.freezePage = () => {
  Me.forEach((e) => e.freeze());
};
we.takeFullSnapshot = (e) => {
  if (!bt)
    throw new Error("please take full snapshot after start recording");
  ht(e);
};
we.mirror = me;
var zn;
(function(e) {
  e[e.NotStarted = 0] = "NotStarted", e[e.Running = 1] = "Running", e[e.Stopped = 2] = "Stopped";
})(zn || (zn = {}));
const { addCustomEvent: Wc } = we, { freezePage: qc } = we, { takeFullSnapshot: jc } = we, ql = "off", jl = "tamp.replay.consent", Hl = "granted";
function Gl(e) {
  const t = {
    "tamp.masking.level": e.maskingLevel,
    "tamp.identity.mode": ql
  }, r = e.serviceName?.trim(), n = e.environment?.trim(), s = e.version?.trim();
  r && (t["service.name"] = r), n && (t["deployment.environment"] = n), s && (t["service.version"] = s);
  const a = Math.round(e.viewportWidth ?? 0), f = Math.round(e.viewportHeight ?? 0);
  return a > 0 && f > 0 && (t["browser.viewport"] = `${a}x${f}`), t;
}
const Vl = "tamp.console", Jl = "tamp.network";
function Yl(e) {
  return e.replace(/[^/]/g, "*");
}
function Qe(e, t, r = !1) {
  try {
    const n = new URL(e, t);
    if (n.protocol !== "http:" && n.protocol !== "https:") return Xl(n);
    const s = r ? Yl(n.pathname) : n.pathname;
    return n.origin === t ? s : `${n.origin}${s}`;
  } catch {
    return "(invalid url)";
  }
}
const Kl = /^([\w.+-]+\/[\w.+-]+)\s*[;,]/;
function Xl(e) {
  if (e.protocol === "data:") {
    const t = Kl.exec(e.pathname)?.[1];
    return t ? `data:${t.toLowerCase()}` : "data:";
  }
  return e.origin === "null" ? e.protocol : e.protocol === "blob:" ? `blob:${e.origin}` : e.origin;
}
const Ql = ["/ingest/replay", "/ingest/client"];
function Zl(e, t, r = []) {
  try {
    const n = new URL(e, t);
    return n.origin === t && Ql.some((s) => n.pathname.startsWith(s)) ? !1 : !r.some((s) => {
      try {
        const a = new URL(s, t);
        return n.origin === a.origin && n.pathname.startsWith(a.pathname);
      } catch {
        return !1;
      }
    });
  } catch {
    return !0;
  }
}
function eu(e, t) {
  try {
    const r = new URL(e, t);
    return r.origin === t && r.pathname.startsWith("/api/");
  } catch {
    return !1;
  }
}
function Wn(e) {
  return Array.from(e, (t) => t.toString(16).padStart(2, "0")).join("");
}
function tu(e = (t) => crypto.getRandomValues(new Uint8Array(t))) {
  let t = Wn(e(16)), r = Wn(e(8));
  return /^0+$/.test(t) && (t = "0".repeat(31) + "1"), /^0+$/.test(r) && (r = "0".repeat(15) + "1"), { header: `00-${t}-${r}-01`, traceId: t };
}
const ru = /^[\da-f]{2}-([\da-f]{32})-[\da-f]{16}-[\da-f]{2}$/i;
function su(e, t, r) {
  const n = e.fetch, s = r.now ?? (() => performance.now()), a = r.mint ?? (() => tu()), f = async (d, l) => {
    const p = d instanceof Request ? d : new URL(String(d), r.base ?? r.origin), i = new Request(p, l);
    if (!Zl(i.url, r.origin, r.unrecorded)) return n(i);
    let h = i.headers.get("traceparent")?.match(ru)?.[1]?.toLowerCase();
    if (!h && eu(i.url, r.origin)) {
      const m = a();
      i.headers.set("traceparent", m.header), h = m.traceId;
    }
    const u = { method: i.method.toUpperCase(), url: Qe(i.url, r.origin, r.maskPaths), traceId: h }, o = s();
    try {
      const m = await n(i);
      return qn(t, { ...u, status: m.status, durationMs: Math.max(0, s() - o) }), m;
    } catch (m) {
      throw qn(t, { ...u, status: 0, durationMs: Math.max(0, s() - o) }), m;
    }
  };
  return e.fetch = f, () => {
    e.fetch === f && (e.fetch = n);
  };
}
function qn(e, t) {
  try {
    e(t);
  } catch {
  }
}
const nu = ["log", "info", "warn", "error", "debug"], iu = 200, ou = 500, au = String.raw`[\w.-]*?(?:password|passwd|secret|token|api[_-]?key|authorization|sess(?:ion)?[_-]?id|sid)`, jn = /^(?:Basic|Bearer|Digest|Negotiate|NTLM)\s+/i, lu = new RegExp(
  String.raw`(?<![\w.-])(["']?)(${au})\1(\s*[:=]\s*)(?:"((?:[^"\\]|\\.)*)"|'([^']*)'|((?:Basic|Bearer|Digest|Negotiate|NTLM)\s+)?([^\s,;"'&}\]]+))`,
  "gi"
);
function uu(e, t, r, n, s, a, f) {
  const d = `${t}${r}${t}${n}`;
  return s !== void 0 ? `${d}"${s.match(jn)?.[0] ?? ""}[masked]"` : a !== void 0 ? `${d}'${a.match(jn)?.[0] ?? ""}[masked]'` : `${d}${f ?? ""}[masked]`;
}
const cu = [
  [/\b(https?:\/\/[^\s?#"']+)\?[^\s#"']*/gi, "$1?[query]"],
  [/\bBearer\s+[^\s"']+/gi, "Bearer [token]"],
  [/\beyJ[\w-]+\.[\w-]+\.[\w-]+/g, "[token]"],
  [/[\w.+-]+@[\w-]+(?:\.[\w-]+)+/g, "[email]"],
  [/\b(?:\d[ -]?){12,18}\d\b/g, "[number]"],
  [/[A-Za-z0-9+/_=-]{32,}/g, "[token]"]
];
function We(e) {
  let t = e.replace(lu, uu);
  for (const [r, n] of cu) t = t.replace(r, n);
  return t;
}
function Hn(e, t) {
  return e.length > t ? e.slice(0, t - 1) + "…" : e;
}
function fu(e) {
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
function hu(e) {
  return Hn(e.map((t) => Hn(We(fu(t)), iu)).join(" "), ou);
}
function du(e, t) {
  const r = /* @__PURE__ */ new Map();
  let n = !1;
  for (const s of nu) {
    const a = e[s];
    typeof a == "function" && (r.set(s, a), e[s] = (...f) => {
      if (!n) {
        n = !0;
        try {
          t(s, hu(f));
        } catch {
        } finally {
          n = !1;
        }
      }
      a.apply(e, f);
    });
  }
  return () => {
    for (const [s, a] of r) e[s] = a;
  };
}
const Gn = 'url("data:,")', Vn = '"data:,"', pu = /* @__PURE__ */ new Set(["url", "src"]), mu = /* @__PURE__ */ new Set(["image-set", "-webkit-image-set", "image"]), gu = /* @__PURE__ */ new Set(["var", "attr"]);
function Ge(e) {
  return !e.includes("(") && !e.includes("@") ? e : ro(e, !1);
}
function ro(e, t) {
  const r = e.length;
  let n = "", s = 0, a = 0;
  const f = (d, l, p) => {
    n += e.slice(s, d) + p, s = l;
  };
  for (; a < r; ) {
    const d = e[a];
    if (d === '"' || d === "'") {
      const l = Hr(e, a);
      t && f(a, l, Vn), a = l;
    } else if (d === "/" && e[a + 1] === "*") {
      const l = e.indexOf("*/", a + 2);
      a = l < 0 ? r : l + 2;
    } else if (d === "@") {
      const [l, p] = Jn(e, a + 1);
      if (a = p, Yn(l).toLowerCase() === "import") {
        const i = wu(e, a);
        (e[i] === '"' || e[i] === "'") && (a = Hr(e, i), f(i, a, Gn));
      }
    } else if (vu(e, a)) {
      const l = a, [p, i] = Jn(e, a);
      if (a = i, e[a] !== "(") continue;
      const h = Yn(p).toLowerCase(), u = pu.has(h) ? Gn : t && gu.has(h) ? Vn : null;
      if (u === null && !mu.has(h)) continue;
      const o = yu(e, a + 1), m = o < 0 ? r : o;
      if (u !== null)
        f(l, m, u);
      else {
        const c = e.slice(a + 1, o < 0 ? r : o - 1);
        f(a + 1, m, ro(c, !0) + (o < 0 ? "" : ")"));
      }
      a = m;
    } else
      a++;
  }
  return s === 0 ? e : n + e.slice(s);
}
function Hr(e, t) {
  const r = e[t];
  let n = t + 1;
  for (; n < e.length; ) {
    const s = e[n];
    if (s === "\\") n += 2;
    else {
      if (s === r) return n + 1;
      if (s === `
`) return n;
      n++;
    }
  }
  return e.length;
}
function yu(e, t) {
  let r = 1, n = t;
  for (; n < e.length; ) {
    const s = e[n];
    if (s === '"' || s === "'") {
      n = Hr(e, n);
      continue;
    }
    if (s === "\\") n++;
    else if (s === "(") r++;
    else if (s === ")" && --r === 0) return n + 1;
    n++;
  }
  return -1;
}
function wu(e, t) {
  let r = t;
  for (; ; ) {
    for (; r < e.length && bu(e.charCodeAt(r)); ) r++;
    if (e[r] !== "/" || e[r + 1] !== "*") return r;
    const n = e.indexOf("*/", r + 2);
    r = n < 0 ? e.length : n + 2;
  }
}
const bu = (e) => e === 32 || e === 9 || e === 10 || e === 12 || e === 13, so = (e) => e >= 65 && e <= 90 || e >= 97 && e <= 122 || e === 95 || e >= 128, Su = (e) => so(e) || e === 45 || e >= 48 && e <= 57, no = (e, t) => e[t] === "\\" && t + 1 < e.length && e[t + 1] !== `
`;
function vu(e, t) {
  const r = e.charCodeAt(t);
  return so(r) || r === 45 || no(e, t);
}
function Jn(e, t) {
  let r = t;
  for (; r < e.length; )
    if (Su(e.charCodeAt(r)))
      r++;
    else if (no(e, r)) {
      const n = /^[\da-fA-F]{1,6}\s?/.exec(e.slice(r + 1, r + 8));
      r += 1 + (n ? n[0].length : 1);
    } else
      break;
  return [e.slice(t, r), r];
}
function Yn(e) {
  return e.includes("\\") ? e.replace(/\\([\da-fA-F]{1,6})\s?|\\([\s\S])/g, (t, r, n) => {
    if (r === void 0) return n;
    const s = parseInt(r, 16);
    return s === 0 || s > 1114111 || s >= 55296 && s <= 57343 ? "�" : String.fromCodePoint(s);
  }) : e;
}
const Cu = 15e3, Ru = 12e4, xu = 16 * 1024;
function Eu(e) {
  const t = Cu + Math.ceil(Math.max(0, e) * 1e3 / xu);
  return Math.min(Ru, t);
}
function St(e) {
  const t = new AbortController();
  let r = !1;
  const n = globalThis.setTimeout(() => {
    r = !0, t.abort(new DOMException("The upload deadline passed", "TimeoutError"));
  }, Eu(e));
  return {
    signal: t.signal,
    expired: () => r,
    clear: () => globalThis.clearTimeout(n)
  };
}
const Ou = 64 * 1024, io = 48 * 1024, Mu = Ou - io, Iu = new TextEncoder();
function Se(e) {
  return Iu.encode(e).length;
}
function Au(e, t, r, n) {
  const s = JSON.stringify(e).slice(0, -1), a = `${s}${s.length > 1 ? "," : ""}"events":[`, f = [];
  let d = Se(a) + Se("]}");
  for (const l of t) {
    if (f.length >= r) break;
    const p = JSON.stringify(l) ?? "null", i = d + Se(p) + (f.length > 0 ? 1 : 0);
    if (i > n) break;
    f.push(p), d = i;
  }
  return { take: f.length, body: `${a}${f.join(",")}]}`, bytes: d };
}
const Gr = ["inputs", "default", "strict"], ps = "default", ku = "tamp-mask", Nu = "tamp-ignore", Lu = /^(?:tamp|rr)-mask$/, Tu = /^(?:tamp|rr)-block$/, _u = `.${ku}, .rr-mask`, Pu = "img, picture, video, audio, canvas, svg, iframe, object, embed";
function oo(e) {
  if (typeof e != "string") return null;
  const t = e.trim().toLowerCase();
  return Gr.includes(t) ? t : null;
}
function Du(e, t) {
  return Gr.indexOf(e) >= Gr.indexOf(t) ? e : t;
}
function Ne(e) {
  return e.replace(/\S/g, "*");
}
function Uu(e) {
  try {
    return !!e?.closest?.(_u);
  } catch {
    return !1;
  }
}
const $u = (e, t) => Uu(t) ? Ne(e) : We(e);
function Fu(e) {
  const t = {
    maskAllInputs: !0,
    maskTextClass: Lu,
    blockClass: Tu,
    ignoreClass: Nu,
    ignoreSelector: ".rr-ignore",
    recordCanvas: !1,
    inlineImages: !1,
    collectFonts: !1
  };
  switch (e) {
    case "strict":
      return { ...t, maskTextSelector: "*", maskTextFn: (r) => Ne(r), blockSelector: Pu };
    case "default":
      return { ...t, maskTextSelector: "*", maskTextFn: $u };
    case "inputs":
      return t;
  }
}
const Bu = /* @__PURE__ */ new Set([
  "title",
  "alt",
  "placeholder",
  "label",
  "aria-label",
  "aria-description",
  "aria-placeholder",
  "aria-roledescription",
  "aria-valuetext"
]), ms = 2, gs = 3, ys = 0, zu = 8, Wu = 10, qu = 13, ju = 15, ao = 2, lo = 3, Hu = 5;
function uo(e, t, r) {
  let n = null;
  for (const [s, a] of Object.entries(e))
    typeof a == "string" && t.has(s.toLowerCase()) && (n ?? (n = { ...e }), n[s] = r(a));
  return n ?? e;
}
function Vr(e, t, r) {
  if (!e || typeof e != "object") return e;
  const n = e.type === ao && e.attributes ? uo(e.attributes, t, r) : e.attributes, s = Array.isArray(e.childNodes) ? e.childNodes.map((a) => Vr(a, t, r)) : e.childNodes;
  return n === e.attributes && s === e.childNodes ? e : { ...e, attributes: n, childNodes: s };
}
function Gu(e) {
  const t = Bu, r = We;
  if (e.type === ms && e.data.node)
    return { ...e, data: { ...e.data, node: Vr(e.data.node, t, r) } };
  if (e.type === gs && e.data.source === ys) {
    const n = { ...e.data };
    return Array.isArray(n.adds) && (n.adds = n.adds.map((s) => ({ ...s, node: Vr(s.node, t, r) }))), Array.isArray(n.attributes) && (n.attributes = n.attributes.map(
      (s) => s.attributes ? { ...s, attributes: uo(s.attributes, t, r) } : s
    )), { ...e, data: n };
  }
  return e;
}
const Ze = (e) => typeof e == "number" || typeof e == "boolean" ? e : void 0, Kn = (e) => typeof e == "string" ? e : Ze(e), ve = (e) => (t) => typeof t == "string" ? e.test(t) ? t : Ne(t) : Ze(t), Vu = (e) => typeof e == "string" ? "" : Ze(e), Xn = (e) => typeof e == "string" ? Ge(e) : !e || typeof e != "object" || Array.isArray(e) ? Ze(e) : Object.fromEntries(
  Object.entries(e).map(([t, r]) => [
    t,
    typeof r == "string" ? Ge(r) : Array.isArray(r) ? [Ge(String(r[0] ?? "")), r[1]] : r
  ])
), Qn = /^[+-]?(?:\d+(?:\.\d*)?|\.\d+)(?:px|%|\*)?$/i, $r = /^[a-z][\w+./ -]{0,127}$/i, Ju = /^(?:true|false|mixed|undefined|page|step|location|date|time|grammar|spelling)$/i, Yu = [
  // The page's selectors match on these, so its stylesheets lay the replay out as they laid out the page.
  ["class", Kn],
  ["id", Kn],
  // Inline style and recorded stylesheet text, URLs neutralized.
  ["style", Xn],
  ["_cssText", Xn],
  // Keywords that change how an element renders: input and list types, link relations, ARIA roles (selectors).
  ["rel", ve($r)],
  ["type", ve($r)],
  ["role", ve($r)],
  // Sizes and table structure.
  ...["width", "height", "colspan", "rowspan", "span", "cols", "rows", "size", "tabindex"].map((e) => [e, ve(Qn)]),
  // Text direction and language change layout (bidi, hyphenation, :lang() selectors).
  ["dir", ve(/^(?:ltr|rtl|auto)$/i)],
  ["lang", ve(/^[a-z]{1,8}(?:-[a-z\d]{1,8})*$/i)],
  // Boolean state: what is shown, open, checked or disabled.
  ...["hidden", "disabled", "checked", "selected", "open", "multiple", "readonly"].map((e) => [e, Vu]),
  // ARIA state from a closed vocabulary: menus and tabs are commonly shown and hidden by selectors on these.
  ...["expanded", "hidden", "selected", "checked", "pressed", "current", "disabled", "invalid", "busy", "modal", "readonly", "required"].map(
    (e) => [`aria-${e}`, ve(Ju)]
  ),
  // rrweb's replay internals: a blocked element's placeholder size, scroll positions, a dialog's modality.
  ...["rr_width", "rr_height", "rr_scrollLeft", "rr_scrollTop"].map((e) => [e, ve(Qn)]),
  ["rr_open_mode", ve(/^(?:modal|non-modal)$/)]
], Zn = new Map(Yu.map(([e, t]) => [e.toLowerCase(), t])), Ku = /* @__PURE__ */ new Set([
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
function Xu(e) {
  if (typeof e != "string") return;
  const t = e.trim();
  if (t === "") return "";
  try {
    const r = new URL(t);
    return r.origin === "null" ? r.protocol : `${r.origin}/`;
  } catch {
    return;
  }
}
function co(e, t = !1) {
  const r = {};
  for (const [n, s] of Object.entries(e)) {
    const a = n.toLowerCase();
    let f;
    s === null ? f = null : Zn.has(a) ? f = Zn.get(a)(s) : a === "href" ? f = t ? void 0 : Xu(s) : Ku.has(a) || a.startsWith("rr_") || a.startsWith("on") ? f = void 0 : f = typeof s == "string" ? Ne(s) : Ze(s), f !== void 0 && (r[n] = f);
  }
  return r;
}
function Jr(e, t) {
  if (!e || typeof e != "object") return e;
  const r = { ...e };
  if (e.type === ao && e.attributes) {
    const n = String(e.tagName ?? "").toLowerCase() === "link";
    n && typeof e.id == "number" && t.links.add(e.id), r.attributes = co(e.attributes, n);
  } else e.type === lo && typeof e.textContent == "string" ? r.textContent = Ge(e.textContent) : e.type === Hu && typeof e.textContent == "string" && (r.textContent = Ne(e.textContent));
  return Array.isArray(e.childNodes) && (r.childNodes = e.childNodes.map((n) => Jr(n, t))), r;
}
const Ue = (e) => typeof e == "string" ? Ge(e) : e, ei = (e) => e && typeof e == "object" ? { ...e, rule: Ue(e.rule) } : e;
function _e(e, t, r) {
  Array.isArray(e[t]) && (e[t] = e[t].map(r));
}
function Qu(e, t) {
  if (e.type === ms && e.data.node)
    return { ...e, data: { ...e.data, node: Jr(e.data.node, t) } };
  if (e.type !== gs) return e;
  const r = { ...e.data };
  switch (r.source) {
    case ys:
      _e(r, "adds", (n) => ({ ...n, node: Jr(n.node, t) })), _e(
        r,
        "attributes",
        (n) => n.attributes ? { ...n, attributes: co(n.attributes, t.links.has(n.id)) } : n
      ), _e(r, "texts", (n) => ({ ...n, value: Ue(n.value) }));
      break;
    case zu:
      _e(r, "adds", ei), "replace" in r && (r.replace = Ue(r.replace)), "replaceSync" in r && (r.replaceSync = Ue(r.replaceSync));
      break;
    case qu:
      if (r.set && typeof r.set == "object") {
        const n = r.set;
        r.set = { ...n, value: Ue(n.value) };
      }
      break;
    case ju:
      _e(r, "styles", (n) => {
        const s = { ...n };
        return _e(s, "rules", ei), s;
      });
      break;
    case Wu:
      "fontSource" in r && (r.fontSource = Ue(r.fontSource));
      break;
    default:
      return e;
  }
  return { ...e, data: r };
}
function ti(e) {
  const t = e;
  return t && typeof t == "object" && t.data ? t : null;
}
function ri(e, t) {
  const r = /* @__PURE__ */ new Set(), n = (s, a) => {
    if (!s || typeof s != "object") return s;
    if (s.type === lo && typeof s.id == "number")
      return s.isShadow !== !0 ? (r.delete(s.id), s) : (r.add(s.id), a && typeof s.textContent == "string" && s.textContent ? { ...s, textContent: e(s.textContent) } : s);
    if (!Array.isArray(s.childNodes)) return s;
    const f = s.childNodes.map((d) => n(d, a));
    return f.some((d, l) => d !== s.childNodes[l]) ? { ...s, childNodes: f } : s;
  };
  return (s) => {
    if (s.type === ms && s.data.node) {
      const d = n(s.data.node, t);
      return d === s.data.node ? s : { ...s, data: { ...s.data, node: d } };
    }
    if (s.type !== gs || s.data.source !== ys) return s;
    if (Array.isArray(s.data.removes))
      for (const d of s.data.removes) typeof d?.id == "number" && r.delete(d.id);
    const a = si(s.data.adds, (d) => {
      const l = n(d?.node, !0);
      return l === d?.node ? d : { ...d, node: l };
    }), f = si(
      s.data.texts,
      (d) => typeof d?.id == "number" && r.has(d.id) && typeof d.value == "string" && d.value ? { ...d, value: e(d.value) } : d
    );
    return a === s.data.adds && f === s.data.texts ? s : { ...s, data: { ...s.data, adds: a, texts: f } };
  };
}
function si(e, t) {
  if (!Array.isArray(e)) return e;
  const r = e.map(t);
  return r.some((n, s) => n !== e[s]) ? r : e;
}
function Zu(e) {
  if (e === "inputs") return (n) => n;
  if (e === "default") {
    const n = ri(We, !1);
    return (s) => {
      const a = ti(s);
      return a ? n(Gu(a)) : s;
    };
  }
  const t = { links: /* @__PURE__ */ new Set() }, r = ri(Ne, !0);
  return (n) => {
    const s = ti(n);
    return s ? r(Qu(s, t)) : n;
  };
}
function ec(e, t) {
  return t === "strict" ? Ne(e) : e;
}
async function tc(e, t, r, n = (...s) => fetch(...s)) {
  if (e === "strict") return "strict";
  const s = St(0);
  try {
    const a = await n(t, { headers: { "X-Tamp-Project-Key": r }, signal: s.signal });
    if (!a.ok) return "strict";
    const f = await a.json(), d = oo(f?.minimumMaskingLevel);
    return d ? Du(e, d) : "strict";
  } catch {
    return "strict";
  } finally {
    s.clear();
  }
}
class rc {
  constructor(t) {
    Oe(this, "segments", []);
    Oe(this, "total", 0);
    Oe(this, "anchor", null);
    Oe(this, "headless", !1);
    Oe(this, "oversize", !1);
    Oe(this, "now");
    this.options = t, this.now = t.now ?? (() => Date.now());
  }
  /** Bytes of serialized events held. Never more than maxBytes after a push returns. */
  get bytes() {
    return this.total;
  }
  /** Events held, across every segment. */
  get size() {
    return this.segments.reduce((t, r) => t + r.events.length, 0);
  }
  /** Segments held, each opening with a full snapshot. */
  get segmentCount() {
    return this.segments.length;
  }
  /** True when the page's bare snapshot is over the cap on its own: the ring holds nothing and asks for no checkout. */
  get overflowed() {
    return this.oversize;
  }
  /** Whether the recorder should take a full snapshot now: the ring lost its head, or (before the trigger) the newest
   *  segment is a window old. */
  checkoutDue() {
    if (this.oversize) return !1;
    if (this.headless) return !0;
    const t = this.segments[this.segments.length - 1];
    return this.anchor === null && t !== void 0 && this.now() - t.startedAt >= this.options.windowMs;
  }
  /** Add one serialized event. `checkout` marks the first event of a fresh full snapshot. */
  push(t, r = !1) {
    if (r || this.segments.length === 0 && !this.headless)
      this.segments.push({ startedAt: this.now(), events: [], bytes: 0 }), this.headless = !1;
    else if (this.headless)
      return;
    const n = this.segments[this.segments.length - 1], s = Se(t);
    n.events.push(t), n.bytes += s, this.total += s, this.trim();
  }
  /** The session was triggered at `at`: from now on the window is anchored there, so the lead-up is kept. */
  anchorAt(t) {
    this.anchor ?? (this.anchor = t), this.trim();
  }
  /** Apply both bounds now (the recorder calls this on its timer as well as on every push). */
  trim() {
    const t = (this.anchor ?? this.now()) - this.options.windowMs;
    for (; this.segments.length > 1 && this.segments[1].startedAt <= t; ) this.dropOldest();
    for (; this.total > this.options.maxBytes && this.segments.length > 1; ) this.dropOldest();
    this.total > this.options.maxBytes && (this.segments[0].events.length <= 2 && (this.oversize = !0), this.dropOldest(), this.headless = !0);
  }
  /** Everything held, one array of serialized events per segment, oldest first; the ring is left empty. */
  drain() {
    const t = this.segments.map((r) => r.events);
    return this.clear(), t;
  }
  /** Discard everything held. */
  clear() {
    this.segments = [], this.total = 0;
  }
  dropOldest() {
    const t = this.segments.shift();
    t && (this.total -= t.bytes);
  }
}
const sc = "/ingest/replay", nc = 5e3, ic = 3e4, oc = 4 * 1024 * 1024, ac = 24, lc = 1e3, ni = 6e4, uc = 3, cc = io;
function fc(e) {
  return JSON.stringify(e) ?? "null";
}
function hc(e) {
  const t = e?.status ?? 202;
  return t >= 200 && t < 300 ? { kind: "sent" } : t === 403 ? { kind: "refused" } : t === 408 || t === 429 || t >= 500 ? { kind: "retry", afterMs: dc(e) } : { kind: "dropped" };
}
function dc(e) {
  const t = e?.headers?.get("Retry-After")?.trim();
  if (!t) return 0;
  if (/^\d+$/.test(t)) return Number(t) * 1e3;
  const r = Date.parse(t);
  return Number.isNaN(r) ? 0 : Math.max(0, r - Date.now());
}
function pc(e, t = 0) {
  const r = Math.min(ni, lc * 2 ** Math.min(e - 1, 30)), n = r / 2 + Math.random() * (r / 2);
  return Math.max(n, Math.min(t, ni));
}
const mc = 4;
function gc(e, t) {
  const r = e;
  return r?.type === mc && typeof r.data?.href == "string" ? { ...r, data: { ...r.data, href: Qe(r.data.href, location.origin, t) } } : e;
}
function yc(e, t = {}, r = {}) {
  const n = r.sessionId ?? crypto.randomUUID(), s = r.ingestUrl ?? sc, a = r.policyUrl ?? `${s}/policy`, f = `${a}${a.includes("?") ? "&" : "?"}session=${encodeURIComponent(n)}`;
  let d = "starting";
  const l = new rc({
    windowMs: r.bufferWindowMs ?? ic,
    maxBytes: r.bufferMaxBytes ?? oc
  });
  let p = !1, i = [], h = [], u = !1, o = 0, m = null, c = 0;
  const g = /* @__PURE__ */ new WeakMap();
  let v = 0, b = !1, S = !1, R = {}, w = !1, y = !1, C = null;
  function E(k) {
    return `${JSON.stringify({
      sessionId: n,
      startUrl: Qe(location.href, location.origin, w),
      userAgent: navigator.userAgent,
      attributes: R
    }).slice(0, -1)},"events":[${k.join(",")}]}`;
  }
  function I(k) {
    return v + k <= cc;
  }
  async function O(k, P = Se(k), j = !0) {
    const re = j && I(P);
    re && (v += P);
    const L = St(P);
    try {
      const G = await fetch(s, {
        method: "POST",
        headers: { "Content-Type": "application/json", "X-Tamp-Project-Key": e },
        body: k,
        keepalive: re,
        signal: L.signal
      });
      return re ? b = !1 : b && (S = !0), hc(G);
    } catch {
      return L.expired() ? { kind: "retry", afterMs: 0, timedOut: !0 } : (re && (b = !0), { kind: "retry", afterMs: 0 });
    } finally {
      L.clear(), re && (v -= P);
    }
  }
  function T(k) {
    return E(k);
  }
  function N() {
    for (i.length > 0 && (h.push(i), i = []); h.length > ac; )
      h.shift(), c += 1;
  }
  function x() {
    m !== null && window.clearTimeout(m), m = null;
  }
  function ae(k, P) {
    if (P.kind === "sent")
      return o = 0, !0;
    if (P.kind === "dropped")
      return c += 1, !0;
    if (P.kind === "refused")
      return J(), !1;
    if (C === null) return !1;
    const j = P.timedOut ? (g.get(k) ?? 0) + 1 : 0;
    return j >= uc ? (g.delete(k), c += 1) : (j > 0 && g.set(k, j), h.unshift(k)), N(), o += 1, m === null && (m = window.setTimeout(() => {
      m = null, se();
    }, pc(o, P.afterMs))), !1;
  }
  async function se() {
    if (N(), !(u || m !== null)) {
      u = !0;
      try {
        for (; h.length > 0 && C !== null && m === null; ) {
          const k = h.shift(), P = T(k);
          if (!ae(k, await O(P, Se(P), !b && !S))) return;
        }
      } finally {
        u = !1;
      }
    }
  }
  function F() {
    if (!(C === null || d !== "streaming"))
      for (N(); h.length > 0; ) {
        const k = h[0];
        let P = Se(E([])), j = 0;
        for (; j < k.length; ) {
          const L = P + Se(k[j]) + (j > 0 ? 1 : 0);
          if (!I(L)) break;
          P = L, j += 1;
        }
        if (j === 0) return;
        const re = j === k.length ? k : k.slice(0, j);
        if (j === k.length ? h.shift() : h[0] = k.slice(j), O(E(k.slice(0, j)), P).then((L) => ae(re, L)).catch(() => {
        }), j < k.length) return;
      }
  }
  function B() {
    N();
    const k = h.flat();
    if (h = [], k.length === 0) return;
    const P = T(k);
    O(P, Se(P), !S).catch(() => {
    });
  }
  function J() {
    C?.(), C = null, d = "stopped", l.clear(), i = [], h = [];
  }
  function te() {
    try {
      we.takeFullSnapshot?.(!0);
    } catch {
    }
  }
  async function X() {
    if (p || d !== "buffering") return;
    p = !0;
    const k = St(0);
    try {
      const P = await fetch(f, { headers: { "X-Tamp-Project-Key": e }, signal: k.signal });
      if (!P.ok) return;
      (await P.json())?.record === !0 && W();
    } catch {
    } finally {
      k.clear(), p = !1;
    }
  }
  function W() {
    if (d !== "buffering") return;
    d = "requested", l.anchorAt(Date.now());
    const k = r.consent;
    (k ? Promise.resolve().then(() => k(n)) : Promise.resolve(!1)).then(
      (j) => j === !0 ? be() : M(),
      () => M()
      // A hook that fails has not approved.
    );
  }
  function be() {
    if (!(d !== "requested" || C === null)) {
      d = "streaming", R = { ...R, [jl]: Hl };
      for (const k of l.drain()) k.length > 0 && h.push(k);
      se();
    }
  }
  function M() {
    d === "requested" && J();
  }
  function de() {
    if (d === "streaming") {
      se();
      return;
    }
    l.checkoutDue() && te(), l.trim(), X();
  }
  function le(k) {
    R = Gl({
      ...t,
      maskingLevel: k,
      viewportWidth: window.innerWidth,
      viewportHeight: window.innerHeight
    }), w = k === "strict";
    const P = Zu(k), j = we({
      emit(Z, z) {
        const Le = fc(P(gc(Z, w)));
        d === "streaming" ? i.push(Le) : l.push(Le, z === !0);
      },
      ...Fu(k)
    }), re = [
      su(globalThis, (Z) => we.addCustomEvent(Jl, Z), {
        origin: location.origin,
        base: location.href,
        unrecorded: [s, a, ...r.unrecorded ?? []],
        maskPaths: w
      }),
      du(
        console,
        (Z, z) => we.addCustomEvent(Vl, { level: Z, message: ec(z, k) })
      )
    ], L = window.setInterval(de, nc), G = globalThis.document, q = () => F(), V = () => {
      G?.visibilityState === "hidden" && F();
    };
    window.addEventListener("pagehide", q), G?.addEventListener("visibilitychange", V), C = () => {
      window.clearInterval(L), x(), window.removeEventListener("pagehide", q), G?.removeEventListener("visibilitychange", V);
      for (const Z of re) Z();
      j?.();
    }, d = "buffering", X();
  }
  const Ee = tc(r.maskingLevel ?? ps, a, e).then((k) => y ? null : (le(k), k));
  return {
    sessionId: n,
    ready: Ee,
    get state() {
      return d;
    },
    get droppedChunks() {
      return c;
    },
    stop() {
      y = !0;
      const k = d === "streaming";
      C?.(), C = null, d = "stopped", k && B(), l.clear();
    }
  };
}
const wc = 5e3, ct = 25, Fr = 100, bc = 1e3, Sc = 8e3, vc = 2048;
function ii(e, t) {
  return e.length > t ? e.slice(0, t - 1) + "…" : e;
}
function Yr(e) {
  if (e instanceof Error) return e.message || e.name;
  if (typeof e == "string") return e;
  if (e === void 0) return "undefined";
  try {
    return JSON.stringify(e) ?? String(e);
  } catch {
    return String(e);
  }
}
function Cc(e, t, r) {
  const n = {
    kind: e.kind?.trim() || "script",
    level: e.level === "warn" ? "warn" : "error",
    message: ii(We(e.message || "Unknown error"), bc),
    atUnixMs: r
  };
  e.stack && (n.stack = ii(We(e.stack), Sc)), e.url && (n.url = Qe(e.url, t));
  const s = typeof e.type == "string" ? e.type.trim() : "";
  return s && s.length <= vc && (n.exceptionType = s), n;
}
function Rc(e, t) {
  const r = e.target;
  if (r && r !== t) {
    const s = typeof r.src == "string" && r.src ? r.src : typeof r.href == "string" && r.href ? r.href : null;
    if (s)
      return { kind: "script", message: `Failed to load ${typeof r.tagName == "string" ? r.tagName.toLowerCase() : "resource"}`, url: s };
  }
  if (e.error === void 0 && !e.message) return null;
  const n = e.error;
  return {
    kind: "script",
    message: n instanceof Error ? Yr(n) : e.message || Yr(n),
    stack: n instanceof Error ? n.stack ?? null : null,
    url: e.filename || null
  };
}
function xc(e) {
  return { kind: "unhandled", message: Yr(e), stack: e instanceof Error ? e.stack ?? null : null };
}
function Ec(e) {
  const t = e.now ?? (() => Date.now()), r = e.send ?? ((g, v) => globalThis.fetch(g, v));
  let n = [], s = !1, a = 0;
  const f = {};
  e.serviceName && (f.serviceName = e.serviceName), e.serviceVersion && (f.serviceVersion = e.serviceVersion), e.environment && (f.deploymentEnvironment = e.environment);
  function d(g) {
    if (!s) {
      try {
        const v = Cc(g, e.origin, t());
        n.push(v.url && g.url ? { event: v, maskedUrl: Qe(g.url, e.origin, !0) } : { event: v });
      } catch {
        return;
      }
      n.length > Fr && (n = n.slice(-Fr)), n.length >= ct && l();
    }
  }
  async function l(g = !1) {
    if (n.length === 0) return;
    const v = e.maskingLevel ? (e.maskingLevel() ?? "strict") === "strict" : !1, b = (O) => v && O.maskedUrl !== void 0 ? { ...O.event, url: O.maskedUrl } : O.event, S = { sessionId: e.sessionId(), userAgent: e.userAgent, ...f }, R = n.slice(0, ct).map(b), w = g ? Au(S, R, ct, Mu - a) : void 0;
    if (w?.take === 0) return;
    const y = n.slice(0, w?.take ?? ct);
    n = n.slice(y.length);
    const C = w?.body ?? JSON.stringify({ ...S, events: R }), E = w?.bytes ?? Se(C), I = St(E);
    g && (a += E);
    try {
      await r(e.ingestUrl, {
        method: "POST",
        headers: { "Content-Type": "application/json", "X-Tamp-Project-Key": e.projectKey },
        body: C,
        keepalive: g,
        signal: I.signal
      });
    } catch {
      n = y.concat(n).slice(0, Fr);
    } finally {
      I.clear(), g && (a -= E);
    }
  }
  const p = (g) => {
    const v = Rc(g, e.target);
    v && d(v);
  }, i = (g) => d(xc(g.reason)), h = () => void l(!0), u = () => {
    e.doc?.visibilityState === "hidden" && l(!0);
  };
  e.target.addEventListener("error", p, !0), e.target.addEventListener("unhandledrejection", i), e.target.addEventListener("pagehide", h), e.doc?.addEventListener("visibilitychange", u);
  const o = e.setInterval ?? ((g, v) => globalThis.setInterval(g, v)), m = e.clearInterval ?? ((g) => globalThis.clearInterval(g)), c = o(() => void l(), wc);
  return {
    report: d,
    flush: l,
    pending: () => n.length,
    stop() {
      s || (s = !0, m(c), e.target.removeEventListener("error", p, !0), e.target.removeEventListener("unhandledrejection", i), e.target.removeEventListener("pagehide", h), e.doc?.removeEventListener("visibilitychange", u), l(!0));
    }
  };
}
const Oc = "tamp_session_id", oi = "tamp.observer.session", Mc = /^[A-Za-z0-9._-]{8,128}$/;
function Ic(e) {
  return typeof e == "string" && Mc.test(e);
}
function Ac(e, t = () => crypto.randomUUID()) {
  try {
    const n = e?.getItem(oi);
    if (Ic(n)) return n;
  } catch {
  }
  const r = t();
  try {
    e?.setItem(oi, r);
  } catch {
  }
  return r;
}
function kc(e, t) {
  return `${Oc}=${encodeURIComponent(e)}; Path=/; SameSite=Lax${t ? "; Secure" : ""}`;
}
function ai(e, t, r) {
  try {
    e.cookie = kc(t, r);
  } catch {
  }
}
const Br = Symbol.for("tamp.observer.browser");
function ce() {
  const e = globalThis;
  return e[Br] ?? (e[Br] = {
    sessionId: null,
    recording: null,
    maskingLevel: null,
    errors: null,
    unlisten: null,
    consentHandler: null,
    pendingRequest: null
  });
}
function Nc(e) {
  if (!e || typeof e != "object") return null;
  const t = e, r = typeof t.projectKey == "string" ? t.projectKey.trim() : "";
  if (!r || typeof t.endpoint != "string") return null;
  const n = (s) => typeof s == "string" && s.trim() ? s.trim() : null;
  return {
    projectKey: r,
    endpoint: t.endpoint.trim().replace(/\/+$/, ""),
    serviceName: n(t.serviceName),
    environment: n(t.environment),
    version: n(t.version),
    replay: t.replay !== !1,
    errors: t.errors !== !1,
    // Absent means the default; a value that is present but unknown fails closed rather than open.
    maskingLevel: t.maskingLevel === void 0 || t.maskingLevel === null ? ps : oo(t.maskingLevel) ?? "strict",
    // Only an explicit pre-approval skips the hook; anything else asks it.
    replayConsent: t.replayConsent === "preapproved" ? "preapproved" : "callback",
    onRecordingRequested: typeof t.onRecordingRequested == "function" ? t.onRecordingRequested : null
  };
}
function fo(e, t) {
  try {
    e(t);
  } catch {
    t.deny();
  }
}
function Lc(e) {
  return (t) => e.replayConsent === "preapproved" ? Promise.resolve(!0) : new Promise((r) => {
    let n = !1;
    const s = (d) => {
      n || (n = !0, ce().pendingRequest === a && (ce().pendingRequest = null), r(d));
    }, a = Object.freeze({
      sessionId: t,
      approve: () => s(!0),
      deny: () => s(!1)
    });
    ce().pendingRequest = a;
    const f = ce().consentHandler;
    f && fo(f, a);
  });
}
function Tc(e) {
  const t = ce();
  t.consentHandler = typeof e == "function" ? e : null, t.consentHandler && t.pendingRequest && fo(t.consentHandler, t.pendingRequest);
}
function _c() {
  try {
    return globalThis.sessionStorage ?? null;
  } catch {
    return null;
  }
}
function ho(e) {
  const t = ce();
  if (t.sessionId) return t.sessionId;
  const r = Nc(e);
  if (!r) return null;
  const n = Ac(_c()), s = location.protocol === "https:";
  ai(document, n, s);
  const a = () => {
    document.visibilityState !== "hidden" && ai(document, n, s);
  };
  document.addEventListener("visibilitychange", a), window.addEventListener("focus", a);
  const f = `${r.endpoint}/ingest/replay`, d = `${r.endpoint}/ingest/client`;
  if (t.sessionId = n, t.maskingLevel = r.replay ? null : r.maskingLevel ?? ps, t.unlisten = () => {
    document.removeEventListener("visibilitychange", a), window.removeEventListener("focus", a);
  }, r.errors && (t.errors = Ec({
    target: window,
    doc: document,
    ingestUrl: d,
    projectKey: r.projectKey,
    sessionId: () => ce().sessionId,
    origin: location.origin,
    userAgent: navigator.userAgent,
    serviceName: r.serviceName,
    serviceVersion: r.version,
    environment: r.environment,
    maskingLevel: () => ce().maskingLevel
  })), r.onRecordingRequested && (t.consentHandler = r.onRecordingRequested), r.replay) {
    t.recording = yc(
      r.projectKey,
      { serviceName: r.serviceName, environment: r.environment, version: r.version },
      {
        sessionId: n,
        ingestUrl: f,
        unrecorded: [d],
        maskingLevel: r.maskingLevel,
        consent: Lc(r)
      }
    );
    const l = t.recording;
    l.ready.then(
      (p) => {
        p && ce().recording === l && (ce().maskingLevel = p);
      },
      () => {
      }
      // Recording failed to start: the level stays unknown, so error paths stay masked.
    );
  }
  return n;
}
function Pc() {
  const e = ce();
  e.recording?.stop(), e.errors?.stop(), e.unlisten?.(), e.recording = null, e.maskingLevel = null, e.errors = null, e.unlisten = null, e.sessionId = null, e.pendingRequest = null;
}
function Dc() {
  return ce().recording?.state ?? null;
}
function Uc() {
  return ce().sessionId;
}
function $c(e) {
  !e || typeof e.message != "string" || ce().errors?.report(e);
}
const Fc = "tamp-observer-config";
function Bc(e) {
  const r = e.getElementById(Fc)?.textContent?.trim();
  if (!r) return null;
  try {
    return JSON.parse(r);
  } catch {
    return null;
  }
}
function po(e = document) {
  try {
    return ho(Bc(e));
  } catch {
    return null;
  }
}
function Hc() {
  po();
}
function Gc() {
  po();
}
globalThis.TampObserver = {
  start: ho,
  stop: Pc,
  sessionId: Uc,
  reportError: $c,
  onRecordingRequested: Tc,
  replayState: Dc
};
export {
  Fc as CONFIG_ELEMENT_ID,
  po as autoStart,
  Gc as beforeStart,
  Hc as beforeWebStart,
  Tc as onRecordingRequested,
  Bc as readConfig,
  Dc as replayState,
  $c as reportError,
  Uc as sessionId,
  ho as start,
  Pc as stop
};
