var In = Object.defineProperty, An = (e, t, s) => t in e ? In(e, t, { enumerable: !0, configurable: !0, writable: !0, value: s }) : e[t] = s, A = (e, t, s) => An(e, typeof t != "symbol" ? t + "" : t, s), es, Nn = Object.defineProperty, kn = (e, t, s) => t in e ? Nn(e, t, { enumerable: !0, configurable: !0, writable: !0, value: s }) : e[t] = s, ts = (e, t, s) => kn(e, typeof t != "symbol" ? t + "" : t, s), X = /* @__PURE__ */ ((e) => (e[e.Document = 0] = "Document", e[e.DocumentType = 1] = "DocumentType", e[e.Element = 2] = "Element", e[e.Text = 3] = "Text", e[e.CDATA = 4] = "CDATA", e[e.Comment = 5] = "Comment", e))(X || {});
const rs = {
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
}, ss = {
  Node: ["contains", "getRootNode"],
  ShadowRoot: ["getSelection"],
  Element: [],
  MutationObserver: ["constructor"]
}, qe = {}, Ni = {}, Pn = () => !!globalThis.Zone;
function Tr(e) {
  if (qe[e])
    return qe[e];
  const t = globalThis[e], s = t.prototype, o = e in rs ? rs[e] : void 0, r = !!(o && // @ts-expect-error 2345
  o.every(
    (m) => {
      var l, d;
      return !!((d = (l = Object.getOwnPropertyDescriptor(s, m)) == null ? void 0 : l.get) != null && d.toString().includes("[native code]"));
    }
  )), u = e in ss ? ss[e] : void 0, h = !!(u && u.every(
    // @ts-expect-error 2345
    (m) => {
      var l;
      return typeof s[m] == "function" && ((l = s[m]) == null ? void 0 : l.toString().includes("[native code]"));
    }
  ));
  if (r && h && !Pn())
    return qe[e] = t.prototype, t.prototype;
  try {
    const m = document.createElement("iframe");
    m.style.display = "none", document.body.appendChild(m);
    const l = m.contentWindow;
    if (!l) return t.prototype;
    const d = l[e].prototype;
    if (!d)
      return m.remove(), s;
    const i = navigator.userAgent;
    return i.includes("Safari") && !i.includes("Chrome") ? (m.classList.add("rr-block"), m.setAttribute("__rrwebUntaintedMutationObserver", ""), Ni[e] = () => m.remove()) : m.remove(), qe[e] = d;
  } catch {
    return s;
  }
}
const vt = {};
function ne(e, t, s) {
  var o, r;
  const u = (o = vt[e]) == null ? void 0 : o[s];
  if (u) return u.call(t);
  const h = Tr(e), m = (r = Object.getOwnPropertyDescriptor(
    h,
    s
  )) == null ? void 0 : r.get;
  return m ? ((vt[e] || (vt[e] = {}))[s] = m, m.call(t)) : t[s];
}
const Ct = {};
function ki(e, t, s) {
  const o = `${e}.${String(s)}`;
  if (Ct[o])
    return Ct[o].bind(
      t
    );
  const u = Tr(e)[s];
  return typeof u != "function" ? t[s] : (Ct[o] = u, u.bind(t));
}
function Ln(e) {
  return ne("Node", e, "ownerDocument");
}
function _n(e) {
  return ne("Node", e, "childNodes");
}
function Dn(e) {
  return ne("Node", e, "parentNode");
}
function Tn(e) {
  return ne("Node", e, "parentElement");
}
function Un(e) {
  return ne("Node", e, "textContent");
}
function $n(e) {
  return ne("Node", e, "firstChild");
}
function Fn(e) {
  return ne("Node", e, "lastChild");
}
function zn(e) {
  return ne("Node", e, "nextSibling");
}
function Bn(e) {
  return ne("Node", e, "previousSibling");
}
function Wn(e, t) {
  return ki("Node", e, "contains")(t);
}
function qn(e) {
  return ki("Node", e, "getRootNode")();
}
function jn(e) {
  return !e || !("host" in e) ? null : ne("ShadowRoot", e, "host");
}
function Hn(e) {
  return e.styleSheets;
}
function Vn(e) {
  return !e || !("shadowRoot" in e) ? null : ne("Element", e, "shadowRoot");
}
function Gn(e, t) {
  return ne("Element", e, "querySelector")(t);
}
function Jn(e, t) {
  return ne("Element", e, "querySelectorAll")(t);
}
function Yn() {
  return [
    Tr("MutationObserver").constructor,
    Ni.MutationObserver ?? (() => {
    })
  ];
}
let Pi = Date.now;
/* @__PURE__ */ /[1-9][0-9]{12}/.test(Date.now().toString()) || (Pi = () => (/* @__PURE__ */ new Date()).getTime());
function Xn(e, t, s) {
  try {
    if (!(t in e))
      return () => {
      };
    const o = e[t], r = s(o);
    return typeof r == "function" && (r.prototype = r.prototype || {}, Object.defineProperties(r, {
      __rrweb_original__: {
        enumerable: !1,
        value: o
      }
    })), e[t] = r, () => {
      e[t] = o;
    };
  } catch {
    return () => {
    };
  }
}
const Q = {
  ownerDocument: Ln,
  childNodes: _n,
  parentNode: Dn,
  parentElement: Tn,
  textContent: Un,
  firstChild: $n,
  lastChild: Fn,
  nextSibling: zn,
  previousSibling: Bn,
  contains: Wn,
  getRootNode: qn,
  host: jn,
  styleSheets: Hn,
  shadowRoot: Vn,
  querySelector: Gn,
  querySelectorAll: Jn,
  nowTimestamp: Pi,
  mutationObserverCtor: Yn,
  patch: Xn
};
function Li(e) {
  return e.nodeType === e.ELEMENT_NODE;
}
function _e(e) {
  const t = (
    // anchor and textarea elements also have a `host` property
    // but only shadow roots have a `mode` property
    e && "host" in e && "mode" in e && Q.host(e) || null
  );
  return !!(t && "shadowRoot" in t && Q.shadowRoot(t) === e);
}
function De(e) {
  return Object.prototype.toString.call(e) === "[object ShadowRoot]";
}
function Kn(e) {
  return e.includes(" background-clip: text;") && !e.includes(" -webkit-background-clip: text;") && (e = e.replace(
    /\sbackground-clip:\s*text;/g,
    " -webkit-background-clip: text; background-clip: text;"
  )), e;
}
function Qn(e) {
  const { cssText: t } = e;
  if (t.split('"').length < 3) return t;
  const s = ["@import", `url(${JSON.stringify(e.href)})`];
  return e.layerName === "" ? s.push("layer") : e.layerName && s.push(`layer(${e.layerName})`), e.supportsText && s.push(`supports(${e.supportsText})`), e.media.length && s.push(e.media.mediaText), s.join(" ") + ";";
}
function Nr(e) {
  try {
    const t = e.rules || e.cssRules;
    if (!t)
      return null;
    let s = e.href;
    !s && e.ownerNode && (s = e.ownerNode.baseURI);
    const o = Array.from(
      t,
      (r) => _i(r, s)
    ).join("");
    return Kn(o);
  } catch {
    return null;
  }
}
function _i(e, t) {
  if (eo(e)) {
    let s;
    try {
      s = // for same-origin stylesheets,
      // we can access the imported stylesheet rules directly
      Nr(e.styleSheet) || // work around browser issues with the raw string `@import url(...)` statement
      Qn(e);
    } catch {
      s = e.cssText;
    }
    return e.styleSheet.href ? st(s, e.styleSheet.href) : s;
  } else {
    let s = e.cssText;
    return to(e) && e.selectorText.includes(":") && (s = Zn(s)), t ? st(s, t) : s;
  }
}
function Zn(e) {
  const t = /(\[(?:[\w-]+)[^\\])(:(?:[\w-]+)\])/gm;
  return e.replace(t, "$1\\$2");
}
function eo(e) {
  return "styleSheet" in e;
}
function to(e) {
  return "selectorText" in e;
}
class Di {
  constructor() {
    ts(this, "idNodeMap", /* @__PURE__ */ new Map()), ts(this, "nodeMetaMap", /* @__PURE__ */ new WeakMap());
  }
  getId(t) {
    var s;
    return t ? ((s = this.getMeta(t)) == null ? void 0 : s.id) ?? -1 : -1;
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
    const s = this.getId(t);
    this.idNodeMap.delete(s), t.childNodes && t.childNodes.forEach(
      (o) => this.removeNodeFromMap(o)
    );
  }
  has(t) {
    return this.idNodeMap.has(t);
  }
  hasNode(t) {
    return this.nodeMetaMap.has(t);
  }
  add(t, s) {
    const o = s.id;
    this.idNodeMap.set(o, t), this.nodeMetaMap.set(t, s);
  }
  replace(t, s) {
    const o = this.getNode(t);
    if (o) {
      const r = this.nodeMetaMap.get(o);
      r && this.nodeMetaMap.set(s, r);
    }
    this.idNodeMap.set(t, s);
  }
  reset() {
    this.idNodeMap = /* @__PURE__ */ new Map(), this.nodeMetaMap = /* @__PURE__ */ new WeakMap();
  }
}
function ro() {
  return new Di();
}
function tt({
  element: e,
  maskInputOptions: t,
  tagName: s,
  type: o,
  value: r,
  maskInputFn: u
}) {
  let h = r || "";
  const m = o && Se(o);
  return (t[s.toLowerCase()] || m && t[m]) && (u ? h = u(h, e) : h = "*".repeat(h.length)), h;
}
function Se(e) {
  return e.toLowerCase();
}
const is = "__rrweb_original__";
function so(e) {
  const t = e.getContext("2d");
  if (!t) return !0;
  const s = 50;
  for (let o = 0; o < e.width; o += s)
    for (let r = 0; r < e.height; r += s) {
      const u = t.getImageData, h = is in u ? u[is] : u;
      if (new Uint32Array(
        // eslint-disable-next-line @typescript-eslint/no-unsafe-argument, @typescript-eslint/no-unsafe-member-access
        h.call(
          t,
          o,
          r,
          Math.min(s, e.width - o),
          Math.min(s, e.height - r)
        ).data.buffer
      ).some((l) => l !== 0)) return !1;
    }
  return !0;
}
function rt(e) {
  const t = e.type;
  return e.hasAttribute("data-rr-is-password") ? "password" : t ? (
    // eslint-disable-next-line @typescript-eslint/no-unnecessary-type-assertion
    Se(t)
  ) : null;
}
function Ti(e, t) {
  let s;
  try {
    s = new URL(e, t ?? window.location.href);
  } catch {
    return null;
  }
  const o = /\.([0-9a-z]+)(?:$)/i, r = s.pathname.match(o);
  return r?.[1] ?? null;
}
function io(e) {
  let t = "";
  return e.indexOf("//") > -1 ? t = e.split("/").slice(0, 3).join("/") : t = e.split("/")[0], t = t.split("?")[0], t;
}
const no = /url\((?:(')([^']*)'|(")(.*?)"|([^)]*))\)/gm, oo = /^(?:[a-z+]+:)?\/\//i, ao = /^www\..*/i, lo = /^(data:)([^,]*),(.*)/i;
function st(e, t) {
  return (e || "").replace(
    no,
    (s, o, r, u, h, m) => {
      const l = r || h || m, d = o || u || "";
      if (!l)
        return s;
      if (oo.test(l) || ao.test(l))
        return `url(${d}${l}${d})`;
      if (lo.test(l))
        return `url(${d}${l}${d})`;
      if (l[0] === "/")
        return `url(${d}${io(t) + l}${d})`;
      const i = l.split("#")[0], f = l.substring(i.length), a = t.split("#")[0].split("/"), n = i.split("/");
      a.pop();
      for (const p of n)
        p !== "." && (p === ".." ? a.pop() : a.push(p));
      return `url(${d}${a.join("/")}${f}${d})`;
    }
  );
}
const Ui = "(?:/\\*[^*]*\\*/)|[\\s;]", uo = new RegExp(`${Ui}|\\b(0)px?`, "g"), co = new RegExp(Ui, "g");
function je(e, t = !1) {
  return t ? e.replace(co, "") : e.replace(uo, "$1");
}
function fo(e, t, s = !1) {
  const o = Array.from(t.childNodes), r = [];
  let u = 0;
  if (o.length > 1 && e && typeof e == "string") {
    let h = je(e, s);
    const m = h.length / e.length;
    for (let l = 1; l < o.length; l++)
      if (o[l].textContent && typeof o[l].textContent == "string") {
        const d = je(
          o[l].textContent,
          s
        ), i = 100;
        let f = 3;
        for (; f < d.length && // keep consuming css identifiers (to get a decent chunk more quickly)
        (d[f].match(/[a-zA-Z0-9]/) || // substring needs to be unique to this section
        d.indexOf(d.substring(0, f), 1) !== -1); f++)
          ;
        for (; f < d.length; f++) {
          let a = d.substring(0, f), n = h.split(a), p = -1;
          if (n.length === 2)
            p = n[0].length;
          else if (n.length > 2 && n[0] === "" && o[l - 1].textContent !== "")
            p = h.indexOf(a, 1);
          else if (n.length === 1) {
            if (a = a.substring(
              0,
              a.length - 1
            ), n = h.split(a), n.length <= 1)
              return r.push(e), r;
            f = i + 1;
          } else f === d.length - 1 && (p = h.indexOf(a));
          if (n.length >= 2 && f > i) {
            const c = o[l - 1].textContent;
            if (c && typeof c == "string") {
              const g = je(c).length;
              p = h.indexOf(a, g);
            }
            p === -1 && (p = n[0].length);
          }
          if (p !== -1) {
            let c = Math.floor(p / m);
            for (; c > 0 && c < e.length; ) {
              if (u += 1, u > 50 * o.length)
                return r.push(e), r;
              const g = je(
                e.substring(0, c),
                s
              );
              if (g.length === p) {
                r.push(e.substring(0, c)), e = e.substring(c), h = h.substring(p);
                break;
              } else g.length < p ? c += Math.max(
                1,
                Math.floor((p - g.length) / m)
              ) : c -= Math.max(
                1,
                Math.floor((g.length - p) * m)
              );
            }
            break;
          }
        }
      }
  }
  return r.push(e), r;
}
function ho(e, t) {
  return fo(e, t).join("/* rr_split */");
}
let po = 1;
const mo = new RegExp("[^a-z0-9-_:]"), it = -2;
function $i() {
  return po++;
}
function go(e) {
  if (e instanceof HTMLFormElement)
    return "form";
  const t = Se(e.tagName);
  return mo.test(t) ? "div" : t;
}
let Ee, ns;
const yo = /^[^ \t\n\r\u000c]+/, wo = /^[, \t\n\r\u000c]+/;
function bo(e, t) {
  if (t.trim() === "")
    return t;
  let s = 0;
  function o(u) {
    let h;
    const m = u.exec(t.substring(s));
    return m ? (h = m[0], s += h.length, h) : "";
  }
  const r = [];
  for (; o(wo), !(s >= t.length); ) {
    let u = o(yo);
    if (u.slice(-1) === ",")
      u = Ae(e, u.substring(0, u.length - 1)), r.push(u);
    else {
      let h = "";
      u = Ae(e, u);
      let m = !1;
      for (; ; ) {
        const l = t.charAt(s);
        if (l === "") {
          r.push((u + h).trim());
          break;
        } else if (m)
          l === ")" && (m = !1);
        else if (l === ",") {
          s += 1, r.push((u + h).trim());
          break;
        } else l === "(" && (m = !0);
        h += l, s += 1;
      }
    }
  }
  return r.join(", ");
}
const os = /* @__PURE__ */ new WeakMap();
function Ae(e, t) {
  return !t || t.trim() === "" ? t : Ur(e, t);
}
function So(e) {
  return !!(e.tagName === "svg" || e.ownerSVGElement);
}
function Ur(e, t) {
  let s = os.get(e);
  if (s || (s = e.createElement("a"), os.set(e, s)), !t)
    t = "";
  else if (t.startsWith("blob:") || t.startsWith("data:"))
    return t;
  return s.setAttribute("href", t), s.href;
}
function Fi(e, t, s, o) {
  return o && (s === "src" || s === "href" && !(t === "use" && o[0] === "#") || s === "xlink:href" && o[0] !== "#" || s === "background" && ["table", "td", "th"].includes(t) ? Ae(e, o) : s === "srcset" ? bo(e, o) : s === "style" ? st(o, Ur(e)) : t === "object" && s === "data" ? Ae(e, o) : o);
}
function zi(e, t, s) {
  return ["video", "audio"].includes(e) && Se(t) === "autoplay";
}
function vo(e, t, s) {
  try {
    if (typeof t == "string") {
      if (e.classList.contains(t))
        return !0;
    } else
      for (let o = e.classList.length; o--; ) {
        const r = e.classList[o];
        if (t.test(r))
          return !0;
      }
    if (s)
      return e.matches(s);
  } catch {
  }
  return !1;
}
function nt(e, t, s) {
  if (!e) return !1;
  if (e.nodeType !== e.ELEMENT_NODE)
    return s ? nt(Q.parentNode(e), t, s) : !1;
  for (let o = e.classList.length; o--; ) {
    const r = e.classList[o];
    if (t.test(r))
      return !0;
  }
  return s ? nt(Q.parentNode(e), t, s) : !1;
}
function Bi(e, t, s, o) {
  let r;
  if (Li(e)) {
    if (r = e, !Q.childNodes(r).length)
      return !1;
  } else {
    if (Q.parentElement(e) === null)
      return !1;
    r = Q.parentElement(e);
  }
  try {
    if (typeof t == "string") {
      if (o) {
        if (r.closest(`.${t}`)) return !0;
      } else if (r.classList.contains(t)) return !0;
    } else if (nt(r, t, o)) return !0;
    if (s) {
      if (o) {
        if (r.closest(s)) return !0;
      } else if (r.matches(s)) return !0;
    }
  } catch {
  }
  return !1;
}
function Co(e, t, s) {
  const o = e.contentWindow;
  if (!o)
    return;
  let r = !1, u;
  try {
    u = o.document.readyState;
  } catch {
    return;
  }
  if (u !== "complete") {
    const m = setTimeout(() => {
      r || (t(), r = !0);
    }, s);
    e.addEventListener("load", () => {
      clearTimeout(m), r = !0, t();
    });
    return;
  }
  const h = "about:blank";
  if (o.location.href !== h || e.src === h || e.src === "")
    return setTimeout(t, 0), e.addEventListener("load", t);
  e.addEventListener("load", t);
}
function xo(e, t, s) {
  let o = !1, r;
  try {
    r = e.sheet;
  } catch {
    return;
  }
  if (r) return;
  const u = setTimeout(() => {
    o || (t(), o = !0);
  }, s);
  e.addEventListener("load", () => {
    clearTimeout(u), o = !0, t();
  });
}
function Ro(e, t) {
  const {
    doc: s,
    mirror: o,
    blockClass: r,
    blockSelector: u,
    needsMask: h,
    inlineStylesheet: m,
    maskInputOptions: l = {},
    maskTextFn: d,
    maskInputFn: i,
    dataURLOptions: f = {},
    inlineImages: a,
    recordCanvas: n,
    keepIframeSrcFn: p,
    newlyAddedElement: c = !1,
    cssCaptured: g = !1
  } = t, v = Oo(s, o);
  switch (e.nodeType) {
    case e.DOCUMENT_NODE:
      return e.compatMode !== "CSS1Compat" ? {
        type: X.Document,
        childNodes: [],
        compatMode: e.compatMode
        // probably "BackCompat"
      } : {
        type: X.Document,
        childNodes: []
      };
    case e.DOCUMENT_TYPE_NODE:
      return {
        type: X.DocumentType,
        name: e.name,
        publicId: e.publicId,
        systemId: e.systemId,
        rootId: v
      };
    case e.ELEMENT_NODE:
      return Mo(e, {
        doc: s,
        blockClass: r,
        blockSelector: u,
        inlineStylesheet: m,
        maskInputOptions: l,
        maskInputFn: i,
        dataURLOptions: f,
        inlineImages: a,
        recordCanvas: n,
        keepIframeSrcFn: p,
        newlyAddedElement: c,
        rootId: v
      });
    case e.TEXT_NODE:
      return Eo(e, {
        doc: s,
        needsMask: h,
        maskTextFn: d,
        rootId: v,
        cssCaptured: g
      });
    case e.CDATA_SECTION_NODE:
      return {
        type: X.CDATA,
        textContent: "",
        rootId: v
      };
    case e.COMMENT_NODE:
      return {
        type: X.Comment,
        textContent: Q.textContent(e) || "",
        rootId: v
      };
    default:
      return !1;
  }
}
function Oo(e, t) {
  if (!t.hasNode(e)) return;
  const s = t.getId(e);
  return s === 1 ? void 0 : s;
}
function Eo(e, t) {
  const { needsMask: s, maskTextFn: o, rootId: r, cssCaptured: u } = t, h = Q.parentNode(e), m = h && h.tagName;
  let l = "";
  const d = m === "STYLE" ? !0 : void 0, i = m === "SCRIPT" ? !0 : void 0;
  return i ? l = "SCRIPT_PLACEHOLDER" : u || (l = Q.textContent(e), d && l && (l = st(l, Ur(t.doc)))), !d && !i && l && s && (l = o ? o(l, Q.parentElement(e)) : l.replace(/[\S]/g, "*")), {
    type: X.Text,
    textContent: l || "",
    rootId: r
  };
}
function Mo(e, t) {
  const {
    doc: s,
    blockClass: o,
    blockSelector: r,
    inlineStylesheet: u,
    maskInputOptions: h = {},
    maskInputFn: m,
    dataURLOptions: l = {},
    inlineImages: d,
    recordCanvas: i,
    keepIframeSrcFn: f,
    newlyAddedElement: a = !1,
    rootId: n
  } = t, p = vo(e, o, r), c = go(e);
  let g = {};
  const v = e.attributes.length;
  for (let S = 0; S < v; S++) {
    const x = e.attributes[S];
    zi(c, x.name, x.value) || (g[x.name] = Fi(
      s,
      c,
      Se(x.name),
      x.value
    ));
  }
  if (c === "link" && u) {
    const S = Array.from(s.styleSheets).find((w) => w.href === e.href);
    let x = null;
    S && (x = Nr(S)), x && (delete g.rel, delete g.href, g._cssText = x);
  }
  if (c === "style" && e.sheet) {
    let S = Nr(
      e.sheet
    );
    S && (e.childNodes.length > 1 && (S = ho(S, e)), g._cssText = S);
  }
  if (["input", "textarea", "select"].includes(c)) {
    const S = e.value, x = e.checked;
    g.type !== "radio" && g.type !== "checkbox" && g.type !== "submit" && g.type !== "button" && S ? g.value = tt({
      element: e,
      type: rt(e),
      tagName: c,
      value: S,
      maskInputOptions: h,
      maskInputFn: m
    }) : x && (g.checked = x);
  }
  if (c === "option" && (e.selected && !h.select ? g.selected = !0 : delete g.selected), c === "dialog" && e.open && (g.rr_open_mode = e.matches("dialog:modal") ? "modal" : "non-modal"), c === "canvas" && i) {
    if (e.__context === "2d")
      so(e) || (g.rr_dataURL = e.toDataURL(
        l.type,
        l.quality
      ));
    else if (!("__context" in e)) {
      const S = e.toDataURL(
        l.type,
        l.quality
      ), x = s.createElement("canvas");
      x.width = e.width, x.height = e.height;
      const w = x.toDataURL(
        l.type,
        l.quality
      );
      S !== w && (g.rr_dataURL = S);
    }
  }
  if (c === "img" && d) {
    Ee || (Ee = s.createElement("canvas"), ns = Ee.getContext("2d"));
    const S = e, x = S.currentSrc || S.getAttribute("src") || "<unknown-src>", w = S.crossOrigin, y = () => {
      S.removeEventListener("load", y);
      try {
        Ee.width = S.naturalWidth, Ee.height = S.naturalHeight, ns.drawImage(S, 0, 0), g.rr_dataURL = Ee.toDataURL(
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
  if (["audio", "video"].includes(c)) {
    const S = g;
    S.rr_mediaState = e.paused ? "paused" : "played", S.rr_mediaCurrentTime = e.currentTime, S.rr_mediaPlaybackRate = e.playbackRate, S.rr_mediaMuted = e.muted, S.rr_mediaLoop = e.loop, S.rr_mediaVolume = e.volume;
  }
  if (a || (e.scrollLeft && (g.rr_scrollLeft = e.scrollLeft), e.scrollTop && (g.rr_scrollTop = e.scrollTop)), p) {
    const { width: S, height: x } = e.getBoundingClientRect();
    g = {
      class: g.class,
      rr_width: `${S}px`,
      rr_height: `${x}px`
    };
  }
  c === "iframe" && !f(g.src) && (e.contentDocument || (g.rr_src = g.src), delete g.src);
  let b;
  try {
    customElements.get(c) && (b = !0);
  } catch {
  }
  return {
    type: X.Element,
    tagName: c,
    attributes: g,
    childNodes: [],
    isSVG: So(e) || void 0,
    needBlock: p,
    rootId: n,
    isCustom: b
  };
}
function W(e) {
  return e == null ? "" : e.toLowerCase();
}
function Wi(e) {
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
function Io(e, t) {
  if (t.comment && e.type === X.Comment)
    return !0;
  if (e.type === X.Element) {
    if (t.script && // script tag
    (e.tagName === "script" || // (module)preload link
    e.tagName === "link" && (e.attributes.rel === "preload" && e.attributes.as === "script" || e.attributes.rel === "modulepreload") || // prefetch link
    e.tagName === "link" && e.attributes.rel === "prefetch" && typeof e.attributes.href == "string" && Ti(e.attributes.href) === "js"))
      return !0;
    if (t.headFavicon && (e.tagName === "link" && e.attributes.rel === "shortcut icon" || e.tagName === "meta" && (W(e.attributes.name).match(
      /^msapplication-tile(image|color)$/
    ) || W(e.attributes.name) === "application-name" || W(e.attributes.rel) === "icon" || W(e.attributes.rel) === "apple-touch-icon" || W(e.attributes.rel) === "shortcut icon")))
      return !0;
    if (e.tagName === "meta") {
      if (t.headMetaDescKeywords && W(e.attributes.name).match(/^description|keywords$/))
        return !0;
      if (t.headMetaSocial && (W(e.attributes.property).match(/^(og|twitter|fb):/) || // og = opengraph (facebook)
      W(e.attributes.name).match(/^(og|twitter):/) || W(e.attributes.name) === "pinterest"))
        return !0;
      if (t.headMetaRobots && (W(e.attributes.name) === "robots" || W(e.attributes.name) === "googlebot" || W(e.attributes.name) === "bingbot"))
        return !0;
      if (t.headMetaHttpEquiv && e.attributes["http-equiv"] !== void 0)
        return !0;
      if (t.headMetaAuthorship && (W(e.attributes.name) === "author" || W(e.attributes.name) === "generator" || W(e.attributes.name) === "framework" || W(e.attributes.name) === "publisher" || W(e.attributes.name) === "progid" || W(e.attributes.property).match(/^article:/) || W(e.attributes.property).match(/^product:/)))
        return !0;
      if (t.headMetaVerification && (W(e.attributes.name) === "google-site-verification" || W(e.attributes.name) === "yandex-verification" || W(e.attributes.name) === "csrf-token" || W(e.attributes.name) === "p:domain_verify" || W(e.attributes.name) === "verify-v1" || W(e.attributes.name) === "verification" || W(e.attributes.name) === "shopify-checkout-api-token"))
        return !0;
    }
  }
  return !1;
}
function Ne(e, t) {
  const {
    doc: s,
    mirror: o,
    blockClass: r,
    blockSelector: u,
    maskTextClass: h,
    maskTextSelector: m,
    skipChild: l = !1,
    inlineStylesheet: d = !0,
    maskInputOptions: i = {},
    maskTextFn: f,
    maskInputFn: a,
    slimDOMOptions: n,
    dataURLOptions: p = {},
    inlineImages: c = !1,
    recordCanvas: g = !1,
    onSerialize: v,
    onIframeLoad: b,
    iframeLoadTimeout: S = 5e3,
    onStylesheetLoad: x,
    stylesheetLoadTimeout: w = 5e3,
    keepIframeSrcFn: y = () => !1,
    newlyAddedElement: C = !1,
    cssCaptured: O = !1
  } = t;
  let { needsMask: I } = t, { preserveWhiteSpace: E = !0 } = t;
  I || (I = Bi(
    e,
    h,
    m,
    I === void 0
  ));
  const k = Ro(e, {
    doc: s,
    mirror: o,
    blockClass: r,
    blockSelector: u,
    needsMask: I,
    inlineStylesheet: d,
    maskInputOptions: i,
    maskTextFn: f,
    maskInputFn: a,
    dataURLOptions: p,
    inlineImages: c,
    recordCanvas: g,
    keepIframeSrcFn: y,
    newlyAddedElement: C,
    cssCaptured: O
  });
  if (!k)
    return console.warn(e, "not serialized"), null;
  let N;
  o.hasNode(e) ? N = o.getId(e) : Io(k, n) || !E && k.type === X.Text && !k.textContent.replace(/^\s+|\s+$/gm, "").length ? N = it : N = $i();
  const R = Object.assign(k, { id: N });
  if (o.add(e, R), N === it)
    return null;
  v && v(e);
  let ue = !l;
  if (R.type === X.Element) {
    ue = ue && !R.needBlock, delete R.needBlock;
    const $ = Q.shadowRoot(e);
    $ && De($) && (R.isShadowHost = !0);
  }
  if ((R.type === X.Document || R.type === X.Element) && ue) {
    n.headWhitespace && R.type === X.Element && R.tagName === "head" && (E = !1);
    const $ = {
      doc: s,
      mirror: o,
      blockClass: r,
      blockSelector: u,
      needsMask: I,
      maskTextClass: h,
      maskTextSelector: m,
      skipChild: l,
      inlineStylesheet: d,
      maskInputOptions: i,
      maskTextFn: f,
      maskInputFn: a,
      slimDOMOptions: n,
      dataURLOptions: p,
      inlineImages: c,
      recordCanvas: g,
      preserveWhiteSpace: E,
      onSerialize: v,
      onIframeLoad: b,
      iframeLoadTimeout: S,
      onStylesheetLoad: x,
      stylesheetLoadTimeout: w,
      keepIframeSrcFn: y,
      cssCaptured: !1
    };
    if (!(R.type === X.Element && R.tagName === "textarea" && R.attributes.value !== void 0)) {
      R.type === X.Element && R.attributes._cssText !== void 0 && typeof R.attributes._cssText == "string" && ($.cssCaptured = !0);
      for (const G of Array.from(Q.childNodes(e))) {
        const K = Ne(G, $);
        K && R.childNodes.push(K);
      }
    }
    let U = null;
    if (Li(e) && (U = Q.shadowRoot(e)))
      for (const G of Array.from(Q.childNodes(U))) {
        const K = Ne(G, $);
        K && (De(U) && (K.isShadow = !0), R.childNodes.push(K));
      }
  }
  const se = Q.parentNode(e);
  return se && _e(se) && De(se) && (R.isShadow = !0), R.type === X.Element && R.tagName === "iframe" && Co(
    e,
    () => {
      const $ = e.contentDocument;
      if ($ && b) {
        const U = Ne($, {
          doc: $,
          mirror: o,
          blockClass: r,
          blockSelector: u,
          needsMask: I,
          maskTextClass: h,
          maskTextSelector: m,
          skipChild: !1,
          inlineStylesheet: d,
          maskInputOptions: i,
          maskTextFn: f,
          maskInputFn: a,
          slimDOMOptions: n,
          dataURLOptions: p,
          inlineImages: c,
          recordCanvas: g,
          preserveWhiteSpace: E,
          onSerialize: v,
          onIframeLoad: b,
          iframeLoadTimeout: S,
          onStylesheetLoad: x,
          stylesheetLoadTimeout: w,
          keepIframeSrcFn: y
        });
        U && b(
          e,
          U
        );
      }
    },
    S
  ), R.type === X.Element && R.tagName === "link" && typeof R.attributes.rel == "string" && (R.attributes.rel === "stylesheet" || R.attributes.rel === "preload" && typeof R.attributes.href == "string" && Ti(R.attributes.href) === "css") && xo(
    e,
    () => {
      if (x) {
        const $ = Ne(e, {
          doc: s,
          mirror: o,
          blockClass: r,
          blockSelector: u,
          needsMask: I,
          maskTextClass: h,
          maskTextSelector: m,
          skipChild: !1,
          inlineStylesheet: d,
          maskInputOptions: i,
          maskTextFn: f,
          maskInputFn: a,
          slimDOMOptions: n,
          dataURLOptions: p,
          inlineImages: c,
          recordCanvas: g,
          preserveWhiteSpace: E,
          onSerialize: v,
          onIframeLoad: b,
          iframeLoadTimeout: S,
          onStylesheetLoad: x,
          stylesheetLoadTimeout: w,
          keepIframeSrcFn: y
        });
        $ && x(
          e,
          $
        );
      }
    },
    w
  ), R;
}
function Ao(e, t) {
  const {
    mirror: s = new Di(),
    blockClass: o = "rr-block",
    blockSelector: r = null,
    maskTextClass: u = "rr-mask",
    maskTextSelector: h = null,
    inlineStylesheet: m = !0,
    inlineImages: l = !1,
    recordCanvas: d = !1,
    maskAllInputs: i = !1,
    maskTextFn: f,
    maskInputFn: a,
    slimDOM: n = !1,
    dataURLOptions: p,
    preserveWhiteSpace: c,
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
  } : i, C = Wi(n);
  return Ne(e, {
    doc: e,
    mirror: s,
    blockClass: o,
    blockSelector: r,
    maskTextClass: u,
    maskTextSelector: h,
    skipChild: !1,
    inlineStylesheet: m,
    maskInputOptions: y,
    maskTextFn: f,
    maskInputFn: a,
    slimDOMOptions: C,
    dataURLOptions: p,
    inlineImages: l,
    recordCanvas: d,
    preserveWhiteSpace: c,
    onSerialize: g,
    onIframeLoad: v,
    iframeLoadTimeout: b,
    onStylesheetLoad: S,
    stylesheetLoadTimeout: x,
    keepIframeSrcFn: w,
    newlyAddedElement: !1
  });
}
function No(e) {
  return e && e.__esModule && Object.prototype.hasOwnProperty.call(e, "default") ? e.default : e;
}
function ko(e) {
  if (e.__esModule) return e;
  var t = e.default;
  if (typeof t == "function") {
    var s = function o() {
      return this instanceof o ? Reflect.construct(t, arguments, this.constructor) : t.apply(this, arguments);
    };
    s.prototype = t.prototype;
  } else s = {};
  return Object.defineProperty(s, "__esModule", { value: !0 }), Object.keys(e).forEach(function(o) {
    var r = Object.getOwnPropertyDescriptor(e, o);
    Object.defineProperty(s, o, r.get ? r : {
      enumerable: !0,
      get: function() {
        return e[o];
      }
    });
  }), s;
}
var He = { exports: {} }, as;
function Po() {
  if (as) return He.exports;
  as = 1;
  var e = String, t = function() {
    return { isColorSupported: !1, reset: e, bold: e, dim: e, italic: e, underline: e, inverse: e, hidden: e, strikethrough: e, black: e, red: e, green: e, yellow: e, blue: e, magenta: e, cyan: e, white: e, gray: e, bgBlack: e, bgRed: e, bgGreen: e, bgYellow: e, bgBlue: e, bgMagenta: e, bgCyan: e, bgWhite: e };
  };
  return He.exports = t(), He.exports.createColors = t, He.exports;
}
const Lo = {}, _o = /* @__PURE__ */ Object.freeze(/* @__PURE__ */ Object.defineProperty({
  __proto__: null,
  default: Lo
}, Symbol.toStringTag, { value: "Module" })), he = /* @__PURE__ */ ko(_o);
var xt, ls;
function $r() {
  if (ls) return xt;
  ls = 1;
  let e = /* @__PURE__ */ Po(), t = he;
  class s extends Error {
    constructor(r, u, h, m, l, d) {
      super(r), this.name = "CssSyntaxError", this.reason = r, l && (this.file = l), m && (this.source = m), d && (this.plugin = d), typeof u < "u" && typeof h < "u" && (typeof u == "number" ? (this.line = u, this.column = h) : (this.line = u.line, this.column = u.column, this.endLine = h.line, this.endColumn = h.column)), this.setMessage(), Error.captureStackTrace && Error.captureStackTrace(this, s);
    }
    setMessage() {
      this.message = this.plugin ? this.plugin + ": " : "", this.message += this.file ? this.file : "<css input>", typeof this.line < "u" && (this.message += ":" + this.line + ":" + this.column), this.message += ": " + this.reason;
    }
    showSourceCode(r) {
      if (!this.source) return "";
      let u = this.source;
      r == null && (r = e.isColorSupported), t && r && (u = t(u));
      let h = u.split(/\r?\n/), m = Math.max(this.line - 3, 0), l = Math.min(this.line + 2, h.length), d = String(l).length, i, f;
      if (r) {
        let { bold: a, gray: n, red: p } = e.createColors(!0);
        i = (c) => a(p(c)), f = (c) => n(c);
      } else
        i = f = (a) => a;
      return h.slice(m, l).map((a, n) => {
        let p = m + 1 + n, c = " " + (" " + p).slice(-d) + " | ";
        if (p === this.line) {
          let g = f(c.replace(/\d/g, " ")) + a.slice(0, this.column - 1).replace(/[^\t]/g, " ");
          return i(">") + f(c) + a + `
 ` + g + i("^");
        }
        return " " + f(c) + a;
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
  return xt = s, s.default = s, xt;
}
var Ve = {}, us;
function Fr() {
  return us || (us = 1, Ve.isClean = Symbol("isClean"), Ve.my = Symbol("my")), Ve;
}
var Rt, cs;
function qi() {
  if (cs) return Rt;
  cs = 1;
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
  function t(o) {
    return o[0].toUpperCase() + o.slice(1);
  }
  class s {
    constructor(r) {
      this.builder = r;
    }
    atrule(r, u) {
      let h = "@" + r.name, m = r.params ? this.rawValue(r, "params") : "";
      if (typeof r.raws.afterName < "u" ? h += r.raws.afterName : m && (h += " "), r.nodes)
        this.block(r, h + m);
      else {
        let l = (r.raws.between || "") + (u ? ";" : "");
        this.builder(h + m + l, r);
      }
    }
    beforeAfter(r, u) {
      let h;
      r.type === "decl" ? h = this.raw(r, null, "beforeDecl") : r.type === "comment" ? h = this.raw(r, null, "beforeComment") : u === "before" ? h = this.raw(r, null, "beforeRule") : h = this.raw(r, null, "beforeClose");
      let m = r.parent, l = 0;
      for (; m && m.type !== "root"; )
        l += 1, m = m.parent;
      if (h.includes(`
`)) {
        let d = this.raw(r, null, "indent");
        if (d.length)
          for (let i = 0; i < l; i++) h += d;
      }
      return h;
    }
    block(r, u) {
      let h = this.raw(r, "between", "beforeOpen");
      this.builder(u + h + "{", r, "start");
      let m;
      r.nodes && r.nodes.length ? (this.body(r), m = this.raw(r, "after")) : m = this.raw(r, "after", "emptyBody"), m && this.builder(m), this.builder("}", r, "end");
    }
    body(r) {
      let u = r.nodes.length - 1;
      for (; u > 0 && r.nodes[u].type === "comment"; )
        u -= 1;
      let h = this.raw(r, "semicolon");
      for (let m = 0; m < r.nodes.length; m++) {
        let l = r.nodes[m], d = this.raw(l, "before");
        d && this.builder(d), this.stringify(l, u !== m || h);
      }
    }
    comment(r) {
      let u = this.raw(r, "left", "commentLeft"), h = this.raw(r, "right", "commentRight");
      this.builder("/*" + u + r.text + h + "*/", r);
    }
    decl(r, u) {
      let h = this.raw(r, "between", "colon"), m = r.prop + h + this.rawValue(r, "value");
      r.important && (m += r.raws.important || " !important"), u && (m += ";"), this.builder(m, r);
    }
    document(r) {
      this.body(r);
    }
    raw(r, u, h) {
      let m;
      if (h || (h = u), u && (m = r.raws[u], typeof m < "u"))
        return m;
      let l = r.parent;
      if (h === "before" && (!l || l.type === "root" && l.first === r || l && l.type === "document"))
        return "";
      if (!l) return e[h];
      let d = r.root();
      if (d.rawCache || (d.rawCache = {}), typeof d.rawCache[h] < "u")
        return d.rawCache[h];
      if (h === "before" || h === "after")
        return this.beforeAfter(r, h);
      {
        let i = "raw" + t(h);
        this[i] ? m = this[i](d, r) : d.walk((f) => {
          if (m = f.raws[u], typeof m < "u") return !1;
        });
      }
      return typeof m > "u" && (m = e[h]), d.rawCache[h] = m, m;
    }
    rawBeforeClose(r) {
      let u;
      return r.walk((h) => {
        if (h.nodes && h.nodes.length > 0 && typeof h.raws.after < "u")
          return u = h.raws.after, u.includes(`
`) && (u = u.replace(/[^\n]+$/, "")), !1;
      }), u && (u = u.replace(/\S/g, "")), u;
    }
    rawBeforeComment(r, u) {
      let h;
      return r.walkComments((m) => {
        if (typeof m.raws.before < "u")
          return h = m.raws.before, h.includes(`
`) && (h = h.replace(/[^\n]+$/, "")), !1;
      }), typeof h > "u" ? h = this.raw(u, null, "beforeDecl") : h && (h = h.replace(/\S/g, "")), h;
    }
    rawBeforeDecl(r, u) {
      let h;
      return r.walkDecls((m) => {
        if (typeof m.raws.before < "u")
          return h = m.raws.before, h.includes(`
`) && (h = h.replace(/[^\n]+$/, "")), !1;
      }), typeof h > "u" ? h = this.raw(u, null, "beforeRule") : h && (h = h.replace(/\S/g, "")), h;
    }
    rawBeforeOpen(r) {
      let u;
      return r.walk((h) => {
        if (h.type !== "decl" && (u = h.raws.between, typeof u < "u"))
          return !1;
      }), u;
    }
    rawBeforeRule(r) {
      let u;
      return r.walk((h) => {
        if (h.nodes && (h.parent !== r || r.first !== h) && typeof h.raws.before < "u")
          return u = h.raws.before, u.includes(`
`) && (u = u.replace(/[^\n]+$/, "")), !1;
      }), u && (u = u.replace(/\S/g, "")), u;
    }
    rawColon(r) {
      let u;
      return r.walkDecls((h) => {
        if (typeof h.raws.between < "u")
          return u = h.raws.between.replace(/[^\s:]/g, ""), !1;
      }), u;
    }
    rawEmptyBody(r) {
      let u;
      return r.walk((h) => {
        if (h.nodes && h.nodes.length === 0 && (u = h.raws.after, typeof u < "u"))
          return !1;
      }), u;
    }
    rawIndent(r) {
      if (r.raws.indent) return r.raws.indent;
      let u;
      return r.walk((h) => {
        let m = h.parent;
        if (m && m !== r && m.parent && m.parent === r && typeof h.raws.before < "u") {
          let l = h.raws.before.split(`
`);
          return u = l[l.length - 1], u = u.replace(/\S/g, ""), !1;
        }
      }), u;
    }
    rawSemicolon(r) {
      let u;
      return r.walk((h) => {
        if (h.nodes && h.nodes.length && h.last.type === "decl" && (u = h.raws.semicolon, typeof u < "u"))
          return !1;
      }), u;
    }
    rawValue(r, u) {
      let h = r[u], m = r.raws[u];
      return m && m.value === h ? m.raw : h;
    }
    root(r) {
      this.body(r), r.raws.after && this.builder(r.raws.after);
    }
    rule(r) {
      this.block(r, this.rawValue(r, "selector")), r.raws.ownSemicolon && this.builder(r.raws.ownSemicolon, r, "end");
    }
    stringify(r, u) {
      if (!this[r.type])
        throw new Error(
          "Unknown AST node type " + r.type + ". Maybe you need to change PostCSS stringifier."
        );
      this[r.type](r, u);
    }
  }
  return Rt = s, s.default = s, Rt;
}
var Ot, fs;
function lt() {
  if (fs) return Ot;
  fs = 1;
  let e = qi();
  function t(s, o) {
    new e(o).stringify(s);
  }
  return Ot = t, t.default = t, Ot;
}
var Et, hs;
function ut() {
  if (hs) return Et;
  hs = 1;
  let { isClean: e, my: t } = Fr(), s = $r(), o = qi(), r = lt();
  function u(m, l) {
    let d = new m.constructor();
    for (let i in m) {
      if (!Object.prototype.hasOwnProperty.call(m, i) || i === "proxyCache") continue;
      let f = m[i], a = typeof f;
      i === "parent" && a === "object" ? l && (d[i] = l) : i === "source" ? d[i] = f : Array.isArray(f) ? d[i] = f.map((n) => u(n, d)) : (a === "object" && f !== null && (f = u(f)), d[i] = f);
    }
    return d;
  }
  class h {
    constructor(l = {}) {
      this.raws = {}, this[e] = !1, this[t] = !0;
      for (let d in l)
        if (d === "nodes") {
          this.nodes = [];
          for (let i of l[d])
            typeof i.clone == "function" ? this.append(i.clone()) : this.append(i);
        } else
          this[d] = l[d];
    }
    addToError(l) {
      if (l.postcssNode = this, l.stack && this.source && /\n\s{4}at /.test(l.stack)) {
        let d = this.source;
        l.stack = l.stack.replace(
          /\n\s{4}at /,
          `$&${d.input.from}:${d.start.line}:${d.start.column}$&`
        );
      }
      return l;
    }
    after(l) {
      return this.parent.insertAfter(this, l), this;
    }
    assign(l = {}) {
      for (let d in l)
        this[d] = l[d];
      return this;
    }
    before(l) {
      return this.parent.insertBefore(this, l), this;
    }
    cleanRaws(l) {
      delete this.raws.before, delete this.raws.after, l || delete this.raws.between;
    }
    clone(l = {}) {
      let d = u(this);
      for (let i in l)
        d[i] = l[i];
      return d;
    }
    cloneAfter(l = {}) {
      let d = this.clone(l);
      return this.parent.insertAfter(this, d), d;
    }
    cloneBefore(l = {}) {
      let d = this.clone(l);
      return this.parent.insertBefore(this, d), d;
    }
    error(l, d = {}) {
      if (this.source) {
        let { end: i, start: f } = this.rangeBy(d);
        return this.source.input.error(
          l,
          { column: f.column, line: f.line },
          { column: i.column, line: i.line },
          d
        );
      }
      return new s(l);
    }
    getProxyProcessor() {
      return {
        get(l, d) {
          return d === "proxyOf" ? l : d === "root" ? () => l.root().toProxy() : l[d];
        },
        set(l, d, i) {
          return l[d] === i || (l[d] = i, (d === "prop" || d === "value" || d === "name" || d === "params" || d === "important" || /* c8 ignore next */
          d === "text") && l.markDirty()), !0;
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
    positionBy(l, d) {
      let i = this.source.start;
      if (l.index)
        i = this.positionInside(l.index, d);
      else if (l.word) {
        d = this.toString();
        let f = d.indexOf(l.word);
        f !== -1 && (i = this.positionInside(f, d));
      }
      return i;
    }
    positionInside(l, d) {
      let i = d || this.toString(), f = this.source.start.column, a = this.source.start.line;
      for (let n = 0; n < l; n++)
        i[n] === `
` ? (f = 1, a += 1) : f += 1;
      return { column: f, line: a };
    }
    prev() {
      if (!this.parent) return;
      let l = this.parent.index(this);
      return this.parent.nodes[l - 1];
    }
    rangeBy(l) {
      let d = {
        column: this.source.start.column,
        line: this.source.start.line
      }, i = this.source.end ? {
        column: this.source.end.column + 1,
        line: this.source.end.line
      } : {
        column: d.column + 1,
        line: d.line
      };
      if (l.word) {
        let f = this.toString(), a = f.indexOf(l.word);
        a !== -1 && (d = this.positionInside(a, f), i = this.positionInside(a + l.word.length, f));
      } else
        l.start ? d = {
          column: l.start.column,
          line: l.start.line
        } : l.index && (d = this.positionInside(l.index)), l.end ? i = {
          column: l.end.column,
          line: l.end.line
        } : typeof l.endIndex == "number" ? i = this.positionInside(l.endIndex) : l.index && (i = this.positionInside(l.index + 1));
      return (i.line < d.line || i.line === d.line && i.column <= d.column) && (i = { column: d.column + 1, line: d.line }), { end: i, start: d };
    }
    raw(l, d) {
      return new o().raw(this, l, d);
    }
    remove() {
      return this.parent && this.parent.removeChild(this), this.parent = void 0, this;
    }
    replaceWith(...l) {
      if (this.parent) {
        let d = this, i = !1;
        for (let f of l)
          f === this ? i = !0 : i ? (this.parent.insertAfter(d, f), d = f) : this.parent.insertBefore(d, f);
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
    toJSON(l, d) {
      let i = {}, f = d == null;
      d = d || /* @__PURE__ */ new Map();
      let a = 0;
      for (let n in this) {
        if (!Object.prototype.hasOwnProperty.call(this, n) || n === "parent" || n === "proxyCache") continue;
        let p = this[n];
        if (Array.isArray(p))
          i[n] = p.map((c) => typeof c == "object" && c.toJSON ? c.toJSON(null, d) : c);
        else if (typeof p == "object" && p.toJSON)
          i[n] = p.toJSON(null, d);
        else if (n === "source") {
          let c = d.get(p.input);
          c == null && (c = a, d.set(p.input, a), a++), i[n] = {
            end: p.end,
            inputId: c,
            start: p.start
          };
        } else
          i[n] = p;
      }
      return f && (i.inputs = [...d.keys()].map((n) => n.toJSON())), i;
    }
    toProxy() {
      return this.proxyCache || (this.proxyCache = new Proxy(this, this.getProxyProcessor())), this.proxyCache;
    }
    toString(l = r) {
      l.stringify && (l = l.stringify);
      let d = "";
      return l(this, (i) => {
        d += i;
      }), d;
    }
    warn(l, d, i) {
      let f = { node: this };
      for (let a in i) f[a] = i[a];
      return l.warn(d, f);
    }
    get proxyOf() {
      return this;
    }
  }
  return Et = h, h.default = h, Et;
}
var Mt, ps;
function ct() {
  if (ps) return Mt;
  ps = 1;
  let e = ut();
  class t extends e {
    constructor(o) {
      o && typeof o.value < "u" && typeof o.value != "string" && (o = { ...o, value: String(o.value) }), super(o), this.type = "decl";
    }
    get variable() {
      return this.prop.startsWith("--") || this.prop[0] === "$";
    }
  }
  return Mt = t, t.default = t, Mt;
}
var It, ds;
function Do() {
  if (ds) return It;
  ds = 1;
  let e = "useandom-26T198340PX75pxJACKVERYMINDBUSHWOLF_GQZbfghjklqvwyzrict";
  return It = { nanoid: (o = 21) => {
    let r = "", u = o;
    for (; u--; )
      r += e[Math.random() * 64 | 0];
    return r;
  }, customAlphabet: (o, r = 21) => (u = r) => {
    let h = "", m = u;
    for (; m--; )
      h += o[Math.random() * o.length | 0];
    return h;
  } }, It;
}
var At, ms;
function ji() {
  if (ms) return At;
  ms = 1;
  let { SourceMapConsumer: e, SourceMapGenerator: t } = he, { existsSync: s, readFileSync: o } = he, { dirname: r, join: u } = he;
  function h(l) {
    return Buffer ? Buffer.from(l, "base64").toString() : window.atob(l);
  }
  class m {
    constructor(d, i) {
      if (i.map === !1) return;
      this.loadAnnotation(d), this.inline = this.startWith(this.annotation, "data:");
      let f = i.map ? i.map.prev : void 0, a = this.loadMap(i.from, f);
      !this.mapFile && i.from && (this.mapFile = i.from), this.mapFile && (this.root = r(this.mapFile)), a && (this.text = a);
    }
    consumer() {
      return this.consumerCache || (this.consumerCache = new e(this.text)), this.consumerCache;
    }
    decodeInline(d) {
      let i = /^data:application\/json;charset=utf-?8;base64,/, f = /^data:application\/json;base64,/, a = /^data:application\/json;charset=utf-?8,/, n = /^data:application\/json,/;
      if (a.test(d) || n.test(d))
        return decodeURIComponent(d.substr(RegExp.lastMatch.length));
      if (i.test(d) || f.test(d))
        return h(d.substr(RegExp.lastMatch.length));
      let p = d.match(/data:application\/json;([^,]+),/)[1];
      throw new Error("Unsupported source map encoding " + p);
    }
    getAnnotationURL(d) {
      return d.replace(/^\/\*\s*# sourceMappingURL=/, "").trim();
    }
    isMap(d) {
      return typeof d != "object" ? !1 : typeof d.mappings == "string" || typeof d._mappings == "string" || Array.isArray(d.sections);
    }
    loadAnnotation(d) {
      let i = d.match(/\/\*\s*# sourceMappingURL=/gm);
      if (!i) return;
      let f = d.lastIndexOf(i.pop()), a = d.indexOf("*/", f);
      f > -1 && a > -1 && (this.annotation = this.getAnnotationURL(d.substring(f, a)));
    }
    loadFile(d) {
      if (this.root = r(d), s(d))
        return this.mapFile = d, o(d, "utf-8").toString().trim();
    }
    loadMap(d, i) {
      if (i === !1) return !1;
      if (i) {
        if (typeof i == "string")
          return i;
        if (typeof i == "function") {
          let f = i(d);
          if (f) {
            let a = this.loadFile(f);
            if (!a)
              throw new Error(
                "Unable to load previous source map: " + f.toString()
              );
            return a;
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
          let f = this.annotation;
          return d && (f = u(r(d), f)), this.loadFile(f);
        }
      }
    }
    startWith(d, i) {
      return d ? d.substr(0, i.length) === i : !1;
    }
    withContent() {
      return !!(this.consumer().sourcesContent && this.consumer().sourcesContent.length > 0);
    }
  }
  return At = m, m.default = m, At;
}
var Nt, gs;
function ft() {
  if (gs) return Nt;
  gs = 1;
  let { SourceMapConsumer: e, SourceMapGenerator: t } = he, { fileURLToPath: s, pathToFileURL: o } = he, { isAbsolute: r, resolve: u } = he, { nanoid: h } = /* @__PURE__ */ Do(), m = he, l = $r(), d = ji(), i = Symbol("fromOffsetCache"), f = !!(e && t), a = !!(u && r);
  class n {
    constructor(c, g = {}) {
      if (c === null || typeof c > "u" || typeof c == "object" && !c.toString)
        throw new Error(`PostCSS received ${c} instead of CSS string`);
      if (this.css = c.toString(), this.css[0] === "\uFEFF" || this.css[0] === "￾" ? (this.hasBOM = !0, this.css = this.css.slice(1)) : this.hasBOM = !1, g.from && (!a || /^\w+:\/\//.test(g.from) || r(g.from) ? this.file = g.from : this.file = u(g.from)), a && f) {
        let v = new d(this.css, g);
        if (v.text) {
          this.map = v;
          let b = v.consumer().file;
          !this.file && b && (this.file = this.mapResolve(b));
        }
      }
      this.file || (this.id = "<input css " + h(6) + ">"), this.map && (this.map.file = this.from);
    }
    error(c, g, v, b = {}) {
      let S, x, w;
      if (g && typeof g == "object") {
        let C = g, O = v;
        if (typeof C.offset == "number") {
          let I = this.fromOffset(C.offset);
          g = I.line, v = I.col;
        } else
          g = C.line, v = C.column;
        if (typeof O.offset == "number") {
          let I = this.fromOffset(O.offset);
          x = I.line, w = I.col;
        } else
          x = O.line, w = O.column;
      } else if (!v) {
        let C = this.fromOffset(g);
        g = C.line, v = C.col;
      }
      let y = this.origin(g, v, x, w);
      return y ? S = new l(
        c,
        y.endLine === void 0 ? y.line : { column: y.column, line: y.line },
        y.endLine === void 0 ? y.column : { column: y.endColumn, line: y.endLine },
        y.source,
        y.file,
        b.plugin
      ) : S = new l(
        c,
        x === void 0 ? g : { column: v, line: g },
        x === void 0 ? v : { column: w, line: x },
        this.css,
        this.file,
        b.plugin
      ), S.input = { column: v, endColumn: w, endLine: x, line: g, source: this.css }, this.file && (o && (S.input.url = o(this.file).toString()), S.input.file = this.file), S;
    }
    fromOffset(c) {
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
      if (c >= g)
        b = v.length - 1;
      else {
        let S = v.length - 2, x;
        for (; b < S; )
          if (x = b + (S - b >> 1), c < v[x])
            S = x - 1;
          else if (c >= v[x + 1])
            b = x + 1;
          else {
            b = x;
            break;
          }
      }
      return {
        col: c - v[b] + 1,
        line: b + 1
      };
    }
    mapResolve(c) {
      return /^\w+:\/\//.test(c) ? c : u(this.map.consumer().sourceRoot || this.map.root || ".", c);
    }
    origin(c, g, v, b) {
      if (!this.map) return !1;
      let S = this.map.consumer(), x = S.originalPositionFor({ column: g, line: c });
      if (!x.source) return !1;
      let w;
      typeof v == "number" && (w = S.originalPositionFor({ column: b, line: v }));
      let y;
      r(x.source) ? y = o(x.source) : y = new URL(
        x.source,
        this.map.consumer().sourceRoot || o(this.map.mapFile)
      );
      let C = {
        column: x.column,
        endColumn: w && w.column,
        endLine: w && w.line,
        line: x.line,
        url: y.toString()
      };
      if (y.protocol === "file:")
        if (s)
          C.file = s(y);
        else
          throw new Error("file: protocol is not available in this PostCSS build");
      let O = S.sourceContentFor(x.source);
      return O && (C.source = O), C;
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
  return Nt = n, n.default = n, m && m.registerInput && m.registerInput(n), Nt;
}
var kt, ys;
function Hi() {
  if (ys) return kt;
  ys = 1;
  let { SourceMapConsumer: e, SourceMapGenerator: t } = he, { dirname: s, relative: o, resolve: r, sep: u } = he, { pathToFileURL: h } = he, m = ft(), l = !!(e && t), d = !!(s && r && o && u);
  class i {
    constructor(a, n, p, c) {
      this.stringify = a, this.mapOpts = p.map || {}, this.root = n, this.opts = p, this.css = c, this.originalCSS = c, this.usesFileUrls = !this.mapOpts.from && this.mapOpts.absolute, this.memoizedFileURLs = /* @__PURE__ */ new Map(), this.memoizedPaths = /* @__PURE__ */ new Map(), this.memoizedURLs = /* @__PURE__ */ new Map();
    }
    addAnnotation() {
      let a;
      this.isInline() ? a = "data:application/json;base64," + this.toBase64(this.map.toString()) : typeof this.mapOpts.annotation == "string" ? a = this.mapOpts.annotation : typeof this.mapOpts.annotation == "function" ? a = this.mapOpts.annotation(this.opts.to, this.root) : a = this.outputFile() + ".map";
      let n = `
`;
      this.css.includes(`\r
`) && (n = `\r
`), this.css += n + "/*# sourceMappingURL=" + a + " */";
    }
    applyPrevMaps() {
      for (let a of this.previous()) {
        let n = this.toUrl(this.path(a.file)), p = a.root || s(a.file), c;
        this.mapOpts.sourcesContent === !1 ? (c = new e(a.text), c.sourcesContent && (c.sourcesContent = null)) : c = a.consumer(), this.map.applySourceMap(c, n, this.toUrl(this.path(p)));
      }
    }
    clearAnnotation() {
      if (this.mapOpts.annotation !== !1)
        if (this.root) {
          let a;
          for (let n = this.root.nodes.length - 1; n >= 0; n--)
            a = this.root.nodes[n], a.type === "comment" && a.text.indexOf("# sourceMappingURL=") === 0 && this.root.removeChild(n);
        } else this.css && (this.css = this.css.replace(/\n*?\/\*#[\S\s]*?\*\/$/gm, ""));
    }
    generate() {
      if (this.clearAnnotation(), d && l && this.isMap())
        return this.generateMap();
      {
        let a = "";
        return this.stringify(this.root, (n) => {
          a += n;
        }), [a];
      }
    }
    generateMap() {
      if (this.root)
        this.generateString();
      else if (this.previous().length === 1) {
        let a = this.previous()[0].consumer();
        a.file = this.outputFile(), this.map = t.fromSourceMap(a, {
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
      let a = 1, n = 1, p = "<no source>", c = {
        generated: { column: 0, line: 0 },
        original: { column: 0, line: 0 },
        source: ""
      }, g, v;
      this.stringify(this.root, (b, S, x) => {
        if (this.css += b, S && x !== "end" && (c.generated.line = a, c.generated.column = n - 1, S.source && S.source.start ? (c.source = this.sourcePath(S), c.original.line = S.source.start.line, c.original.column = S.source.start.column - 1, this.map.addMapping(c)) : (c.source = p, c.original.line = 1, c.original.column = 0, this.map.addMapping(c))), g = b.match(/\n/g), g ? (a += g.length, v = b.lastIndexOf(`
`), n = b.length - v) : n += b.length, S && x !== "start") {
          let w = S.parent || { raws: {} };
          (!(S.type === "decl" || S.type === "atrule" && !S.nodes) || S !== w.last || w.raws.semicolon) && (S.source && S.source.end ? (c.source = this.sourcePath(S), c.original.line = S.source.end.line, c.original.column = S.source.end.column - 1, c.generated.line = a, c.generated.column = n - 2, this.map.addMapping(c)) : (c.source = p, c.original.line = 1, c.original.column = 0, c.generated.line = a, c.generated.column = n - 1, this.map.addMapping(c)));
        }
      });
    }
    isAnnotation() {
      return this.isInline() ? !0 : typeof this.mapOpts.annotation < "u" ? this.mapOpts.annotation : this.previous().length ? this.previous().some((a) => a.annotation) : !0;
    }
    isInline() {
      if (typeof this.mapOpts.inline < "u")
        return this.mapOpts.inline;
      let a = this.mapOpts.annotation;
      return typeof a < "u" && a !== !0 ? !1 : this.previous().length ? this.previous().some((n) => n.inline) : !0;
    }
    isMap() {
      return typeof this.opts.map < "u" ? !!this.opts.map : this.previous().length > 0;
    }
    isSourcesContent() {
      return typeof this.mapOpts.sourcesContent < "u" ? this.mapOpts.sourcesContent : this.previous().length ? this.previous().some((a) => a.withContent()) : !0;
    }
    outputFile() {
      return this.opts.to ? this.path(this.opts.to) : this.opts.from ? this.path(this.opts.from) : "to.css";
    }
    path(a) {
      if (this.mapOpts.absolute || a.charCodeAt(0) === 60 || /^\w+:\/\//.test(a)) return a;
      let n = this.memoizedPaths.get(a);
      if (n) return n;
      let p = this.opts.to ? s(this.opts.to) : ".";
      typeof this.mapOpts.annotation == "string" && (p = s(r(p, this.mapOpts.annotation)));
      let c = o(p, a);
      return this.memoizedPaths.set(a, c), c;
    }
    previous() {
      if (!this.previousMaps)
        if (this.previousMaps = [], this.root)
          this.root.walk((a) => {
            if (a.source && a.source.input.map) {
              let n = a.source.input.map;
              this.previousMaps.includes(n) || this.previousMaps.push(n);
            }
          });
        else {
          let a = new m(this.originalCSS, this.opts);
          a.map && this.previousMaps.push(a.map);
        }
      return this.previousMaps;
    }
    setSourcesContent() {
      let a = {};
      if (this.root)
        this.root.walk((n) => {
          if (n.source) {
            let p = n.source.input.from;
            if (p && !a[p]) {
              a[p] = !0;
              let c = this.usesFileUrls ? this.toFileUrl(p) : this.toUrl(this.path(p));
              this.map.setSourceContent(c, n.source.input.css);
            }
          }
        });
      else if (this.css) {
        let n = this.opts.from ? this.toUrl(this.path(this.opts.from)) : "<no source>";
        this.map.setSourceContent(n, this.css);
      }
    }
    sourcePath(a) {
      return this.mapOpts.from ? this.toUrl(this.mapOpts.from) : this.usesFileUrls ? this.toFileUrl(a.source.input.from) : this.toUrl(this.path(a.source.input.from));
    }
    toBase64(a) {
      return Buffer ? Buffer.from(a).toString("base64") : window.btoa(unescape(encodeURIComponent(a)));
    }
    toFileUrl(a) {
      let n = this.memoizedFileURLs.get(a);
      if (n) return n;
      if (h) {
        let p = h(a).toString();
        return this.memoizedFileURLs.set(a, p), p;
      } else
        throw new Error(
          "`map.absolute` option is not available in this PostCSS build"
        );
    }
    toUrl(a) {
      let n = this.memoizedURLs.get(a);
      if (n) return n;
      u === "\\" && (a = a.replace(/\\/g, "/"));
      let p = encodeURI(a).replace(/[#?]/g, encodeURIComponent);
      return this.memoizedURLs.set(a, p), p;
    }
  }
  return kt = i, kt;
}
var Pt, ws;
function ht() {
  if (ws) return Pt;
  ws = 1;
  let e = ut();
  class t extends e {
    constructor(o) {
      super(o), this.type = "comment";
    }
  }
  return Pt = t, t.default = t, Pt;
}
var Lt, bs;
function xe() {
  if (bs) return Lt;
  bs = 1;
  let { isClean: e, my: t } = Fr(), s = ct(), o = ht(), r = ut(), u, h, m, l;
  function d(a) {
    return a.map((n) => (n.nodes && (n.nodes = d(n.nodes)), delete n.source, n));
  }
  function i(a) {
    if (a[e] = !1, a.proxyOf.nodes)
      for (let n of a.proxyOf.nodes)
        i(n);
  }
  class f extends r {
    append(...n) {
      for (let p of n) {
        let c = this.normalize(p, this.last);
        for (let g of c) this.proxyOf.nodes.push(g);
      }
      return this.markDirty(), this;
    }
    cleanRaws(n) {
      if (super.cleanRaws(n), this.nodes)
        for (let p of this.nodes) p.cleanRaws(n);
    }
    each(n) {
      if (!this.proxyOf.nodes) return;
      let p = this.getIterator(), c, g;
      for (; this.indexes[p] < this.proxyOf.nodes.length && (c = this.indexes[p], g = n(this.proxyOf.nodes[c], c), g !== !1); )
        this.indexes[p] += 1;
      return delete this.indexes[p], g;
    }
    every(n) {
      return this.nodes.every(n);
    }
    getIterator() {
      this.lastEach || (this.lastEach = 0), this.indexes || (this.indexes = {}), this.lastEach += 1;
      let n = this.lastEach;
      return this.indexes[n] = 0, n;
    }
    getProxyProcessor() {
      return {
        get(n, p) {
          return p === "proxyOf" ? n : n[p] ? p === "each" || typeof p == "string" && p.startsWith("walk") ? (...c) => n[p](
            ...c.map((g) => typeof g == "function" ? (v, b) => g(v.toProxy(), b) : g)
          ) : p === "every" || p === "some" ? (c) => n[p](
            (g, ...v) => c(g.toProxy(), ...v)
          ) : p === "root" ? () => n.root().toProxy() : p === "nodes" ? n.nodes.map((c) => c.toProxy()) : p === "first" || p === "last" ? n[p].toProxy() : n[p] : n[p];
        },
        set(n, p, c) {
          return n[p] === c || (n[p] = c, (p === "name" || p === "params" || p === "selector") && n.markDirty()), !0;
        }
      };
    }
    index(n) {
      return typeof n == "number" ? n : (n.proxyOf && (n = n.proxyOf), this.proxyOf.nodes.indexOf(n));
    }
    insertAfter(n, p) {
      let c = this.index(n), g = this.normalize(p, this.proxyOf.nodes[c]).reverse();
      c = this.index(n);
      for (let b of g) this.proxyOf.nodes.splice(c + 1, 0, b);
      let v;
      for (let b in this.indexes)
        v = this.indexes[b], c < v && (this.indexes[b] = v + g.length);
      return this.markDirty(), this;
    }
    insertBefore(n, p) {
      let c = this.index(n), g = c === 0 ? "prepend" : !1, v = this.normalize(p, this.proxyOf.nodes[c], g).reverse();
      c = this.index(n);
      for (let S of v) this.proxyOf.nodes.splice(c, 0, S);
      let b;
      for (let S in this.indexes)
        b = this.indexes[S], c <= b && (this.indexes[S] = b + v.length);
      return this.markDirty(), this;
    }
    normalize(n, p) {
      if (typeof n == "string")
        n = d(u(n).nodes);
      else if (typeof n > "u")
        n = [];
      else if (Array.isArray(n)) {
        n = n.slice(0);
        for (let g of n)
          g.parent && g.parent.removeChild(g, "ignore");
      } else if (n.type === "root" && this.type !== "document") {
        n = n.nodes.slice(0);
        for (let g of n)
          g.parent && g.parent.removeChild(g, "ignore");
      } else if (n.type)
        n = [n];
      else if (n.prop) {
        if (typeof n.value > "u")
          throw new Error("Value field is missed in node creation");
        typeof n.value != "string" && (n.value = String(n.value)), n = [new s(n)];
      } else if (n.selector)
        n = [new h(n)];
      else if (n.name)
        n = [new m(n)];
      else if (n.text)
        n = [new o(n)];
      else
        throw new Error("Unknown node type in node creation");
      return n.map((g) => (g[t] || f.rebuild(g), g = g.proxyOf, g.parent && g.parent.removeChild(g), g[e] && i(g), typeof g.raws.before > "u" && p && typeof p.raws.before < "u" && (g.raws.before = p.raws.before.replace(/\S/g, "")), g.parent = this.proxyOf, g));
    }
    prepend(...n) {
      n = n.reverse();
      for (let p of n) {
        let c = this.normalize(p, this.first, "prepend").reverse();
        for (let g of c) this.proxyOf.nodes.unshift(g);
        for (let g in this.indexes)
          this.indexes[g] = this.indexes[g] + c.length;
      }
      return this.markDirty(), this;
    }
    push(n) {
      return n.parent = this, this.proxyOf.nodes.push(n), this;
    }
    removeAll() {
      for (let n of this.proxyOf.nodes) n.parent = void 0;
      return this.proxyOf.nodes = [], this.markDirty(), this;
    }
    removeChild(n) {
      n = this.index(n), this.proxyOf.nodes[n].parent = void 0, this.proxyOf.nodes.splice(n, 1);
      let p;
      for (let c in this.indexes)
        p = this.indexes[c], p >= n && (this.indexes[c] = p - 1);
      return this.markDirty(), this;
    }
    replaceValues(n, p, c) {
      return c || (c = p, p = {}), this.walkDecls((g) => {
        p.props && !p.props.includes(g.prop) || p.fast && !g.value.includes(p.fast) || (g.value = g.value.replace(n, c));
      }), this.markDirty(), this;
    }
    some(n) {
      return this.nodes.some(n);
    }
    walk(n) {
      return this.each((p, c) => {
        let g;
        try {
          g = n(p, c);
        } catch (v) {
          throw p.addToError(v);
        }
        return g !== !1 && p.walk && (g = p.walk(n)), g;
      });
    }
    walkAtRules(n, p) {
      return p ? n instanceof RegExp ? this.walk((c, g) => {
        if (c.type === "atrule" && n.test(c.name))
          return p(c, g);
      }) : this.walk((c, g) => {
        if (c.type === "atrule" && c.name === n)
          return p(c, g);
      }) : (p = n, this.walk((c, g) => {
        if (c.type === "atrule")
          return p(c, g);
      }));
    }
    walkComments(n) {
      return this.walk((p, c) => {
        if (p.type === "comment")
          return n(p, c);
      });
    }
    walkDecls(n, p) {
      return p ? n instanceof RegExp ? this.walk((c, g) => {
        if (c.type === "decl" && n.test(c.prop))
          return p(c, g);
      }) : this.walk((c, g) => {
        if (c.type === "decl" && c.prop === n)
          return p(c, g);
      }) : (p = n, this.walk((c, g) => {
        if (c.type === "decl")
          return p(c, g);
      }));
    }
    walkRules(n, p) {
      return p ? n instanceof RegExp ? this.walk((c, g) => {
        if (c.type === "rule" && n.test(c.selector))
          return p(c, g);
      }) : this.walk((c, g) => {
        if (c.type === "rule" && c.selector === n)
          return p(c, g);
      }) : (p = n, this.walk((c, g) => {
        if (c.type === "rule")
          return p(c, g);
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
  return f.registerParse = (a) => {
    u = a;
  }, f.registerRule = (a) => {
    h = a;
  }, f.registerAtRule = (a) => {
    m = a;
  }, f.registerRoot = (a) => {
    l = a;
  }, Lt = f, f.default = f, f.rebuild = (a) => {
    a.type === "atrule" ? Object.setPrototypeOf(a, m.prototype) : a.type === "rule" ? Object.setPrototypeOf(a, h.prototype) : a.type === "decl" ? Object.setPrototypeOf(a, s.prototype) : a.type === "comment" ? Object.setPrototypeOf(a, o.prototype) : a.type === "root" && Object.setPrototypeOf(a, l.prototype), a[t] = !0, a.nodes && a.nodes.forEach((n) => {
      f.rebuild(n);
    });
  }, Lt;
}
var _t, Ss;
function zr() {
  if (Ss) return _t;
  Ss = 1;
  let e = xe(), t, s;
  class o extends e {
    constructor(u) {
      super({ type: "document", ...u }), this.nodes || (this.nodes = []);
    }
    toResult(u = {}) {
      return new t(new s(), this, u).stringify();
    }
  }
  return o.registerLazyResult = (r) => {
    t = r;
  }, o.registerProcessor = (r) => {
    s = r;
  }, _t = o, o.default = o, _t;
}
var Dt, vs;
function Vi() {
  if (vs) return Dt;
  vs = 1;
  let e = {};
  return Dt = function(s) {
    e[s] || (e[s] = !0, typeof console < "u" && console.warn && console.warn(s));
  }, Dt;
}
var Tt, Cs;
function Gi() {
  if (Cs) return Tt;
  Cs = 1;
  class e {
    constructor(s, o = {}) {
      if (this.type = "warning", this.text = s, o.node && o.node.source) {
        let r = o.node.rangeBy(o);
        this.line = r.start.line, this.column = r.start.column, this.endLine = r.end.line, this.endColumn = r.end.column;
      }
      for (let r in o) this[r] = o[r];
    }
    toString() {
      return this.node ? this.node.error(this.text, {
        index: this.index,
        plugin: this.plugin,
        word: this.word
      }).message : this.plugin ? this.plugin + ": " + this.text : this.text;
    }
  }
  return Tt = e, e.default = e, Tt;
}
var Ut, xs;
function Br() {
  if (xs) return Ut;
  xs = 1;
  let e = Gi();
  class t {
    constructor(o, r, u) {
      this.processor = o, this.messages = [], this.root = r, this.opts = u, this.css = void 0, this.map = void 0;
    }
    toString() {
      return this.css;
    }
    warn(o, r = {}) {
      r.plugin || this.lastPlugin && this.lastPlugin.postcssPlugin && (r.plugin = this.lastPlugin.postcssPlugin);
      let u = new e(o, r);
      return this.messages.push(u), u;
    }
    warnings() {
      return this.messages.filter((o) => o.type === "warning");
    }
    get content() {
      return this.css;
    }
  }
  return Ut = t, t.default = t, Ut;
}
var $t, Rs;
function To() {
  if (Rs) return $t;
  Rs = 1;
  const e = 39, t = 34, s = 92, o = 47, r = 10, u = 32, h = 12, m = 9, l = 13, d = 91, i = 93, f = 40, a = 41, n = 123, p = 125, c = 59, g = 42, v = 58, b = 64, S = /[\t\n\f\r "#'()/;[\\\]{}]/g, x = /[\t\n\f\r !"#'():;@[\\\]{}]|\/(?=\*)/g, w = /.[\r\n"'(/\\]/, y = /[\da-f]/i;
  return $t = function(O, I = {}) {
    let E = O.css.valueOf(), k = I.ignoreErrors, N, R, ue, se, $, U, G, K, J, F, ye = E.length, M = 0, de = [], ae = [];
    function Le() {
      return M;
    }
    function Z(P) {
      throw O.error("Unclosed " + P, M);
    }
    function ce() {
      return ae.length === 0 && M >= ye;
    }
    function ve(P) {
      if (ae.length) return ae.pop();
      if (M >= ye) return;
      let Y = P ? P.ignoreUnclosed : !1;
      switch (N = E.charCodeAt(M), N) {
        case r:
        case u:
        case m:
        case l:
        case h: {
          R = M;
          do
            R += 1, N = E.charCodeAt(R);
          while (N === u || N === r || N === m || N === l || N === h);
          F = ["space", E.slice(M, R)], M = R - 1;
          break;
        }
        case d:
        case i:
        case n:
        case p:
        case v:
        case c:
        case a: {
          let z = String.fromCharCode(N);
          F = [z, z, M];
          break;
        }
        case f: {
          if (K = de.length ? de.pop()[1] : "", J = E.charCodeAt(M + 1), K === "url" && J !== e && J !== t && J !== u && J !== r && J !== m && J !== h && J !== l) {
            R = M;
            do {
              if (U = !1, R = E.indexOf(")", R + 1), R === -1)
                if (k || Y) {
                  R = M;
                  break;
                } else
                  Z("bracket");
              for (G = R; E.charCodeAt(G - 1) === s; )
                G -= 1, U = !U;
            } while (U);
            F = ["brackets", E.slice(M, R + 1), M, R], M = R;
          } else
            R = E.indexOf(")", M + 1), se = E.slice(M, R + 1), R === -1 || w.test(se) ? F = ["(", "(", M] : (F = ["brackets", se, M, R], M = R);
          break;
        }
        case e:
        case t: {
          ue = N === e ? "'" : '"', R = M;
          do {
            if (U = !1, R = E.indexOf(ue, R + 1), R === -1)
              if (k || Y) {
                R = M + 1;
                break;
              } else
                Z("string");
            for (G = R; E.charCodeAt(G - 1) === s; )
              G -= 1, U = !U;
          } while (U);
          F = ["string", E.slice(M, R + 1), M, R], M = R;
          break;
        }
        case b: {
          S.lastIndex = M + 1, S.test(E), S.lastIndex === 0 ? R = E.length - 1 : R = S.lastIndex - 2, F = ["at-word", E.slice(M, R + 1), M, R], M = R;
          break;
        }
        case s: {
          for (R = M, $ = !0; E.charCodeAt(R + 1) === s; )
            R += 1, $ = !$;
          if (N = E.charCodeAt(R + 1), $ && N !== o && N !== u && N !== r && N !== m && N !== l && N !== h && (R += 1, y.test(E.charAt(R)))) {
            for (; y.test(E.charAt(R + 1)); )
              R += 1;
            E.charCodeAt(R + 1) === u && (R += 1);
          }
          F = ["word", E.slice(M, R + 1), M, R], M = R;
          break;
        }
        default: {
          N === o && E.charCodeAt(M + 1) === g ? (R = E.indexOf("*/", M + 2) + 1, R === 0 && (k || Y ? R = E.length : Z("comment")), F = ["comment", E.slice(M, R + 1), M, R], M = R) : (x.lastIndex = M + 1, x.test(E), x.lastIndex === 0 ? R = E.length - 1 : R = x.lastIndex - 2, F = ["word", E.slice(M, R + 1), M, R], de.push(F), M = R);
          break;
        }
      }
      return M++, F;
    }
    function we(P) {
      ae.push(P);
    }
    return {
      back: we,
      endOfFile: ce,
      nextToken: ve,
      position: Le
    };
  }, $t;
}
var Ft, Os;
function Wr() {
  if (Os) return Ft;
  Os = 1;
  let e = xe();
  class t extends e {
    constructor(o) {
      super(o), this.type = "atrule";
    }
    append(...o) {
      return this.proxyOf.nodes || (this.nodes = []), super.append(...o);
    }
    prepend(...o) {
      return this.proxyOf.nodes || (this.nodes = []), super.prepend(...o);
    }
  }
  return Ft = t, t.default = t, e.registerAtRule(t), Ft;
}
var zt, Es;
function ze() {
  if (Es) return zt;
  Es = 1;
  let e = xe(), t, s;
  class o extends e {
    constructor(u) {
      super(u), this.type = "root", this.nodes || (this.nodes = []);
    }
    normalize(u, h, m) {
      let l = super.normalize(u);
      if (h) {
        if (m === "prepend")
          this.nodes.length > 1 ? h.raws.before = this.nodes[1].raws.before : delete h.raws.before;
        else if (this.first !== h)
          for (let d of l)
            d.raws.before = h.raws.before;
      }
      return l;
    }
    removeChild(u, h) {
      let m = this.index(u);
      return !h && m === 0 && this.nodes.length > 1 && (this.nodes[1].raws.before = this.nodes[m].raws.before), super.removeChild(u);
    }
    toResult(u = {}) {
      return new t(new s(), this, u).stringify();
    }
  }
  return o.registerLazyResult = (r) => {
    t = r;
  }, o.registerProcessor = (r) => {
    s = r;
  }, zt = o, o.default = o, e.registerRoot(o), zt;
}
var Bt, Ms;
function Ji() {
  if (Ms) return Bt;
  Ms = 1;
  let e = {
    comma(t) {
      return e.split(t, [","], !0);
    },
    space(t) {
      let s = [" ", `
`, "	"];
      return e.split(t, s);
    },
    split(t, s, o) {
      let r = [], u = "", h = !1, m = 0, l = !1, d = "", i = !1;
      for (let f of t)
        i ? i = !1 : f === "\\" ? i = !0 : l ? f === d && (l = !1) : f === '"' || f === "'" ? (l = !0, d = f) : f === "(" ? m += 1 : f === ")" ? m > 0 && (m -= 1) : m === 0 && s.includes(f) && (h = !0), h ? (u !== "" && r.push(u.trim()), u = "", h = !1) : u += f;
      return (o || u !== "") && r.push(u.trim()), r;
    }
  };
  return Bt = e, e.default = e, Bt;
}
var Wt, Is;
function qr() {
  if (Is) return Wt;
  Is = 1;
  let e = xe(), t = Ji();
  class s extends e {
    constructor(r) {
      super(r), this.type = "rule", this.nodes || (this.nodes = []);
    }
    get selectors() {
      return t.comma(this.selector);
    }
    set selectors(r) {
      let u = this.selector ? this.selector.match(/,\s*/) : null, h = u ? u[0] : "," + this.raw("between", "beforeOpen");
      this.selector = r.join(h);
    }
  }
  return Wt = s, s.default = s, e.registerRule(s), Wt;
}
var qt, As;
function Uo() {
  if (As) return qt;
  As = 1;
  let e = ct(), t = To(), s = ht(), o = Wr(), r = ze(), u = qr();
  const h = {
    empty: !0,
    space: !0
  };
  function m(d) {
    for (let i = d.length - 1; i >= 0; i--) {
      let f = d[i], a = f[3] || f[2];
      if (a) return a;
    }
  }
  class l {
    constructor(i) {
      this.input = i, this.root = new r(), this.current = this.root, this.spaces = "", this.semicolon = !1, this.createTokenizer(), this.root.source = { input: i, start: { column: 1, line: 1, offset: 0 } };
    }
    atrule(i) {
      let f = new o();
      f.name = i[1].slice(1), f.name === "" && this.unnamedAtrule(f, i), this.init(f, i[2]);
      let a, n, p, c = !1, g = !1, v = [], b = [];
      for (; !this.tokenizer.endOfFile(); ) {
        if (i = this.tokenizer.nextToken(), a = i[0], a === "(" || a === "[" ? b.push(a === "(" ? ")" : "]") : a === "{" && b.length > 0 ? b.push("}") : a === b[b.length - 1] && b.pop(), b.length === 0)
          if (a === ";") {
            f.source.end = this.getPosition(i[2]), f.source.end.offset++, this.semicolon = !0;
            break;
          } else if (a === "{") {
            g = !0;
            break;
          } else if (a === "}") {
            if (v.length > 0) {
              for (p = v.length - 1, n = v[p]; n && n[0] === "space"; )
                n = v[--p];
              n && (f.source.end = this.getPosition(n[3] || n[2]), f.source.end.offset++);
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
      f.raws.between = this.spacesAndCommentsFromEnd(v), v.length ? (f.raws.afterName = this.spacesAndCommentsFromStart(v), this.raw(f, "params", v), c && (i = v[v.length - 1], f.source.end = this.getPosition(i[3] || i[2]), f.source.end.offset++, this.spaces = f.raws.between, f.raws.between = "")) : (f.raws.afterName = "", f.params = ""), g && (f.nodes = [], this.current = f);
    }
    checkMissedSemicolon(i) {
      let f = this.colon(i);
      if (f === !1) return;
      let a = 0, n;
      for (let p = f - 1; p >= 0 && (n = i[p], !(n[0] !== "space" && (a += 1, a === 2))); p--)
        ;
      throw this.input.error(
        "Missed semicolon",
        n[0] === "word" ? n[3] + 1 : n[2]
      );
    }
    colon(i) {
      let f = 0, a, n, p;
      for (let [c, g] of i.entries()) {
        if (a = g, n = a[0], n === "(" && (f += 1), n === ")" && (f -= 1), f === 0 && n === ":")
          if (!p)
            this.doubleColon(a);
          else {
            if (p[0] === "word" && p[1] === "progid")
              continue;
            return c;
          }
        p = a;
      }
      return !1;
    }
    comment(i) {
      let f = new s();
      this.init(f, i[2]), f.source.end = this.getPosition(i[3] || i[2]), f.source.end.offset++;
      let a = i[1].slice(2, -2);
      if (/^\s*$/.test(a))
        f.text = "", f.raws.left = a, f.raws.right = "";
      else {
        let n = a.match(/^(\s*)([^]*\S)(\s*)$/);
        f.text = n[2], f.raws.left = n[1], f.raws.right = n[3];
      }
    }
    createTokenizer() {
      this.tokenizer = t(this.input);
    }
    decl(i, f) {
      let a = new e();
      this.init(a, i[0][2]);
      let n = i[i.length - 1];
      for (n[0] === ";" && (this.semicolon = !0, i.pop()), a.source.end = this.getPosition(
        n[3] || n[2] || m(i)
      ), a.source.end.offset++; i[0][0] !== "word"; )
        i.length === 1 && this.unknownWord(i), a.raws.before += i.shift()[1];
      for (a.source.start = this.getPosition(i[0][2]), a.prop = ""; i.length; ) {
        let b = i[0][0];
        if (b === ":" || b === "space" || b === "comment")
          break;
        a.prop += i.shift()[1];
      }
      a.raws.between = "";
      let p;
      for (; i.length; )
        if (p = i.shift(), p[0] === ":") {
          a.raws.between += p[1];
          break;
        } else
          p[0] === "word" && /\w/.test(p[1]) && this.unknownWord([p]), a.raws.between += p[1];
      (a.prop[0] === "_" || a.prop[0] === "*") && (a.raws.before += a.prop[0], a.prop = a.prop.slice(1));
      let c = [], g;
      for (; i.length && (g = i[0][0], !(g !== "space" && g !== "comment")); )
        c.push(i.shift());
      this.precheckMissedSemicolon(i);
      for (let b = i.length - 1; b >= 0; b--) {
        if (p = i[b], p[1].toLowerCase() === "!important") {
          a.important = !0;
          let S = this.stringFrom(i, b);
          S = this.spacesFromEnd(i) + S, S !== " !important" && (a.raws.important = S);
          break;
        } else if (p[1].toLowerCase() === "important") {
          let S = i.slice(0), x = "";
          for (let w = b; w > 0; w--) {
            let y = S[w][0];
            if (x.trim().indexOf("!") === 0 && y !== "space")
              break;
            x = S.pop()[1] + x;
          }
          x.trim().indexOf("!") === 0 && (a.important = !0, a.raws.important = x, i = S);
        }
        if (p[0] !== "space" && p[0] !== "comment")
          break;
      }
      i.some((b) => b[0] !== "space" && b[0] !== "comment") && (a.raws.between += c.map((b) => b[1]).join(""), c = []), this.raw(a, "value", c.concat(i), f), a.value.includes(":") && !f && this.checkMissedSemicolon(i);
    }
    doubleColon(i) {
      throw this.input.error(
        "Double colon",
        { offset: i[2] },
        { offset: i[2] + i[1].length }
      );
    }
    emptyRule(i) {
      let f = new u();
      this.init(f, i[2]), f.selector = "", f.raws.between = "", this.current = f;
    }
    end(i) {
      this.current.nodes && this.current.nodes.length && (this.current.raws.semicolon = this.semicolon), this.semicolon = !1, this.current.raws.after = (this.current.raws.after || "") + this.spaces, this.spaces = "", this.current.parent ? (this.current.source.end = this.getPosition(i[2]), this.current.source.end.offset++, this.current = this.current.parent) : this.unexpectedClose(i);
    }
    endFile() {
      this.current.parent && this.unclosedBlock(), this.current.nodes && this.current.nodes.length && (this.current.raws.semicolon = this.semicolon), this.current.raws.after = (this.current.raws.after || "") + this.spaces, this.root.source.end = this.getPosition(this.tokenizer.position());
    }
    freeSemicolon(i) {
      if (this.spaces += i[1], this.current.nodes) {
        let f = this.current.nodes[this.current.nodes.length - 1];
        f && f.type === "rule" && !f.raws.ownSemicolon && (f.raws.ownSemicolon = this.spaces, this.spaces = "");
      }
    }
    // Helpers
    getPosition(i) {
      let f = this.input.fromOffset(i);
      return {
        column: f.col,
        line: f.line,
        offset: i
      };
    }
    init(i, f) {
      this.current.push(i), i.source = {
        input: this.input,
        start: this.getPosition(f)
      }, i.raws.before = this.spaces, this.spaces = "", i.type !== "comment" && (this.semicolon = !1);
    }
    other(i) {
      let f = !1, a = null, n = !1, p = null, c = [], g = i[1].startsWith("--"), v = [], b = i;
      for (; b; ) {
        if (a = b[0], v.push(b), a === "(" || a === "[")
          p || (p = b), c.push(a === "(" ? ")" : "]");
        else if (g && n && a === "{")
          p || (p = b), c.push("}");
        else if (c.length === 0)
          if (a === ";")
            if (n) {
              this.decl(v, g);
              return;
            } else
              break;
          else if (a === "{") {
            this.rule(v);
            return;
          } else if (a === "}") {
            this.tokenizer.back(v.pop()), f = !0;
            break;
          } else a === ":" && (n = !0);
        else a === c[c.length - 1] && (c.pop(), c.length === 0 && (p = null));
        b = this.tokenizer.nextToken();
      }
      if (this.tokenizer.endOfFile() && (f = !0), c.length > 0 && this.unclosedBracket(p), f && n) {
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
    raw(i, f, a, n) {
      let p, c, g = a.length, v = "", b = !0, S, x;
      for (let w = 0; w < g; w += 1)
        p = a[w], c = p[0], c === "space" && w === g - 1 && !n ? b = !1 : c === "comment" ? (x = a[w - 1] ? a[w - 1][0] : "empty", S = a[w + 1] ? a[w + 1][0] : "empty", !h[x] && !h[S] ? v.slice(-1) === "," ? b = !1 : v += p[1] : b = !1) : v += p[1];
      if (!b) {
        let w = a.reduce((y, C) => y + C[1], "");
        i.raws[f] = { raw: w, value: v };
      }
      i[f] = v;
    }
    rule(i) {
      i.pop();
      let f = new u();
      this.init(f, i[0][2]), f.raws.between = this.spacesAndCommentsFromEnd(i), this.raw(f, "selector", i), this.current = f;
    }
    spacesAndCommentsFromEnd(i) {
      let f, a = "";
      for (; i.length && (f = i[i.length - 1][0], !(f !== "space" && f !== "comment")); )
        a = i.pop()[1] + a;
      return a;
    }
    // Errors
    spacesAndCommentsFromStart(i) {
      let f, a = "";
      for (; i.length && (f = i[0][0], !(f !== "space" && f !== "comment")); )
        a += i.shift()[1];
      return a;
    }
    spacesFromEnd(i) {
      let f, a = "";
      for (; i.length && (f = i[i.length - 1][0], f === "space"); )
        a = i.pop()[1] + a;
      return a;
    }
    stringFrom(i, f) {
      let a = "";
      for (let n = f; n < i.length; n++)
        a += i[n][1];
      return i.splice(f, i.length - f), a;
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
    unnamedAtrule(i, f) {
      throw this.input.error(
        "At-rule without name",
        { offset: f[2] },
        { offset: f[2] + f[1].length }
      );
    }
  }
  return qt = l, qt;
}
var jt, Ns;
function jr() {
  if (Ns) return jt;
  Ns = 1;
  let e = xe(), t = Uo(), s = ft();
  function o(r, u) {
    let h = new s(r, u), m = new t(h);
    try {
      m.parse();
    } catch (l) {
      throw process.env.NODE_ENV !== "production" && l.name === "CssSyntaxError" && u && u.from && (/\.scss$/i.test(u.from) ? l.message += `
You tried to parse SCSS with the standard CSS parser; try again with the postcss-scss parser` : /\.sass/i.test(u.from) ? l.message += `
You tried to parse Sass with the standard CSS parser; try again with the postcss-sass parser` : /\.less$/i.test(u.from) && (l.message += `
You tried to parse Less with the standard CSS parser; try again with the postcss-less parser`)), l;
    }
    return m.root;
  }
  return jt = o, o.default = o, e.registerParse(o), jt;
}
var Ht, ks;
function Yi() {
  if (ks) return Ht;
  ks = 1;
  let { isClean: e, my: t } = Fr(), s = Hi(), o = lt(), r = xe(), u = zr(), h = Vi(), m = Br(), l = jr(), d = ze();
  const i = {
    atrule: "AtRule",
    comment: "Comment",
    decl: "Declaration",
    document: "Document",
    root: "Root",
    rule: "Rule"
  }, f = {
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
  }, a = {
    Once: !0,
    postcssPlugin: !0,
    prepare: !0
  }, n = 0;
  function p(x) {
    return typeof x == "object" && typeof x.then == "function";
  }
  function c(x) {
    let w = !1, y = i[x.type];
    return x.type === "decl" ? w = x.prop.toLowerCase() : x.type === "atrule" && (w = x.name.toLowerCase()), w && x.append ? [
      y,
      y + "-" + w,
      n,
      y + "Exit",
      y + "Exit-" + w
    ] : w ? [y, y + "-" + w, y + "Exit", y + "Exit-" + w] : x.append ? [y, n, y + "Exit"] : [y, y + "Exit"];
  }
  function g(x) {
    let w;
    return x.type === "document" ? w = ["Document", n, "DocumentExit"] : x.type === "root" ? w = ["Root", n, "RootExit"] : w = c(x), {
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
      let O;
      if (typeof y == "object" && y !== null && (y.type === "root" || y.type === "document"))
        O = v(y);
      else if (y instanceof S || y instanceof m)
        O = v(y.root), y.map && (typeof C.map > "u" && (C.map = {}), C.map.inline || (C.map.inline = !1), C.map.prev = y.map);
      else {
        let I = l;
        C.syntax && (I = C.syntax.parse), C.parser && (I = C.parser), I.parse && (I = I.parse);
        try {
          O = I(y, C);
        } catch (E) {
          this.processed = !0, this.error = E;
        }
        O && !O[t] && r.rebuild(O);
      }
      this.result = new m(w, O, C), this.helpers = { ...b, postcss: b, result: this.result }, this.plugins = this.processor.plugins.map((I) => typeof I == "object" && I.prepare ? { ...I, ...I.prepare(this.result) } : I);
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
          let O = C.postcssPlugin, I = C.postcssVersion, E = this.result.processor.version, k = I.split("."), N = E.split(".");
          (k[0] !== N[0] || parseInt(k[1]) > parseInt(N[1])) && console.error(
            "Unknown error from PostCSS plugin. Your current PostCSS version is " + E + ", but " + O + " uses " + I + ". Perhaps this is the source of the error below."
          );
        }
      } catch (O) {
        console && console.error && console.error(O);
      }
      return w;
    }
    prepareVisitors() {
      this.listeners = {};
      let w = (y, C, O) => {
        this.listeners[C] || (this.listeners[C] = []), this.listeners[C].push([y, O]);
      };
      for (let y of this.plugins)
        if (typeof y == "object")
          for (let C in y) {
            if (!f[C] && /^[A-Z]/.test(C))
              throw new Error(
                `Unknown event ${C} in ${y.postcssPlugin}. Try to update PostCSS (${this.processor.version} now).`
              );
            if (!a[C])
              if (typeof y[C] == "object")
                for (let O in y[C])
                  O === "*" ? w(y, C, y[C][O]) : w(
                    y,
                    C + "-" + O.toLowerCase(),
                    y[C][O]
                  );
              else typeof y[C] == "function" && w(y, C, y[C]);
          }
      this.hasListener = Object.keys(this.listeners).length > 0;
    }
    async runAsync() {
      this.plugin = 0;
      for (let w = 0; w < this.plugins.length; w++) {
        let y = this.plugins[w], C = this.runOnRoot(y);
        if (p(C))
          try {
            await C;
          } catch (O) {
            throw this.handleError(O);
          }
      }
      if (this.prepareVisitors(), this.hasListener) {
        let w = this.result.root;
        for (; !w[e]; ) {
          w[e] = !0;
          let y = [g(w)];
          for (; y.length > 0; ) {
            let C = this.visitTick(y);
            if (p(C))
              try {
                await C;
              } catch (O) {
                let I = y[y.length - 1].node;
                throw this.handleError(O, I);
              }
          }
        }
        if (this.listeners.OnceExit)
          for (let [y, C] of this.listeners.OnceExit) {
            this.result.lastPlugin = y;
            try {
              if (w.type === "document") {
                let O = w.nodes.map(
                  (I) => C(I, this.helpers)
                );
                await Promise.all(O);
              } else
                await C(w, this.helpers);
            } catch (O) {
              throw this.handleError(O);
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
            return p(y[0]) ? Promise.all(y) : y;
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
      let w = this.result.opts, y = o;
      w.syntax && (y = w.syntax.stringify), w.stringifier && (y = w.stringifier), y.stringify && (y = y.stringify);
      let O = new s(y, this.result.root, this.result.opts).generate();
      return this.result.css = O[0], this.result.map = O[1], this.result;
    }
    sync() {
      if (this.error) throw this.error;
      if (this.processed) return this.result;
      if (this.processed = !0, this.processing)
        throw this.getAsyncError();
      for (let w of this.plugins) {
        let y = this.runOnRoot(w);
        if (p(y))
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
      return process.env.NODE_ENV !== "production" && ("from" in this.opts || h(
        "Without `from` option PostCSS could generate wrong source map and will not find Browserslist config. Set it to CSS file path or to `undefined` to prevent this warning."
      )), this.async().then(w, y);
    }
    toString() {
      return this.css;
    }
    visitSync(w, y) {
      for (let [C, O] of w) {
        this.result.lastPlugin = C;
        let I;
        try {
          I = O(y, this.helpers);
        } catch (E) {
          throw this.handleError(E, y.proxyOf);
        }
        if (y.type !== "root" && y.type !== "document" && !y.parent)
          return !0;
        if (p(I))
          throw this.getAsyncError();
      }
    }
    visitTick(w) {
      let y = w[w.length - 1], { node: C, visitors: O } = y;
      if (C.type !== "root" && C.type !== "document" && !C.parent) {
        w.pop();
        return;
      }
      if (O.length > 0 && y.visitorIndex < O.length) {
        let [E, k] = O[y.visitorIndex];
        y.visitorIndex += 1, y.visitorIndex === O.length && (y.visitors = [], y.visitorIndex = 0), this.result.lastPlugin = E;
        try {
          return k(C.toProxy(), this.helpers);
        } catch (N) {
          throw this.handleError(N, C);
        }
      }
      if (y.iterator !== 0) {
        let E = y.iterator, k;
        for (; k = C.nodes[C.indexes[E]]; )
          if (C.indexes[E] += 1, !k[e]) {
            k[e] = !0, w.push(g(k));
            return;
          }
        y.iterator = 0, delete C.indexes[E];
      }
      let I = y.events;
      for (; y.eventIndex < I.length; ) {
        let E = I[y.eventIndex];
        if (y.eventIndex += 1, E === n) {
          C.nodes && C.nodes.length && (C[e] = !0, y.iterator = C.getIterator());
          return;
        } else if (this.listeners[E]) {
          y.visitors = this.listeners[E];
          return;
        }
      }
      w.pop();
    }
    walkSync(w) {
      w[e] = !0;
      let y = c(w);
      for (let C of y)
        if (C === n)
          w.nodes && w.each((O) => {
            O[e] || this.walkSync(O);
          });
        else {
          let O = this.listeners[C];
          if (O && this.visitSync(O, w.toProxy()))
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
  }, Ht = S, S.default = S, d.registerLazyResult(S), u.registerLazyResult(S), Ht;
}
var Vt, Ps;
function $o() {
  if (Ps) return Vt;
  Ps = 1;
  let e = Hi(), t = lt(), s = Vi(), o = jr();
  const r = Br();
  class u {
    constructor(m, l, d) {
      l = l.toString(), this.stringified = !1, this._processor = m, this._css = l, this._opts = d, this._map = void 0;
      let i, f = t;
      this.result = new r(this._processor, i, this._opts), this.result.css = l;
      let a = this;
      Object.defineProperty(this.result, "root", {
        get() {
          return a.root;
        }
      });
      let n = new e(f, i, this._opts, l);
      if (n.isMap()) {
        let [p, c] = n.generate();
        p && (this.result.css = p), c && (this.result.map = c);
      } else
        n.clearAnnotation(), this.result.css = n.css;
    }
    async() {
      return this.error ? Promise.reject(this.error) : Promise.resolve(this.result);
    }
    catch(m) {
      return this.async().catch(m);
    }
    finally(m) {
      return this.async().then(m, m);
    }
    sync() {
      if (this.error) throw this.error;
      return this.result;
    }
    then(m, l) {
      return process.env.NODE_ENV !== "production" && ("from" in this._opts || s(
        "Without `from` option PostCSS could generate wrong source map and will not find Browserslist config. Set it to CSS file path or to `undefined` to prevent this warning."
      )), this.async().then(m, l);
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
      let m, l = o;
      try {
        m = l(this._css, this._opts);
      } catch (d) {
        this.error = d;
      }
      if (this.error)
        throw this.error;
      return this._root = m, m;
    }
    get [Symbol.toStringTag]() {
      return "NoWorkResult";
    }
  }
  return Vt = u, u.default = u, Vt;
}
var Gt, Ls;
function Fo() {
  if (Ls) return Gt;
  Ls = 1;
  let e = $o(), t = Yi(), s = zr(), o = ze();
  class r {
    constructor(h = []) {
      this.version = "8.4.38", this.plugins = this.normalize(h);
    }
    normalize(h) {
      let m = [];
      for (let l of h)
        if (l.postcss === !0 ? l = l() : l.postcss && (l = l.postcss), typeof l == "object" && Array.isArray(l.plugins))
          m = m.concat(l.plugins);
        else if (typeof l == "object" && l.postcssPlugin)
          m.push(l);
        else if (typeof l == "function")
          m.push(l);
        else if (typeof l == "object" && (l.parse || l.stringify)) {
          if (process.env.NODE_ENV !== "production")
            throw new Error(
              "PostCSS syntaxes cannot be used as plugins. Instead, please use one of the syntax/parser/stringifier options as outlined in your PostCSS runner documentation."
            );
        } else
          throw new Error(l + " is not a PostCSS plugin");
      return m;
    }
    process(h, m = {}) {
      return !this.plugins.length && !m.parser && !m.stringifier && !m.syntax ? new e(this, h, m) : new t(this, h, m);
    }
    use(h) {
      return this.plugins = this.plugins.concat(this.normalize([h])), this;
    }
  }
  return Gt = r, r.default = r, o.registerProcessor(r), s.registerProcessor(r), Gt;
}
var Jt, _s;
function zo() {
  if (_s) return Jt;
  _s = 1;
  let e = ct(), t = ji(), s = ht(), o = Wr(), r = ft(), u = ze(), h = qr();
  function m(l, d) {
    if (Array.isArray(l)) return l.map((a) => m(a));
    let { inputs: i, ...f } = l;
    if (i) {
      d = [];
      for (let a of i) {
        let n = { ...a, __proto__: r.prototype };
        n.map && (n.map = {
          ...n.map,
          __proto__: t.prototype
        }), d.push(n);
      }
    }
    if (f.nodes && (f.nodes = l.nodes.map((a) => m(a, d))), f.source) {
      let { inputId: a, ...n } = f.source;
      f.source = n, a != null && (f.source.input = d[a]);
    }
    if (f.type === "root")
      return new u(f);
    if (f.type === "decl")
      return new e(f);
    if (f.type === "rule")
      return new h(f);
    if (f.type === "comment")
      return new s(f);
    if (f.type === "atrule")
      return new o(f);
    throw new Error("Unknown node type: " + l.type);
  }
  return Jt = m, m.default = m, Jt;
}
var Yt, Ds;
function Bo() {
  if (Ds) return Yt;
  Ds = 1;
  let e = $r(), t = ct(), s = Yi(), o = xe(), r = Fo(), u = lt(), h = zo(), m = zr(), l = Gi(), d = ht(), i = Wr(), f = Br(), a = ft(), n = jr(), p = Ji(), c = qr(), g = ze(), v = ut();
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
      let E = w(...I);
      return E.postcssPlugin = x, E.postcssVersion = new r().version, E;
    }
    let O;
    return Object.defineProperty(C, "postcss", {
      get() {
        return O || (O = C()), O;
      }
    }), C.process = function(I, E, k) {
      return b([C(k)]).process(I, E);
    }, C;
  }, b.stringify = u, b.parse = n, b.fromJSON = h, b.list = p, b.comment = (S) => new d(S), b.atRule = (S) => new i(S), b.decl = (S) => new t(S), b.rule = (S) => new c(S), b.root = (S) => new g(S), b.document = (S) => new m(S), b.CssSyntaxError = e, b.Declaration = t, b.Container = o, b.Processor = r, b.Document = m, b.Comment = d, b.Warning = l, b.AtRule = i, b.Result = f, b.Input = a, b.Rule = c, b.Root = g, b.Node = v, s.registerPostcss(b), Yt = b, b.default = b, Yt;
}
var Wo = Bo();
const q = /* @__PURE__ */ No(Wo);
q.stringify;
q.fromJSON;
q.plugin;
q.parse;
q.list;
q.document;
q.comment;
q.atRule;
q.rule;
q.decl;
q.root;
q.CssSyntaxError;
q.Declaration;
q.Container;
q.Processor;
q.Document;
q.Comment;
q.Warning;
q.AtRule;
q.Result;
q.Input;
q.Rule;
q.Root;
q.Node;
var qo = Object.defineProperty, jo = (e, t, s) => t in e ? qo(e, t, { enumerable: !0, configurable: !0, writable: !0, value: s }) : e[t] = s, le = (e, t, s) => jo(e, typeof t != "symbol" ? t + "" : t, s);
Date.now().toString();
function Ho(e) {
  return e && e.__esModule && Object.prototype.hasOwnProperty.call(e, "default") ? e.default : e;
}
function Vo(e) {
  if (e.__esModule) return e;
  var t = e.default;
  if (typeof t == "function") {
    var s = function o() {
      return this instanceof o ? Reflect.construct(t, arguments, this.constructor) : t.apply(this, arguments);
    };
    s.prototype = t.prototype;
  } else s = {};
  return Object.defineProperty(s, "__esModule", { value: !0 }), Object.keys(e).forEach(function(o) {
    var r = Object.getOwnPropertyDescriptor(e, o);
    Object.defineProperty(s, o, r.get ? r : {
      enumerable: !0,
      get: function() {
        return e[o];
      }
    });
  }), s;
}
var Ge = { exports: {} }, Ts;
function Go() {
  if (Ts) return Ge.exports;
  Ts = 1;
  var e = String, t = function() {
    return { isColorSupported: !1, reset: e, bold: e, dim: e, italic: e, underline: e, inverse: e, hidden: e, strikethrough: e, black: e, red: e, green: e, yellow: e, blue: e, magenta: e, cyan: e, white: e, gray: e, bgBlack: e, bgRed: e, bgGreen: e, bgYellow: e, bgBlue: e, bgMagenta: e, bgCyan: e, bgWhite: e };
  };
  return Ge.exports = t(), Ge.exports.createColors = t, Ge.exports;
}
const Jo = {}, Yo = /* @__PURE__ */ Object.freeze(/* @__PURE__ */ Object.defineProperty({
  __proto__: null,
  default: Jo
}, Symbol.toStringTag, { value: "Module" })), pe = /* @__PURE__ */ Vo(Yo);
var Xt, Us;
function Hr() {
  if (Us) return Xt;
  Us = 1;
  let e = /* @__PURE__ */ Go(), t = pe;
  class s extends Error {
    constructor(r, u, h, m, l, d) {
      super(r), this.name = "CssSyntaxError", this.reason = r, l && (this.file = l), m && (this.source = m), d && (this.plugin = d), typeof u < "u" && typeof h < "u" && (typeof u == "number" ? (this.line = u, this.column = h) : (this.line = u.line, this.column = u.column, this.endLine = h.line, this.endColumn = h.column)), this.setMessage(), Error.captureStackTrace && Error.captureStackTrace(this, s);
    }
    setMessage() {
      this.message = this.plugin ? this.plugin + ": " : "", this.message += this.file ? this.file : "<css input>", typeof this.line < "u" && (this.message += ":" + this.line + ":" + this.column), this.message += ": " + this.reason;
    }
    showSourceCode(r) {
      if (!this.source) return "";
      let u = this.source;
      r == null && (r = e.isColorSupported), t && r && (u = t(u));
      let h = u.split(/\r?\n/), m = Math.max(this.line - 3, 0), l = Math.min(this.line + 2, h.length), d = String(l).length, i, f;
      if (r) {
        let { bold: a, gray: n, red: p } = e.createColors(!0);
        i = (c) => a(p(c)), f = (c) => n(c);
      } else
        i = f = (a) => a;
      return h.slice(m, l).map((a, n) => {
        let p = m + 1 + n, c = " " + (" " + p).slice(-d) + " | ";
        if (p === this.line) {
          let g = f(c.replace(/\d/g, " ")) + a.slice(0, this.column - 1).replace(/[^\t]/g, " ");
          return i(">") + f(c) + a + `
 ` + g + i("^");
        }
        return " " + f(c) + a;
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
  return Xt = s, s.default = s, Xt;
}
var Je = {}, $s;
function Vr() {
  return $s || ($s = 1, Je.isClean = Symbol("isClean"), Je.my = Symbol("my")), Je;
}
var Kt, Fs;
function Xi() {
  if (Fs) return Kt;
  Fs = 1;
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
  function t(o) {
    return o[0].toUpperCase() + o.slice(1);
  }
  class s {
    constructor(r) {
      this.builder = r;
    }
    atrule(r, u) {
      let h = "@" + r.name, m = r.params ? this.rawValue(r, "params") : "";
      if (typeof r.raws.afterName < "u" ? h += r.raws.afterName : m && (h += " "), r.nodes)
        this.block(r, h + m);
      else {
        let l = (r.raws.between || "") + (u ? ";" : "");
        this.builder(h + m + l, r);
      }
    }
    beforeAfter(r, u) {
      let h;
      r.type === "decl" ? h = this.raw(r, null, "beforeDecl") : r.type === "comment" ? h = this.raw(r, null, "beforeComment") : u === "before" ? h = this.raw(r, null, "beforeRule") : h = this.raw(r, null, "beforeClose");
      let m = r.parent, l = 0;
      for (; m && m.type !== "root"; )
        l += 1, m = m.parent;
      if (h.includes(`
`)) {
        let d = this.raw(r, null, "indent");
        if (d.length)
          for (let i = 0; i < l; i++) h += d;
      }
      return h;
    }
    block(r, u) {
      let h = this.raw(r, "between", "beforeOpen");
      this.builder(u + h + "{", r, "start");
      let m;
      r.nodes && r.nodes.length ? (this.body(r), m = this.raw(r, "after")) : m = this.raw(r, "after", "emptyBody"), m && this.builder(m), this.builder("}", r, "end");
    }
    body(r) {
      let u = r.nodes.length - 1;
      for (; u > 0 && r.nodes[u].type === "comment"; )
        u -= 1;
      let h = this.raw(r, "semicolon");
      for (let m = 0; m < r.nodes.length; m++) {
        let l = r.nodes[m], d = this.raw(l, "before");
        d && this.builder(d), this.stringify(l, u !== m || h);
      }
    }
    comment(r) {
      let u = this.raw(r, "left", "commentLeft"), h = this.raw(r, "right", "commentRight");
      this.builder("/*" + u + r.text + h + "*/", r);
    }
    decl(r, u) {
      let h = this.raw(r, "between", "colon"), m = r.prop + h + this.rawValue(r, "value");
      r.important && (m += r.raws.important || " !important"), u && (m += ";"), this.builder(m, r);
    }
    document(r) {
      this.body(r);
    }
    raw(r, u, h) {
      let m;
      if (h || (h = u), u && (m = r.raws[u], typeof m < "u"))
        return m;
      let l = r.parent;
      if (h === "before" && (!l || l.type === "root" && l.first === r || l && l.type === "document"))
        return "";
      if (!l) return e[h];
      let d = r.root();
      if (d.rawCache || (d.rawCache = {}), typeof d.rawCache[h] < "u")
        return d.rawCache[h];
      if (h === "before" || h === "after")
        return this.beforeAfter(r, h);
      {
        let i = "raw" + t(h);
        this[i] ? m = this[i](d, r) : d.walk((f) => {
          if (m = f.raws[u], typeof m < "u") return !1;
        });
      }
      return typeof m > "u" && (m = e[h]), d.rawCache[h] = m, m;
    }
    rawBeforeClose(r) {
      let u;
      return r.walk((h) => {
        if (h.nodes && h.nodes.length > 0 && typeof h.raws.after < "u")
          return u = h.raws.after, u.includes(`
`) && (u = u.replace(/[^\n]+$/, "")), !1;
      }), u && (u = u.replace(/\S/g, "")), u;
    }
    rawBeforeComment(r, u) {
      let h;
      return r.walkComments((m) => {
        if (typeof m.raws.before < "u")
          return h = m.raws.before, h.includes(`
`) && (h = h.replace(/[^\n]+$/, "")), !1;
      }), typeof h > "u" ? h = this.raw(u, null, "beforeDecl") : h && (h = h.replace(/\S/g, "")), h;
    }
    rawBeforeDecl(r, u) {
      let h;
      return r.walkDecls((m) => {
        if (typeof m.raws.before < "u")
          return h = m.raws.before, h.includes(`
`) && (h = h.replace(/[^\n]+$/, "")), !1;
      }), typeof h > "u" ? h = this.raw(u, null, "beforeRule") : h && (h = h.replace(/\S/g, "")), h;
    }
    rawBeforeOpen(r) {
      let u;
      return r.walk((h) => {
        if (h.type !== "decl" && (u = h.raws.between, typeof u < "u"))
          return !1;
      }), u;
    }
    rawBeforeRule(r) {
      let u;
      return r.walk((h) => {
        if (h.nodes && (h.parent !== r || r.first !== h) && typeof h.raws.before < "u")
          return u = h.raws.before, u.includes(`
`) && (u = u.replace(/[^\n]+$/, "")), !1;
      }), u && (u = u.replace(/\S/g, "")), u;
    }
    rawColon(r) {
      let u;
      return r.walkDecls((h) => {
        if (typeof h.raws.between < "u")
          return u = h.raws.between.replace(/[^\s:]/g, ""), !1;
      }), u;
    }
    rawEmptyBody(r) {
      let u;
      return r.walk((h) => {
        if (h.nodes && h.nodes.length === 0 && (u = h.raws.after, typeof u < "u"))
          return !1;
      }), u;
    }
    rawIndent(r) {
      if (r.raws.indent) return r.raws.indent;
      let u;
      return r.walk((h) => {
        let m = h.parent;
        if (m && m !== r && m.parent && m.parent === r && typeof h.raws.before < "u") {
          let l = h.raws.before.split(`
`);
          return u = l[l.length - 1], u = u.replace(/\S/g, ""), !1;
        }
      }), u;
    }
    rawSemicolon(r) {
      let u;
      return r.walk((h) => {
        if (h.nodes && h.nodes.length && h.last.type === "decl" && (u = h.raws.semicolon, typeof u < "u"))
          return !1;
      }), u;
    }
    rawValue(r, u) {
      let h = r[u], m = r.raws[u];
      return m && m.value === h ? m.raw : h;
    }
    root(r) {
      this.body(r), r.raws.after && this.builder(r.raws.after);
    }
    rule(r) {
      this.block(r, this.rawValue(r, "selector")), r.raws.ownSemicolon && this.builder(r.raws.ownSemicolon, r, "end");
    }
    stringify(r, u) {
      if (!this[r.type])
        throw new Error(
          "Unknown AST node type " + r.type + ". Maybe you need to change PostCSS stringifier."
        );
      this[r.type](r, u);
    }
  }
  return Kt = s, s.default = s, Kt;
}
var Qt, zs;
function pt() {
  if (zs) return Qt;
  zs = 1;
  let e = Xi();
  function t(s, o) {
    new e(o).stringify(s);
  }
  return Qt = t, t.default = t, Qt;
}
var Zt, Bs;
function dt() {
  if (Bs) return Zt;
  Bs = 1;
  let { isClean: e, my: t } = Vr(), s = Hr(), o = Xi(), r = pt();
  function u(m, l) {
    let d = new m.constructor();
    for (let i in m) {
      if (!Object.prototype.hasOwnProperty.call(m, i) || i === "proxyCache") continue;
      let f = m[i], a = typeof f;
      i === "parent" && a === "object" ? l && (d[i] = l) : i === "source" ? d[i] = f : Array.isArray(f) ? d[i] = f.map((n) => u(n, d)) : (a === "object" && f !== null && (f = u(f)), d[i] = f);
    }
    return d;
  }
  class h {
    constructor(l = {}) {
      this.raws = {}, this[e] = !1, this[t] = !0;
      for (let d in l)
        if (d === "nodes") {
          this.nodes = [];
          for (let i of l[d])
            typeof i.clone == "function" ? this.append(i.clone()) : this.append(i);
        } else
          this[d] = l[d];
    }
    addToError(l) {
      if (l.postcssNode = this, l.stack && this.source && /\n\s{4}at /.test(l.stack)) {
        let d = this.source;
        l.stack = l.stack.replace(
          /\n\s{4}at /,
          `$&${d.input.from}:${d.start.line}:${d.start.column}$&`
        );
      }
      return l;
    }
    after(l) {
      return this.parent.insertAfter(this, l), this;
    }
    assign(l = {}) {
      for (let d in l)
        this[d] = l[d];
      return this;
    }
    before(l) {
      return this.parent.insertBefore(this, l), this;
    }
    cleanRaws(l) {
      delete this.raws.before, delete this.raws.after, l || delete this.raws.between;
    }
    clone(l = {}) {
      let d = u(this);
      for (let i in l)
        d[i] = l[i];
      return d;
    }
    cloneAfter(l = {}) {
      let d = this.clone(l);
      return this.parent.insertAfter(this, d), d;
    }
    cloneBefore(l = {}) {
      let d = this.clone(l);
      return this.parent.insertBefore(this, d), d;
    }
    error(l, d = {}) {
      if (this.source) {
        let { end: i, start: f } = this.rangeBy(d);
        return this.source.input.error(
          l,
          { column: f.column, line: f.line },
          { column: i.column, line: i.line },
          d
        );
      }
      return new s(l);
    }
    getProxyProcessor() {
      return {
        get(l, d) {
          return d === "proxyOf" ? l : d === "root" ? () => l.root().toProxy() : l[d];
        },
        set(l, d, i) {
          return l[d] === i || (l[d] = i, (d === "prop" || d === "value" || d === "name" || d === "params" || d === "important" || /* c8 ignore next */
          d === "text") && l.markDirty()), !0;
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
    positionBy(l, d) {
      let i = this.source.start;
      if (l.index)
        i = this.positionInside(l.index, d);
      else if (l.word) {
        d = this.toString();
        let f = d.indexOf(l.word);
        f !== -1 && (i = this.positionInside(f, d));
      }
      return i;
    }
    positionInside(l, d) {
      let i = d || this.toString(), f = this.source.start.column, a = this.source.start.line;
      for (let n = 0; n < l; n++)
        i[n] === `
` ? (f = 1, a += 1) : f += 1;
      return { column: f, line: a };
    }
    prev() {
      if (!this.parent) return;
      let l = this.parent.index(this);
      return this.parent.nodes[l - 1];
    }
    rangeBy(l) {
      let d = {
        column: this.source.start.column,
        line: this.source.start.line
      }, i = this.source.end ? {
        column: this.source.end.column + 1,
        line: this.source.end.line
      } : {
        column: d.column + 1,
        line: d.line
      };
      if (l.word) {
        let f = this.toString(), a = f.indexOf(l.word);
        a !== -1 && (d = this.positionInside(a, f), i = this.positionInside(a + l.word.length, f));
      } else
        l.start ? d = {
          column: l.start.column,
          line: l.start.line
        } : l.index && (d = this.positionInside(l.index)), l.end ? i = {
          column: l.end.column,
          line: l.end.line
        } : typeof l.endIndex == "number" ? i = this.positionInside(l.endIndex) : l.index && (i = this.positionInside(l.index + 1));
      return (i.line < d.line || i.line === d.line && i.column <= d.column) && (i = { column: d.column + 1, line: d.line }), { end: i, start: d };
    }
    raw(l, d) {
      return new o().raw(this, l, d);
    }
    remove() {
      return this.parent && this.parent.removeChild(this), this.parent = void 0, this;
    }
    replaceWith(...l) {
      if (this.parent) {
        let d = this, i = !1;
        for (let f of l)
          f === this ? i = !0 : i ? (this.parent.insertAfter(d, f), d = f) : this.parent.insertBefore(d, f);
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
    toJSON(l, d) {
      let i = {}, f = d == null;
      d = d || /* @__PURE__ */ new Map();
      let a = 0;
      for (let n in this) {
        if (!Object.prototype.hasOwnProperty.call(this, n) || n === "parent" || n === "proxyCache") continue;
        let p = this[n];
        if (Array.isArray(p))
          i[n] = p.map((c) => typeof c == "object" && c.toJSON ? c.toJSON(null, d) : c);
        else if (typeof p == "object" && p.toJSON)
          i[n] = p.toJSON(null, d);
        else if (n === "source") {
          let c = d.get(p.input);
          c == null && (c = a, d.set(p.input, a), a++), i[n] = {
            end: p.end,
            inputId: c,
            start: p.start
          };
        } else
          i[n] = p;
      }
      return f && (i.inputs = [...d.keys()].map((n) => n.toJSON())), i;
    }
    toProxy() {
      return this.proxyCache || (this.proxyCache = new Proxy(this, this.getProxyProcessor())), this.proxyCache;
    }
    toString(l = r) {
      l.stringify && (l = l.stringify);
      let d = "";
      return l(this, (i) => {
        d += i;
      }), d;
    }
    warn(l, d, i) {
      let f = { node: this };
      for (let a in i) f[a] = i[a];
      return l.warn(d, f);
    }
    get proxyOf() {
      return this;
    }
  }
  return Zt = h, h.default = h, Zt;
}
var er, Ws;
function mt() {
  if (Ws) return er;
  Ws = 1;
  let e = dt();
  class t extends e {
    constructor(o) {
      o && typeof o.value < "u" && typeof o.value != "string" && (o = { ...o, value: String(o.value) }), super(o), this.type = "decl";
    }
    get variable() {
      return this.prop.startsWith("--") || this.prop[0] === "$";
    }
  }
  return er = t, t.default = t, er;
}
var tr, qs;
function Xo() {
  if (qs) return tr;
  qs = 1;
  let e = "useandom-26T198340PX75pxJACKVERYMINDBUSHWOLF_GQZbfghjklqvwyzrict";
  return tr = { nanoid: (o = 21) => {
    let r = "", u = o;
    for (; u--; )
      r += e[Math.random() * 64 | 0];
    return r;
  }, customAlphabet: (o, r = 21) => (u = r) => {
    let h = "", m = u;
    for (; m--; )
      h += o[Math.random() * o.length | 0];
    return h;
  } }, tr;
}
var rr, js;
function Ki() {
  if (js) return rr;
  js = 1;
  let { SourceMapConsumer: e, SourceMapGenerator: t } = pe, { existsSync: s, readFileSync: o } = pe, { dirname: r, join: u } = pe;
  function h(l) {
    return Buffer ? Buffer.from(l, "base64").toString() : window.atob(l);
  }
  class m {
    constructor(d, i) {
      if (i.map === !1) return;
      this.loadAnnotation(d), this.inline = this.startWith(this.annotation, "data:");
      let f = i.map ? i.map.prev : void 0, a = this.loadMap(i.from, f);
      !this.mapFile && i.from && (this.mapFile = i.from), this.mapFile && (this.root = r(this.mapFile)), a && (this.text = a);
    }
    consumer() {
      return this.consumerCache || (this.consumerCache = new e(this.text)), this.consumerCache;
    }
    decodeInline(d) {
      let i = /^data:application\/json;charset=utf-?8;base64,/, f = /^data:application\/json;base64,/, a = /^data:application\/json;charset=utf-?8,/, n = /^data:application\/json,/;
      if (a.test(d) || n.test(d))
        return decodeURIComponent(d.substr(RegExp.lastMatch.length));
      if (i.test(d) || f.test(d))
        return h(d.substr(RegExp.lastMatch.length));
      let p = d.match(/data:application\/json;([^,]+),/)[1];
      throw new Error("Unsupported source map encoding " + p);
    }
    getAnnotationURL(d) {
      return d.replace(/^\/\*\s*# sourceMappingURL=/, "").trim();
    }
    isMap(d) {
      return typeof d != "object" ? !1 : typeof d.mappings == "string" || typeof d._mappings == "string" || Array.isArray(d.sections);
    }
    loadAnnotation(d) {
      let i = d.match(/\/\*\s*# sourceMappingURL=/gm);
      if (!i) return;
      let f = d.lastIndexOf(i.pop()), a = d.indexOf("*/", f);
      f > -1 && a > -1 && (this.annotation = this.getAnnotationURL(d.substring(f, a)));
    }
    loadFile(d) {
      if (this.root = r(d), s(d))
        return this.mapFile = d, o(d, "utf-8").toString().trim();
    }
    loadMap(d, i) {
      if (i === !1) return !1;
      if (i) {
        if (typeof i == "string")
          return i;
        if (typeof i == "function") {
          let f = i(d);
          if (f) {
            let a = this.loadFile(f);
            if (!a)
              throw new Error(
                "Unable to load previous source map: " + f.toString()
              );
            return a;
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
          let f = this.annotation;
          return d && (f = u(r(d), f)), this.loadFile(f);
        }
      }
    }
    startWith(d, i) {
      return d ? d.substr(0, i.length) === i : !1;
    }
    withContent() {
      return !!(this.consumer().sourcesContent && this.consumer().sourcesContent.length > 0);
    }
  }
  return rr = m, m.default = m, rr;
}
var sr, Hs;
function gt() {
  if (Hs) return sr;
  Hs = 1;
  let { SourceMapConsumer: e, SourceMapGenerator: t } = pe, { fileURLToPath: s, pathToFileURL: o } = pe, { isAbsolute: r, resolve: u } = pe, { nanoid: h } = /* @__PURE__ */ Xo(), m = pe, l = Hr(), d = Ki(), i = Symbol("fromOffsetCache"), f = !!(e && t), a = !!(u && r);
  class n {
    constructor(c, g = {}) {
      if (c === null || typeof c > "u" || typeof c == "object" && !c.toString)
        throw new Error(`PostCSS received ${c} instead of CSS string`);
      if (this.css = c.toString(), this.css[0] === "\uFEFF" || this.css[0] === "￾" ? (this.hasBOM = !0, this.css = this.css.slice(1)) : this.hasBOM = !1, g.from && (!a || /^\w+:\/\//.test(g.from) || r(g.from) ? this.file = g.from : this.file = u(g.from)), a && f) {
        let v = new d(this.css, g);
        if (v.text) {
          this.map = v;
          let b = v.consumer().file;
          !this.file && b && (this.file = this.mapResolve(b));
        }
      }
      this.file || (this.id = "<input css " + h(6) + ">"), this.map && (this.map.file = this.from);
    }
    error(c, g, v, b = {}) {
      let S, x, w;
      if (g && typeof g == "object") {
        let C = g, O = v;
        if (typeof C.offset == "number") {
          let I = this.fromOffset(C.offset);
          g = I.line, v = I.col;
        } else
          g = C.line, v = C.column;
        if (typeof O.offset == "number") {
          let I = this.fromOffset(O.offset);
          x = I.line, w = I.col;
        } else
          x = O.line, w = O.column;
      } else if (!v) {
        let C = this.fromOffset(g);
        g = C.line, v = C.col;
      }
      let y = this.origin(g, v, x, w);
      return y ? S = new l(
        c,
        y.endLine === void 0 ? y.line : { column: y.column, line: y.line },
        y.endLine === void 0 ? y.column : { column: y.endColumn, line: y.endLine },
        y.source,
        y.file,
        b.plugin
      ) : S = new l(
        c,
        x === void 0 ? g : { column: v, line: g },
        x === void 0 ? v : { column: w, line: x },
        this.css,
        this.file,
        b.plugin
      ), S.input = { column: v, endColumn: w, endLine: x, line: g, source: this.css }, this.file && (o && (S.input.url = o(this.file).toString()), S.input.file = this.file), S;
    }
    fromOffset(c) {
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
      if (c >= g)
        b = v.length - 1;
      else {
        let S = v.length - 2, x;
        for (; b < S; )
          if (x = b + (S - b >> 1), c < v[x])
            S = x - 1;
          else if (c >= v[x + 1])
            b = x + 1;
          else {
            b = x;
            break;
          }
      }
      return {
        col: c - v[b] + 1,
        line: b + 1
      };
    }
    mapResolve(c) {
      return /^\w+:\/\//.test(c) ? c : u(this.map.consumer().sourceRoot || this.map.root || ".", c);
    }
    origin(c, g, v, b) {
      if (!this.map) return !1;
      let S = this.map.consumer(), x = S.originalPositionFor({ column: g, line: c });
      if (!x.source) return !1;
      let w;
      typeof v == "number" && (w = S.originalPositionFor({ column: b, line: v }));
      let y;
      r(x.source) ? y = o(x.source) : y = new URL(
        x.source,
        this.map.consumer().sourceRoot || o(this.map.mapFile)
      );
      let C = {
        column: x.column,
        endColumn: w && w.column,
        endLine: w && w.line,
        line: x.line,
        url: y.toString()
      };
      if (y.protocol === "file:")
        if (s)
          C.file = s(y);
        else
          throw new Error("file: protocol is not available in this PostCSS build");
      let O = S.sourceContentFor(x.source);
      return O && (C.source = O), C;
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
  return sr = n, n.default = n, m && m.registerInput && m.registerInput(n), sr;
}
var ir, Vs;
function Qi() {
  if (Vs) return ir;
  Vs = 1;
  let { SourceMapConsumer: e, SourceMapGenerator: t } = pe, { dirname: s, relative: o, resolve: r, sep: u } = pe, { pathToFileURL: h } = pe, m = gt(), l = !!(e && t), d = !!(s && r && o && u);
  class i {
    constructor(a, n, p, c) {
      this.stringify = a, this.mapOpts = p.map || {}, this.root = n, this.opts = p, this.css = c, this.originalCSS = c, this.usesFileUrls = !this.mapOpts.from && this.mapOpts.absolute, this.memoizedFileURLs = /* @__PURE__ */ new Map(), this.memoizedPaths = /* @__PURE__ */ new Map(), this.memoizedURLs = /* @__PURE__ */ new Map();
    }
    addAnnotation() {
      let a;
      this.isInline() ? a = "data:application/json;base64," + this.toBase64(this.map.toString()) : typeof this.mapOpts.annotation == "string" ? a = this.mapOpts.annotation : typeof this.mapOpts.annotation == "function" ? a = this.mapOpts.annotation(this.opts.to, this.root) : a = this.outputFile() + ".map";
      let n = `
`;
      this.css.includes(`\r
`) && (n = `\r
`), this.css += n + "/*# sourceMappingURL=" + a + " */";
    }
    applyPrevMaps() {
      for (let a of this.previous()) {
        let n = this.toUrl(this.path(a.file)), p = a.root || s(a.file), c;
        this.mapOpts.sourcesContent === !1 ? (c = new e(a.text), c.sourcesContent && (c.sourcesContent = null)) : c = a.consumer(), this.map.applySourceMap(c, n, this.toUrl(this.path(p)));
      }
    }
    clearAnnotation() {
      if (this.mapOpts.annotation !== !1)
        if (this.root) {
          let a;
          for (let n = this.root.nodes.length - 1; n >= 0; n--)
            a = this.root.nodes[n], a.type === "comment" && a.text.indexOf("# sourceMappingURL=") === 0 && this.root.removeChild(n);
        } else this.css && (this.css = this.css.replace(/\n*?\/\*#[\S\s]*?\*\/$/gm, ""));
    }
    generate() {
      if (this.clearAnnotation(), d && l && this.isMap())
        return this.generateMap();
      {
        let a = "";
        return this.stringify(this.root, (n) => {
          a += n;
        }), [a];
      }
    }
    generateMap() {
      if (this.root)
        this.generateString();
      else if (this.previous().length === 1) {
        let a = this.previous()[0].consumer();
        a.file = this.outputFile(), this.map = t.fromSourceMap(a, {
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
      let a = 1, n = 1, p = "<no source>", c = {
        generated: { column: 0, line: 0 },
        original: { column: 0, line: 0 },
        source: ""
      }, g, v;
      this.stringify(this.root, (b, S, x) => {
        if (this.css += b, S && x !== "end" && (c.generated.line = a, c.generated.column = n - 1, S.source && S.source.start ? (c.source = this.sourcePath(S), c.original.line = S.source.start.line, c.original.column = S.source.start.column - 1, this.map.addMapping(c)) : (c.source = p, c.original.line = 1, c.original.column = 0, this.map.addMapping(c))), g = b.match(/\n/g), g ? (a += g.length, v = b.lastIndexOf(`
`), n = b.length - v) : n += b.length, S && x !== "start") {
          let w = S.parent || { raws: {} };
          (!(S.type === "decl" || S.type === "atrule" && !S.nodes) || S !== w.last || w.raws.semicolon) && (S.source && S.source.end ? (c.source = this.sourcePath(S), c.original.line = S.source.end.line, c.original.column = S.source.end.column - 1, c.generated.line = a, c.generated.column = n - 2, this.map.addMapping(c)) : (c.source = p, c.original.line = 1, c.original.column = 0, c.generated.line = a, c.generated.column = n - 1, this.map.addMapping(c)));
        }
      });
    }
    isAnnotation() {
      return this.isInline() ? !0 : typeof this.mapOpts.annotation < "u" ? this.mapOpts.annotation : this.previous().length ? this.previous().some((a) => a.annotation) : !0;
    }
    isInline() {
      if (typeof this.mapOpts.inline < "u")
        return this.mapOpts.inline;
      let a = this.mapOpts.annotation;
      return typeof a < "u" && a !== !0 ? !1 : this.previous().length ? this.previous().some((n) => n.inline) : !0;
    }
    isMap() {
      return typeof this.opts.map < "u" ? !!this.opts.map : this.previous().length > 0;
    }
    isSourcesContent() {
      return typeof this.mapOpts.sourcesContent < "u" ? this.mapOpts.sourcesContent : this.previous().length ? this.previous().some((a) => a.withContent()) : !0;
    }
    outputFile() {
      return this.opts.to ? this.path(this.opts.to) : this.opts.from ? this.path(this.opts.from) : "to.css";
    }
    path(a) {
      if (this.mapOpts.absolute || a.charCodeAt(0) === 60 || /^\w+:\/\//.test(a)) return a;
      let n = this.memoizedPaths.get(a);
      if (n) return n;
      let p = this.opts.to ? s(this.opts.to) : ".";
      typeof this.mapOpts.annotation == "string" && (p = s(r(p, this.mapOpts.annotation)));
      let c = o(p, a);
      return this.memoizedPaths.set(a, c), c;
    }
    previous() {
      if (!this.previousMaps)
        if (this.previousMaps = [], this.root)
          this.root.walk((a) => {
            if (a.source && a.source.input.map) {
              let n = a.source.input.map;
              this.previousMaps.includes(n) || this.previousMaps.push(n);
            }
          });
        else {
          let a = new m(this.originalCSS, this.opts);
          a.map && this.previousMaps.push(a.map);
        }
      return this.previousMaps;
    }
    setSourcesContent() {
      let a = {};
      if (this.root)
        this.root.walk((n) => {
          if (n.source) {
            let p = n.source.input.from;
            if (p && !a[p]) {
              a[p] = !0;
              let c = this.usesFileUrls ? this.toFileUrl(p) : this.toUrl(this.path(p));
              this.map.setSourceContent(c, n.source.input.css);
            }
          }
        });
      else if (this.css) {
        let n = this.opts.from ? this.toUrl(this.path(this.opts.from)) : "<no source>";
        this.map.setSourceContent(n, this.css);
      }
    }
    sourcePath(a) {
      return this.mapOpts.from ? this.toUrl(this.mapOpts.from) : this.usesFileUrls ? this.toFileUrl(a.source.input.from) : this.toUrl(this.path(a.source.input.from));
    }
    toBase64(a) {
      return Buffer ? Buffer.from(a).toString("base64") : window.btoa(unescape(encodeURIComponent(a)));
    }
    toFileUrl(a) {
      let n = this.memoizedFileURLs.get(a);
      if (n) return n;
      if (h) {
        let p = h(a).toString();
        return this.memoizedFileURLs.set(a, p), p;
      } else
        throw new Error(
          "`map.absolute` option is not available in this PostCSS build"
        );
    }
    toUrl(a) {
      let n = this.memoizedURLs.get(a);
      if (n) return n;
      u === "\\" && (a = a.replace(/\\/g, "/"));
      let p = encodeURI(a).replace(/[#?]/g, encodeURIComponent);
      return this.memoizedURLs.set(a, p), p;
    }
  }
  return ir = i, ir;
}
var nr, Gs;
function yt() {
  if (Gs) return nr;
  Gs = 1;
  let e = dt();
  class t extends e {
    constructor(o) {
      super(o), this.type = "comment";
    }
  }
  return nr = t, t.default = t, nr;
}
var or, Js;
function Re() {
  if (Js) return or;
  Js = 1;
  let { isClean: e, my: t } = Vr(), s = mt(), o = yt(), r = dt(), u, h, m, l;
  function d(a) {
    return a.map((n) => (n.nodes && (n.nodes = d(n.nodes)), delete n.source, n));
  }
  function i(a) {
    if (a[e] = !1, a.proxyOf.nodes)
      for (let n of a.proxyOf.nodes)
        i(n);
  }
  class f extends r {
    append(...n) {
      for (let p of n) {
        let c = this.normalize(p, this.last);
        for (let g of c) this.proxyOf.nodes.push(g);
      }
      return this.markDirty(), this;
    }
    cleanRaws(n) {
      if (super.cleanRaws(n), this.nodes)
        for (let p of this.nodes) p.cleanRaws(n);
    }
    each(n) {
      if (!this.proxyOf.nodes) return;
      let p = this.getIterator(), c, g;
      for (; this.indexes[p] < this.proxyOf.nodes.length && (c = this.indexes[p], g = n(this.proxyOf.nodes[c], c), g !== !1); )
        this.indexes[p] += 1;
      return delete this.indexes[p], g;
    }
    every(n) {
      return this.nodes.every(n);
    }
    getIterator() {
      this.lastEach || (this.lastEach = 0), this.indexes || (this.indexes = {}), this.lastEach += 1;
      let n = this.lastEach;
      return this.indexes[n] = 0, n;
    }
    getProxyProcessor() {
      return {
        get(n, p) {
          return p === "proxyOf" ? n : n[p] ? p === "each" || typeof p == "string" && p.startsWith("walk") ? (...c) => n[p](
            ...c.map((g) => typeof g == "function" ? (v, b) => g(v.toProxy(), b) : g)
          ) : p === "every" || p === "some" ? (c) => n[p](
            (g, ...v) => c(g.toProxy(), ...v)
          ) : p === "root" ? () => n.root().toProxy() : p === "nodes" ? n.nodes.map((c) => c.toProxy()) : p === "first" || p === "last" ? n[p].toProxy() : n[p] : n[p];
        },
        set(n, p, c) {
          return n[p] === c || (n[p] = c, (p === "name" || p === "params" || p === "selector") && n.markDirty()), !0;
        }
      };
    }
    index(n) {
      return typeof n == "number" ? n : (n.proxyOf && (n = n.proxyOf), this.proxyOf.nodes.indexOf(n));
    }
    insertAfter(n, p) {
      let c = this.index(n), g = this.normalize(p, this.proxyOf.nodes[c]).reverse();
      c = this.index(n);
      for (let b of g) this.proxyOf.nodes.splice(c + 1, 0, b);
      let v;
      for (let b in this.indexes)
        v = this.indexes[b], c < v && (this.indexes[b] = v + g.length);
      return this.markDirty(), this;
    }
    insertBefore(n, p) {
      let c = this.index(n), g = c === 0 ? "prepend" : !1, v = this.normalize(p, this.proxyOf.nodes[c], g).reverse();
      c = this.index(n);
      for (let S of v) this.proxyOf.nodes.splice(c, 0, S);
      let b;
      for (let S in this.indexes)
        b = this.indexes[S], c <= b && (this.indexes[S] = b + v.length);
      return this.markDirty(), this;
    }
    normalize(n, p) {
      if (typeof n == "string")
        n = d(u(n).nodes);
      else if (typeof n > "u")
        n = [];
      else if (Array.isArray(n)) {
        n = n.slice(0);
        for (let g of n)
          g.parent && g.parent.removeChild(g, "ignore");
      } else if (n.type === "root" && this.type !== "document") {
        n = n.nodes.slice(0);
        for (let g of n)
          g.parent && g.parent.removeChild(g, "ignore");
      } else if (n.type)
        n = [n];
      else if (n.prop) {
        if (typeof n.value > "u")
          throw new Error("Value field is missed in node creation");
        typeof n.value != "string" && (n.value = String(n.value)), n = [new s(n)];
      } else if (n.selector)
        n = [new h(n)];
      else if (n.name)
        n = [new m(n)];
      else if (n.text)
        n = [new o(n)];
      else
        throw new Error("Unknown node type in node creation");
      return n.map((g) => (g[t] || f.rebuild(g), g = g.proxyOf, g.parent && g.parent.removeChild(g), g[e] && i(g), typeof g.raws.before > "u" && p && typeof p.raws.before < "u" && (g.raws.before = p.raws.before.replace(/\S/g, "")), g.parent = this.proxyOf, g));
    }
    prepend(...n) {
      n = n.reverse();
      for (let p of n) {
        let c = this.normalize(p, this.first, "prepend").reverse();
        for (let g of c) this.proxyOf.nodes.unshift(g);
        for (let g in this.indexes)
          this.indexes[g] = this.indexes[g] + c.length;
      }
      return this.markDirty(), this;
    }
    push(n) {
      return n.parent = this, this.proxyOf.nodes.push(n), this;
    }
    removeAll() {
      for (let n of this.proxyOf.nodes) n.parent = void 0;
      return this.proxyOf.nodes = [], this.markDirty(), this;
    }
    removeChild(n) {
      n = this.index(n), this.proxyOf.nodes[n].parent = void 0, this.proxyOf.nodes.splice(n, 1);
      let p;
      for (let c in this.indexes)
        p = this.indexes[c], p >= n && (this.indexes[c] = p - 1);
      return this.markDirty(), this;
    }
    replaceValues(n, p, c) {
      return c || (c = p, p = {}), this.walkDecls((g) => {
        p.props && !p.props.includes(g.prop) || p.fast && !g.value.includes(p.fast) || (g.value = g.value.replace(n, c));
      }), this.markDirty(), this;
    }
    some(n) {
      return this.nodes.some(n);
    }
    walk(n) {
      return this.each((p, c) => {
        let g;
        try {
          g = n(p, c);
        } catch (v) {
          throw p.addToError(v);
        }
        return g !== !1 && p.walk && (g = p.walk(n)), g;
      });
    }
    walkAtRules(n, p) {
      return p ? n instanceof RegExp ? this.walk((c, g) => {
        if (c.type === "atrule" && n.test(c.name))
          return p(c, g);
      }) : this.walk((c, g) => {
        if (c.type === "atrule" && c.name === n)
          return p(c, g);
      }) : (p = n, this.walk((c, g) => {
        if (c.type === "atrule")
          return p(c, g);
      }));
    }
    walkComments(n) {
      return this.walk((p, c) => {
        if (p.type === "comment")
          return n(p, c);
      });
    }
    walkDecls(n, p) {
      return p ? n instanceof RegExp ? this.walk((c, g) => {
        if (c.type === "decl" && n.test(c.prop))
          return p(c, g);
      }) : this.walk((c, g) => {
        if (c.type === "decl" && c.prop === n)
          return p(c, g);
      }) : (p = n, this.walk((c, g) => {
        if (c.type === "decl")
          return p(c, g);
      }));
    }
    walkRules(n, p) {
      return p ? n instanceof RegExp ? this.walk((c, g) => {
        if (c.type === "rule" && n.test(c.selector))
          return p(c, g);
      }) : this.walk((c, g) => {
        if (c.type === "rule" && c.selector === n)
          return p(c, g);
      }) : (p = n, this.walk((c, g) => {
        if (c.type === "rule")
          return p(c, g);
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
  return f.registerParse = (a) => {
    u = a;
  }, f.registerRule = (a) => {
    h = a;
  }, f.registerAtRule = (a) => {
    m = a;
  }, f.registerRoot = (a) => {
    l = a;
  }, or = f, f.default = f, f.rebuild = (a) => {
    a.type === "atrule" ? Object.setPrototypeOf(a, m.prototype) : a.type === "rule" ? Object.setPrototypeOf(a, h.prototype) : a.type === "decl" ? Object.setPrototypeOf(a, s.prototype) : a.type === "comment" ? Object.setPrototypeOf(a, o.prototype) : a.type === "root" && Object.setPrototypeOf(a, l.prototype), a[t] = !0, a.nodes && a.nodes.forEach((n) => {
      f.rebuild(n);
    });
  }, or;
}
var ar, Ys;
function Gr() {
  if (Ys) return ar;
  Ys = 1;
  let e = Re(), t, s;
  class o extends e {
    constructor(u) {
      super({ type: "document", ...u }), this.nodes || (this.nodes = []);
    }
    toResult(u = {}) {
      return new t(new s(), this, u).stringify();
    }
  }
  return o.registerLazyResult = (r) => {
    t = r;
  }, o.registerProcessor = (r) => {
    s = r;
  }, ar = o, o.default = o, ar;
}
var lr, Xs;
function Zi() {
  if (Xs) return lr;
  Xs = 1;
  let e = {};
  return lr = function(s) {
    e[s] || (e[s] = !0, typeof console < "u" && console.warn && console.warn(s));
  }, lr;
}
var ur, Ks;
function en() {
  if (Ks) return ur;
  Ks = 1;
  class e {
    constructor(s, o = {}) {
      if (this.type = "warning", this.text = s, o.node && o.node.source) {
        let r = o.node.rangeBy(o);
        this.line = r.start.line, this.column = r.start.column, this.endLine = r.end.line, this.endColumn = r.end.column;
      }
      for (let r in o) this[r] = o[r];
    }
    toString() {
      return this.node ? this.node.error(this.text, {
        index: this.index,
        plugin: this.plugin,
        word: this.word
      }).message : this.plugin ? this.plugin + ": " + this.text : this.text;
    }
  }
  return ur = e, e.default = e, ur;
}
var cr, Qs;
function Jr() {
  if (Qs) return cr;
  Qs = 1;
  let e = en();
  class t {
    constructor(o, r, u) {
      this.processor = o, this.messages = [], this.root = r, this.opts = u, this.css = void 0, this.map = void 0;
    }
    toString() {
      return this.css;
    }
    warn(o, r = {}) {
      r.plugin || this.lastPlugin && this.lastPlugin.postcssPlugin && (r.plugin = this.lastPlugin.postcssPlugin);
      let u = new e(o, r);
      return this.messages.push(u), u;
    }
    warnings() {
      return this.messages.filter((o) => o.type === "warning");
    }
    get content() {
      return this.css;
    }
  }
  return cr = t, t.default = t, cr;
}
var fr, Zs;
function Ko() {
  if (Zs) return fr;
  Zs = 1;
  const e = 39, t = 34, s = 92, o = 47, r = 10, u = 32, h = 12, m = 9, l = 13, d = 91, i = 93, f = 40, a = 41, n = 123, p = 125, c = 59, g = 42, v = 58, b = 64, S = /[\t\n\f\r "#'()/;[\\\]{}]/g, x = /[\t\n\f\r !"#'():;@[\\\]{}]|\/(?=\*)/g, w = /.[\r\n"'(/\\]/, y = /[\da-f]/i;
  return fr = function(O, I = {}) {
    let E = O.css.valueOf(), k = I.ignoreErrors, N, R, ue, se, $, U, G, K, J, F, ye = E.length, M = 0, de = [], ae = [];
    function Le() {
      return M;
    }
    function Z(P) {
      throw O.error("Unclosed " + P, M);
    }
    function ce() {
      return ae.length === 0 && M >= ye;
    }
    function ve(P) {
      if (ae.length) return ae.pop();
      if (M >= ye) return;
      let Y = P ? P.ignoreUnclosed : !1;
      switch (N = E.charCodeAt(M), N) {
        case r:
        case u:
        case m:
        case l:
        case h: {
          R = M;
          do
            R += 1, N = E.charCodeAt(R);
          while (N === u || N === r || N === m || N === l || N === h);
          F = ["space", E.slice(M, R)], M = R - 1;
          break;
        }
        case d:
        case i:
        case n:
        case p:
        case v:
        case c:
        case a: {
          let z = String.fromCharCode(N);
          F = [z, z, M];
          break;
        }
        case f: {
          if (K = de.length ? de.pop()[1] : "", J = E.charCodeAt(M + 1), K === "url" && J !== e && J !== t && J !== u && J !== r && J !== m && J !== h && J !== l) {
            R = M;
            do {
              if (U = !1, R = E.indexOf(")", R + 1), R === -1)
                if (k || Y) {
                  R = M;
                  break;
                } else
                  Z("bracket");
              for (G = R; E.charCodeAt(G - 1) === s; )
                G -= 1, U = !U;
            } while (U);
            F = ["brackets", E.slice(M, R + 1), M, R], M = R;
          } else
            R = E.indexOf(")", M + 1), se = E.slice(M, R + 1), R === -1 || w.test(se) ? F = ["(", "(", M] : (F = ["brackets", se, M, R], M = R);
          break;
        }
        case e:
        case t: {
          ue = N === e ? "'" : '"', R = M;
          do {
            if (U = !1, R = E.indexOf(ue, R + 1), R === -1)
              if (k || Y) {
                R = M + 1;
                break;
              } else
                Z("string");
            for (G = R; E.charCodeAt(G - 1) === s; )
              G -= 1, U = !U;
          } while (U);
          F = ["string", E.slice(M, R + 1), M, R], M = R;
          break;
        }
        case b: {
          S.lastIndex = M + 1, S.test(E), S.lastIndex === 0 ? R = E.length - 1 : R = S.lastIndex - 2, F = ["at-word", E.slice(M, R + 1), M, R], M = R;
          break;
        }
        case s: {
          for (R = M, $ = !0; E.charCodeAt(R + 1) === s; )
            R += 1, $ = !$;
          if (N = E.charCodeAt(R + 1), $ && N !== o && N !== u && N !== r && N !== m && N !== l && N !== h && (R += 1, y.test(E.charAt(R)))) {
            for (; y.test(E.charAt(R + 1)); )
              R += 1;
            E.charCodeAt(R + 1) === u && (R += 1);
          }
          F = ["word", E.slice(M, R + 1), M, R], M = R;
          break;
        }
        default: {
          N === o && E.charCodeAt(M + 1) === g ? (R = E.indexOf("*/", M + 2) + 1, R === 0 && (k || Y ? R = E.length : Z("comment")), F = ["comment", E.slice(M, R + 1), M, R], M = R) : (x.lastIndex = M + 1, x.test(E), x.lastIndex === 0 ? R = E.length - 1 : R = x.lastIndex - 2, F = ["word", E.slice(M, R + 1), M, R], de.push(F), M = R);
          break;
        }
      }
      return M++, F;
    }
    function we(P) {
      ae.push(P);
    }
    return {
      back: we,
      endOfFile: ce,
      nextToken: ve,
      position: Le
    };
  }, fr;
}
var hr, ei;
function Yr() {
  if (ei) return hr;
  ei = 1;
  let e = Re();
  class t extends e {
    constructor(o) {
      super(o), this.type = "atrule";
    }
    append(...o) {
      return this.proxyOf.nodes || (this.nodes = []), super.append(...o);
    }
    prepend(...o) {
      return this.proxyOf.nodes || (this.nodes = []), super.prepend(...o);
    }
  }
  return hr = t, t.default = t, e.registerAtRule(t), hr;
}
var pr, ti;
function Be() {
  if (ti) return pr;
  ti = 1;
  let e = Re(), t, s;
  class o extends e {
    constructor(u) {
      super(u), this.type = "root", this.nodes || (this.nodes = []);
    }
    normalize(u, h, m) {
      let l = super.normalize(u);
      if (h) {
        if (m === "prepend")
          this.nodes.length > 1 ? h.raws.before = this.nodes[1].raws.before : delete h.raws.before;
        else if (this.first !== h)
          for (let d of l)
            d.raws.before = h.raws.before;
      }
      return l;
    }
    removeChild(u, h) {
      let m = this.index(u);
      return !h && m === 0 && this.nodes.length > 1 && (this.nodes[1].raws.before = this.nodes[m].raws.before), super.removeChild(u);
    }
    toResult(u = {}) {
      return new t(new s(), this, u).stringify();
    }
  }
  return o.registerLazyResult = (r) => {
    t = r;
  }, o.registerProcessor = (r) => {
    s = r;
  }, pr = o, o.default = o, e.registerRoot(o), pr;
}
var dr, ri;
function tn() {
  if (ri) return dr;
  ri = 1;
  let e = {
    comma(t) {
      return e.split(t, [","], !0);
    },
    space(t) {
      let s = [" ", `
`, "	"];
      return e.split(t, s);
    },
    split(t, s, o) {
      let r = [], u = "", h = !1, m = 0, l = !1, d = "", i = !1;
      for (let f of t)
        i ? i = !1 : f === "\\" ? i = !0 : l ? f === d && (l = !1) : f === '"' || f === "'" ? (l = !0, d = f) : f === "(" ? m += 1 : f === ")" ? m > 0 && (m -= 1) : m === 0 && s.includes(f) && (h = !0), h ? (u !== "" && r.push(u.trim()), u = "", h = !1) : u += f;
      return (o || u !== "") && r.push(u.trim()), r;
    }
  };
  return dr = e, e.default = e, dr;
}
var mr, si;
function Xr() {
  if (si) return mr;
  si = 1;
  let e = Re(), t = tn();
  class s extends e {
    constructor(r) {
      super(r), this.type = "rule", this.nodes || (this.nodes = []);
    }
    get selectors() {
      return t.comma(this.selector);
    }
    set selectors(r) {
      let u = this.selector ? this.selector.match(/,\s*/) : null, h = u ? u[0] : "," + this.raw("between", "beforeOpen");
      this.selector = r.join(h);
    }
  }
  return mr = s, s.default = s, e.registerRule(s), mr;
}
var gr, ii;
function Qo() {
  if (ii) return gr;
  ii = 1;
  let e = mt(), t = Ko(), s = yt(), o = Yr(), r = Be(), u = Xr();
  const h = {
    empty: !0,
    space: !0
  };
  function m(d) {
    for (let i = d.length - 1; i >= 0; i--) {
      let f = d[i], a = f[3] || f[2];
      if (a) return a;
    }
  }
  class l {
    constructor(i) {
      this.input = i, this.root = new r(), this.current = this.root, this.spaces = "", this.semicolon = !1, this.createTokenizer(), this.root.source = { input: i, start: { column: 1, line: 1, offset: 0 } };
    }
    atrule(i) {
      let f = new o();
      f.name = i[1].slice(1), f.name === "" && this.unnamedAtrule(f, i), this.init(f, i[2]);
      let a, n, p, c = !1, g = !1, v = [], b = [];
      for (; !this.tokenizer.endOfFile(); ) {
        if (i = this.tokenizer.nextToken(), a = i[0], a === "(" || a === "[" ? b.push(a === "(" ? ")" : "]") : a === "{" && b.length > 0 ? b.push("}") : a === b[b.length - 1] && b.pop(), b.length === 0)
          if (a === ";") {
            f.source.end = this.getPosition(i[2]), f.source.end.offset++, this.semicolon = !0;
            break;
          } else if (a === "{") {
            g = !0;
            break;
          } else if (a === "}") {
            if (v.length > 0) {
              for (p = v.length - 1, n = v[p]; n && n[0] === "space"; )
                n = v[--p];
              n && (f.source.end = this.getPosition(n[3] || n[2]), f.source.end.offset++);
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
      f.raws.between = this.spacesAndCommentsFromEnd(v), v.length ? (f.raws.afterName = this.spacesAndCommentsFromStart(v), this.raw(f, "params", v), c && (i = v[v.length - 1], f.source.end = this.getPosition(i[3] || i[2]), f.source.end.offset++, this.spaces = f.raws.between, f.raws.between = "")) : (f.raws.afterName = "", f.params = ""), g && (f.nodes = [], this.current = f);
    }
    checkMissedSemicolon(i) {
      let f = this.colon(i);
      if (f === !1) return;
      let a = 0, n;
      for (let p = f - 1; p >= 0 && (n = i[p], !(n[0] !== "space" && (a += 1, a === 2))); p--)
        ;
      throw this.input.error(
        "Missed semicolon",
        n[0] === "word" ? n[3] + 1 : n[2]
      );
    }
    colon(i) {
      let f = 0, a, n, p;
      for (let [c, g] of i.entries()) {
        if (a = g, n = a[0], n === "(" && (f += 1), n === ")" && (f -= 1), f === 0 && n === ":")
          if (!p)
            this.doubleColon(a);
          else {
            if (p[0] === "word" && p[1] === "progid")
              continue;
            return c;
          }
        p = a;
      }
      return !1;
    }
    comment(i) {
      let f = new s();
      this.init(f, i[2]), f.source.end = this.getPosition(i[3] || i[2]), f.source.end.offset++;
      let a = i[1].slice(2, -2);
      if (/^\s*$/.test(a))
        f.text = "", f.raws.left = a, f.raws.right = "";
      else {
        let n = a.match(/^(\s*)([^]*\S)(\s*)$/);
        f.text = n[2], f.raws.left = n[1], f.raws.right = n[3];
      }
    }
    createTokenizer() {
      this.tokenizer = t(this.input);
    }
    decl(i, f) {
      let a = new e();
      this.init(a, i[0][2]);
      let n = i[i.length - 1];
      for (n[0] === ";" && (this.semicolon = !0, i.pop()), a.source.end = this.getPosition(
        n[3] || n[2] || m(i)
      ), a.source.end.offset++; i[0][0] !== "word"; )
        i.length === 1 && this.unknownWord(i), a.raws.before += i.shift()[1];
      for (a.source.start = this.getPosition(i[0][2]), a.prop = ""; i.length; ) {
        let b = i[0][0];
        if (b === ":" || b === "space" || b === "comment")
          break;
        a.prop += i.shift()[1];
      }
      a.raws.between = "";
      let p;
      for (; i.length; )
        if (p = i.shift(), p[0] === ":") {
          a.raws.between += p[1];
          break;
        } else
          p[0] === "word" && /\w/.test(p[1]) && this.unknownWord([p]), a.raws.between += p[1];
      (a.prop[0] === "_" || a.prop[0] === "*") && (a.raws.before += a.prop[0], a.prop = a.prop.slice(1));
      let c = [], g;
      for (; i.length && (g = i[0][0], !(g !== "space" && g !== "comment")); )
        c.push(i.shift());
      this.precheckMissedSemicolon(i);
      for (let b = i.length - 1; b >= 0; b--) {
        if (p = i[b], p[1].toLowerCase() === "!important") {
          a.important = !0;
          let S = this.stringFrom(i, b);
          S = this.spacesFromEnd(i) + S, S !== " !important" && (a.raws.important = S);
          break;
        } else if (p[1].toLowerCase() === "important") {
          let S = i.slice(0), x = "";
          for (let w = b; w > 0; w--) {
            let y = S[w][0];
            if (x.trim().indexOf("!") === 0 && y !== "space")
              break;
            x = S.pop()[1] + x;
          }
          x.trim().indexOf("!") === 0 && (a.important = !0, a.raws.important = x, i = S);
        }
        if (p[0] !== "space" && p[0] !== "comment")
          break;
      }
      i.some((b) => b[0] !== "space" && b[0] !== "comment") && (a.raws.between += c.map((b) => b[1]).join(""), c = []), this.raw(a, "value", c.concat(i), f), a.value.includes(":") && !f && this.checkMissedSemicolon(i);
    }
    doubleColon(i) {
      throw this.input.error(
        "Double colon",
        { offset: i[2] },
        { offset: i[2] + i[1].length }
      );
    }
    emptyRule(i) {
      let f = new u();
      this.init(f, i[2]), f.selector = "", f.raws.between = "", this.current = f;
    }
    end(i) {
      this.current.nodes && this.current.nodes.length && (this.current.raws.semicolon = this.semicolon), this.semicolon = !1, this.current.raws.after = (this.current.raws.after || "") + this.spaces, this.spaces = "", this.current.parent ? (this.current.source.end = this.getPosition(i[2]), this.current.source.end.offset++, this.current = this.current.parent) : this.unexpectedClose(i);
    }
    endFile() {
      this.current.parent && this.unclosedBlock(), this.current.nodes && this.current.nodes.length && (this.current.raws.semicolon = this.semicolon), this.current.raws.after = (this.current.raws.after || "") + this.spaces, this.root.source.end = this.getPosition(this.tokenizer.position());
    }
    freeSemicolon(i) {
      if (this.spaces += i[1], this.current.nodes) {
        let f = this.current.nodes[this.current.nodes.length - 1];
        f && f.type === "rule" && !f.raws.ownSemicolon && (f.raws.ownSemicolon = this.spaces, this.spaces = "");
      }
    }
    // Helpers
    getPosition(i) {
      let f = this.input.fromOffset(i);
      return {
        column: f.col,
        line: f.line,
        offset: i
      };
    }
    init(i, f) {
      this.current.push(i), i.source = {
        input: this.input,
        start: this.getPosition(f)
      }, i.raws.before = this.spaces, this.spaces = "", i.type !== "comment" && (this.semicolon = !1);
    }
    other(i) {
      let f = !1, a = null, n = !1, p = null, c = [], g = i[1].startsWith("--"), v = [], b = i;
      for (; b; ) {
        if (a = b[0], v.push(b), a === "(" || a === "[")
          p || (p = b), c.push(a === "(" ? ")" : "]");
        else if (g && n && a === "{")
          p || (p = b), c.push("}");
        else if (c.length === 0)
          if (a === ";")
            if (n) {
              this.decl(v, g);
              return;
            } else
              break;
          else if (a === "{") {
            this.rule(v);
            return;
          } else if (a === "}") {
            this.tokenizer.back(v.pop()), f = !0;
            break;
          } else a === ":" && (n = !0);
        else a === c[c.length - 1] && (c.pop(), c.length === 0 && (p = null));
        b = this.tokenizer.nextToken();
      }
      if (this.tokenizer.endOfFile() && (f = !0), c.length > 0 && this.unclosedBracket(p), f && n) {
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
    raw(i, f, a, n) {
      let p, c, g = a.length, v = "", b = !0, S, x;
      for (let w = 0; w < g; w += 1)
        p = a[w], c = p[0], c === "space" && w === g - 1 && !n ? b = !1 : c === "comment" ? (x = a[w - 1] ? a[w - 1][0] : "empty", S = a[w + 1] ? a[w + 1][0] : "empty", !h[x] && !h[S] ? v.slice(-1) === "," ? b = !1 : v += p[1] : b = !1) : v += p[1];
      if (!b) {
        let w = a.reduce((y, C) => y + C[1], "");
        i.raws[f] = { raw: w, value: v };
      }
      i[f] = v;
    }
    rule(i) {
      i.pop();
      let f = new u();
      this.init(f, i[0][2]), f.raws.between = this.spacesAndCommentsFromEnd(i), this.raw(f, "selector", i), this.current = f;
    }
    spacesAndCommentsFromEnd(i) {
      let f, a = "";
      for (; i.length && (f = i[i.length - 1][0], !(f !== "space" && f !== "comment")); )
        a = i.pop()[1] + a;
      return a;
    }
    // Errors
    spacesAndCommentsFromStart(i) {
      let f, a = "";
      for (; i.length && (f = i[0][0], !(f !== "space" && f !== "comment")); )
        a += i.shift()[1];
      return a;
    }
    spacesFromEnd(i) {
      let f, a = "";
      for (; i.length && (f = i[i.length - 1][0], f === "space"); )
        a = i.pop()[1] + a;
      return a;
    }
    stringFrom(i, f) {
      let a = "";
      for (let n = f; n < i.length; n++)
        a += i[n][1];
      return i.splice(f, i.length - f), a;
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
    unnamedAtrule(i, f) {
      throw this.input.error(
        "At-rule without name",
        { offset: f[2] },
        { offset: f[2] + f[1].length }
      );
    }
  }
  return gr = l, gr;
}
var yr, ni;
function Kr() {
  if (ni) return yr;
  ni = 1;
  let e = Re(), t = Qo(), s = gt();
  function o(r, u) {
    let h = new s(r, u), m = new t(h);
    try {
      m.parse();
    } catch (l) {
      throw process.env.NODE_ENV !== "production" && l.name === "CssSyntaxError" && u && u.from && (/\.scss$/i.test(u.from) ? l.message += `
You tried to parse SCSS with the standard CSS parser; try again with the postcss-scss parser` : /\.sass/i.test(u.from) ? l.message += `
You tried to parse Sass with the standard CSS parser; try again with the postcss-sass parser` : /\.less$/i.test(u.from) && (l.message += `
You tried to parse Less with the standard CSS parser; try again with the postcss-less parser`)), l;
    }
    return m.root;
  }
  return yr = o, o.default = o, e.registerParse(o), yr;
}
var wr, oi;
function rn() {
  if (oi) return wr;
  oi = 1;
  let { isClean: e, my: t } = Vr(), s = Qi(), o = pt(), r = Re(), u = Gr(), h = Zi(), m = Jr(), l = Kr(), d = Be();
  const i = {
    atrule: "AtRule",
    comment: "Comment",
    decl: "Declaration",
    document: "Document",
    root: "Root",
    rule: "Rule"
  }, f = {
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
  }, a = {
    Once: !0,
    postcssPlugin: !0,
    prepare: !0
  }, n = 0;
  function p(x) {
    return typeof x == "object" && typeof x.then == "function";
  }
  function c(x) {
    let w = !1, y = i[x.type];
    return x.type === "decl" ? w = x.prop.toLowerCase() : x.type === "atrule" && (w = x.name.toLowerCase()), w && x.append ? [
      y,
      y + "-" + w,
      n,
      y + "Exit",
      y + "Exit-" + w
    ] : w ? [y, y + "-" + w, y + "Exit", y + "Exit-" + w] : x.append ? [y, n, y + "Exit"] : [y, y + "Exit"];
  }
  function g(x) {
    let w;
    return x.type === "document" ? w = ["Document", n, "DocumentExit"] : x.type === "root" ? w = ["Root", n, "RootExit"] : w = c(x), {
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
      let O;
      if (typeof y == "object" && y !== null && (y.type === "root" || y.type === "document"))
        O = v(y);
      else if (y instanceof S || y instanceof m)
        O = v(y.root), y.map && (typeof C.map > "u" && (C.map = {}), C.map.inline || (C.map.inline = !1), C.map.prev = y.map);
      else {
        let I = l;
        C.syntax && (I = C.syntax.parse), C.parser && (I = C.parser), I.parse && (I = I.parse);
        try {
          O = I(y, C);
        } catch (E) {
          this.processed = !0, this.error = E;
        }
        O && !O[t] && r.rebuild(O);
      }
      this.result = new m(w, O, C), this.helpers = { ...b, postcss: b, result: this.result }, this.plugins = this.processor.plugins.map((I) => typeof I == "object" && I.prepare ? { ...I, ...I.prepare(this.result) } : I);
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
          let O = C.postcssPlugin, I = C.postcssVersion, E = this.result.processor.version, k = I.split("."), N = E.split(".");
          (k[0] !== N[0] || parseInt(k[1]) > parseInt(N[1])) && console.error(
            "Unknown error from PostCSS plugin. Your current PostCSS version is " + E + ", but " + O + " uses " + I + ". Perhaps this is the source of the error below."
          );
        }
      } catch (O) {
        console && console.error && console.error(O);
      }
      return w;
    }
    prepareVisitors() {
      this.listeners = {};
      let w = (y, C, O) => {
        this.listeners[C] || (this.listeners[C] = []), this.listeners[C].push([y, O]);
      };
      for (let y of this.plugins)
        if (typeof y == "object")
          for (let C in y) {
            if (!f[C] && /^[A-Z]/.test(C))
              throw new Error(
                `Unknown event ${C} in ${y.postcssPlugin}. Try to update PostCSS (${this.processor.version} now).`
              );
            if (!a[C])
              if (typeof y[C] == "object")
                for (let O in y[C])
                  O === "*" ? w(y, C, y[C][O]) : w(
                    y,
                    C + "-" + O.toLowerCase(),
                    y[C][O]
                  );
              else typeof y[C] == "function" && w(y, C, y[C]);
          }
      this.hasListener = Object.keys(this.listeners).length > 0;
    }
    async runAsync() {
      this.plugin = 0;
      for (let w = 0; w < this.plugins.length; w++) {
        let y = this.plugins[w], C = this.runOnRoot(y);
        if (p(C))
          try {
            await C;
          } catch (O) {
            throw this.handleError(O);
          }
      }
      if (this.prepareVisitors(), this.hasListener) {
        let w = this.result.root;
        for (; !w[e]; ) {
          w[e] = !0;
          let y = [g(w)];
          for (; y.length > 0; ) {
            let C = this.visitTick(y);
            if (p(C))
              try {
                await C;
              } catch (O) {
                let I = y[y.length - 1].node;
                throw this.handleError(O, I);
              }
          }
        }
        if (this.listeners.OnceExit)
          for (let [y, C] of this.listeners.OnceExit) {
            this.result.lastPlugin = y;
            try {
              if (w.type === "document") {
                let O = w.nodes.map(
                  (I) => C(I, this.helpers)
                );
                await Promise.all(O);
              } else
                await C(w, this.helpers);
            } catch (O) {
              throw this.handleError(O);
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
            return p(y[0]) ? Promise.all(y) : y;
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
      let w = this.result.opts, y = o;
      w.syntax && (y = w.syntax.stringify), w.stringifier && (y = w.stringifier), y.stringify && (y = y.stringify);
      let O = new s(y, this.result.root, this.result.opts).generate();
      return this.result.css = O[0], this.result.map = O[1], this.result;
    }
    sync() {
      if (this.error) throw this.error;
      if (this.processed) return this.result;
      if (this.processed = !0, this.processing)
        throw this.getAsyncError();
      for (let w of this.plugins) {
        let y = this.runOnRoot(w);
        if (p(y))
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
      return process.env.NODE_ENV !== "production" && ("from" in this.opts || h(
        "Without `from` option PostCSS could generate wrong source map and will not find Browserslist config. Set it to CSS file path or to `undefined` to prevent this warning."
      )), this.async().then(w, y);
    }
    toString() {
      return this.css;
    }
    visitSync(w, y) {
      for (let [C, O] of w) {
        this.result.lastPlugin = C;
        let I;
        try {
          I = O(y, this.helpers);
        } catch (E) {
          throw this.handleError(E, y.proxyOf);
        }
        if (y.type !== "root" && y.type !== "document" && !y.parent)
          return !0;
        if (p(I))
          throw this.getAsyncError();
      }
    }
    visitTick(w) {
      let y = w[w.length - 1], { node: C, visitors: O } = y;
      if (C.type !== "root" && C.type !== "document" && !C.parent) {
        w.pop();
        return;
      }
      if (O.length > 0 && y.visitorIndex < O.length) {
        let [E, k] = O[y.visitorIndex];
        y.visitorIndex += 1, y.visitorIndex === O.length && (y.visitors = [], y.visitorIndex = 0), this.result.lastPlugin = E;
        try {
          return k(C.toProxy(), this.helpers);
        } catch (N) {
          throw this.handleError(N, C);
        }
      }
      if (y.iterator !== 0) {
        let E = y.iterator, k;
        for (; k = C.nodes[C.indexes[E]]; )
          if (C.indexes[E] += 1, !k[e]) {
            k[e] = !0, w.push(g(k));
            return;
          }
        y.iterator = 0, delete C.indexes[E];
      }
      let I = y.events;
      for (; y.eventIndex < I.length; ) {
        let E = I[y.eventIndex];
        if (y.eventIndex += 1, E === n) {
          C.nodes && C.nodes.length && (C[e] = !0, y.iterator = C.getIterator());
          return;
        } else if (this.listeners[E]) {
          y.visitors = this.listeners[E];
          return;
        }
      }
      w.pop();
    }
    walkSync(w) {
      w[e] = !0;
      let y = c(w);
      for (let C of y)
        if (C === n)
          w.nodes && w.each((O) => {
            O[e] || this.walkSync(O);
          });
        else {
          let O = this.listeners[C];
          if (O && this.visitSync(O, w.toProxy()))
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
  }, wr = S, S.default = S, d.registerLazyResult(S), u.registerLazyResult(S), wr;
}
var br, ai;
function Zo() {
  if (ai) return br;
  ai = 1;
  let e = Qi(), t = pt(), s = Zi(), o = Kr();
  const r = Jr();
  class u {
    constructor(m, l, d) {
      l = l.toString(), this.stringified = !1, this._processor = m, this._css = l, this._opts = d, this._map = void 0;
      let i, f = t;
      this.result = new r(this._processor, i, this._opts), this.result.css = l;
      let a = this;
      Object.defineProperty(this.result, "root", {
        get() {
          return a.root;
        }
      });
      let n = new e(f, i, this._opts, l);
      if (n.isMap()) {
        let [p, c] = n.generate();
        p && (this.result.css = p), c && (this.result.map = c);
      } else
        n.clearAnnotation(), this.result.css = n.css;
    }
    async() {
      return this.error ? Promise.reject(this.error) : Promise.resolve(this.result);
    }
    catch(m) {
      return this.async().catch(m);
    }
    finally(m) {
      return this.async().then(m, m);
    }
    sync() {
      if (this.error) throw this.error;
      return this.result;
    }
    then(m, l) {
      return process.env.NODE_ENV !== "production" && ("from" in this._opts || s(
        "Without `from` option PostCSS could generate wrong source map and will not find Browserslist config. Set it to CSS file path or to `undefined` to prevent this warning."
      )), this.async().then(m, l);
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
      let m, l = o;
      try {
        m = l(this._css, this._opts);
      } catch (d) {
        this.error = d;
      }
      if (this.error)
        throw this.error;
      return this._root = m, m;
    }
    get [Symbol.toStringTag]() {
      return "NoWorkResult";
    }
  }
  return br = u, u.default = u, br;
}
var Sr, li;
function ea() {
  if (li) return Sr;
  li = 1;
  let e = Zo(), t = rn(), s = Gr(), o = Be();
  class r {
    constructor(h = []) {
      this.version = "8.4.38", this.plugins = this.normalize(h);
    }
    normalize(h) {
      let m = [];
      for (let l of h)
        if (l.postcss === !0 ? l = l() : l.postcss && (l = l.postcss), typeof l == "object" && Array.isArray(l.plugins))
          m = m.concat(l.plugins);
        else if (typeof l == "object" && l.postcssPlugin)
          m.push(l);
        else if (typeof l == "function")
          m.push(l);
        else if (typeof l == "object" && (l.parse || l.stringify)) {
          if (process.env.NODE_ENV !== "production")
            throw new Error(
              "PostCSS syntaxes cannot be used as plugins. Instead, please use one of the syntax/parser/stringifier options as outlined in your PostCSS runner documentation."
            );
        } else
          throw new Error(l + " is not a PostCSS plugin");
      return m;
    }
    process(h, m = {}) {
      return !this.plugins.length && !m.parser && !m.stringifier && !m.syntax ? new e(this, h, m) : new t(this, h, m);
    }
    use(h) {
      return this.plugins = this.plugins.concat(this.normalize([h])), this;
    }
  }
  return Sr = r, r.default = r, o.registerProcessor(r), s.registerProcessor(r), Sr;
}
var vr, ui;
function ta() {
  if (ui) return vr;
  ui = 1;
  let e = mt(), t = Ki(), s = yt(), o = Yr(), r = gt(), u = Be(), h = Xr();
  function m(l, d) {
    if (Array.isArray(l)) return l.map((a) => m(a));
    let { inputs: i, ...f } = l;
    if (i) {
      d = [];
      for (let a of i) {
        let n = { ...a, __proto__: r.prototype };
        n.map && (n.map = {
          ...n.map,
          __proto__: t.prototype
        }), d.push(n);
      }
    }
    if (f.nodes && (f.nodes = l.nodes.map((a) => m(a, d))), f.source) {
      let { inputId: a, ...n } = f.source;
      f.source = n, a != null && (f.source.input = d[a]);
    }
    if (f.type === "root")
      return new u(f);
    if (f.type === "decl")
      return new e(f);
    if (f.type === "rule")
      return new h(f);
    if (f.type === "comment")
      return new s(f);
    if (f.type === "atrule")
      return new o(f);
    throw new Error("Unknown node type: " + l.type);
  }
  return vr = m, m.default = m, vr;
}
var Cr, ci;
function ra() {
  if (ci) return Cr;
  ci = 1;
  let e = Hr(), t = mt(), s = rn(), o = Re(), r = ea(), u = pt(), h = ta(), m = Gr(), l = en(), d = yt(), i = Yr(), f = Jr(), a = gt(), n = Kr(), p = tn(), c = Xr(), g = Be(), v = dt();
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
      let E = w(...I);
      return E.postcssPlugin = x, E.postcssVersion = new r().version, E;
    }
    let O;
    return Object.defineProperty(C, "postcss", {
      get() {
        return O || (O = C()), O;
      }
    }), C.process = function(I, E, k) {
      return b([C(k)]).process(I, E);
    }, C;
  }, b.stringify = u, b.parse = n, b.fromJSON = h, b.list = p, b.comment = (S) => new d(S), b.atRule = (S) => new i(S), b.decl = (S) => new t(S), b.rule = (S) => new c(S), b.root = (S) => new g(S), b.document = (S) => new m(S), b.CssSyntaxError = e, b.Declaration = t, b.Container = o, b.Processor = r, b.Document = m, b.Comment = d, b.Warning = l, b.AtRule = i, b.Result = f, b.Input = a, b.Rule = c, b.Root = g, b.Node = v, s.registerPostcss(b), Cr = b, b.default = b, Cr;
}
var sa = ra();
const j = /* @__PURE__ */ Ho(sa);
j.stringify;
j.fromJSON;
j.plugin;
j.parse;
j.list;
j.document;
j.comment;
j.atRule;
j.rule;
j.decl;
j.root;
j.CssSyntaxError;
j.Declaration;
j.Container;
j.Processor;
j.Document;
j.Comment;
j.Warning;
j.AtRule;
j.Result;
j.Input;
j.Rule;
j.Root;
j.Node;
class Qr {
  // eslint-disable-next-line @typescript-eslint/no-unused-vars, @typescript-eslint/no-explicit-any
  constructor(...t) {
    le(this, "parentElement", null), le(this, "parentNode", null), le(this, "ownerDocument"), le(this, "firstChild", null), le(this, "lastChild", null), le(this, "previousSibling", null), le(this, "nextSibling", null), le(this, "ELEMENT_NODE", 1), le(this, "TEXT_NODE", 3), le(this, "nodeType"), le(this, "nodeName"), le(this, "RRNodeType");
  }
  get childNodes() {
    const t = [];
    let s = this.firstChild;
    for (; s; )
      t.push(s), s = s.nextSibling;
    return t;
  }
  contains(t) {
    if (t instanceof Qr) {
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
  insertBefore(t, s) {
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
const fi = {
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
}, hi = {
  Node: ["contains", "getRootNode"],
  ShadowRoot: ["getSelection"],
  Element: [],
  MutationObserver: ["constructor"]
}, Ye = {}, sn = {}, ia = () => !!globalThis.Zone;
function Zr(e) {
  if (Ye[e])
    return Ye[e];
  const t = globalThis[e], s = t.prototype, o = e in fi ? fi[e] : void 0, r = !!(o && // @ts-expect-error 2345
  o.every(
    (m) => {
      var l, d;
      return !!((d = (l = Object.getOwnPropertyDescriptor(s, m)) == null ? void 0 : l.get) != null && d.toString().includes("[native code]"));
    }
  )), u = e in hi ? hi[e] : void 0, h = !!(u && u.every(
    // @ts-expect-error 2345
    (m) => {
      var l;
      return typeof s[m] == "function" && ((l = s[m]) == null ? void 0 : l.toString().includes("[native code]"));
    }
  ));
  if (r && h && !ia())
    return Ye[e] = t.prototype, t.prototype;
  try {
    const m = document.createElement("iframe");
    m.style.display = "none", document.body.appendChild(m);
    const l = m.contentWindow;
    if (!l) return t.prototype;
    const d = l[e].prototype;
    if (!d)
      return m.remove(), s;
    const i = navigator.userAgent;
    return i.includes("Safari") && !i.includes("Chrome") ? (m.classList.add("rr-block"), m.setAttribute("__rrwebUntaintedMutationObserver", ""), sn[e] = () => m.remove()) : m.remove(), Ye[e] = d;
  } catch {
    return s;
  }
}
const xr = {};
function oe(e, t, s) {
  var o, r;
  const u = (o = xr[e]) == null ? void 0 : o[s];
  if (u) return u.call(t);
  const h = Zr(e), m = (r = Object.getOwnPropertyDescriptor(
    h,
    s
  )) == null ? void 0 : r.get;
  return m ? ((xr[e] || (xr[e] = {}))[s] = m, m.call(t)) : t[s];
}
const Rr = {};
function nn(e, t, s) {
  const o = `${e}.${String(s)}`;
  if (Rr[o])
    return Rr[o].bind(
      t
    );
  const u = Zr(e)[s];
  return typeof u != "function" ? t[s] : (Rr[o] = u, u.bind(t));
}
function na(e) {
  return oe("Node", e, "ownerDocument");
}
function oa(e) {
  return oe("Node", e, "childNodes");
}
function aa(e) {
  return oe("Node", e, "parentNode");
}
function la(e) {
  return oe("Node", e, "parentElement");
}
function ua(e) {
  return oe("Node", e, "textContent");
}
function ca(e) {
  return oe("Node", e, "firstChild");
}
function fa(e) {
  return oe("Node", e, "lastChild");
}
function ha(e) {
  return oe("Node", e, "nextSibling");
}
function pa(e) {
  return oe("Node", e, "previousSibling");
}
function da(e, t) {
  return nn("Node", e, "contains")(t);
}
function ma(e) {
  return nn("Node", e, "getRootNode")();
}
function ga(e) {
  return !e || !("host" in e) ? null : oe("ShadowRoot", e, "host");
}
function ya(e) {
  return e.styleSheets;
}
function wa(e) {
  return !e || !("shadowRoot" in e) ? null : oe("Element", e, "shadowRoot");
}
function ba(e, t) {
  return oe("Element", e, "querySelector")(t);
}
function Sa(e, t) {
  return oe("Element", e, "querySelectorAll")(t);
}
function on() {
  return [
    Zr("MutationObserver").constructor,
    sn.MutationObserver ?? (() => {
    })
  ];
}
let Ue = Date.now;
/* @__PURE__ */ /[1-9][0-9]{12}/.test(Date.now().toString()) || (Ue = () => (/* @__PURE__ */ new Date()).getTime());
function Oe(e, t, s) {
  try {
    if (!(t in e))
      return () => {
      };
    const o = e[t], r = s(o);
    return typeof r == "function" && (r.prototype = r.prototype || {}, Object.defineProperties(r, {
      __rrweb_original__: {
        enumerable: !1,
        value: o
      }
    })), e[t] = r, () => {
      e[t] = o;
    };
  } catch {
    return () => {
    };
  }
}
const L = {
  ownerDocument: na,
  childNodes: oa,
  parentNode: aa,
  parentElement: la,
  textContent: ua,
  firstChild: ca,
  lastChild: fa,
  nextSibling: ha,
  previousSibling: pa,
  contains: da,
  getRootNode: ma,
  host: ga,
  styleSheets: ya,
  shadowRoot: wa,
  querySelector: ba,
  querySelectorAll: Sa,
  nowTimestamp: Ue,
  mutationObserverCtor: on,
  patch: Oe
};
function ee(e, t, s = document) {
  const o = { capture: !0, passive: !0 };
  return s.addEventListener(e, t, o), () => s.removeEventListener(e, t, o);
}
const Me = `Please stop import mirror directly. Instead of that,\r
now you can use replayer.getMirror() to access the mirror instance of a replayer,\r
or you can use record.mirror to access the mirror instance during recording.`;
let pi = {
  map: {},
  getId() {
    return console.error(Me), -1;
  },
  getNode() {
    return console.error(Me), null;
  },
  removeNodeFromMap() {
    console.error(Me);
  },
  has() {
    return console.error(Me), !1;
  },
  reset() {
    console.error(Me);
  }
};
typeof window < "u" && window.Proxy && window.Reflect && (pi = new Proxy(pi, {
  get(e, t, s) {
    return t === "map" && console.error(Me), Reflect.get(e, t, s);
  }
}));
function $e(e, t, s = {}) {
  let o = null, r = 0;
  return function(...u) {
    const h = Date.now();
    !r && s.leading === !1 && (r = h);
    const m = t - (h - r), l = this;
    m <= 0 || m > t ? (o && (clearTimeout(o), o = null), r = h, e.apply(l, u)) : !o && s.trailing !== !1 && (o = setTimeout(() => {
      r = s.leading === !1 ? 0 : Date.now(), o = null, e.apply(l, u);
    }, m));
  };
}
function wt(e, t, s, o, r = window) {
  const u = r.Object.getOwnPropertyDescriptor(e, t);
  return r.Object.defineProperty(
    e,
    t,
    o ? s : {
      set(h) {
        setTimeout(() => {
          s.set.call(this, h);
        }, 0), u && u.set && u.set.call(this, h);
      }
    }
  ), () => wt(e, t, u || {}, !0);
}
function an(e) {
  var t, s, o, r;
  const u = e.document;
  return {
    left: u.scrollingElement ? u.scrollingElement.scrollLeft : e.pageXOffset !== void 0 ? e.pageXOffset : u.documentElement.scrollLeft || u?.body && ((t = L.parentElement(u.body)) == null ? void 0 : t.scrollLeft) || ((s = u?.body) == null ? void 0 : s.scrollLeft) || 0,
    top: u.scrollingElement ? u.scrollingElement.scrollTop : e.pageYOffset !== void 0 ? e.pageYOffset : u?.documentElement.scrollTop || u?.body && ((o = L.parentElement(u.body)) == null ? void 0 : o.scrollTop) || ((r = u?.body) == null ? void 0 : r.scrollTop) || 0
  };
}
function ln() {
  return window.innerHeight || document.documentElement && document.documentElement.clientHeight || document.body && document.body.clientHeight;
}
function un() {
  return window.innerWidth || document.documentElement && document.documentElement.clientWidth || document.body && document.body.clientWidth;
}
function cn(e) {
  return e ? e.nodeType === e.ELEMENT_NODE ? e : L.parentElement(e) : null;
}
function te(e, t, s, o) {
  if (!e)
    return !1;
  const r = cn(e);
  if (!r)
    return !1;
  try {
    if (typeof t == "string") {
      if (r.classList.contains(t) || o && r.closest("." + t) !== null) return !0;
    } else if (nt(r, t, o)) return !0;
  } catch {
  }
  return !!(s && (r.matches(s) || o && r.closest(s) !== null));
}
function va(e, t) {
  return t.getId(e) !== -1;
}
function Or(e, t, s) {
  return e.tagName === "TITLE" && s.headTitleMutations ? !0 : t.getId(e) === it;
}
function fn(e, t) {
  if (_e(e))
    return !1;
  const s = t.getId(e);
  if (!t.has(s))
    return !0;
  const o = L.parentNode(e);
  return o && o.nodeType === e.DOCUMENT_NODE ? !1 : o ? fn(o, t) : !0;
}
function kr(e) {
  return !!e.changedTouches;
}
function Ca(e = window) {
  "NodeList" in e && !e.NodeList.prototype.forEach && (e.NodeList.prototype.forEach = Array.prototype.forEach), "DOMTokenList" in e && !e.DOMTokenList.prototype.forEach && (e.DOMTokenList.prototype.forEach = Array.prototype.forEach);
}
function hn(e, t) {
  return !!(e.nodeName === "IFRAME" && t.getMeta(e));
}
function pn(e, t) {
  return !!(e.nodeName === "LINK" && e.nodeType === e.ELEMENT_NODE && e.getAttribute && e.getAttribute("rel") === "stylesheet" && t.getMeta(e));
}
function Pr(e) {
  return e ? e instanceof Qr && "shadowRoot" in e ? !!e.shadowRoot : !!L.shadowRoot(e) : !1;
}
class xa {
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
  add(t, s) {
    if (this.has(t)) return this.getId(t);
    let o;
    return s === void 0 ? o = this.id++ : o = s, this.styleIDMap.set(t, o), this.idStyleMap.set(o, t), o;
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
function dn(e) {
  var t;
  let s = null;
  return "getRootNode" in e && ((t = L.getRootNode(e)) == null ? void 0 : t.nodeType) === Node.DOCUMENT_FRAGMENT_NODE && L.host(L.getRootNode(e)) && (s = L.host(L.getRootNode(e))), s;
}
function Ra(e) {
  let t = e, s;
  for (; s = dn(t); )
    t = s;
  return t;
}
function Oa(e) {
  const t = L.ownerDocument(e);
  if (!t) return !1;
  const s = Ra(e);
  return L.contains(t, s);
}
function mn(e) {
  const t = L.ownerDocument(e);
  return t ? L.contains(t, e) || Oa(e) : !1;
}
var T = /* @__PURE__ */ ((e) => (e[e.DomContentLoaded = 0] = "DomContentLoaded", e[e.Load = 1] = "Load", e[e.FullSnapshot = 2] = "FullSnapshot", e[e.IncrementalSnapshot = 3] = "IncrementalSnapshot", e[e.Meta = 4] = "Meta", e[e.Custom = 5] = "Custom", e[e.Plugin = 6] = "Plugin", e[e.Asset = 7] = "Asset", e))(T || {}), _ = /* @__PURE__ */ ((e) => (e[e.Mutation = 0] = "Mutation", e[e.MouseMove = 1] = "MouseMove", e[e.MouseInteraction = 2] = "MouseInteraction", e[e.Scroll = 3] = "Scroll", e[e.ViewportResize = 4] = "ViewportResize", e[e.Input = 5] = "Input", e[e.TouchMove = 6] = "TouchMove", e[e.MediaInteraction = 7] = "MediaInteraction", e[e.StyleSheetRule = 8] = "StyleSheetRule", e[e.CanvasMutation = 9] = "CanvasMutation", e[e.Font = 10] = "Font", e[e.Log = 11] = "Log", e[e.Drag = 12] = "Drag", e[e.StyleDeclaration = 13] = "StyleDeclaration", e[e.Selection = 14] = "Selection", e[e.AdoptedStyleSheet = 15] = "AdoptedStyleSheet", e[e.CustomElement = 16] = "CustomElement", e))(_ || {}), re = /* @__PURE__ */ ((e) => (e[e.MouseUp = 0] = "MouseUp", e[e.MouseDown = 1] = "MouseDown", e[e.Click = 2] = "Click", e[e.ContextMenu = 3] = "ContextMenu", e[e.DblClick = 4] = "DblClick", e[e.Focus = 5] = "Focus", e[e.Blur = 6] = "Blur", e[e.TouchStart = 7] = "TouchStart", e[e.TouchMove_Departed = 8] = "TouchMove_Departed", e[e.TouchEnd = 9] = "TouchEnd", e[e.TouchCancel = 10] = "TouchCancel", e))(re || {}), ge = /* @__PURE__ */ ((e) => (e[e.Mouse = 0] = "Mouse", e[e.Pen = 1] = "Pen", e[e.Touch = 2] = "Touch", e))(ge || {}), Pe = /* @__PURE__ */ ((e) => (e[e["2D"] = 0] = "2D", e[e.WebGL = 1] = "WebGL", e[e.WebGL2 = 2] = "WebGL2", e))(Pe || {}), Ie = /* @__PURE__ */ ((e) => (e[e.Play = 0] = "Play", e[e.Pause = 1] = "Pause", e[e.Seeked = 2] = "Seeked", e[e.VolumeChange = 3] = "VolumeChange", e[e.RateChange = 4] = "RateChange", e))(Ie || {}), gn = /* @__PURE__ */ ((e) => (e[e.Document = 0] = "Document", e[e.DocumentType = 1] = "DocumentType", e[e.Element = 2] = "Element", e[e.Text = 3] = "Text", e[e.CDATA = 4] = "CDATA", e[e.Comment = 5] = "Comment", e))(gn || {});
const di = (e, t) => `${e}@${t}`;
class Ea {
  constructor() {
    A(this, "frozen", !1), A(this, "locked", !1), A(this, "texts", []), A(this, "attributes", []), A(this, "attributeMap", /* @__PURE__ */ new WeakMap()), A(this, "removes", []), A(this, "mapRemoves", []), A(this, "movedMap", {}), A(this, "addedSet", /* @__PURE__ */ new Set()), A(this, "movedSet", /* @__PURE__ */ new Set()), A(this, "droppedSet", /* @__PURE__ */ new Set()), A(this, "removesSubTreeCache", /* @__PURE__ */ new Set()), A(this, "mutationCb"), A(this, "blockClass"), A(this, "blockSelector"), A(this, "maskTextClass"), A(this, "maskTextSelector"), A(this, "inlineStylesheet"), A(this, "maskInputOptions"), A(this, "maskTextFn"), A(this, "maskInputFn"), A(this, "keepIframeSrcFn"), A(this, "recordCanvas"), A(this, "inlineImages"), A(this, "slimDOMOptions"), A(this, "dataURLOptions"), A(this, "doc"), A(this, "mirror"), A(this, "iframeManager"), A(this, "stylesheetManager"), A(this, "shadowDomManager"), A(this, "canvasManager"), A(this, "processedNodeManager"), A(this, "unattachedDoc"), A(this, "processMutations", (t) => {
      t.forEach(this.processMutation), this.emit();
    }), A(this, "emit", () => {
      if (this.frozen || this.locked)
        return;
      const t = [], s = /* @__PURE__ */ new Set();
      for (; this.mapRemoves.length; )
        this.mirror.removeNodeFromMap(this.mapRemoves.shift());
      for (const a of this.movedSet) {
        const n = L.parentNode(a);
        this.removesSubTreeCache.has(n) && !this.movedSet.has(n) || this.addedSet.add(a);
      }
      let o = null, r = null, u = -1, h = null, m = !1;
      const l = /* @__PURE__ */ new Set(), d = this.addedSet.values();
      let i = d.next();
      for (; this.addedSet.size; ) {
        if (o !== null && this.addedSet.has(L.previousSibling(o)))
          h = o, o = L.previousSibling(o);
        else {
          for (this.addedSet.has(i.value) || (i = d.next()), o = i.value; ; ) {
            if (r = L.parentNode(o), this.addedSet.has(r)) {
              o = r;
              continue;
            }
            break;
          }
          if (l.has(r))
            r = null;
          else if (r) {
            if (mn(r) ? (m = mi(this.droppedSet, r) || this.removesSubTreeCache.has(r), m && mi(this.movedSet, o) && (m = !1)) : m = !0, this.addedSet.has(L.lastChild(r)))
              o = L.lastChild(r), h = null;
            else
              for (; ; ) {
                if (h = L.nextSibling(o), this.addedSet.has(h)) {
                  o = h;
                  continue;
                }
                break;
              }
            if (u = _e(r) ? this.mirror.getId(dn(o)) : this.mirror.getId(r), u === -1 && r.nodeType === Node.DOCUMENT_FRAGMENT_NODE) {
              const c = L.host(r);
              u = this.mirror.getId(c);
            }
          }
        }
        if (this.addedSet.delete(o), !r || u === -1) {
          l.add(o);
          continue;
        } else if (m) {
          this.droppedSet.add(o);
          continue;
        }
        let a = !1;
        if (o.nodeType === Node.TEXT_NODE) {
          const c = r.tagName;
          if (c === "TEXTAREA")
            continue;
          c === "STYLE" && s.has(u) && (a = !0);
        }
        let n = h ? this.mirror.getId(h) : null;
        for (; n === it; )
          h = h && L.nextSibling(h), n = h && this.mirror.getId(h);
        if (n === -1) {
          console.warn(
            "Couldn't record new node. Couldn't find mirror id for nextSibling:",
            h
          ), o = null;
          continue;
        }
        const p = Ne(o, {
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
            hn(c, this.mirror) && this.iframeManager.addIframe(c), pn(c, this.mirror) && this.stylesheetManager.trackLinkElement(
              c
            ), Pr(o) && this.shadowDomManager.addShadowRoot(
              L.shadowRoot(o),
              this.doc
            );
          },
          onIframeLoad: (c, g) => {
            this.iframeManager.attachIframe(c, g), this.shadowDomManager.observeAttachShadow(c);
          },
          onStylesheetLoad: (c, g) => {
            this.stylesheetManager.attachLinkElement(c, g);
          },
          cssCaptured: a
        });
        p && (t.push({
          parentId: u,
          nextId: n,
          node: p
        }), s.add(p.id));
      }
      const f = {
        texts: this.texts.map((a) => {
          const n = a.node, p = L.parentNode(n);
          return p && p.tagName === "TEXTAREA" && this.genTextAreaValueMutation(p), {
            id: this.mirror.getId(n),
            value: a.value
          };
        }).filter((a) => !s.has(a.id)).filter((a) => this.mirror.has(a.id)),
        attributes: this.attributes.map((a) => {
          const { attributes: n } = a;
          if (typeof n.style == "string") {
            const p = JSON.stringify(a.styleDiff), c = JSON.stringify(a._unchangedStyles);
            p.length < n.style.length && (p + c).split("var(").length === n.style.split("var(").length && (n.style = a.styleDiff);
          }
          return {
            id: this.mirror.getId(a.node),
            attributes: n
          };
        }).filter((a) => !s.has(a.id)).filter((a) => this.mirror.has(a.id)),
        removes: this.removes,
        adds: t
      };
      !f.texts.length && !f.attributes.length && !f.removes.length && !f.adds.length || (this.texts = [], this.attributes = [], this.attributeMap = /* @__PURE__ */ new WeakMap(), this.removes = [], this.addedSet = /* @__PURE__ */ new Set(), this.movedSet = /* @__PURE__ */ new Set(), this.droppedSet = /* @__PURE__ */ new Set(), this.removesSubTreeCache = /* @__PURE__ */ new Set(), this.movedMap = {}, this.mutationCb(f));
    }), A(this, "genTextAreaValueMutation", (t) => {
      let s = this.attributeMap.get(t);
      s || (s = {
        node: t,
        attributes: {},
        styleDiff: {},
        _unchangedStyles: {}
      }, this.attributes.push(s), this.attributeMap.set(t, s));
      const o = Array.from(
        L.childNodes(t),
        (r) => L.textContent(r) || ""
      ).join("");
      s.attributes.value = tt({
        element: t,
        maskInputOptions: this.maskInputOptions,
        tagName: t.tagName,
        type: rt(t),
        value: o,
        maskInputFn: this.maskInputFn
      });
    }), A(this, "processMutation", (t) => {
      if (!Or(t.target, this.mirror, this.slimDOMOptions))
        switch (t.type) {
          case "characterData": {
            const s = L.textContent(t.target);
            !te(t.target, this.blockClass, this.blockSelector, !1) && s !== t.oldValue && this.texts.push({
              value: Bi(
                t.target,
                this.maskTextClass,
                this.maskTextSelector,
                !0
                // checkAncestors
              ) && s ? this.maskTextFn ? this.maskTextFn(s, cn(t.target)) : s.replace(/[\S]/g, "*") : s,
              node: t.target
            });
            break;
          }
          case "attributes": {
            const s = t.target, o = Se(s.tagName);
            let r = t.attributeName, u = t.target.getAttribute(r);
            if (r === "value") {
              const m = rt(s);
              u = tt({
                element: s,
                maskInputOptions: this.maskInputOptions,
                tagName: s.tagName,
                type: m,
                value: u,
                maskInputFn: this.maskInputFn
              });
            }
            if (te(t.target, this.blockClass, this.blockSelector, !1) || u === t.oldValue)
              return;
            let h = this.attributeMap.get(t.target);
            if (o === "iframe" && r === "src" && !this.keepIframeSrcFn(u))
              if (!s.contentDocument)
                r = "rr_src";
              else
                return;
            if (h || (h = {
              node: t.target,
              attributes: {},
              styleDiff: {},
              _unchangedStyles: {}
            }, this.attributes.push(h), this.attributeMap.set(t.target, h)), r === "type" && o === "input" && (t.oldValue || "").toLowerCase() === "password" && s.setAttribute("data-rr-is-password", "true"), !zi(o, r))
              if (h.attributes[r] = Fi(
                this.doc,
                o,
                Se(r),
                u
              ), r === "style") {
                if (!this.unattachedDoc)
                  try {
                    this.unattachedDoc = document.implementation.createHTMLDocument();
                  } catch {
                    this.unattachedDoc = this.doc;
                  }
                const m = this.unattachedDoc.createElement("span");
                t.oldValue && m.setAttribute("style", t.oldValue);
                for (const l of Array.from(s.style)) {
                  const d = s.style.getPropertyValue(l), i = s.style.getPropertyPriority(l);
                  d !== m.style.getPropertyValue(l) || i !== m.style.getPropertyPriority(l) ? i === "" ? h.styleDiff[l] = d : h.styleDiff[l] = [d, i] : h._unchangedStyles[l] = [d, i];
                }
                for (const l of Array.from(m.style))
                  s.style.getPropertyValue(l) === "" && (h.styleDiff[l] = !1);
              } else r === "open" && s.tagName === "DIALOG" && (s.matches("dialog:modal") ? h.attributes.rr_open_mode = "modal" : h.attributes.rr_open_mode = "non-modal");
            break;
          }
          case "childList": {
            if (te(t.target, this.blockClass, this.blockSelector, !0))
              return;
            if (t.target.tagName === "TEXTAREA") {
              this.genTextAreaValueMutation(t.target);
              return;
            }
            t.addedNodes.forEach((s) => this.genAdds(s, t.target)), t.removedNodes.forEach((s) => {
              const o = this.mirror.getId(s), r = _e(t.target) ? this.mirror.getId(L.host(t.target)) : this.mirror.getId(t.target);
              te(t.target, this.blockClass, this.blockSelector, !1) || Or(s, this.mirror, this.slimDOMOptions) || !va(s, this.mirror) || (this.addedSet.has(s) ? (Lr(this.addedSet, s), this.droppedSet.add(s)) : this.addedSet.has(t.target) && o === -1 || fn(t.target, this.mirror) || (this.movedSet.has(s) && this.movedMap[di(o, r)] ? Lr(this.movedSet, s) : (this.removes.push({
                parentId: r,
                id: o,
                isShadow: _e(t.target) && De(t.target) ? !0 : void 0
              }), Ma(s, this.removesSubTreeCache))), this.mapRemoves.push(s));
            });
            break;
          }
        }
    }), A(this, "genAdds", (t, s) => {
      if (!this.processedNodeManager.inOtherBuffer(t, this) && !(this.addedSet.has(t) || this.movedSet.has(t))) {
        if (this.mirror.hasNode(t)) {
          if (Or(t, this.mirror, this.slimDOMOptions))
            return;
          this.movedSet.add(t);
          let o = null;
          s && this.mirror.hasNode(s) && (o = this.mirror.getId(s)), o && o !== -1 && (this.movedMap[di(this.mirror.getId(t), o)] = !0);
        } else
          this.addedSet.add(t), this.droppedSet.delete(t);
        te(t, this.blockClass, this.blockSelector, !1) || (L.childNodes(t).forEach((o) => this.genAdds(o)), Pr(t) && L.childNodes(L.shadowRoot(t)).forEach((o) => {
          this.processedNodeManager.add(o, this), this.genAdds(o, t);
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
    ].forEach((s) => {
      this[s] = t[s];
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
function Lr(e, t) {
  e.delete(t), L.childNodes(t).forEach((s) => Lr(e, s));
}
function Ma(e, t) {
  const s = [e];
  for (; s.length; ) {
    const o = s.pop();
    t.has(o) || (t.add(o), L.childNodes(o).forEach((r) => s.push(r)));
  }
}
function mi(e, t) {
  return e.size === 0 ? !1 : yn(e, t);
}
function yn(e, t) {
  if (e.has(t))
    return !0;
  const s = L.parentNode(t);
  return s ? yn(e, s) : !1;
}
let Te;
function Ia(e) {
  Te = e;
}
function Aa() {
  Te = void 0;
}
const D = (e) => Te ? (...s) => {
  try {
    return e(...s);
  } catch (o) {
    if (Te && Te(o) === !0)
      return;
    throw o;
  }
} : e, Ce = [];
function We(e) {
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
function wn(e, t) {
  const s = new Ea();
  Ce.push(s), s.init(e);
  const [o, r] = on(), u = new o(
    D(s.processMutations.bind(s))
  );
  return u.observe(t, {
    attributes: !0,
    attributeOldValue: !0,
    characterData: !0,
    characterDataOldValue: !0,
    childList: !0,
    subtree: !0
  }), [u, r];
}
function Na({
  mousemoveCb: e,
  sampling: t,
  doc: s,
  mirror: o
}) {
  if (t.mousemove === !1)
    return () => {
    };
  const r = typeof t.mousemove == "number" ? t.mousemove : 50, u = typeof t.mousemoveCallback == "number" ? t.mousemoveCallback : 500;
  let h = [], m;
  const l = $e(
    D(
      (f) => {
        const a = Date.now() - m;
        e(
          h.map((n) => (n.timeOffset -= a, n)),
          f
        ), h = [], m = null;
      }
    ),
    u
  ), d = D(
    $e(
      D((f) => {
        const a = We(f), { clientX: n, clientY: p } = kr(f) ? f.changedTouches[0] : f;
        m || (m = Ue()), h.push({
          x: n,
          y: p,
          id: o.getId(a),
          timeOffset: Ue() - m
        }), l(
          typeof DragEvent < "u" && f instanceof DragEvent ? _.Drag : f instanceof MouseEvent ? _.MouseMove : _.TouchMove
        );
      }),
      r,
      {
        trailing: !1
      }
    )
  ), i = [
    ee("mousemove", d, s),
    ee("touchmove", d, s),
    ee("drag", d, s)
  ];
  return D(() => {
    i.forEach((f) => f());
  });
}
function ka({
  mouseInteractionCb: e,
  doc: t,
  mirror: s,
  blockClass: o,
  blockSelector: r,
  sampling: u
}) {
  if (u.mouseInteraction === !1)
    return () => {
    };
  const h = u.mouseInteraction === !0 || u.mouseInteraction === void 0 ? {} : u.mouseInteraction, m = [];
  let l = null;
  const d = (i) => (f) => {
    const a = We(f);
    if (te(a, o, r, !0))
      return;
    let n = null, p = i;
    if ("pointerType" in f) {
      switch (f.pointerType) {
        case "mouse":
          n = ge.Mouse;
          break;
        case "touch":
          n = ge.Touch;
          break;
        case "pen":
          n = ge.Pen;
          break;
      }
      n === ge.Touch ? re[i] === re.MouseDown ? p = "TouchStart" : re[i] === re.MouseUp && (p = "TouchEnd") : ge.Pen;
    } else kr(f) && (n = ge.Touch);
    n !== null ? (l = n, (p.startsWith("Touch") && n === ge.Touch || p.startsWith("Mouse") && n === ge.Mouse) && (n = null)) : re[i] === re.Click && (n = l, l = null);
    const c = kr(f) ? f.changedTouches[0] : f;
    if (!c)
      return;
    const g = s.getId(a), { clientX: v, clientY: b } = c;
    D(e)({
      type: re[p],
      id: g,
      x: v,
      y: b,
      ...n !== null && { pointerType: n }
    });
  };
  return Object.keys(re).filter(
    (i) => Number.isNaN(Number(i)) && !i.endsWith("_Departed") && h[i] !== !1
  ).forEach((i) => {
    let f = Se(i);
    const a = d(i);
    if (window.PointerEvent)
      switch (re[i]) {
        case re.MouseDown:
        case re.MouseUp:
          f = f.replace(
            "mouse",
            "pointer"
          );
          break;
        case re.TouchStart:
        case re.TouchEnd:
          return;
      }
    m.push(ee(f, a, t));
  }), D(() => {
    m.forEach((i) => i());
  });
}
function bn({
  scrollCb: e,
  doc: t,
  mirror: s,
  blockClass: o,
  blockSelector: r,
  sampling: u
}) {
  const h = D(
    $e(
      D((m) => {
        const l = We(m);
        if (!l || te(l, o, r, !0))
          return;
        const d = s.getId(l);
        if (l === t && t.defaultView) {
          const i = an(t.defaultView);
          e({
            id: d,
            x: i.left,
            y: i.top
          });
        } else
          e({
            id: d,
            x: l.scrollLeft,
            y: l.scrollTop
          });
      }),
      u.scroll || 100
    )
  );
  return ee("scroll", h, t);
}
function Pa({ viewportResizeCb: e }, { win: t }) {
  let s = -1, o = -1;
  const r = D(
    $e(
      D(() => {
        const u = ln(), h = un();
        (s !== u || o !== h) && (e({
          width: Number(h),
          height: Number(u)
        }), s = u, o = h);
      }),
      200
    )
  );
  return ee("resize", r, t);
}
const La = ["INPUT", "TEXTAREA", "SELECT"], gi = /* @__PURE__ */ new WeakMap();
function _a({
  inputCb: e,
  doc: t,
  mirror: s,
  blockClass: o,
  blockSelector: r,
  ignoreClass: u,
  ignoreSelector: h,
  maskInputOptions: m,
  maskInputFn: l,
  sampling: d,
  userTriggeredOnInput: i
}) {
  function f(b) {
    let S = We(b);
    const x = b.isTrusted, w = S && S.tagName;
    if (S && w === "OPTION" && (S = L.parentElement(S)), !S || !w || La.indexOf(w) < 0 || te(S, o, r, !0) || S.classList.contains(u) || h && S.matches(h))
      return;
    let y = S.value, C = !1;
    const O = rt(S) || "";
    O === "radio" || O === "checkbox" ? C = S.checked : (m[w.toLowerCase()] || m[O]) && (y = tt({
      element: S,
      maskInputOptions: m,
      tagName: w,
      type: O,
      value: y,
      maskInputFn: l
    })), a(
      S,
      i ? { text: y, isChecked: C, userTriggered: x } : { text: y, isChecked: C }
    );
    const I = S.name;
    O === "radio" && I && C && t.querySelectorAll(`input[type="radio"][name="${I}"]`).forEach((E) => {
      if (E !== S) {
        const k = E.value;
        a(
          E,
          i ? { text: k, isChecked: !C, userTriggered: !1 } : { text: k, isChecked: !C }
        );
      }
    });
  }
  function a(b, S) {
    const x = gi.get(b);
    if (!x || x.text !== S.text || x.isChecked !== S.isChecked) {
      gi.set(b, S);
      const w = s.getId(b);
      D(e)({
        ...S,
        id: w
      });
    }
  }
  const p = (d.input === "last" ? ["change"] : ["input", "change"]).map(
    (b) => ee(b, D(f), t)
  ), c = t.defaultView;
  if (!c)
    return () => {
      p.forEach((b) => b());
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
  return g && g.set && p.push(
    ...v.map(
      (b) => wt(
        b[0],
        b[1],
        {
          set() {
            D(f)({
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
  ), D(() => {
    p.forEach((b) => b());
  });
}
function ot(e) {
  const t = [];
  function s(o, r) {
    if (Xe("CSSGroupingRule") && o.parentRule instanceof CSSGroupingRule || Xe("CSSMediaRule") && o.parentRule instanceof CSSMediaRule || Xe("CSSSupportsRule") && o.parentRule instanceof CSSSupportsRule || Xe("CSSConditionRule") && o.parentRule instanceof CSSConditionRule) {
      const h = Array.from(
        o.parentRule.cssRules
      ).indexOf(o);
      return r.unshift(h), s(o.parentRule, r);
    } else if (o.parentStyleSheet) {
      const h = Array.from(o.parentStyleSheet.cssRules).indexOf(o);
      r.unshift(h);
    }
    return r;
  }
  return s(e, t);
}
function be(e, t, s) {
  let o, r;
  return e ? (e.ownerNode ? o = t.getId(e.ownerNode) : r = s.getId(e), {
    styleId: r,
    id: o
  }) : {};
}
function Da({ styleSheetRuleCb: e, mirror: t, stylesheetManager: s }, { win: o }) {
  if (!o.CSSStyleSheet || !o.CSSStyleSheet.prototype)
    return () => {
    };
  const r = o.CSSStyleSheet.prototype.insertRule;
  o.CSSStyleSheet.prototype.insertRule = new Proxy(r, {
    apply: D(
      (i, f, a) => {
        const [n, p] = a, { id: c, styleId: g } = be(
          f,
          t,
          s.styleMirror
        );
        return (c && c !== -1 || g && g !== -1) && e({
          id: c,
          styleId: g,
          adds: [{ rule: n, index: p }]
        }), i.apply(f, a);
      }
    )
  }), o.CSSStyleSheet.prototype.addRule = function(i, f, a = this.cssRules.length) {
    const n = `${i} { ${f} }`;
    return o.CSSStyleSheet.prototype.insertRule.apply(this, [n, a]);
  };
  const u = o.CSSStyleSheet.prototype.deleteRule;
  o.CSSStyleSheet.prototype.deleteRule = new Proxy(u, {
    apply: D(
      (i, f, a) => {
        const [n] = a, { id: p, styleId: c } = be(
          f,
          t,
          s.styleMirror
        );
        return (p && p !== -1 || c && c !== -1) && e({
          id: p,
          styleId: c,
          removes: [{ index: n }]
        }), i.apply(f, a);
      }
    )
  }), o.CSSStyleSheet.prototype.removeRule = function(i) {
    return o.CSSStyleSheet.prototype.deleteRule.apply(this, [i]);
  };
  let h;
  o.CSSStyleSheet.prototype.replace && (h = o.CSSStyleSheet.prototype.replace, o.CSSStyleSheet.prototype.replace = new Proxy(h, {
    apply: D(
      (i, f, a) => {
        const [n] = a, { id: p, styleId: c } = be(
          f,
          t,
          s.styleMirror
        );
        return (p && p !== -1 || c && c !== -1) && e({
          id: p,
          styleId: c,
          replace: n
        }), i.apply(f, a);
      }
    )
  }));
  let m;
  o.CSSStyleSheet.prototype.replaceSync && (m = o.CSSStyleSheet.prototype.replaceSync, o.CSSStyleSheet.prototype.replaceSync = new Proxy(m, {
    apply: D(
      (i, f, a) => {
        const [n] = a, { id: p, styleId: c } = be(
          f,
          t,
          s.styleMirror
        );
        return (p && p !== -1 || c && c !== -1) && e({
          id: p,
          styleId: c,
          replaceSync: n
        }), i.apply(f, a);
      }
    )
  }));
  const l = {};
  Ke("CSSGroupingRule") ? l.CSSGroupingRule = o.CSSGroupingRule : (Ke("CSSMediaRule") && (l.CSSMediaRule = o.CSSMediaRule), Ke("CSSConditionRule") && (l.CSSConditionRule = o.CSSConditionRule), Ke("CSSSupportsRule") && (l.CSSSupportsRule = o.CSSSupportsRule));
  const d = {};
  return Object.entries(l).forEach(([i, f]) => {
    d[i] = {
      // eslint-disable-next-line @typescript-eslint/unbound-method
      insertRule: f.prototype.insertRule,
      // eslint-disable-next-line @typescript-eslint/unbound-method
      deleteRule: f.prototype.deleteRule
    }, f.prototype.insertRule = new Proxy(
      d[i].insertRule,
      {
        apply: D(
          (a, n, p) => {
            const [c, g] = p, { id: v, styleId: b } = be(
              n.parentStyleSheet,
              t,
              s.styleMirror
            );
            return (v && v !== -1 || b && b !== -1) && e({
              id: v,
              styleId: b,
              adds: [
                {
                  rule: c,
                  index: [
                    ...ot(n),
                    g || 0
                    // defaults to 0
                  ]
                }
              ]
            }), a.apply(n, p);
          }
        )
      }
    ), f.prototype.deleteRule = new Proxy(
      d[i].deleteRule,
      {
        apply: D(
          (a, n, p) => {
            const [c] = p, { id: g, styleId: v } = be(
              n.parentStyleSheet,
              t,
              s.styleMirror
            );
            return (g && g !== -1 || v && v !== -1) && e({
              id: g,
              styleId: v,
              removes: [
                { index: [...ot(n), c] }
              ]
            }), a.apply(n, p);
          }
        )
      }
    );
  }), D(() => {
    o.CSSStyleSheet.prototype.insertRule = r, o.CSSStyleSheet.prototype.deleteRule = u, h && (o.CSSStyleSheet.prototype.replace = h), m && (o.CSSStyleSheet.prototype.replaceSync = m), Object.entries(l).forEach(([i, f]) => {
      f.prototype.insertRule = d[i].insertRule, f.prototype.deleteRule = d[i].deleteRule;
    });
  });
}
function Sn({
  mirror: e,
  stylesheetManager: t
}, s) {
  var o, r, u;
  let h = null;
  s.nodeName === "#document" ? h = e.getId(s) : h = e.getId(L.host(s));
  const m = s.nodeName === "#document" ? (o = s.defaultView) == null ? void 0 : o.Document : (u = (r = s.ownerDocument) == null ? void 0 : r.defaultView) == null ? void 0 : u.ShadowRoot, l = m?.prototype ? Object.getOwnPropertyDescriptor(
    m?.prototype,
    "adoptedStyleSheets"
  ) : void 0;
  return h === null || h === -1 || !m || !l ? () => {
  } : (Object.defineProperty(s, "adoptedStyleSheets", {
    configurable: l.configurable,
    enumerable: l.enumerable,
    get() {
      var d;
      return (d = l.get) == null ? void 0 : d.call(this);
    },
    set(d) {
      var i;
      const f = (i = l.set) == null ? void 0 : i.call(this, d);
      if (h !== null && h !== -1)
        try {
          t.adoptStyleSheets(d, h);
        } catch {
        }
      return f;
    }
  }), D(() => {
    Object.defineProperty(s, "adoptedStyleSheets", {
      configurable: l.configurable,
      enumerable: l.enumerable,
      // eslint-disable-next-line @typescript-eslint/unbound-method
      get: l.get,
      // eslint-disable-next-line @typescript-eslint/unbound-method
      set: l.set
    });
  }));
}
function Ta({
  styleDeclarationCb: e,
  mirror: t,
  ignoreCSSAttributes: s,
  stylesheetManager: o
}, { win: r }) {
  const u = r.CSSStyleDeclaration.prototype.setProperty;
  r.CSSStyleDeclaration.prototype.setProperty = new Proxy(u, {
    apply: D(
      (m, l, d) => {
        var i;
        const [f, a, n] = d;
        if (s.has(f))
          return u.apply(l, [f, a, n]);
        const { id: p, styleId: c } = be(
          (i = l.parentRule) == null ? void 0 : i.parentStyleSheet,
          t,
          o.styleMirror
        );
        return (p && p !== -1 || c && c !== -1) && e({
          id: p,
          styleId: c,
          set: {
            property: f,
            value: a,
            priority: n
          },
          // eslint-disable-next-line @typescript-eslint/no-non-null-assertion
          index: ot(l.parentRule)
        }), m.apply(l, d);
      }
    )
  });
  const h = r.CSSStyleDeclaration.prototype.removeProperty;
  return r.CSSStyleDeclaration.prototype.removeProperty = new Proxy(h, {
    apply: D(
      (m, l, d) => {
        var i;
        const [f] = d;
        if (s.has(f))
          return h.apply(l, [f]);
        const { id: a, styleId: n } = be(
          (i = l.parentRule) == null ? void 0 : i.parentStyleSheet,
          t,
          o.styleMirror
        );
        return (a && a !== -1 || n && n !== -1) && e({
          id: a,
          styleId: n,
          remove: {
            property: f
          },
          // eslint-disable-next-line @typescript-eslint/no-non-null-assertion
          index: ot(l.parentRule)
        }), m.apply(l, d);
      }
    )
  }), D(() => {
    r.CSSStyleDeclaration.prototype.setProperty = u, r.CSSStyleDeclaration.prototype.removeProperty = h;
  });
}
function Ua({
  mediaInteractionCb: e,
  blockClass: t,
  blockSelector: s,
  mirror: o,
  sampling: r,
  doc: u
}) {
  const h = D(
    (l) => $e(
      D((d) => {
        const i = We(d);
        if (!i || te(i, t, s, !0))
          return;
        const { currentTime: f, volume: a, muted: n, playbackRate: p, loop: c } = i;
        e({
          type: l,
          id: o.getId(i),
          currentTime: f,
          volume: a,
          muted: n,
          playbackRate: p,
          loop: c
        });
      }),
      r.media || 500
    )
  ), m = [
    ee("play", h(Ie.Play), u),
    ee("pause", h(Ie.Pause), u),
    ee("seeked", h(Ie.Seeked), u),
    ee("volumechange", h(Ie.VolumeChange), u),
    ee("ratechange", h(Ie.RateChange), u)
  ];
  return D(() => {
    m.forEach((l) => l());
  });
}
function $a({ fontCb: e, doc: t }) {
  const s = t.defaultView;
  if (!s)
    return () => {
    };
  const o = [], r = /* @__PURE__ */ new WeakMap(), u = s.FontFace;
  s.FontFace = function(l, d, i) {
    const f = new u(l, d, i);
    return r.set(f, {
      family: l,
      buffer: typeof d != "string",
      descriptors: i,
      fontSource: typeof d == "string" ? d : JSON.stringify(Array.from(new Uint8Array(d)))
    }), f;
  };
  const h = Oe(
    t.fonts,
    "add",
    function(m) {
      return function(l) {
        return setTimeout(
          D(() => {
            const d = r.get(l);
            d && (e(d), r.delete(l));
          }),
          0
        ), m.apply(this, [l]);
      };
    }
  );
  return o.push(() => {
    s.FontFace = u;
  }), o.push(h), D(() => {
    o.forEach((m) => m());
  });
}
function Fa(e) {
  const { doc: t, mirror: s, blockClass: o, blockSelector: r, selectionCb: u } = e;
  let h = !0;
  const m = D(() => {
    const l = t.getSelection();
    if (!l || h && l?.isCollapsed) return;
    h = l.isCollapsed || !1;
    const d = [], i = l.rangeCount || 0;
    for (let f = 0; f < i; f++) {
      const a = l.getRangeAt(f), { startContainer: n, startOffset: p, endContainer: c, endOffset: g } = a;
      te(n, o, r, !0) || te(c, o, r, !0) || d.push({
        start: s.getId(n),
        startOffset: p,
        end: s.getId(c),
        endOffset: g
      });
    }
    u({ ranges: d });
  });
  return m(), ee("selectionchange", m);
}
function za({
  doc: e,
  customElementCb: t
}) {
  const s = e.defaultView;
  return !s || !s.customElements ? () => {
  } : Oe(
    s.customElements,
    "define",
    function(r) {
      return function(u, h, m) {
        try {
          t({
            define: {
              name: u
            }
          });
        } catch {
          console.warn(`Custom element callback failed for ${u}`);
        }
        return r.apply(this, [u, h, m]);
      };
    }
  );
}
function Ba(e, t) {
  const {
    mutationCb: s,
    mousemoveCb: o,
    mouseInteractionCb: r,
    scrollCb: u,
    viewportResizeCb: h,
    inputCb: m,
    mediaInteractionCb: l,
    styleSheetRuleCb: d,
    styleDeclarationCb: i,
    canvasMutationCb: f,
    fontCb: a,
    selectionCb: n,
    customElementCb: p
  } = e;
  e.mutationCb = (...c) => {
    t.mutation && t.mutation(...c), s(...c);
  }, e.mousemoveCb = (...c) => {
    t.mousemove && t.mousemove(...c), o(...c);
  }, e.mouseInteractionCb = (...c) => {
    t.mouseInteraction && t.mouseInteraction(...c), r(...c);
  }, e.scrollCb = (...c) => {
    t.scroll && t.scroll(...c), u(...c);
  }, e.viewportResizeCb = (...c) => {
    t.viewportResize && t.viewportResize(...c), h(...c);
  }, e.inputCb = (...c) => {
    t.input && t.input(...c), m(...c);
  }, e.mediaInteractionCb = (...c) => {
    t.mediaInteaction && t.mediaInteaction(...c), l(...c);
  }, e.styleSheetRuleCb = (...c) => {
    t.styleSheetRule && t.styleSheetRule(...c), d(...c);
  }, e.styleDeclarationCb = (...c) => {
    t.styleDeclaration && t.styleDeclaration(...c), i(...c);
  }, e.canvasMutationCb = (...c) => {
    t.canvasMutation && t.canvasMutation(...c), f(...c);
  }, e.fontCb = (...c) => {
    t.font && t.font(...c), a(...c);
  }, e.selectionCb = (...c) => {
    t.selection && t.selection(...c), n(...c);
  }, e.customElementCb = (...c) => {
    t.customElement && t.customElement(...c), p(...c);
  };
}
function Wa(e, t = {}) {
  const s = e.doc.defaultView;
  if (!s)
    return () => {
    };
  Ba(e, t);
  let o, r = () => {
  };
  e.recordDOM && ([o, r] = wn(e, e.doc));
  const u = Na(e), h = ka(e), m = bn(e), l = Pa(e, {
    win: s
  }), d = _a(e), i = Ua(e);
  let f = () => {
  }, a = () => {
  }, n = () => {
  }, p = () => {
  };
  e.recordDOM && (f = Da(e, { win: s }), a = Sn(e, e.doc), n = Ta(e, {
    win: s
  }), e.collectFonts && (p = $a(e)));
  const c = Fa(e), g = za(e), v = [];
  for (const b of e.plugins)
    v.push(
      b.observer(b.callback, s, b.options)
    );
  return D(() => {
    Ce.forEach((b) => b.reset()), o?.disconnect(), r(), u(), h(), m(), l(), d(), i(), f(), a(), n(), p(), c(), g(), v.forEach((b) => b());
  });
}
function Xe(e) {
  return typeof window[e] < "u";
}
function Ke(e) {
  return !!(typeof window[e] < "u" && // Note: Generally, this check _shouldn't_ be necessary
  // However, in some scenarios (e.g. jsdom) this can sometimes fail, so we check for it here
  window[e].prototype && "insertRule" in window[e].prototype && "deleteRule" in window[e].prototype);
}
class yi {
  constructor(t) {
    A(this, "iframeIdToRemoteIdMap", /* @__PURE__ */ new WeakMap()), A(this, "iframeRemoteIdToIdMap", /* @__PURE__ */ new WeakMap()), this.generateIdFn = t;
  }
  getId(t, s, o, r) {
    const u = o || this.getIdToRemoteIdMap(t), h = r || this.getRemoteIdToIdMap(t);
    let m = u.get(s);
    return m || (m = this.generateIdFn(), u.set(s, m), h.set(m, s)), m;
  }
  getIds(t, s) {
    const o = this.getIdToRemoteIdMap(t), r = this.getRemoteIdToIdMap(t);
    return s.map(
      (u) => this.getId(t, u, o, r)
    );
  }
  getRemoteId(t, s, o) {
    const r = o || this.getRemoteIdToIdMap(t);
    if (typeof s != "number") return s;
    const u = r.get(s);
    return u || -1;
  }
  getRemoteIds(t, s) {
    const o = this.getRemoteIdToIdMap(t);
    return s.map((r) => this.getRemoteId(t, r, o));
  }
  reset(t) {
    if (!t) {
      this.iframeIdToRemoteIdMap = /* @__PURE__ */ new WeakMap(), this.iframeRemoteIdToIdMap = /* @__PURE__ */ new WeakMap();
      return;
    }
    this.iframeIdToRemoteIdMap.delete(t), this.iframeRemoteIdToIdMap.delete(t);
  }
  getIdToRemoteIdMap(t) {
    let s = this.iframeIdToRemoteIdMap.get(t);
    return s || (s = /* @__PURE__ */ new Map(), this.iframeIdToRemoteIdMap.set(t, s)), s;
  }
  getRemoteIdToIdMap(t) {
    let s = this.iframeRemoteIdToIdMap.get(t);
    return s || (s = /* @__PURE__ */ new Map(), this.iframeRemoteIdToIdMap.set(t, s)), s;
  }
}
class qa {
  constructor(t) {
    A(this, "iframes", /* @__PURE__ */ new WeakMap()), A(this, "crossOriginIframeMap", /* @__PURE__ */ new WeakMap()), A(this, "crossOriginIframeMirror", new yi($i)), A(this, "crossOriginIframeStyleMirror"), A(this, "crossOriginIframeRootIdMap", /* @__PURE__ */ new WeakMap()), A(this, "mirror"), A(this, "mutationCb"), A(this, "wrappedEmit"), A(this, "loadListener"), A(this, "stylesheetManager"), A(this, "recordCrossOriginIframes"), this.mutationCb = t.mutationCb, this.wrappedEmit = t.wrappedEmit, this.stylesheetManager = t.stylesheetManager, this.recordCrossOriginIframes = t.recordCrossOriginIframes, this.crossOriginIframeStyleMirror = new yi(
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
  attachIframe(t, s) {
    var o, r;
    this.mutationCb({
      adds: [
        {
          parentId: this.mirror.getId(t),
          nextId: null,
          node: s
        }
      ],
      removes: [],
      texts: [],
      attributes: [],
      isAttachIframe: !0
    }), this.recordCrossOriginIframes && ((o = t.contentWindow) == null || o.addEventListener(
      "message",
      this.handleMessage.bind(this)
    )), (r = this.loadListener) == null || r.call(this, t), t.contentDocument && t.contentDocument.adoptedStyleSheets && t.contentDocument.adoptedStyleSheets.length > 0 && this.stylesheetManager.adoptStyleSheets(
      t.contentDocument.adoptedStyleSheets,
      this.mirror.getId(t.contentDocument)
    );
  }
  handleMessage(t) {
    const s = t;
    if (s.data.type !== "rrweb" || // To filter out the rrweb messages which are forwarded by some sites.
    s.origin !== s.data.origin || !t.source) return;
    const r = this.crossOriginIframeMap.get(t.source);
    if (!r) return;
    const u = this.transformCrossOriginEvent(
      r,
      s.data.event
    );
    u && this.wrappedEmit(
      u,
      s.data.isCheckout
    );
  }
  transformCrossOriginEvent(t, s) {
    var o;
    switch (s.type) {
      case T.FullSnapshot: {
        this.crossOriginIframeMirror.reset(t), this.crossOriginIframeStyleMirror.reset(t), this.replaceIdOnNode(s.data.node, t);
        const r = s.data.node.id;
        return this.crossOriginIframeRootIdMap.set(t, r), this.patchRootIdOnNode(s.data.node, r), {
          timestamp: s.timestamp,
          type: T.IncrementalSnapshot,
          data: {
            source: _.Mutation,
            adds: [
              {
                parentId: this.mirror.getId(t),
                nextId: null,
                node: s.data.node
              }
            ],
            removes: [],
            texts: [],
            attributes: [],
            isAttachIframe: !0
          }
        };
      }
      case T.Meta:
      case T.Load:
      case T.DomContentLoaded:
        return !1;
      case T.Plugin:
        return s;
      case T.Custom:
        return this.replaceIds(
          s.data.payload,
          t,
          ["id", "parentId", "previousId", "nextId"]
        ), s;
      case T.IncrementalSnapshot:
        switch (s.data.source) {
          case _.Mutation:
            return s.data.adds.forEach((r) => {
              this.replaceIds(r, t, [
                "parentId",
                "nextId",
                "previousId"
              ]), this.replaceIdOnNode(r.node, t);
              const u = this.crossOriginIframeRootIdMap.get(t);
              u && this.patchRootIdOnNode(r.node, u);
            }), s.data.removes.forEach((r) => {
              this.replaceIds(r, t, ["parentId", "id"]);
            }), s.data.attributes.forEach((r) => {
              this.replaceIds(r, t, ["id"]);
            }), s.data.texts.forEach((r) => {
              this.replaceIds(r, t, ["id"]);
            }), s;
          case _.Drag:
          case _.TouchMove:
          case _.MouseMove:
            return s.data.positions.forEach((r) => {
              this.replaceIds(r, t, ["id"]);
            }), s;
          case _.ViewportResize:
            return !1;
          case _.MediaInteraction:
          case _.MouseInteraction:
          case _.Scroll:
          case _.CanvasMutation:
          case _.Input:
            return this.replaceIds(s.data, t, ["id"]), s;
          case _.StyleSheetRule:
          case _.StyleDeclaration:
            return this.replaceIds(s.data, t, ["id"]), this.replaceStyleIds(s.data, t, ["styleId"]), s;
          case _.Font:
            return s;
          case _.Selection:
            return s.data.ranges.forEach((r) => {
              this.replaceIds(r, t, ["start", "end"]);
            }), s;
          case _.AdoptedStyleSheet:
            return this.replaceIds(s.data, t, ["id"]), this.replaceStyleIds(s.data, t, ["styleIds"]), (o = s.data.styles) == null || o.forEach((r) => {
              this.replaceStyleIds(r, t, ["styleId"]);
            }), s;
        }
    }
    return !1;
  }
  replace(t, s, o, r) {
    for (const u of r)
      !Array.isArray(s[u]) && typeof s[u] != "number" || (Array.isArray(s[u]) ? s[u] = t.getIds(
        o,
        s[u]
      ) : s[u] = t.getId(o, s[u]));
    return s;
  }
  replaceIds(t, s, o) {
    return this.replace(this.crossOriginIframeMirror, t, s, o);
  }
  replaceStyleIds(t, s, o) {
    return this.replace(this.crossOriginIframeStyleMirror, t, s, o);
  }
  replaceIdOnNode(t, s) {
    this.replaceIds(t, s, ["id", "rootId"]), "childNodes" in t && t.childNodes.forEach((o) => {
      this.replaceIdOnNode(o, s);
    });
  }
  patchRootIdOnNode(t, s) {
    t.type !== gn.Document && !t.rootId && (t.rootId = s), "childNodes" in t && t.childNodes.forEach((o) => {
      this.patchRootIdOnNode(o, s);
    });
  }
}
class ja {
  constructor(t) {
    A(this, "shadowDoms", /* @__PURE__ */ new WeakSet()), A(this, "mutationCb"), A(this, "scrollCb"), A(this, "bypassOptions"), A(this, "mirror"), A(this, "restoreHandlers", []), this.mutationCb = t.mutationCb, this.scrollCb = t.scrollCb, this.bypassOptions = t.bypassOptions, this.mirror = t.mirror, this.init();
  }
  init() {
    this.reset(), this.patchAttachShadow(Element, document);
  }
  addShadowRoot(t, s) {
    if (!De(t) || this.shadowDoms.has(t)) return;
    this.shadowDoms.add(t);
    const [o] = wn(
      {
        ...this.bypassOptions,
        doc: s,
        mutationCb: this.mutationCb,
        mirror: this.mirror,
        shadowDomManager: this
      },
      t
    );
    this.restoreHandlers.push(() => o.disconnect()), this.restoreHandlers.push(
      bn({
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
        this.mirror.getId(L.host(t))
      ), this.restoreHandlers.push(
        Sn(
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
  patchAttachShadow(t, s) {
    const o = this;
    this.restoreHandlers.push(
      Oe(
        t.prototype,
        "attachShadow",
        function(r) {
          return function(u) {
            const h = r.call(this, u), m = L.shadowRoot(this);
            return m && mn(this) && o.addShadowRoot(m, s), h;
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
var ke = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789+/", Ha = typeof Uint8Array > "u" ? [] : new Uint8Array(256);
for (var Qe = 0; Qe < ke.length; Qe++)
  Ha[ke.charCodeAt(Qe)] = Qe;
var Va = function(e) {
  var t = new Uint8Array(e), s, o = t.length, r = "";
  for (s = 0; s < o; s += 3)
    r += ke[t[s] >> 2], r += ke[(t[s] & 3) << 4 | t[s + 1] >> 4], r += ke[(t[s + 1] & 15) << 2 | t[s + 2] >> 6], r += ke[t[s + 2] & 63];
  return o % 3 === 2 ? r = r.substring(0, r.length - 1) + "=" : o % 3 === 1 && (r = r.substring(0, r.length - 2) + "=="), r;
};
const wi = /* @__PURE__ */ new Map();
function Ga(e, t) {
  let s = wi.get(e);
  return s || (s = /* @__PURE__ */ new Map(), wi.set(e, s)), s.has(t) || s.set(t, []), s.get(t);
}
const vn = (e, t, s) => {
  if (!e || !(xn(e, t) || typeof e == "object"))
    return;
  const o = e.constructor.name, r = Ga(s, o);
  let u = r.indexOf(e);
  return u === -1 && (u = r.length, r.push(e)), u;
};
function Ze(e, t, s) {
  if (e instanceof Array)
    return e.map((o) => Ze(o, t, s));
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
    const o = e.constructor.name, r = Va(e);
    return {
      rr_type: o,
      base64: r
    };
  } else {
    if (e instanceof DataView)
      return {
        rr_type: e.constructor.name,
        args: [
          Ze(e.buffer, t, s),
          e.byteOffset,
          e.byteLength
        ]
      };
    if (e instanceof HTMLImageElement) {
      const o = e.constructor.name, { src: r } = e;
      return {
        rr_type: o,
        src: r
      };
    } else if (e instanceof HTMLCanvasElement) {
      const o = "HTMLImageElement", r = e.toDataURL();
      return {
        rr_type: o,
        src: r
      };
    } else {
      if (e instanceof ImageData)
        return {
          rr_type: e.constructor.name,
          args: [Ze(e.data, t, s), e.width, e.height]
        };
      if (xn(e, t) || typeof e == "object") {
        const o = e.constructor.name, r = vn(e, t, s);
        return {
          rr_type: o,
          index: r
        };
      }
    }
  }
  return e;
}
const Cn = (e, t, s) => e.map((o) => Ze(o, t, s)), xn = (e, t) => !![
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
function Ja(e, t, s, o) {
  const r = [], u = Object.getOwnPropertyNames(
    t.CanvasRenderingContext2D.prototype
  );
  for (const h of u)
    try {
      if (typeof t.CanvasRenderingContext2D.prototype[h] != "function")
        continue;
      const m = Oe(
        t.CanvasRenderingContext2D.prototype,
        h,
        function(l) {
          return function(...d) {
            return te(this.canvas, s, o, !0) || setTimeout(() => {
              const i = Cn(d, t, this);
              e(this.canvas, {
                type: Pe["2D"],
                property: h,
                args: i
              });
            }, 0), l.apply(this, d);
          };
        }
      );
      r.push(m);
    } catch {
      const m = wt(
        t.CanvasRenderingContext2D.prototype,
        h,
        {
          set(l) {
            e(this.canvas, {
              type: Pe["2D"],
              property: h,
              args: [l],
              setter: !0
            });
          }
        }
      );
      r.push(m);
    }
  return () => {
    r.forEach((h) => h());
  };
}
function Ya(e) {
  return e === "experimental-webgl" ? "webgl" : e;
}
function bi(e, t, s, o) {
  const r = [];
  try {
    const u = Oe(
      e.HTMLCanvasElement.prototype,
      "getContext",
      function(h) {
        return function(m, ...l) {
          if (!te(this, t, s, !0)) {
            const d = Ya(m);
            if ("__context" in this || (this.__context = d), o && ["webgl", "webgl2"].includes(d))
              if (l[0] && typeof l[0] == "object") {
                const i = l[0];
                i.preserveDrawingBuffer || (i.preserveDrawingBuffer = !0);
              } else
                l.splice(0, 1, {
                  preserveDrawingBuffer: !0
                });
          }
          return h.apply(this, [m, ...l]);
        };
      }
    );
    r.push(u);
  } catch {
    console.error("failed to patch HTMLCanvasElement.prototype.getContext");
  }
  return () => {
    r.forEach((u) => u());
  };
}
function Si(e, t, s, o, r, u) {
  const h = [], m = Object.getOwnPropertyNames(e);
  for (const l of m)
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
        const d = Oe(
          e,
          l,
          function(i) {
            return function(...f) {
              const a = i.apply(this, f);
              if (vn(a, u, this), "tagName" in this.canvas && !te(this.canvas, o, r, !0)) {
                const n = Cn(f, u, this), p = {
                  type: t,
                  property: l,
                  args: n
                };
                s(this.canvas, p);
              }
              return a;
            };
          }
        );
        h.push(d);
      } catch {
        const d = wt(e, l, {
          set(i) {
            s(this.canvas, {
              type: t,
              property: l,
              args: [i],
              setter: !0
            });
          }
        });
        h.push(d);
      }
  return h;
}
function Xa(e, t, s, o) {
  const r = [];
  return typeof t.WebGLRenderingContext < "u" && r.push(
    ...Si(
      t.WebGLRenderingContext.prototype,
      Pe.WebGL,
      e,
      s,
      o,
      t
    )
  ), typeof t.WebGL2RenderingContext < "u" && r.push(
    ...Si(
      t.WebGL2RenderingContext.prototype,
      Pe.WebGL2,
      e,
      s,
      o,
      t
    )
  ), () => {
    r.forEach((u) => u());
  };
}
const Rn = `(function() {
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
`, vi = typeof self < "u" && self.Blob && new Blob([Rn], { type: "text/javascript;charset=utf-8" });
function Ka(e) {
  let t;
  try {
    if (t = vi && (self.URL || self.webkitURL).createObjectURL(vi), !t) throw "";
    const s = new Worker(t, {
      name: e?.name
    });
    return s.addEventListener("error", () => {
      (self.URL || self.webkitURL).revokeObjectURL(t);
    }), s;
  } catch {
    return new Worker(
      "data:text/javascript;charset=utf-8," + encodeURIComponent(Rn),
      {
        name: e?.name
      }
    );
  } finally {
    t && (self.URL || self.webkitURL).revokeObjectURL(t);
  }
}
class Qa {
  constructor(t) {
    A(this, "pendingCanvasMutations", /* @__PURE__ */ new Map()), A(this, "rafStamps", { latestId: 0, invokeId: null }), A(this, "mirror"), A(this, "mutationCb"), A(this, "resetObservers"), A(this, "frozen", !1), A(this, "locked", !1), A(this, "processMutation", (l, d) => {
      (this.rafStamps.invokeId && this.rafStamps.latestId !== this.rafStamps.invokeId || !this.rafStamps.invokeId) && (this.rafStamps.invokeId = this.rafStamps.latestId), this.pendingCanvasMutations.has(l) || this.pendingCanvasMutations.set(l, []), this.pendingCanvasMutations.get(l).push(d);
    });
    const {
      sampling: s = "all",
      win: o,
      blockClass: r,
      blockSelector: u,
      recordCanvas: h,
      dataURLOptions: m
    } = t;
    this.mutationCb = t.mutationCb, this.mirror = t.mirror, h && s === "all" && this.initCanvasMutationObserver(o, r, u), h && typeof s == "number" && this.initCanvasFPSObserver(s, o, r, u, {
      dataURLOptions: m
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
  initCanvasFPSObserver(t, s, o, r, u) {
    const h = bi(
      s,
      o,
      r,
      !0
    ), m = /* @__PURE__ */ new Map(), l = new Ka();
    l.onmessage = (p) => {
      const { id: c } = p.data;
      if (m.set(c, !1), !("base64" in p.data)) return;
      const { base64: g, type: v, width: b, height: S } = p.data;
      this.mutationCb({
        id: c,
        type: Pe["2D"],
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
    const d = 1e3 / t;
    let i = 0, f;
    const a = () => {
      const p = [];
      return s.document.querySelectorAll("canvas").forEach((c) => {
        te(c, o, r, !0) || p.push(c);
      }), p;
    }, n = (p) => {
      if (i && p - i < d) {
        f = requestAnimationFrame(n);
        return;
      }
      i = p, a().forEach(async (c) => {
        var g;
        const v = this.mirror.getId(c);
        if (m.get(v) || c.width === 0 || c.height === 0) return;
        if (m.set(v, !0), ["webgl", "webgl2"].includes(c.__context)) {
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
            dataURLOptions: u.dataURLOptions
          },
          [b]
        );
      }), f = requestAnimationFrame(n);
    };
    f = requestAnimationFrame(n), this.resetObservers = () => {
      h(), cancelAnimationFrame(f);
    };
  }
  initCanvasMutationObserver(t, s, o) {
    this.startRAFTimestamping(), this.startPendingCanvasMutationFlusher();
    const r = bi(
      t,
      s,
      o,
      !1
    ), u = Ja(
      this.processMutation.bind(this),
      t,
      s,
      o
    ), h = Xa(
      this.processMutation.bind(this),
      t,
      s,
      o
    );
    this.resetObservers = () => {
      r(), u(), h();
    };
  }
  startPendingCanvasMutationFlusher() {
    requestAnimationFrame(() => this.flushPendingCanvasMutations());
  }
  startRAFTimestamping() {
    const t = (s) => {
      this.rafStamps.latestId = s, requestAnimationFrame(t);
    };
    requestAnimationFrame(t);
  }
  flushPendingCanvasMutations() {
    this.pendingCanvasMutations.forEach(
      (t, s) => {
        const o = this.mirror.getId(s);
        this.flushPendingCanvasMutationFor(s, o);
      }
    ), requestAnimationFrame(() => this.flushPendingCanvasMutations());
  }
  flushPendingCanvasMutationFor(t, s) {
    if (this.frozen || this.locked)
      return;
    const o = this.pendingCanvasMutations.get(t);
    if (!o || s === -1) return;
    const r = o.map((h) => {
      const { type: m, ...l } = h;
      return l;
    }), { type: u } = o[0];
    this.mutationCb({ id: s, type: u, commands: r }), this.pendingCanvasMutations.delete(t);
  }
}
class Za {
  constructor(t) {
    A(this, "trackedLinkElements", /* @__PURE__ */ new WeakSet()), A(this, "mutationCb"), A(this, "adoptedStyleSheetCb"), A(this, "styleMirror", new xa()), this.mutationCb = t.mutationCb, this.adoptedStyleSheetCb = t.adoptedStyleSheetCb;
  }
  attachLinkElement(t, s) {
    "_cssText" in s.attributes && this.mutationCb({
      adds: [],
      removes: [],
      texts: [],
      attributes: [
        {
          id: s.id,
          attributes: s.attributes
        }
      ]
    }), this.trackLinkElement(t);
  }
  trackLinkElement(t) {
    this.trackedLinkElements.has(t) || (this.trackedLinkElements.add(t), this.trackStylesheetInLinkElement(t));
  }
  adoptStyleSheets(t, s) {
    if (t.length === 0) return;
    const o = {
      id: s,
      styleIds: []
    }, r = [];
    for (const u of t) {
      let h;
      this.styleMirror.has(u) ? h = this.styleMirror.getId(u) : (h = this.styleMirror.add(u), r.push({
        styleId: h,
        rules: Array.from(u.rules || CSSRule, (m, l) => ({
          rule: _i(m, u.href),
          index: l
        }))
      })), o.styleIds.push(h);
    }
    r.length > 0 && (o.styles = r), this.adoptedStyleSheetCb(o);
  }
  reset() {
    this.styleMirror.reset(), this.trackedLinkElements = /* @__PURE__ */ new WeakSet();
  }
  // TODO: take snapshot on stylesheet reload by applying event listener
  trackStylesheetInLinkElement(t) {
  }
}
class el {
  constructor() {
    A(this, "nodeMap", /* @__PURE__ */ new WeakMap()), A(this, "active", !1);
  }
  inOtherBuffer(t, s) {
    const o = this.nodeMap.get(t);
    return o && Array.from(o).some((r) => r !== s);
  }
  add(t, s) {
    this.active || (this.active = !0, requestAnimationFrame(() => {
      this.nodeMap = /* @__PURE__ */ new WeakMap(), this.active = !1;
    })), this.nodeMap.set(t, (this.nodeMap.get(t) || /* @__PURE__ */ new Set()).add(s));
  }
  destroy() {
  }
}
let V, et, Er, at = !1;
try {
  if (Array.from([1], (e) => e * 2)[0] !== 2) {
    const e = document.createElement("iframe");
    document.body.appendChild(e), Array.from = ((es = e.contentWindow) == null ? void 0 : es.Array.from) || Array.from, document.body.removeChild(e);
  }
} catch (e) {
  console.debug("Unable to override Array.from", e);
}
const fe = ro();
function me(e = {}) {
  const {
    emit: t,
    checkoutEveryNms: s,
    checkoutEveryNth: o,
    blockClass: r = "rr-block",
    blockSelector: u = null,
    ignoreClass: h = "rr-ignore",
    ignoreSelector: m = null,
    maskTextClass: l = "rr-mask",
    maskTextSelector: d = null,
    inlineStylesheet: i = !0,
    maskAllInputs: f,
    maskInputOptions: a,
    slimDOMOptions: n,
    maskInputFn: p,
    maskTextFn: c,
    hooks: g,
    packFn: v,
    sampling: b = {},
    dataURLOptions: S = {},
    mousemoveWait: x,
    recordDOM: w = !0,
    recordCanvas: y = !1,
    recordCrossOriginIframes: C = !1,
    recordAfter: O = e.recordAfter === "DOMContentLoaded" ? e.recordAfter : "load",
    userTriggeredOnInput: I = !1,
    collectFonts: E = !1,
    inlineImages: k = !1,
    plugins: N,
    keepIframeSrcFn: R = () => !1,
    ignoreCSSAttributes: ue = /* @__PURE__ */ new Set([]),
    errorHandler: se
  } = e;
  Ia(se);
  const $ = C ? window.parent === window : !0;
  let U = !1;
  if (!$)
    try {
      window.parent.document && (U = !1);
    } catch {
      U = !0;
    }
  if ($ && !t)
    throw new Error("emit function is required");
  if (!$ && !U)
    return () => {
    };
  x !== void 0 && b.mousemove === void 0 && (b.mousemove = x), fe.reset();
  const G = f === !0 ? {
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
  } : a !== void 0 ? a : { password: !0 }, K = Wi(n);
  Ca();
  let J, F = 0;
  const ye = (P) => {
    for (const Y of N || [])
      Y.eventProcessor && (P = Y.eventProcessor(P));
    return v && // Disable packing events which will be emitted to parent frames.
    !U && (P = v(P)), P;
  };
  V = (P, Y) => {
    var z;
    const H = P;
    if (H.timestamp = Ue(), (z = Ce[0]) != null && z.isFrozen() && H.type !== T.FullSnapshot && !(H.type === T.IncrementalSnapshot && H.data.source === _.Mutation) && Ce.forEach((ie) => ie.unfreeze()), $)
      t?.(ye(H), Y);
    else if (U) {
      const ie = {
        type: "rrweb",
        event: ye(H),
        origin: window.location.origin,
        isCheckout: Y
      };
      window.parent.postMessage(ie, "*");
    }
    if (H.type === T.FullSnapshot)
      J = H, F = 0;
    else if (H.type === T.IncrementalSnapshot) {
      if (H.data.source === _.Mutation && H.data.isAttachIframe)
        return;
      F++;
      const ie = o && F >= o, B = s && H.timestamp - J.timestamp > s;
      (ie || B) && et(!0);
    }
  };
  const M = (P) => {
    V({
      type: T.IncrementalSnapshot,
      data: {
        source: _.Mutation,
        ...P
      }
    });
  }, de = (P) => V({
    type: T.IncrementalSnapshot,
    data: {
      source: _.Scroll,
      ...P
    }
  }), ae = (P) => V({
    type: T.IncrementalSnapshot,
    data: {
      source: _.CanvasMutation,
      ...P
    }
  }), Le = (P) => V({
    type: T.IncrementalSnapshot,
    data: {
      source: _.AdoptedStyleSheet,
      ...P
    }
  }), Z = new Za({
    mutationCb: M,
    adoptedStyleSheetCb: Le
  }), ce = new qa({
    mirror: fe,
    mutationCb: M,
    stylesheetManager: Z,
    recordCrossOriginIframes: C,
    wrappedEmit: V
  });
  for (const P of N || [])
    P.getMirror && P.getMirror({
      nodeMirror: fe,
      crossOriginIframeMirror: ce.crossOriginIframeMirror,
      crossOriginIframeStyleMirror: ce.crossOriginIframeStyleMirror
    });
  const ve = new el();
  Er = new Qa({
    recordCanvas: y,
    mutationCb: ae,
    win: window,
    blockClass: r,
    blockSelector: u,
    mirror: fe,
    sampling: b.canvas,
    dataURLOptions: S
  });
  const we = new ja({
    mutationCb: M,
    scrollCb: de,
    bypassOptions: {
      blockClass: r,
      blockSelector: u,
      maskTextClass: l,
      maskTextSelector: d,
      inlineStylesheet: i,
      maskInputOptions: G,
      dataURLOptions: S,
      maskTextFn: c,
      maskInputFn: p,
      recordCanvas: y,
      inlineImages: k,
      sampling: b,
      slimDOMOptions: K,
      iframeManager: ce,
      stylesheetManager: Z,
      canvasManager: Er,
      keepIframeSrcFn: R,
      processedNodeManager: ve
    },
    mirror: fe
  });
  et = (P = !1) => {
    if (!w)
      return;
    V(
      {
        type: T.Meta,
        data: {
          href: window.location.href,
          width: un(),
          height: ln()
        }
      },
      P
    ), Z.reset(), we.init(), Ce.forEach((z) => z.lock());
    const Y = Ao(document, {
      mirror: fe,
      blockClass: r,
      blockSelector: u,
      maskTextClass: l,
      maskTextSelector: d,
      inlineStylesheet: i,
      maskAllInputs: G,
      maskTextFn: c,
      maskInputFn: p,
      slimDOM: K,
      dataURLOptions: S,
      recordCanvas: y,
      inlineImages: k,
      onSerialize: (z) => {
        hn(z, fe) && ce.addIframe(z), pn(z, fe) && Z.trackLinkElement(z), Pr(z) && we.addShadowRoot(L.shadowRoot(z), document);
      },
      onIframeLoad: (z, H) => {
        ce.attachIframe(z, H), we.observeAttachShadow(z);
      },
      onStylesheetLoad: (z, H) => {
        Z.attachLinkElement(z, H);
      },
      keepIframeSrcFn: R
    });
    if (!Y)
      return console.warn("Failed to snapshot the document");
    V(
      {
        type: T.FullSnapshot,
        data: {
          node: Y,
          initialOffset: an(window)
        }
      },
      P
    ), Ce.forEach((z) => z.unlock()), document.adoptedStyleSheets && document.adoptedStyleSheets.length > 0 && Z.adoptStyleSheets(
      document.adoptedStyleSheets,
      fe.getId(document)
    );
  };
  try {
    const P = [], Y = (H) => {
      var ie;
      return D(Wa)(
        {
          mutationCb: M,
          mousemoveCb: (B, St) => V({
            type: T.IncrementalSnapshot,
            data: {
              source: St,
              positions: B
            }
          }),
          mouseInteractionCb: (B) => V({
            type: T.IncrementalSnapshot,
            data: {
              source: _.MouseInteraction,
              ...B
            }
          }),
          scrollCb: de,
          viewportResizeCb: (B) => V({
            type: T.IncrementalSnapshot,
            data: {
              source: _.ViewportResize,
              ...B
            }
          }),
          inputCb: (B) => V({
            type: T.IncrementalSnapshot,
            data: {
              source: _.Input,
              ...B
            }
          }),
          mediaInteractionCb: (B) => V({
            type: T.IncrementalSnapshot,
            data: {
              source: _.MediaInteraction,
              ...B
            }
          }),
          styleSheetRuleCb: (B) => V({
            type: T.IncrementalSnapshot,
            data: {
              source: _.StyleSheetRule,
              ...B
            }
          }),
          styleDeclarationCb: (B) => V({
            type: T.IncrementalSnapshot,
            data: {
              source: _.StyleDeclaration,
              ...B
            }
          }),
          canvasMutationCb: ae,
          fontCb: (B) => V({
            type: T.IncrementalSnapshot,
            data: {
              source: _.Font,
              ...B
            }
          }),
          selectionCb: (B) => {
            V({
              type: T.IncrementalSnapshot,
              data: {
                source: _.Selection,
                ...B
              }
            });
          },
          customElementCb: (B) => {
            V({
              type: T.IncrementalSnapshot,
              data: {
                source: _.CustomElement,
                ...B
              }
            });
          },
          blockClass: r,
          ignoreClass: h,
          ignoreSelector: m,
          maskTextClass: l,
          maskTextSelector: d,
          maskInputOptions: G,
          inlineStylesheet: i,
          sampling: b,
          recordDOM: w,
          recordCanvas: y,
          inlineImages: k,
          userTriggeredOnInput: I,
          collectFonts: E,
          doc: H,
          maskInputFn: p,
          maskTextFn: c,
          keepIframeSrcFn: R,
          blockSelector: u,
          slimDOMOptions: K,
          dataURLOptions: S,
          mirror: fe,
          iframeManager: ce,
          stylesheetManager: Z,
          shadowDomManager: we,
          processedNodeManager: ve,
          canvasManager: Er,
          ignoreCSSAttributes: ue,
          plugins: ((ie = N?.filter((B) => B.observer)) == null ? void 0 : ie.map((B) => ({
            observer: B.observer,
            options: B.options,
            callback: (St) => V({
              type: T.Plugin,
              data: {
                plugin: B.name,
                payload: St
              }
            })
          }))) || []
        },
        g
      );
    };
    ce.addLoadListener((H) => {
      try {
        P.push(Y(H.contentDocument));
      } catch (ie) {
        console.warn(ie);
      }
    });
    const z = () => {
      et(), P.push(Y(document)), at = !0;
    };
    return ["interactive", "complete"].includes(document.readyState) ? z() : (P.push(
      ee("DOMContentLoaded", () => {
        V({
          type: T.DomContentLoaded,
          data: {}
        }), O === "DOMContentLoaded" && z();
      })
    ), P.push(
      ee(
        "load",
        () => {
          V({
            type: T.Load,
            data: {}
          }), O === "load" && z();
        },
        window
      )
    )), () => {
      P.forEach((H) => {
        try {
          H();
        } catch (ie) {
          String(ie).toLowerCase().includes("cross-origin") || console.warn(ie);
        }
      }), ve.destroy(), at = !1, Aa();
    };
  } catch (P) {
    console.warn(P);
  }
}
me.addCustomEvent = (e, t) => {
  if (!at)
    throw new Error("please add custom event after start recording");
  V({
    type: T.Custom,
    data: {
      tag: e,
      payload: t
    }
  });
};
me.freezePage = () => {
  Ce.forEach((e) => e.freeze());
};
me.takeFullSnapshot = (e) => {
  if (!at)
    throw new Error("please take full snapshot after start recording");
  et(e);
};
me.mirror = fe;
var Ci;
(function(e) {
  e[e.NotStarted = 0] = "NotStarted", e[e.Running = 1] = "Running", e[e.Stopped = 2] = "Stopped";
})(Ci || (Ci = {}));
const { addCustomEvent: Gl } = me, { freezePage: Jl } = me, { takeFullSnapshot: Yl } = me, tl = "inputs", rl = "off";
function sl(e) {
  const t = {
    "tamp.masking.level": tl,
    "tamp.identity.mode": rl
  }, s = e.environment?.trim(), o = e.version?.trim();
  s && (t["deployment.environment"] = s), o && (t["service.version"] = o);
  const r = Math.round(e.viewportWidth ?? 0), u = Math.round(e.viewportHeight ?? 0);
  return r > 0 && u > 0 && (t["browser.viewport"] = `${r}x${u}`), t;
}
const il = "tamp.console", nl = "tamp.network";
function bt(e, t) {
  try {
    const s = new URL(e, t);
    return s.origin === t ? s.pathname : `${s.origin}${s.pathname}`;
  } catch {
    return "(invalid url)";
  }
}
const ol = ["/ingest/replay", "/ingest/client"];
function al(e, t, s = []) {
  try {
    const o = new URL(e, t);
    return o.origin === t && ol.some((r) => o.pathname.startsWith(r)) ? !1 : !s.some((r) => {
      try {
        const u = new URL(r, t);
        return o.origin === u.origin && o.pathname.startsWith(u.pathname);
      } catch {
        return !1;
      }
    });
  } catch {
    return !0;
  }
}
function ll(e, t) {
  try {
    const s = new URL(e, t);
    return s.origin === t && s.pathname.startsWith("/api/");
  } catch {
    return !1;
  }
}
function xi(e) {
  return Array.from(e, (t) => t.toString(16).padStart(2, "0")).join("");
}
function ul(e = (t) => crypto.getRandomValues(new Uint8Array(t))) {
  let t = xi(e(16)), s = xi(e(8));
  return /^0+$/.test(t) && (t = "0".repeat(31) + "1"), /^0+$/.test(s) && (s = "0".repeat(15) + "1"), { header: `00-${t}-${s}-01`, traceId: t };
}
const cl = /^[\da-f]{2}-([\da-f]{32})-[\da-f]{16}-[\da-f]{2}$/i;
function fl(e, t, s) {
  const o = e.fetch, r = s.now ?? (() => performance.now()), u = s.mint ?? (() => ul()), h = async (m, l) => {
    const d = m instanceof Request ? m : new URL(String(m), s.base ?? s.origin), i = new Request(d, l);
    if (!al(i.url, s.origin, s.unrecorded)) return o(i);
    let f = i.headers.get("traceparent")?.match(cl)?.[1]?.toLowerCase();
    if (!f && ll(i.url, s.origin)) {
      const p = u();
      i.headers.set("traceparent", p.header), f = p.traceId;
    }
    const a = { method: i.method.toUpperCase(), url: bt(i.url, s.origin), traceId: f }, n = r();
    try {
      const p = await o(i);
      return Ri(t, { ...a, status: p.status, durationMs: Math.max(0, r() - n) }), p;
    } catch (p) {
      throw Ri(t, { ...a, status: 0, durationMs: Math.max(0, r() - n) }), p;
    }
  };
  return e.fetch = h, () => {
    e.fetch === h && (e.fetch = o);
  };
}
function Ri(e, t) {
  try {
    e(t);
  } catch {
  }
}
const hl = ["log", "info", "warn", "error", "debug"], pl = 200, dl = 500, ml = String.raw`[\w.-]*?(?:password|passwd|secret|token|api[_-]?key|authorization|sess(?:ion)?[_-]?id|sid)`, Oi = /^(?:Basic|Bearer|Digest|Negotiate|NTLM)\s+/i, gl = new RegExp(
  String.raw`(?<![\w.-])(["']?)(${ml})\1(\s*[:=]\s*)(?:"((?:[^"\\]|\\.)*)"|'([^']*)'|((?:Basic|Bearer|Digest|Negotiate|NTLM)\s+)?([^\s,;"'&}\]]+))`,
  "gi"
);
function yl(e, t, s, o, r, u, h) {
  const m = `${t}${s}${t}${o}`;
  return r !== void 0 ? `${m}"${r.match(Oi)?.[0] ?? ""}[masked]"` : u !== void 0 ? `${m}'${u.match(Oi)?.[0] ?? ""}[masked]'` : `${m}${h ?? ""}[masked]`;
}
const wl = [
  [/\b(https?:\/\/[^\s?#"']+)\?[^\s#"']*/gi, "$1?[query]"],
  [/\bBearer\s+[^\s"']+/gi, "Bearer [token]"],
  [/\beyJ[\w-]+\.[\w-]+\.[\w-]+/g, "[token]"],
  [/[\w.+-]+@[\w-]+(?:\.[\w-]+)+/g, "[email]"],
  [/\b(?:\d[ -]?){12,18}\d\b/g, "[number]"],
  [/[A-Za-z0-9+/_=-]{32,}/g, "[token]"]
];
function _r(e) {
  let t = e.replace(gl, yl);
  for (const [s, o] of wl) t = t.replace(s, o);
  return t;
}
function Ei(e, t) {
  return e.length > t ? e.slice(0, t - 1) + "…" : e;
}
function bl(e) {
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
function Sl(e) {
  return Ei(e.map((t) => Ei(_r(bl(t)), pl)).join(" "), dl);
}
function vl(e, t) {
  const s = /* @__PURE__ */ new Map();
  let o = !1;
  for (const r of hl) {
    const u = e[r];
    typeof u == "function" && (s.set(r, u), e[r] = (...h) => {
      if (!o) {
        o = !0;
        try {
          t(r, Sl(h));
        } catch {
        } finally {
          o = !1;
        }
      }
      u.apply(e, h);
    });
  }
  return () => {
    for (const [r, u] of s) e[r] = u;
  };
}
const Cl = "/ingest/replay", xl = 5e3, Rl = 4;
function Ol(e) {
  const t = e;
  return t?.type === Rl && typeof t.data?.href == "string" ? { ...t, data: { ...t.data, href: bt(t.data.href, location.origin) } } : e;
}
function El(e, t = {}, s = {}) {
  const o = s.sessionId ?? crypto.randomUUID(), r = s.ingestUrl ?? Cl;
  let u = [];
  const h = sl({
    ...t,
    viewportWidth: window.innerWidth,
    viewportHeight: window.innerHeight
  });
  async function m(a = !1) {
    if (u.length === 0) return;
    const n = u;
    u = [];
    const p = JSON.stringify({
      sessionId: o,
      startUrl: bt(location.href, location.origin),
      userAgent: navigator.userAgent,
      attributes: h,
      events: n
    });
    try {
      await fetch(r, {
        method: "POST",
        headers: { "Content-Type": "application/json", "X-Tamp-Project-Key": e },
        body: p,
        keepalive: a
      });
    } catch {
      u = n.concat(u);
    }
  }
  const l = me({
    emit(a) {
      u.push(Ol(a));
    },
    maskAllInputs: !0
  }), d = [
    fl(globalThis, (a) => me.addCustomEvent(nl, a), {
      origin: location.origin,
      base: location.href,
      unrecorded: [r, ...s.unrecorded ?? []]
    }),
    vl(console, (a, n) => me.addCustomEvent(il, { level: a, message: n }))
  ], i = window.setInterval(() => void m(), xl), f = () => void m(!0);
  return window.addEventListener("beforeunload", f), {
    sessionId: o,
    stop() {
      window.clearInterval(i), window.removeEventListener("beforeunload", f);
      for (const a of d) a();
      l?.(), m(!0);
    }
  };
}
function On(e) {
  return e instanceof Error && (typeof e.name == "string" ? e.name.trim() : "") || void 0;
}
const Ml = 5e3, Mr = 25, Ir = 100, Il = 1e3, Al = 8e3, Nl = 256;
function Mi(e, t) {
  return e.length > t ? e.slice(0, t - 1) + "…" : e;
}
function Dr(e) {
  if (e instanceof Error) return e.message || e.name;
  if (typeof e == "string") return e;
  if (e === void 0) return "undefined";
  try {
    return JSON.stringify(e) ?? String(e);
  } catch {
    return String(e);
  }
}
function kl(e, t, s) {
  const o = {
    kind: e.kind?.trim() || "script",
    level: e.level === "warn" ? "warn" : "error",
    message: Mi(_r(e.message || "Unknown error"), Il),
    atUnixMs: s
  };
  e.stack && (o.stack = Mi(_r(e.stack), Al)), e.url && (o.url = bt(e.url, t));
  const r = typeof e.type == "string" ? e.type.trim() : "";
  return r && r.length <= Nl && (o.exceptionType = r), o;
}
function Pl(e, t) {
  const s = e.target;
  if (s && s !== t) {
    const r = typeof s.src == "string" && s.src ? s.src : typeof s.href == "string" && s.href ? s.href : null;
    if (r)
      return { kind: "script", message: `Failed to load ${typeof s.tagName == "string" ? s.tagName.toLowerCase() : "resource"}`, url: r };
  }
  if (e.error === void 0 && !e.message) return null;
  const o = e.error;
  return {
    kind: "script",
    message: o instanceof Error ? Dr(o) : e.message || Dr(o),
    stack: o instanceof Error ? o.stack ?? null : null,
    url: e.filename || null,
    type: On(o)
  };
}
function Ll(e) {
  return {
    kind: "unhandled",
    message: Dr(e),
    stack: e instanceof Error ? e.stack ?? null : null,
    type: On(e)
  };
}
function _l(e) {
  const t = e.now ?? (() => Date.now()), s = e.send ?? ((c, g) => globalThis.fetch(c, g));
  let o = [], r = !1;
  const u = {};
  e.serviceName && (u.serviceName = e.serviceName), e.serviceVersion && (u.serviceVersion = e.serviceVersion), e.environment && (u.deploymentEnvironment = e.environment);
  function h(c) {
    if (!r) {
      try {
        o.push(kl(c, e.origin, t()));
      } catch {
        return;
      }
      o.length > Ir && (o = o.slice(-Ir)), o.length >= Mr && m();
    }
  }
  async function m(c = !1) {
    if (o.length === 0) return;
    const g = o.slice(0, Mr);
    o = o.slice(Mr);
    try {
      await s(e.ingestUrl, {
        method: "POST",
        headers: { "Content-Type": "application/json", "X-Tamp-Project-Key": e.projectKey },
        body: JSON.stringify({ sessionId: e.sessionId(), userAgent: e.userAgent, ...u, events: g }),
        keepalive: c
      });
    } catch {
      o = g.concat(o).slice(0, Ir);
    }
  }
  const l = (c) => {
    const g = Pl(c, e.target);
    g && h(g);
  }, d = (c) => h(Ll(c.reason)), i = () => void m(!0), f = () => {
    e.doc?.visibilityState === "hidden" && m(!0);
  };
  e.target.addEventListener("error", l, !0), e.target.addEventListener("unhandledrejection", d), e.target.addEventListener("pagehide", i), e.doc?.addEventListener("visibilitychange", f);
  const a = e.setInterval ?? ((c, g) => globalThis.setInterval(c, g)), n = e.clearInterval ?? ((c) => globalThis.clearInterval(c)), p = a(() => void m(), Ml);
  return {
    report: h,
    flush: m,
    pending: () => o.length,
    stop() {
      r || (r = !0, n(p), e.target.removeEventListener("error", l, !0), e.target.removeEventListener("unhandledrejection", d), e.target.removeEventListener("pagehide", i), e.doc?.removeEventListener("visibilitychange", f), m(!0));
    }
  };
}
const Dl = "tamp_session_id", Ii = "tamp.observer.session", Tl = /^[A-Za-z0-9._-]{8,128}$/;
function Ul(e) {
  return typeof e == "string" && Tl.test(e);
}
function $l(e, t = () => crypto.randomUUID()) {
  try {
    const o = e?.getItem(Ii);
    if (Ul(o)) return o;
  } catch {
  }
  const s = t();
  try {
    e?.setItem(Ii, s);
  } catch {
  }
  return s;
}
function Fl(e, t) {
  return `${Dl}=${encodeURIComponent(e)}; Path=/; SameSite=Lax${t ? "; Secure" : ""}`;
}
function Ai(e, t, s) {
  try {
    e.cookie = Fl(t, s);
  } catch {
  }
}
const Ar = Symbol.for("tamp.observer.browser");
function Fe() {
  const e = globalThis;
  return e[Ar] ?? (e[Ar] = { sessionId: null, recording: null, errors: null, unlisten: null });
}
function zl(e) {
  if (!e || typeof e != "object") return null;
  const t = e, s = typeof t.projectKey == "string" ? t.projectKey.trim() : "";
  if (!s || typeof t.endpoint != "string") return null;
  const o = (r) => typeof r == "string" && r.trim() ? r.trim() : null;
  return {
    projectKey: s,
    endpoint: t.endpoint.trim().replace(/\/+$/, ""),
    serviceName: o(t.serviceName),
    environment: o(t.environment),
    version: o(t.version),
    replay: t.replay !== !1,
    errors: t.errors !== !1
  };
}
function Bl() {
  try {
    return globalThis.sessionStorage ?? null;
  } catch {
    return null;
  }
}
function En(e) {
  const t = Fe();
  if (t.sessionId) return t.sessionId;
  const s = zl(e);
  if (!s) return null;
  const o = $l(Bl()), r = location.protocol === "https:";
  Ai(document, o, r);
  const u = () => {
    document.visibilityState !== "hidden" && Ai(document, o, r);
  };
  document.addEventListener("visibilitychange", u), window.addEventListener("focus", u);
  const h = `${s.endpoint}/ingest/replay`, m = `${s.endpoint}/ingest/client`;
  return t.sessionId = o, t.unlisten = () => {
    document.removeEventListener("visibilitychange", u), window.removeEventListener("focus", u);
  }, s.errors && (t.errors = _l({
    target: window,
    doc: document,
    ingestUrl: m,
    projectKey: s.projectKey,
    sessionId: () => Fe().sessionId,
    origin: location.origin,
    userAgent: navigator.userAgent,
    serviceName: s.serviceName,
    serviceVersion: s.version,
    environment: s.environment
  })), s.replay && (t.recording = El(
    s.projectKey,
    { environment: s.environment, version: s.version },
    { sessionId: o, ingestUrl: h, unrecorded: [m] }
  )), o;
}
function Wl() {
  const e = Fe();
  e.recording?.stop(), e.errors?.stop(), e.unlisten?.(), e.recording = null, e.errors = null, e.unlisten = null, e.sessionId = null;
}
function ql() {
  return Fe().sessionId;
}
function jl(e) {
  !e || typeof e.message != "string" || Fe().errors?.report(e);
}
const Hl = "tamp-observer-config";
function Vl(e) {
  const s = e.getElementById(Hl)?.textContent?.trim();
  if (!s) return null;
  try {
    return JSON.parse(s);
  } catch {
    return null;
  }
}
function Mn(e = document) {
  try {
    return En(Vl(e));
  } catch {
    return null;
  }
}
function Xl() {
  Mn();
}
function Kl() {
  Mn();
}
globalThis.TampObserver = { start: En, stop: Wl, sessionId: ql, reportError: jl };
export {
  Hl as CONFIG_ELEMENT_ID,
  Mn as autoStart,
  Kl as beforeStart,
  Xl as beforeWebStart,
  Vl as readConfig,
  jl as reportError,
  ql as sessionId,
  En as start,
  Wl as stop
};
