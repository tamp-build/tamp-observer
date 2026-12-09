var lo = Object.defineProperty, uo = (e, t, s) => t in e ? lo(e, t, { enumerable: !0, configurable: !0, writable: !0, value: s }) : e[t] = s, A = (e, t, s) => uo(e, typeof t != "symbol" ? t + "" : t, s), ms, co = Object.defineProperty, fo = (e, t, s) => t in e ? co(e, t, { enumerable: !0, configurable: !0, writable: !0, value: s }) : e[t] = s, gs = (e, t, s) => fo(e, typeof t != "symbol" ? t + "" : t, s), K = /* @__PURE__ */ ((e) => (e[e.Document = 0] = "Document", e[e.DocumentType = 1] = "DocumentType", e[e.Element = 2] = "Element", e[e.Text = 3] = "Text", e[e.CDATA = 4] = "CDATA", e[e.Comment = 5] = "Comment", e))(K || {});
const ys = {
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
}, ws = {
  Node: ["contains", "getRootNode"],
  ShadowRoot: ["getSelection"],
  Element: [],
  MutationObserver: ["constructor"]
}, Xe = {}, sn = {}, ho = () => !!globalThis.Zone;
function Gr(e) {
  if (Xe[e])
    return Xe[e];
  const t = globalThis[e], s = t.prototype, i = e in ys ? ys[e] : void 0, r = !!(i && // @ts-expect-error 2345
  i.every(
    (d) => {
      var u, p;
      return !!((p = (u = Object.getOwnPropertyDescriptor(s, d)) == null ? void 0 : u.get) != null && p.toString().includes("[native code]"));
    }
  )), a = e in ws ? ws[e] : void 0, f = !!(a && a.every(
    // @ts-expect-error 2345
    (d) => {
      var u;
      return typeof s[d] == "function" && ((u = s[d]) == null ? void 0 : u.toString().includes("[native code]"));
    }
  ));
  if (r && f && !ho())
    return Xe[e] = t.prototype, t.prototype;
  try {
    const d = document.createElement("iframe");
    d.style.display = "none", document.body.appendChild(d);
    const u = d.contentWindow;
    if (!u) return t.prototype;
    const p = u[e].prototype;
    if (!p)
      return d.remove(), s;
    const n = navigator.userAgent;
    return n.includes("Safari") && !n.includes("Chrome") ? (d.classList.add("rr-block"), d.setAttribute("__rrwebUntaintedMutationObserver", ""), sn[e] = () => d.remove()) : d.remove(), Xe[e] = p;
  } catch {
    return s;
  }
}
const It = {};
function ne(e, t, s) {
  var i, r;
  const a = (i = It[e]) == null ? void 0 : i[s];
  if (a) return a.call(t);
  const f = Gr(e), d = (r = Object.getOwnPropertyDescriptor(
    f,
    s
  )) == null ? void 0 : r.get;
  return d ? ((It[e] || (It[e] = {}))[s] = d, d.call(t)) : t[s];
}
const At = {};
function nn(e, t, s) {
  const i = `${e}.${String(s)}`;
  if (At[i])
    return At[i].bind(
      t
    );
  const a = Gr(e)[s];
  return typeof a != "function" ? t[s] : (At[i] = a, a.bind(t));
}
function po(e) {
  return ne("Node", e, "ownerDocument");
}
function mo(e) {
  return ne("Node", e, "childNodes");
}
function go(e) {
  return ne("Node", e, "parentNode");
}
function yo(e) {
  return ne("Node", e, "parentElement");
}
function wo(e) {
  return ne("Node", e, "textContent");
}
function bo(e) {
  return ne("Node", e, "firstChild");
}
function So(e) {
  return ne("Node", e, "lastChild");
}
function vo(e) {
  return ne("Node", e, "nextSibling");
}
function Co(e) {
  return ne("Node", e, "previousSibling");
}
function xo(e, t) {
  return nn("Node", e, "contains")(t);
}
function Ro(e) {
  return nn("Node", e, "getRootNode")();
}
function Oo(e) {
  return !e || !("host" in e) ? null : ne("ShadowRoot", e, "host");
}
function Eo(e) {
  return e.styleSheets;
}
function Mo(e) {
  return !e || !("shadowRoot" in e) ? null : ne("Element", e, "shadowRoot");
}
function Io(e, t) {
  return ne("Element", e, "querySelector")(t);
}
function Ao(e, t) {
  return ne("Element", e, "querySelectorAll")(t);
}
function No() {
  return [
    Gr("MutationObserver").constructor,
    sn.MutationObserver ?? (() => {
    })
  ];
}
let on = Date.now;
/* @__PURE__ */ /[1-9][0-9]{12}/.test(Date.now().toString()) || (on = () => (/* @__PURE__ */ new Date()).getTime());
function ko(e, t, s) {
  try {
    if (!(t in e))
      return () => {
      };
    const i = e[t], r = s(i);
    return typeof r == "function" && (r.prototype = r.prototype || {}, Object.defineProperties(r, {
      __rrweb_original__: {
        enumerable: !1,
        value: i
      }
    })), e[t] = r, () => {
      e[t] = i;
    };
  } catch {
    return () => {
    };
  }
}
const Q = {
  ownerDocument: po,
  childNodes: mo,
  parentNode: go,
  parentElement: yo,
  textContent: wo,
  firstChild: bo,
  lastChild: So,
  nextSibling: vo,
  previousSibling: Co,
  contains: xo,
  getRootNode: Ro,
  host: Oo,
  styleSheets: Eo,
  shadowRoot: Mo,
  querySelector: Io,
  querySelectorAll: Ao,
  nowTimestamp: on,
  mutationObserverCtor: No,
  patch: ko
};
function an(e) {
  return e.nodeType === e.ELEMENT_NODE;
}
function Be(e) {
  const t = (
    // anchor and textarea elements also have a `host` property
    // but only shadow roots have a `mode` property
    e && "host" in e && "mode" in e && Q.host(e) || null
  );
  return !!(t && "shadowRoot" in t && Q.shadowRoot(t) === e);
}
function ze(e) {
  return Object.prototype.toString.call(e) === "[object ShadowRoot]";
}
function Lo(e) {
  return e.includes(" background-clip: text;") && !e.includes(" -webkit-background-clip: text;") && (e = e.replace(
    /\sbackground-clip:\s*text;/g,
    " -webkit-background-clip: text; background-clip: text;"
  )), e;
}
function Po(e) {
  const { cssText: t } = e;
  if (t.split('"').length < 3) return t;
  const s = ["@import", `url(${JSON.stringify(e.href)})`];
  return e.layerName === "" ? s.push("layer") : e.layerName && s.push(`layer(${e.layerName})`), e.supportsText && s.push(`supports(${e.supportsText})`), e.media.length && s.push(e.media.mediaText), s.join(" ") + ";";
}
function $r(e) {
  try {
    const t = e.rules || e.cssRules;
    if (!t)
      return null;
    let s = e.href;
    !s && e.ownerNode && (s = e.ownerNode.baseURI);
    const i = Array.from(
      t,
      (r) => ln(r, s)
    ).join("");
    return Lo(i);
  } catch {
    return null;
  }
}
function ln(e, t) {
  if (_o(e)) {
    let s;
    try {
      s = // for same-origin stylesheets,
      // we can access the imported stylesheet rules directly
      $r(e.styleSheet) || // work around browser issues with the raw string `@import url(...)` statement
      Po(e);
    } catch {
      s = e.cssText;
    }
    return e.styleSheet.href ? ft(s, e.styleSheet.href) : s;
  } else {
    let s = e.cssText;
    return Do(e) && e.selectorText.includes(":") && (s = To(s)), t ? ft(s, t) : s;
  }
}
function To(e) {
  const t = /(\[(?:[\w-]+)[^\\])(:(?:[\w-]+)\])/gm;
  return e.replace(t, "$1\\$2");
}
function _o(e) {
  return "styleSheet" in e;
}
function Do(e) {
  return "selectorText" in e;
}
class un {
  constructor() {
    gs(this, "idNodeMap", /* @__PURE__ */ new Map()), gs(this, "nodeMetaMap", /* @__PURE__ */ new WeakMap());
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
      (i) => this.removeNodeFromMap(i)
    );
  }
  has(t) {
    return this.idNodeMap.has(t);
  }
  hasNode(t) {
    return this.nodeMetaMap.has(t);
  }
  add(t, s) {
    const i = s.id;
    this.idNodeMap.set(i, t), this.nodeMetaMap.set(t, s);
  }
  replace(t, s) {
    const i = this.getNode(t);
    if (i) {
      const r = this.nodeMetaMap.get(i);
      r && this.nodeMetaMap.set(s, r);
    }
    this.idNodeMap.set(t, s);
  }
  reset() {
    this.idNodeMap = /* @__PURE__ */ new Map(), this.nodeMetaMap = /* @__PURE__ */ new WeakMap();
  }
}
function Uo() {
  return new un();
}
function ut({
  element: e,
  maskInputOptions: t,
  tagName: s,
  type: i,
  value: r,
  maskInputFn: a
}) {
  let f = r || "";
  const d = i && Ce(i);
  return (t[s.toLowerCase()] || d && t[d]) && (a ? f = a(f, e) : f = "*".repeat(f.length)), f;
}
function Ce(e) {
  return e.toLowerCase();
}
const bs = "__rrweb_original__";
function $o(e) {
  const t = e.getContext("2d");
  if (!t) return !0;
  const s = 50;
  for (let i = 0; i < e.width; i += s)
    for (let r = 0; r < e.height; r += s) {
      const a = t.getImageData, f = bs in a ? a[bs] : a;
      if (new Uint32Array(
        // eslint-disable-next-line @typescript-eslint/no-unsafe-argument, @typescript-eslint/no-unsafe-member-access
        f.call(
          t,
          i,
          r,
          Math.min(s, e.width - i),
          Math.min(s, e.height - r)
        ).data.buffer
      ).some((u) => u !== 0)) return !1;
    }
  return !0;
}
function ct(e) {
  const t = e.type;
  return e.hasAttribute("data-rr-is-password") ? "password" : t ? (
    // eslint-disable-next-line @typescript-eslint/no-unnecessary-type-assertion
    Ce(t)
  ) : null;
}
function cn(e, t) {
  let s;
  try {
    s = new URL(e, t ?? window.location.href);
  } catch {
    return null;
  }
  const i = /\.([0-9a-z]+)(?:$)/i, r = s.pathname.match(i);
  return r?.[1] ?? null;
}
function Fo(e) {
  let t = "";
  return e.indexOf("//") > -1 ? t = e.split("/").slice(0, 3).join("/") : t = e.split("/")[0], t = t.split("?")[0], t;
}
const Bo = /url\((?:(')([^']*)'|(")(.*?)"|([^)]*))\)/gm, zo = /^(?:[a-z+]+:)?\/\//i, Wo = /^www\..*/i, jo = /^(data:)([^,]*),(.*)/i;
function ft(e, t) {
  return (e || "").replace(
    Bo,
    (s, i, r, a, f, d) => {
      const u = r || f || d, p = i || a || "";
      if (!u)
        return s;
      if (zo.test(u) || Wo.test(u))
        return `url(${p}${u}${p})`;
      if (jo.test(u))
        return `url(${p}${u}${p})`;
      if (u[0] === "/")
        return `url(${p}${Fo(t) + u}${p})`;
      const n = u.split("#")[0], h = u.substring(n.length), l = t.split("#")[0].split("/"), o = n.split("/");
      l.pop();
      for (const m of o)
        m !== "." && (m === ".." ? l.pop() : l.push(m));
      return `url(${p}${l.join("/")}${h}${p})`;
    }
  );
}
const fn = "(?:/\\*[^*]*\\*/)|[\\s;]", qo = new RegExp(`${fn}|\\b(0)px?`, "g"), Ho = new RegExp(fn, "g");
function Qe(e, t = !1) {
  return t ? e.replace(Ho, "") : e.replace(qo, "$1");
}
function Vo(e, t, s = !1) {
  const i = Array.from(t.childNodes), r = [];
  let a = 0;
  if (i.length > 1 && e && typeof e == "string") {
    let f = Qe(e, s);
    const d = f.length / e.length;
    for (let u = 1; u < i.length; u++)
      if (i[u].textContent && typeof i[u].textContent == "string") {
        const p = Qe(
          i[u].textContent,
          s
        ), n = 100;
        let h = 3;
        for (; h < p.length && // keep consuming css identifiers (to get a decent chunk more quickly)
        (p[h].match(/[a-zA-Z0-9]/) || // substring needs to be unique to this section
        p.indexOf(p.substring(0, h), 1) !== -1); h++)
          ;
        for (; h < p.length; h++) {
          let l = p.substring(0, h), o = f.split(l), m = -1;
          if (o.length === 2)
            m = o[0].length;
          else if (o.length > 2 && o[0] === "" && i[u - 1].textContent !== "")
            m = f.indexOf(l, 1);
          else if (o.length === 1) {
            if (l = l.substring(
              0,
              l.length - 1
            ), o = f.split(l), o.length <= 1)
              return r.push(e), r;
            h = n + 1;
          } else h === p.length - 1 && (m = f.indexOf(l));
          if (o.length >= 2 && h > n) {
            const c = i[u - 1].textContent;
            if (c && typeof c == "string") {
              const g = Qe(c).length;
              m = f.indexOf(l, g);
            }
            m === -1 && (m = o[0].length);
          }
          if (m !== -1) {
            let c = Math.floor(m / d);
            for (; c > 0 && c < e.length; ) {
              if (a += 1, a > 50 * i.length)
                return r.push(e), r;
              const g = Qe(
                e.substring(0, c),
                s
              );
              if (g.length === m) {
                r.push(e.substring(0, c)), e = e.substring(c), f = f.substring(m);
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
  return r.push(e), r;
}
function Go(e, t) {
  return Vo(e, t).join("/* rr_split */");
}
let Jo = 1;
const Yo = new RegExp("[^a-z0-9-_:]"), ht = -2;
function hn() {
  return Jo++;
}
function Ko(e) {
  if (e instanceof HTMLFormElement)
    return "form";
  const t = Ce(e.tagName);
  return Yo.test(t) ? "div" : t;
}
let Ae, Ss;
const Xo = /^[^ \t\n\r\u000c]+/, Qo = /^[, \t\n\r\u000c]+/;
function Zo(e, t) {
  if (t.trim() === "")
    return t;
  let s = 0;
  function i(a) {
    let f;
    const d = a.exec(t.substring(s));
    return d ? (f = d[0], s += f.length, f) : "";
  }
  const r = [];
  for (; i(Qo), !(s >= t.length); ) {
    let a = i(Xo);
    if (a.slice(-1) === ",")
      a = Te(e, a.substring(0, a.length - 1)), r.push(a);
    else {
      let f = "";
      a = Te(e, a);
      let d = !1;
      for (; ; ) {
        const u = t.charAt(s);
        if (u === "") {
          r.push((a + f).trim());
          break;
        } else if (d)
          u === ")" && (d = !1);
        else if (u === ",") {
          s += 1, r.push((a + f).trim());
          break;
        } else u === "(" && (d = !0);
        f += u, s += 1;
      }
    }
  }
  return r.join(", ");
}
const vs = /* @__PURE__ */ new WeakMap();
function Te(e, t) {
  return !t || t.trim() === "" ? t : Jr(e, t);
}
function ea(e) {
  return !!(e.tagName === "svg" || e.ownerSVGElement);
}
function Jr(e, t) {
  let s = vs.get(e);
  if (s || (s = e.createElement("a"), vs.set(e, s)), !t)
    t = "";
  else if (t.startsWith("blob:") || t.startsWith("data:"))
    return t;
  return s.setAttribute("href", t), s.href;
}
function dn(e, t, s, i) {
  return i && (s === "src" || s === "href" && !(t === "use" && i[0] === "#") || s === "xlink:href" && i[0] !== "#" || s === "background" && ["table", "td", "th"].includes(t) ? Te(e, i) : s === "srcset" ? Zo(e, i) : s === "style" ? ft(i, Jr(e)) : t === "object" && s === "data" ? Te(e, i) : i);
}
function pn(e, t, s) {
  return ["video", "audio"].includes(e) && Ce(t) === "autoplay";
}
function ta(e, t, s) {
  try {
    if (typeof t == "string") {
      if (e.classList.contains(t))
        return !0;
    } else
      for (let i = e.classList.length; i--; ) {
        const r = e.classList[i];
        if (t.test(r))
          return !0;
      }
    if (s)
      return e.matches(s);
  } catch {
  }
  return !1;
}
function dt(e, t, s) {
  if (!e) return !1;
  if (e.nodeType !== e.ELEMENT_NODE)
    return s ? dt(Q.parentNode(e), t, s) : !1;
  for (let i = e.classList.length; i--; ) {
    const r = e.classList[i];
    if (t.test(r))
      return !0;
  }
  return s ? dt(Q.parentNode(e), t, s) : !1;
}
function mn(e, t, s, i) {
  let r;
  if (an(e)) {
    if (r = e, !Q.childNodes(r).length)
      return !1;
  } else {
    if (Q.parentElement(e) === null)
      return !1;
    r = Q.parentElement(e);
  }
  try {
    if (typeof t == "string") {
      if (i) {
        if (r.closest(`.${t}`)) return !0;
      } else if (r.classList.contains(t)) return !0;
    } else if (dt(r, t, i)) return !0;
    if (s) {
      if (i) {
        if (r.closest(s)) return !0;
      } else if (r.matches(s)) return !0;
    }
  } catch {
  }
  return !1;
}
function ra(e, t, s) {
  const i = e.contentWindow;
  if (!i)
    return;
  let r = !1, a;
  try {
    a = i.document.readyState;
  } catch {
    return;
  }
  if (a !== "complete") {
    const d = setTimeout(() => {
      r || (t(), r = !0);
    }, s);
    e.addEventListener("load", () => {
      clearTimeout(d), r = !0, t();
    });
    return;
  }
  const f = "about:blank";
  if (i.location.href !== f || e.src === f || e.src === "")
    return setTimeout(t, 0), e.addEventListener("load", t);
  e.addEventListener("load", t);
}
function sa(e, t, s) {
  let i = !1, r;
  try {
    r = e.sheet;
  } catch {
    return;
  }
  if (r) return;
  const a = setTimeout(() => {
    i || (t(), i = !0);
  }, s);
  e.addEventListener("load", () => {
    clearTimeout(a), i = !0, t();
  });
}
function ia(e, t) {
  const {
    doc: s,
    mirror: i,
    blockClass: r,
    blockSelector: a,
    needsMask: f,
    inlineStylesheet: d,
    maskInputOptions: u = {},
    maskTextFn: p,
    maskInputFn: n,
    dataURLOptions: h = {},
    inlineImages: l,
    recordCanvas: o,
    keepIframeSrcFn: m,
    newlyAddedElement: c = !1,
    cssCaptured: g = !1
  } = t, v = na(s, i);
  switch (e.nodeType) {
    case e.DOCUMENT_NODE:
      return e.compatMode !== "CSS1Compat" ? {
        type: K.Document,
        childNodes: [],
        compatMode: e.compatMode
        // probably "BackCompat"
      } : {
        type: K.Document,
        childNodes: []
      };
    case e.DOCUMENT_TYPE_NODE:
      return {
        type: K.DocumentType,
        name: e.name,
        publicId: e.publicId,
        systemId: e.systemId,
        rootId: v
      };
    case e.ELEMENT_NODE:
      return aa(e, {
        doc: s,
        blockClass: r,
        blockSelector: a,
        inlineStylesheet: d,
        maskInputOptions: u,
        maskInputFn: n,
        dataURLOptions: h,
        inlineImages: l,
        recordCanvas: o,
        keepIframeSrcFn: m,
        newlyAddedElement: c,
        rootId: v
      });
    case e.TEXT_NODE:
      return oa(e, {
        doc: s,
        needsMask: f,
        maskTextFn: p,
        rootId: v,
        cssCaptured: g
      });
    case e.CDATA_SECTION_NODE:
      return {
        type: K.CDATA,
        textContent: "",
        rootId: v
      };
    case e.COMMENT_NODE:
      return {
        type: K.Comment,
        textContent: Q.textContent(e) || "",
        rootId: v
      };
    default:
      return !1;
  }
}
function na(e, t) {
  if (!t.hasNode(e)) return;
  const s = t.getId(e);
  return s === 1 ? void 0 : s;
}
function oa(e, t) {
  const { needsMask: s, maskTextFn: i, rootId: r, cssCaptured: a } = t, f = Q.parentNode(e), d = f && f.tagName;
  let u = "";
  const p = d === "STYLE" ? !0 : void 0, n = d === "SCRIPT" ? !0 : void 0;
  return n ? u = "SCRIPT_PLACEHOLDER" : a || (u = Q.textContent(e), p && u && (u = ft(u, Jr(t.doc)))), !p && !n && u && s && (u = i ? i(u, Q.parentElement(e)) : u.replace(/[\S]/g, "*")), {
    type: K.Text,
    textContent: u || "",
    rootId: r
  };
}
function aa(e, t) {
  const {
    doc: s,
    blockClass: i,
    blockSelector: r,
    inlineStylesheet: a,
    maskInputOptions: f = {},
    maskInputFn: d,
    dataURLOptions: u = {},
    inlineImages: p,
    recordCanvas: n,
    keepIframeSrcFn: h,
    newlyAddedElement: l = !1,
    rootId: o
  } = t, m = ta(e, i, r), c = Ko(e);
  let g = {};
  const v = e.attributes.length;
  for (let S = 0; S < v; S++) {
    const x = e.attributes[S];
    pn(c, x.name, x.value) || (g[x.name] = dn(
      s,
      c,
      Ce(x.name),
      x.value
    ));
  }
  if (c === "link" && a) {
    const S = Array.from(s.styleSheets).find((y) => y.href === e.href);
    let x = null;
    S && (x = $r(S)), x && (delete g.rel, delete g.href, g._cssText = x);
  }
  if (c === "style" && e.sheet) {
    let S = $r(
      e.sheet
    );
    S && (e.childNodes.length > 1 && (S = Go(S, e)), g._cssText = S);
  }
  if (["input", "textarea", "select"].includes(c)) {
    const S = e.value, x = e.checked;
    g.type !== "radio" && g.type !== "checkbox" && g.type !== "submit" && g.type !== "button" && S ? g.value = ut({
      element: e,
      type: ct(e),
      tagName: c,
      value: S,
      maskInputOptions: f,
      maskInputFn: d
    }) : x && (g.checked = x);
  }
  if (c === "option" && (e.selected && !f.select ? g.selected = !0 : delete g.selected), c === "dialog" && e.open && (g.rr_open_mode = e.matches("dialog:modal") ? "modal" : "non-modal"), c === "canvas" && n) {
    if (e.__context === "2d")
      $o(e) || (g.rr_dataURL = e.toDataURL(
        u.type,
        u.quality
      ));
    else if (!("__context" in e)) {
      const S = e.toDataURL(
        u.type,
        u.quality
      ), x = s.createElement("canvas");
      x.width = e.width, x.height = e.height;
      const y = x.toDataURL(
        u.type,
        u.quality
      );
      S !== y && (g.rr_dataURL = S);
    }
  }
  if (c === "img" && p) {
    Ae || (Ae = s.createElement("canvas"), Ss = Ae.getContext("2d"));
    const S = e, x = S.currentSrc || S.getAttribute("src") || "<unknown-src>", y = S.crossOrigin, w = () => {
      S.removeEventListener("load", w);
      try {
        Ae.width = S.naturalWidth, Ae.height = S.naturalHeight, Ss.drawImage(S, 0, 0), g.rr_dataURL = Ae.toDataURL(
          u.type,
          u.quality
        );
      } catch (C) {
        if (S.crossOrigin !== "anonymous") {
          S.crossOrigin = "anonymous", S.complete && S.naturalWidth !== 0 ? w() : S.addEventListener("load", w);
          return;
        } else
          console.warn(
            `Cannot inline img src=${x}! Error: ${C}`
          );
      }
      S.crossOrigin === "anonymous" && (y ? g.crossOrigin = y : S.removeAttribute("crossorigin"));
    };
    S.complete && S.naturalWidth !== 0 ? w() : S.addEventListener("load", w);
  }
  if (["audio", "video"].includes(c)) {
    const S = g;
    S.rr_mediaState = e.paused ? "paused" : "played", S.rr_mediaCurrentTime = e.currentTime, S.rr_mediaPlaybackRate = e.playbackRate, S.rr_mediaMuted = e.muted, S.rr_mediaLoop = e.loop, S.rr_mediaVolume = e.volume;
  }
  if (l || (e.scrollLeft && (g.rr_scrollLeft = e.scrollLeft), e.scrollTop && (g.rr_scrollTop = e.scrollTop)), m) {
    const { width: S, height: x } = e.getBoundingClientRect();
    g = {
      class: g.class,
      rr_width: `${S}px`,
      rr_height: `${x}px`
    };
  }
  c === "iframe" && !h(g.src) && (e.contentDocument || (g.rr_src = g.src), delete g.src);
  let b;
  try {
    customElements.get(c) && (b = !0);
  } catch {
  }
  return {
    type: K.Element,
    tagName: c,
    attributes: g,
    childNodes: [],
    isSVG: ea(e) || void 0,
    needBlock: m,
    rootId: o,
    isCustom: b
  };
}
function W(e) {
  return e == null ? "" : e.toLowerCase();
}
function gn(e) {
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
function la(e, t) {
  if (t.comment && e.type === K.Comment)
    return !0;
  if (e.type === K.Element) {
    if (t.script && // script tag
    (e.tagName === "script" || // (module)preload link
    e.tagName === "link" && (e.attributes.rel === "preload" && e.attributes.as === "script" || e.attributes.rel === "modulepreload") || // prefetch link
    e.tagName === "link" && e.attributes.rel === "prefetch" && typeof e.attributes.href == "string" && cn(e.attributes.href) === "js"))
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
function _e(e, t) {
  const {
    doc: s,
    mirror: i,
    blockClass: r,
    blockSelector: a,
    maskTextClass: f,
    maskTextSelector: d,
    skipChild: u = !1,
    inlineStylesheet: p = !0,
    maskInputOptions: n = {},
    maskTextFn: h,
    maskInputFn: l,
    slimDOMOptions: o,
    dataURLOptions: m = {},
    inlineImages: c = !1,
    recordCanvas: g = !1,
    onSerialize: v,
    onIframeLoad: b,
    iframeLoadTimeout: S = 5e3,
    onStylesheetLoad: x,
    stylesheetLoadTimeout: y = 5e3,
    keepIframeSrcFn: w = () => !1,
    newlyAddedElement: C = !1,
    cssCaptured: O = !1
  } = t;
  let { needsMask: I } = t, { preserveWhiteSpace: E = !0 } = t;
  I || (I = mn(
    e,
    f,
    d,
    I === void 0
  ));
  const k = ia(e, {
    doc: s,
    mirror: i,
    blockClass: r,
    blockSelector: a,
    needsMask: I,
    inlineStylesheet: p,
    maskInputOptions: n,
    maskTextFn: h,
    maskInputFn: l,
    dataURLOptions: m,
    inlineImages: c,
    recordCanvas: g,
    keepIframeSrcFn: w,
    newlyAddedElement: C,
    cssCaptured: O
  });
  if (!k)
    return console.warn(e, "not serialized"), null;
  let N;
  i.hasNode(e) ? N = i.getId(e) : la(k, o) || !E && k.type === K.Text && !k.textContent.replace(/^\s+|\s+$/gm, "").length ? N = ht : N = hn();
  const R = Object.assign(k, { id: N });
  if (i.add(e, R), N === ht)
    return null;
  v && v(e);
  let ue = !u;
  if (R.type === K.Element) {
    ue = ue && !R.needBlock, delete R.needBlock;
    const $ = Q.shadowRoot(e);
    $ && ze($) && (R.isShadowHost = !0);
  }
  if ((R.type === K.Document || R.type === K.Element) && ue) {
    o.headWhitespace && R.type === K.Element && R.tagName === "head" && (E = !1);
    const $ = {
      doc: s,
      mirror: i,
      blockClass: r,
      blockSelector: a,
      needsMask: I,
      maskTextClass: f,
      maskTextSelector: d,
      skipChild: u,
      inlineStylesheet: p,
      maskInputOptions: n,
      maskTextFn: h,
      maskInputFn: l,
      slimDOMOptions: o,
      dataURLOptions: m,
      inlineImages: c,
      recordCanvas: g,
      preserveWhiteSpace: E,
      onSerialize: v,
      onIframeLoad: b,
      iframeLoadTimeout: S,
      onStylesheetLoad: x,
      stylesheetLoadTimeout: y,
      keepIframeSrcFn: w,
      cssCaptured: !1
    };
    if (!(R.type === K.Element && R.tagName === "textarea" && R.attributes.value !== void 0)) {
      R.type === K.Element && R.attributes._cssText !== void 0 && typeof R.attributes._cssText == "string" && ($.cssCaptured = !0);
      for (const G of Array.from(Q.childNodes(e))) {
        const X = _e(G, $);
        X && R.childNodes.push(X);
      }
    }
    let U = null;
    if (an(e) && (U = Q.shadowRoot(e)))
      for (const G of Array.from(Q.childNodes(U))) {
        const X = _e(G, $);
        X && (ze(U) && (X.isShadow = !0), R.childNodes.push(X));
      }
  }
  const se = Q.parentNode(e);
  return se && Be(se) && ze(se) && (R.isShadow = !0), R.type === K.Element && R.tagName === "iframe" && ra(
    e,
    () => {
      const $ = e.contentDocument;
      if ($ && b) {
        const U = _e($, {
          doc: $,
          mirror: i,
          blockClass: r,
          blockSelector: a,
          needsMask: I,
          maskTextClass: f,
          maskTextSelector: d,
          skipChild: !1,
          inlineStylesheet: p,
          maskInputOptions: n,
          maskTextFn: h,
          maskInputFn: l,
          slimDOMOptions: o,
          dataURLOptions: m,
          inlineImages: c,
          recordCanvas: g,
          preserveWhiteSpace: E,
          onSerialize: v,
          onIframeLoad: b,
          iframeLoadTimeout: S,
          onStylesheetLoad: x,
          stylesheetLoadTimeout: y,
          keepIframeSrcFn: w
        });
        U && b(
          e,
          U
        );
      }
    },
    S
  ), R.type === K.Element && R.tagName === "link" && typeof R.attributes.rel == "string" && (R.attributes.rel === "stylesheet" || R.attributes.rel === "preload" && typeof R.attributes.href == "string" && cn(R.attributes.href) === "css") && sa(
    e,
    () => {
      if (x) {
        const $ = _e(e, {
          doc: s,
          mirror: i,
          blockClass: r,
          blockSelector: a,
          needsMask: I,
          maskTextClass: f,
          maskTextSelector: d,
          skipChild: !1,
          inlineStylesheet: p,
          maskInputOptions: n,
          maskTextFn: h,
          maskInputFn: l,
          slimDOMOptions: o,
          dataURLOptions: m,
          inlineImages: c,
          recordCanvas: g,
          preserveWhiteSpace: E,
          onSerialize: v,
          onIframeLoad: b,
          iframeLoadTimeout: S,
          onStylesheetLoad: x,
          stylesheetLoadTimeout: y,
          keepIframeSrcFn: w
        });
        $ && x(
          e,
          $
        );
      }
    },
    y
  ), R;
}
function ua(e, t) {
  const {
    mirror: s = new un(),
    blockClass: i = "rr-block",
    blockSelector: r = null,
    maskTextClass: a = "rr-mask",
    maskTextSelector: f = null,
    inlineStylesheet: d = !0,
    inlineImages: u = !1,
    recordCanvas: p = !1,
    maskAllInputs: n = !1,
    maskTextFn: h,
    maskInputFn: l,
    slimDOM: o = !1,
    dataURLOptions: m,
    preserveWhiteSpace: c,
    onSerialize: g,
    onIframeLoad: v,
    iframeLoadTimeout: b,
    onStylesheetLoad: S,
    stylesheetLoadTimeout: x,
    keepIframeSrcFn: y = () => !1
  } = t, w = n === !0 ? {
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
  } : n === !1 ? {
    password: !0
  } : n, C = gn(o);
  return _e(e, {
    doc: e,
    mirror: s,
    blockClass: i,
    blockSelector: r,
    maskTextClass: a,
    maskTextSelector: f,
    skipChild: !1,
    inlineStylesheet: d,
    maskInputOptions: w,
    maskTextFn: h,
    maskInputFn: l,
    slimDOMOptions: C,
    dataURLOptions: m,
    inlineImages: u,
    recordCanvas: p,
    preserveWhiteSpace: c,
    onSerialize: g,
    onIframeLoad: v,
    iframeLoadTimeout: b,
    onStylesheetLoad: S,
    stylesheetLoadTimeout: x,
    keepIframeSrcFn: y,
    newlyAddedElement: !1
  });
}
function ca(e) {
  return e && e.__esModule && Object.prototype.hasOwnProperty.call(e, "default") ? e.default : e;
}
function fa(e) {
  if (e.__esModule) return e;
  var t = e.default;
  if (typeof t == "function") {
    var s = function i() {
      return this instanceof i ? Reflect.construct(t, arguments, this.constructor) : t.apply(this, arguments);
    };
    s.prototype = t.prototype;
  } else s = {};
  return Object.defineProperty(s, "__esModule", { value: !0 }), Object.keys(e).forEach(function(i) {
    var r = Object.getOwnPropertyDescriptor(e, i);
    Object.defineProperty(s, i, r.get ? r : {
      enumerable: !0,
      get: function() {
        return e[i];
      }
    });
  }), s;
}
var Ze = { exports: {} }, Cs;
function ha() {
  if (Cs) return Ze.exports;
  Cs = 1;
  var e = String, t = function() {
    return { isColorSupported: !1, reset: e, bold: e, dim: e, italic: e, underline: e, inverse: e, hidden: e, strikethrough: e, black: e, red: e, green: e, yellow: e, blue: e, magenta: e, cyan: e, white: e, gray: e, bgBlack: e, bgRed: e, bgGreen: e, bgYellow: e, bgBlue: e, bgMagenta: e, bgCyan: e, bgWhite: e };
  };
  return Ze.exports = t(), Ze.exports.createColors = t, Ze.exports;
}
const da = {}, pa = /* @__PURE__ */ Object.freeze(/* @__PURE__ */ Object.defineProperty({
  __proto__: null,
  default: da
}, Symbol.toStringTag, { value: "Module" })), he = /* @__PURE__ */ fa(pa);
var Nt, xs;
function Yr() {
  if (xs) return Nt;
  xs = 1;
  let e = /* @__PURE__ */ ha(), t = he;
  class s extends Error {
    constructor(r, a, f, d, u, p) {
      super(r), this.name = "CssSyntaxError", this.reason = r, u && (this.file = u), d && (this.source = d), p && (this.plugin = p), typeof a < "u" && typeof f < "u" && (typeof a == "number" ? (this.line = a, this.column = f) : (this.line = a.line, this.column = a.column, this.endLine = f.line, this.endColumn = f.column)), this.setMessage(), Error.captureStackTrace && Error.captureStackTrace(this, s);
    }
    setMessage() {
      this.message = this.plugin ? this.plugin + ": " : "", this.message += this.file ? this.file : "<css input>", typeof this.line < "u" && (this.message += ":" + this.line + ":" + this.column), this.message += ": " + this.reason;
    }
    showSourceCode(r) {
      if (!this.source) return "";
      let a = this.source;
      r == null && (r = e.isColorSupported), t && r && (a = t(a));
      let f = a.split(/\r?\n/), d = Math.max(this.line - 3, 0), u = Math.min(this.line + 2, f.length), p = String(u).length, n, h;
      if (r) {
        let { bold: l, gray: o, red: m } = e.createColors(!0);
        n = (c) => l(m(c)), h = (c) => o(c);
      } else
        n = h = (l) => l;
      return f.slice(d, u).map((l, o) => {
        let m = d + 1 + o, c = " " + (" " + m).slice(-p) + " | ";
        if (m === this.line) {
          let g = h(c.replace(/\d/g, " ")) + l.slice(0, this.column - 1).replace(/[^\t]/g, " ");
          return n(">") + h(c) + l + `
 ` + g + n("^");
        }
        return " " + h(c) + l;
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
  return Nt = s, s.default = s, Nt;
}
var et = {}, Rs;
function Kr() {
  return Rs || (Rs = 1, et.isClean = Symbol("isClean"), et.my = Symbol("my")), et;
}
var kt, Os;
function yn() {
  if (Os) return kt;
  Os = 1;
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
  function t(i) {
    return i[0].toUpperCase() + i.slice(1);
  }
  class s {
    constructor(r) {
      this.builder = r;
    }
    atrule(r, a) {
      let f = "@" + r.name, d = r.params ? this.rawValue(r, "params") : "";
      if (typeof r.raws.afterName < "u" ? f += r.raws.afterName : d && (f += " "), r.nodes)
        this.block(r, f + d);
      else {
        let u = (r.raws.between || "") + (a ? ";" : "");
        this.builder(f + d + u, r);
      }
    }
    beforeAfter(r, a) {
      let f;
      r.type === "decl" ? f = this.raw(r, null, "beforeDecl") : r.type === "comment" ? f = this.raw(r, null, "beforeComment") : a === "before" ? f = this.raw(r, null, "beforeRule") : f = this.raw(r, null, "beforeClose");
      let d = r.parent, u = 0;
      for (; d && d.type !== "root"; )
        u += 1, d = d.parent;
      if (f.includes(`
`)) {
        let p = this.raw(r, null, "indent");
        if (p.length)
          for (let n = 0; n < u; n++) f += p;
      }
      return f;
    }
    block(r, a) {
      let f = this.raw(r, "between", "beforeOpen");
      this.builder(a + f + "{", r, "start");
      let d;
      r.nodes && r.nodes.length ? (this.body(r), d = this.raw(r, "after")) : d = this.raw(r, "after", "emptyBody"), d && this.builder(d), this.builder("}", r, "end");
    }
    body(r) {
      let a = r.nodes.length - 1;
      for (; a > 0 && r.nodes[a].type === "comment"; )
        a -= 1;
      let f = this.raw(r, "semicolon");
      for (let d = 0; d < r.nodes.length; d++) {
        let u = r.nodes[d], p = this.raw(u, "before");
        p && this.builder(p), this.stringify(u, a !== d || f);
      }
    }
    comment(r) {
      let a = this.raw(r, "left", "commentLeft"), f = this.raw(r, "right", "commentRight");
      this.builder("/*" + a + r.text + f + "*/", r);
    }
    decl(r, a) {
      let f = this.raw(r, "between", "colon"), d = r.prop + f + this.rawValue(r, "value");
      r.important && (d += r.raws.important || " !important"), a && (d += ";"), this.builder(d, r);
    }
    document(r) {
      this.body(r);
    }
    raw(r, a, f) {
      let d;
      if (f || (f = a), a && (d = r.raws[a], typeof d < "u"))
        return d;
      let u = r.parent;
      if (f === "before" && (!u || u.type === "root" && u.first === r || u && u.type === "document"))
        return "";
      if (!u) return e[f];
      let p = r.root();
      if (p.rawCache || (p.rawCache = {}), typeof p.rawCache[f] < "u")
        return p.rawCache[f];
      if (f === "before" || f === "after")
        return this.beforeAfter(r, f);
      {
        let n = "raw" + t(f);
        this[n] ? d = this[n](p, r) : p.walk((h) => {
          if (d = h.raws[a], typeof d < "u") return !1;
        });
      }
      return typeof d > "u" && (d = e[f]), p.rawCache[f] = d, d;
    }
    rawBeforeClose(r) {
      let a;
      return r.walk((f) => {
        if (f.nodes && f.nodes.length > 0 && typeof f.raws.after < "u")
          return a = f.raws.after, a.includes(`
`) && (a = a.replace(/[^\n]+$/, "")), !1;
      }), a && (a = a.replace(/\S/g, "")), a;
    }
    rawBeforeComment(r, a) {
      let f;
      return r.walkComments((d) => {
        if (typeof d.raws.before < "u")
          return f = d.raws.before, f.includes(`
`) && (f = f.replace(/[^\n]+$/, "")), !1;
      }), typeof f > "u" ? f = this.raw(a, null, "beforeDecl") : f && (f = f.replace(/\S/g, "")), f;
    }
    rawBeforeDecl(r, a) {
      let f;
      return r.walkDecls((d) => {
        if (typeof d.raws.before < "u")
          return f = d.raws.before, f.includes(`
`) && (f = f.replace(/[^\n]+$/, "")), !1;
      }), typeof f > "u" ? f = this.raw(a, null, "beforeRule") : f && (f = f.replace(/\S/g, "")), f;
    }
    rawBeforeOpen(r) {
      let a;
      return r.walk((f) => {
        if (f.type !== "decl" && (a = f.raws.between, typeof a < "u"))
          return !1;
      }), a;
    }
    rawBeforeRule(r) {
      let a;
      return r.walk((f) => {
        if (f.nodes && (f.parent !== r || r.first !== f) && typeof f.raws.before < "u")
          return a = f.raws.before, a.includes(`
`) && (a = a.replace(/[^\n]+$/, "")), !1;
      }), a && (a = a.replace(/\S/g, "")), a;
    }
    rawColon(r) {
      let a;
      return r.walkDecls((f) => {
        if (typeof f.raws.between < "u")
          return a = f.raws.between.replace(/[^\s:]/g, ""), !1;
      }), a;
    }
    rawEmptyBody(r) {
      let a;
      return r.walk((f) => {
        if (f.nodes && f.nodes.length === 0 && (a = f.raws.after, typeof a < "u"))
          return !1;
      }), a;
    }
    rawIndent(r) {
      if (r.raws.indent) return r.raws.indent;
      let a;
      return r.walk((f) => {
        let d = f.parent;
        if (d && d !== r && d.parent && d.parent === r && typeof f.raws.before < "u") {
          let u = f.raws.before.split(`
`);
          return a = u[u.length - 1], a = a.replace(/\S/g, ""), !1;
        }
      }), a;
    }
    rawSemicolon(r) {
      let a;
      return r.walk((f) => {
        if (f.nodes && f.nodes.length && f.last.type === "decl" && (a = f.raws.semicolon, typeof a < "u"))
          return !1;
      }), a;
    }
    rawValue(r, a) {
      let f = r[a], d = r.raws[a];
      return d && d.value === f ? d.raw : f;
    }
    root(r) {
      this.body(r), r.raws.after && this.builder(r.raws.after);
    }
    rule(r) {
      this.block(r, this.rawValue(r, "selector")), r.raws.ownSemicolon && this.builder(r.raws.ownSemicolon, r, "end");
    }
    stringify(r, a) {
      if (!this[r.type])
        throw new Error(
          "Unknown AST node type " + r.type + ". Maybe you need to change PostCSS stringifier."
        );
      this[r.type](r, a);
    }
  }
  return kt = s, s.default = s, kt;
}
var Lt, Es;
function gt() {
  if (Es) return Lt;
  Es = 1;
  let e = yn();
  function t(s, i) {
    new e(i).stringify(s);
  }
  return Lt = t, t.default = t, Lt;
}
var Pt, Ms;
function yt() {
  if (Ms) return Pt;
  Ms = 1;
  let { isClean: e, my: t } = Kr(), s = Yr(), i = yn(), r = gt();
  function a(d, u) {
    let p = new d.constructor();
    for (let n in d) {
      if (!Object.prototype.hasOwnProperty.call(d, n) || n === "proxyCache") continue;
      let h = d[n], l = typeof h;
      n === "parent" && l === "object" ? u && (p[n] = u) : n === "source" ? p[n] = h : Array.isArray(h) ? p[n] = h.map((o) => a(o, p)) : (l === "object" && h !== null && (h = a(h)), p[n] = h);
    }
    return p;
  }
  class f {
    constructor(u = {}) {
      this.raws = {}, this[e] = !1, this[t] = !0;
      for (let p in u)
        if (p === "nodes") {
          this.nodes = [];
          for (let n of u[p])
            typeof n.clone == "function" ? this.append(n.clone()) : this.append(n);
        } else
          this[p] = u[p];
    }
    addToError(u) {
      if (u.postcssNode = this, u.stack && this.source && /\n\s{4}at /.test(u.stack)) {
        let p = this.source;
        u.stack = u.stack.replace(
          /\n\s{4}at /,
          `$&${p.input.from}:${p.start.line}:${p.start.column}$&`
        );
      }
      return u;
    }
    after(u) {
      return this.parent.insertAfter(this, u), this;
    }
    assign(u = {}) {
      for (let p in u)
        this[p] = u[p];
      return this;
    }
    before(u) {
      return this.parent.insertBefore(this, u), this;
    }
    cleanRaws(u) {
      delete this.raws.before, delete this.raws.after, u || delete this.raws.between;
    }
    clone(u = {}) {
      let p = a(this);
      for (let n in u)
        p[n] = u[n];
      return p;
    }
    cloneAfter(u = {}) {
      let p = this.clone(u);
      return this.parent.insertAfter(this, p), p;
    }
    cloneBefore(u = {}) {
      let p = this.clone(u);
      return this.parent.insertBefore(this, p), p;
    }
    error(u, p = {}) {
      if (this.source) {
        let { end: n, start: h } = this.rangeBy(p);
        return this.source.input.error(
          u,
          { column: h.column, line: h.line },
          { column: n.column, line: n.line },
          p
        );
      }
      return new s(u);
    }
    getProxyProcessor() {
      return {
        get(u, p) {
          return p === "proxyOf" ? u : p === "root" ? () => u.root().toProxy() : u[p];
        },
        set(u, p, n) {
          return u[p] === n || (u[p] = n, (p === "prop" || p === "value" || p === "name" || p === "params" || p === "important" || /* c8 ignore next */
          p === "text") && u.markDirty()), !0;
        }
      };
    }
    markDirty() {
      if (this[e]) {
        this[e] = !1;
        let u = this;
        for (; u = u.parent; )
          u[e] = !1;
      }
    }
    next() {
      if (!this.parent) return;
      let u = this.parent.index(this);
      return this.parent.nodes[u + 1];
    }
    positionBy(u, p) {
      let n = this.source.start;
      if (u.index)
        n = this.positionInside(u.index, p);
      else if (u.word) {
        p = this.toString();
        let h = p.indexOf(u.word);
        h !== -1 && (n = this.positionInside(h, p));
      }
      return n;
    }
    positionInside(u, p) {
      let n = p || this.toString(), h = this.source.start.column, l = this.source.start.line;
      for (let o = 0; o < u; o++)
        n[o] === `
` ? (h = 1, l += 1) : h += 1;
      return { column: h, line: l };
    }
    prev() {
      if (!this.parent) return;
      let u = this.parent.index(this);
      return this.parent.nodes[u - 1];
    }
    rangeBy(u) {
      let p = {
        column: this.source.start.column,
        line: this.source.start.line
      }, n = this.source.end ? {
        column: this.source.end.column + 1,
        line: this.source.end.line
      } : {
        column: p.column + 1,
        line: p.line
      };
      if (u.word) {
        let h = this.toString(), l = h.indexOf(u.word);
        l !== -1 && (p = this.positionInside(l, h), n = this.positionInside(l + u.word.length, h));
      } else
        u.start ? p = {
          column: u.start.column,
          line: u.start.line
        } : u.index && (p = this.positionInside(u.index)), u.end ? n = {
          column: u.end.column,
          line: u.end.line
        } : typeof u.endIndex == "number" ? n = this.positionInside(u.endIndex) : u.index && (n = this.positionInside(u.index + 1));
      return (n.line < p.line || n.line === p.line && n.column <= p.column) && (n = { column: p.column + 1, line: p.line }), { end: n, start: p };
    }
    raw(u, p) {
      return new i().raw(this, u, p);
    }
    remove() {
      return this.parent && this.parent.removeChild(this), this.parent = void 0, this;
    }
    replaceWith(...u) {
      if (this.parent) {
        let p = this, n = !1;
        for (let h of u)
          h === this ? n = !0 : n ? (this.parent.insertAfter(p, h), p = h) : this.parent.insertBefore(p, h);
        n || this.remove();
      }
      return this;
    }
    root() {
      let u = this;
      for (; u.parent && u.parent.type !== "document"; )
        u = u.parent;
      return u;
    }
    toJSON(u, p) {
      let n = {}, h = p == null;
      p = p || /* @__PURE__ */ new Map();
      let l = 0;
      for (let o in this) {
        if (!Object.prototype.hasOwnProperty.call(this, o) || o === "parent" || o === "proxyCache") continue;
        let m = this[o];
        if (Array.isArray(m))
          n[o] = m.map((c) => typeof c == "object" && c.toJSON ? c.toJSON(null, p) : c);
        else if (typeof m == "object" && m.toJSON)
          n[o] = m.toJSON(null, p);
        else if (o === "source") {
          let c = p.get(m.input);
          c == null && (c = l, p.set(m.input, l), l++), n[o] = {
            end: m.end,
            inputId: c,
            start: m.start
          };
        } else
          n[o] = m;
      }
      return h && (n.inputs = [...p.keys()].map((o) => o.toJSON())), n;
    }
    toProxy() {
      return this.proxyCache || (this.proxyCache = new Proxy(this, this.getProxyProcessor())), this.proxyCache;
    }
    toString(u = r) {
      u.stringify && (u = u.stringify);
      let p = "";
      return u(this, (n) => {
        p += n;
      }), p;
    }
    warn(u, p, n) {
      let h = { node: this };
      for (let l in n) h[l] = n[l];
      return u.warn(p, h);
    }
    get proxyOf() {
      return this;
    }
  }
  return Pt = f, f.default = f, Pt;
}
var Tt, Is;
function wt() {
  if (Is) return Tt;
  Is = 1;
  let e = yt();
  class t extends e {
    constructor(i) {
      i && typeof i.value < "u" && typeof i.value != "string" && (i = { ...i, value: String(i.value) }), super(i), this.type = "decl";
    }
    get variable() {
      return this.prop.startsWith("--") || this.prop[0] === "$";
    }
  }
  return Tt = t, t.default = t, Tt;
}
var _t, As;
function ma() {
  if (As) return _t;
  As = 1;
  let e = "useandom-26T198340PX75pxJACKVERYMINDBUSHWOLF_GQZbfghjklqvwyzrict";
  return _t = { nanoid: (i = 21) => {
    let r = "", a = i;
    for (; a--; )
      r += e[Math.random() * 64 | 0];
    return r;
  }, customAlphabet: (i, r = 21) => (a = r) => {
    let f = "", d = a;
    for (; d--; )
      f += i[Math.random() * i.length | 0];
    return f;
  } }, _t;
}
var Dt, Ns;
function wn() {
  if (Ns) return Dt;
  Ns = 1;
  let { SourceMapConsumer: e, SourceMapGenerator: t } = he, { existsSync: s, readFileSync: i } = he, { dirname: r, join: a } = he;
  function f(u) {
    return Buffer ? Buffer.from(u, "base64").toString() : window.atob(u);
  }
  class d {
    constructor(p, n) {
      if (n.map === !1) return;
      this.loadAnnotation(p), this.inline = this.startWith(this.annotation, "data:");
      let h = n.map ? n.map.prev : void 0, l = this.loadMap(n.from, h);
      !this.mapFile && n.from && (this.mapFile = n.from), this.mapFile && (this.root = r(this.mapFile)), l && (this.text = l);
    }
    consumer() {
      return this.consumerCache || (this.consumerCache = new e(this.text)), this.consumerCache;
    }
    decodeInline(p) {
      let n = /^data:application\/json;charset=utf-?8;base64,/, h = /^data:application\/json;base64,/, l = /^data:application\/json;charset=utf-?8,/, o = /^data:application\/json,/;
      if (l.test(p) || o.test(p))
        return decodeURIComponent(p.substr(RegExp.lastMatch.length));
      if (n.test(p) || h.test(p))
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
      let n = p.match(/\/\*\s*# sourceMappingURL=/gm);
      if (!n) return;
      let h = p.lastIndexOf(n.pop()), l = p.indexOf("*/", h);
      h > -1 && l > -1 && (this.annotation = this.getAnnotationURL(p.substring(h, l)));
    }
    loadFile(p) {
      if (this.root = r(p), s(p))
        return this.mapFile = p, i(p, "utf-8").toString().trim();
    }
    loadMap(p, n) {
      if (n === !1) return !1;
      if (n) {
        if (typeof n == "string")
          return n;
        if (typeof n == "function") {
          let h = n(p);
          if (h) {
            let l = this.loadFile(h);
            if (!l)
              throw new Error(
                "Unable to load previous source map: " + h.toString()
              );
            return l;
          }
        } else {
          if (n instanceof e)
            return t.fromSourceMap(n).toString();
          if (n instanceof t)
            return n.toString();
          if (this.isMap(n))
            return JSON.stringify(n);
          throw new Error(
            "Unsupported previous source map format: " + n.toString()
          );
        }
      } else {
        if (this.inline)
          return this.decodeInline(this.annotation);
        if (this.annotation) {
          let h = this.annotation;
          return p && (h = a(r(p), h)), this.loadFile(h);
        }
      }
    }
    startWith(p, n) {
      return p ? p.substr(0, n.length) === n : !1;
    }
    withContent() {
      return !!(this.consumer().sourcesContent && this.consumer().sourcesContent.length > 0);
    }
  }
  return Dt = d, d.default = d, Dt;
}
var Ut, ks;
function bt() {
  if (ks) return Ut;
  ks = 1;
  let { SourceMapConsumer: e, SourceMapGenerator: t } = he, { fileURLToPath: s, pathToFileURL: i } = he, { isAbsolute: r, resolve: a } = he, { nanoid: f } = /* @__PURE__ */ ma(), d = he, u = Yr(), p = wn(), n = Symbol("fromOffsetCache"), h = !!(e && t), l = !!(a && r);
  class o {
    constructor(c, g = {}) {
      if (c === null || typeof c > "u" || typeof c == "object" && !c.toString)
        throw new Error(`PostCSS received ${c} instead of CSS string`);
      if (this.css = c.toString(), this.css[0] === "\uFEFF" || this.css[0] === "￾" ? (this.hasBOM = !0, this.css = this.css.slice(1)) : this.hasBOM = !1, g.from && (!l || /^\w+:\/\//.test(g.from) || r(g.from) ? this.file = g.from : this.file = a(g.from)), l && h) {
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
      let S, x, y;
      if (g && typeof g == "object") {
        let C = g, O = v;
        if (typeof C.offset == "number") {
          let I = this.fromOffset(C.offset);
          g = I.line, v = I.col;
        } else
          g = C.line, v = C.column;
        if (typeof O.offset == "number") {
          let I = this.fromOffset(O.offset);
          x = I.line, y = I.col;
        } else
          x = O.line, y = O.column;
      } else if (!v) {
        let C = this.fromOffset(g);
        g = C.line, v = C.col;
      }
      let w = this.origin(g, v, x, y);
      return w ? S = new u(
        c,
        w.endLine === void 0 ? w.line : { column: w.column, line: w.line },
        w.endLine === void 0 ? w.column : { column: w.endColumn, line: w.endLine },
        w.source,
        w.file,
        b.plugin
      ) : S = new u(
        c,
        x === void 0 ? g : { column: v, line: g },
        x === void 0 ? v : { column: y, line: x },
        this.css,
        this.file,
        b.plugin
      ), S.input = { column: v, endColumn: y, endLine: x, line: g, source: this.css }, this.file && (i && (S.input.url = i(this.file).toString()), S.input.file = this.file), S;
    }
    fromOffset(c) {
      let g, v;
      if (this[n])
        v = this[n];
      else {
        let S = this.css.split(`
`);
        v = new Array(S.length);
        let x = 0;
        for (let y = 0, w = S.length; y < w; y++)
          v[y] = x, x += S[y].length + 1;
        this[n] = v;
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
      return /^\w+:\/\//.test(c) ? c : a(this.map.consumer().sourceRoot || this.map.root || ".", c);
    }
    origin(c, g, v, b) {
      if (!this.map) return !1;
      let S = this.map.consumer(), x = S.originalPositionFor({ column: g, line: c });
      if (!x.source) return !1;
      let y;
      typeof v == "number" && (y = S.originalPositionFor({ column: b, line: v }));
      let w;
      r(x.source) ? w = i(x.source) : w = new URL(
        x.source,
        this.map.consumer().sourceRoot || i(this.map.mapFile)
      );
      let C = {
        column: x.column,
        endColumn: y && y.column,
        endLine: y && y.line,
        line: x.line,
        url: w.toString()
      };
      if (w.protocol === "file:")
        if (s)
          C.file = s(w);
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
  return Ut = o, o.default = o, d && d.registerInput && d.registerInput(o), Ut;
}
var $t, Ls;
function bn() {
  if (Ls) return $t;
  Ls = 1;
  let { SourceMapConsumer: e, SourceMapGenerator: t } = he, { dirname: s, relative: i, resolve: r, sep: a } = he, { pathToFileURL: f } = he, d = bt(), u = !!(e && t), p = !!(s && r && i && a);
  class n {
    constructor(l, o, m, c) {
      this.stringify = l, this.mapOpts = m.map || {}, this.root = o, this.opts = m, this.css = c, this.originalCSS = c, this.usesFileUrls = !this.mapOpts.from && this.mapOpts.absolute, this.memoizedFileURLs = /* @__PURE__ */ new Map(), this.memoizedPaths = /* @__PURE__ */ new Map(), this.memoizedURLs = /* @__PURE__ */ new Map();
    }
    addAnnotation() {
      let l;
      this.isInline() ? l = "data:application/json;base64," + this.toBase64(this.map.toString()) : typeof this.mapOpts.annotation == "string" ? l = this.mapOpts.annotation : typeof this.mapOpts.annotation == "function" ? l = this.mapOpts.annotation(this.opts.to, this.root) : l = this.outputFile() + ".map";
      let o = `
`;
      this.css.includes(`\r
`) && (o = `\r
`), this.css += o + "/*# sourceMappingURL=" + l + " */";
    }
    applyPrevMaps() {
      for (let l of this.previous()) {
        let o = this.toUrl(this.path(l.file)), m = l.root || s(l.file), c;
        this.mapOpts.sourcesContent === !1 ? (c = new e(l.text), c.sourcesContent && (c.sourcesContent = null)) : c = l.consumer(), this.map.applySourceMap(c, o, this.toUrl(this.path(m)));
      }
    }
    clearAnnotation() {
      if (this.mapOpts.annotation !== !1)
        if (this.root) {
          let l;
          for (let o = this.root.nodes.length - 1; o >= 0; o--)
            l = this.root.nodes[o], l.type === "comment" && l.text.indexOf("# sourceMappingURL=") === 0 && this.root.removeChild(o);
        } else this.css && (this.css = this.css.replace(/\n*?\/\*#[\S\s]*?\*\/$/gm, ""));
    }
    generate() {
      if (this.clearAnnotation(), p && u && this.isMap())
        return this.generateMap();
      {
        let l = "";
        return this.stringify(this.root, (o) => {
          l += o;
        }), [l];
      }
    }
    generateMap() {
      if (this.root)
        this.generateString();
      else if (this.previous().length === 1) {
        let l = this.previous()[0].consumer();
        l.file = this.outputFile(), this.map = t.fromSourceMap(l, {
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
      let l = 1, o = 1, m = "<no source>", c = {
        generated: { column: 0, line: 0 },
        original: { column: 0, line: 0 },
        source: ""
      }, g, v;
      this.stringify(this.root, (b, S, x) => {
        if (this.css += b, S && x !== "end" && (c.generated.line = l, c.generated.column = o - 1, S.source && S.source.start ? (c.source = this.sourcePath(S), c.original.line = S.source.start.line, c.original.column = S.source.start.column - 1, this.map.addMapping(c)) : (c.source = m, c.original.line = 1, c.original.column = 0, this.map.addMapping(c))), g = b.match(/\n/g), g ? (l += g.length, v = b.lastIndexOf(`
`), o = b.length - v) : o += b.length, S && x !== "start") {
          let y = S.parent || { raws: {} };
          (!(S.type === "decl" || S.type === "atrule" && !S.nodes) || S !== y.last || y.raws.semicolon) && (S.source && S.source.end ? (c.source = this.sourcePath(S), c.original.line = S.source.end.line, c.original.column = S.source.end.column - 1, c.generated.line = l, c.generated.column = o - 2, this.map.addMapping(c)) : (c.source = m, c.original.line = 1, c.original.column = 0, c.generated.line = l, c.generated.column = o - 1, this.map.addMapping(c)));
        }
      });
    }
    isAnnotation() {
      return this.isInline() ? !0 : typeof this.mapOpts.annotation < "u" ? this.mapOpts.annotation : this.previous().length ? this.previous().some((l) => l.annotation) : !0;
    }
    isInline() {
      if (typeof this.mapOpts.inline < "u")
        return this.mapOpts.inline;
      let l = this.mapOpts.annotation;
      return typeof l < "u" && l !== !0 ? !1 : this.previous().length ? this.previous().some((o) => o.inline) : !0;
    }
    isMap() {
      return typeof this.opts.map < "u" ? !!this.opts.map : this.previous().length > 0;
    }
    isSourcesContent() {
      return typeof this.mapOpts.sourcesContent < "u" ? this.mapOpts.sourcesContent : this.previous().length ? this.previous().some((l) => l.withContent()) : !0;
    }
    outputFile() {
      return this.opts.to ? this.path(this.opts.to) : this.opts.from ? this.path(this.opts.from) : "to.css";
    }
    path(l) {
      if (this.mapOpts.absolute || l.charCodeAt(0) === 60 || /^\w+:\/\//.test(l)) return l;
      let o = this.memoizedPaths.get(l);
      if (o) return o;
      let m = this.opts.to ? s(this.opts.to) : ".";
      typeof this.mapOpts.annotation == "string" && (m = s(r(m, this.mapOpts.annotation)));
      let c = i(m, l);
      return this.memoizedPaths.set(l, c), c;
    }
    previous() {
      if (!this.previousMaps)
        if (this.previousMaps = [], this.root)
          this.root.walk((l) => {
            if (l.source && l.source.input.map) {
              let o = l.source.input.map;
              this.previousMaps.includes(o) || this.previousMaps.push(o);
            }
          });
        else {
          let l = new d(this.originalCSS, this.opts);
          l.map && this.previousMaps.push(l.map);
        }
      return this.previousMaps;
    }
    setSourcesContent() {
      let l = {};
      if (this.root)
        this.root.walk((o) => {
          if (o.source) {
            let m = o.source.input.from;
            if (m && !l[m]) {
              l[m] = !0;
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
    sourcePath(l) {
      return this.mapOpts.from ? this.toUrl(this.mapOpts.from) : this.usesFileUrls ? this.toFileUrl(l.source.input.from) : this.toUrl(this.path(l.source.input.from));
    }
    toBase64(l) {
      return Buffer ? Buffer.from(l).toString("base64") : window.btoa(unescape(encodeURIComponent(l)));
    }
    toFileUrl(l) {
      let o = this.memoizedFileURLs.get(l);
      if (o) return o;
      if (f) {
        let m = f(l).toString();
        return this.memoizedFileURLs.set(l, m), m;
      } else
        throw new Error(
          "`map.absolute` option is not available in this PostCSS build"
        );
    }
    toUrl(l) {
      let o = this.memoizedURLs.get(l);
      if (o) return o;
      a === "\\" && (l = l.replace(/\\/g, "/"));
      let m = encodeURI(l).replace(/[#?]/g, encodeURIComponent);
      return this.memoizedURLs.set(l, m), m;
    }
  }
  return $t = n, $t;
}
var Ft, Ps;
function St() {
  if (Ps) return Ft;
  Ps = 1;
  let e = yt();
  class t extends e {
    constructor(i) {
      super(i), this.type = "comment";
    }
  }
  return Ft = t, t.default = t, Ft;
}
var Bt, Ts;
function Oe() {
  if (Ts) return Bt;
  Ts = 1;
  let { isClean: e, my: t } = Kr(), s = wt(), i = St(), r = yt(), a, f, d, u;
  function p(l) {
    return l.map((o) => (o.nodes && (o.nodes = p(o.nodes)), delete o.source, o));
  }
  function n(l) {
    if (l[e] = !1, l.proxyOf.nodes)
      for (let o of l.proxyOf.nodes)
        n(o);
  }
  class h extends r {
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
        typeof o.value != "string" && (o.value = String(o.value)), o = [new s(o)];
      } else if (o.selector)
        o = [new f(o)];
      else if (o.name)
        o = [new d(o)];
      else if (o.text)
        o = [new i(o)];
      else
        throw new Error("Unknown node type in node creation");
      return o.map((g) => (g[t] || h.rebuild(g), g = g.proxyOf, g.parent && g.parent.removeChild(g), g[e] && n(g), typeof g.raws.before > "u" && m && typeof m.raws.before < "u" && (g.raws.before = m.raws.before.replace(/\S/g, "")), g.parent = this.proxyOf, g));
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
  return h.registerParse = (l) => {
    a = l;
  }, h.registerRule = (l) => {
    f = l;
  }, h.registerAtRule = (l) => {
    d = l;
  }, h.registerRoot = (l) => {
    u = l;
  }, Bt = h, h.default = h, h.rebuild = (l) => {
    l.type === "atrule" ? Object.setPrototypeOf(l, d.prototype) : l.type === "rule" ? Object.setPrototypeOf(l, f.prototype) : l.type === "decl" ? Object.setPrototypeOf(l, s.prototype) : l.type === "comment" ? Object.setPrototypeOf(l, i.prototype) : l.type === "root" && Object.setPrototypeOf(l, u.prototype), l[t] = !0, l.nodes && l.nodes.forEach((o) => {
      h.rebuild(o);
    });
  }, Bt;
}
var zt, _s;
function Xr() {
  if (_s) return zt;
  _s = 1;
  let e = Oe(), t, s;
  class i extends e {
    constructor(a) {
      super({ type: "document", ...a }), this.nodes || (this.nodes = []);
    }
    toResult(a = {}) {
      return new t(new s(), this, a).stringify();
    }
  }
  return i.registerLazyResult = (r) => {
    t = r;
  }, i.registerProcessor = (r) => {
    s = r;
  }, zt = i, i.default = i, zt;
}
var Wt, Ds;
function Sn() {
  if (Ds) return Wt;
  Ds = 1;
  let e = {};
  return Wt = function(s) {
    e[s] || (e[s] = !0, typeof console < "u" && console.warn && console.warn(s));
  }, Wt;
}
var jt, Us;
function vn() {
  if (Us) return jt;
  Us = 1;
  class e {
    constructor(s, i = {}) {
      if (this.type = "warning", this.text = s, i.node && i.node.source) {
        let r = i.node.rangeBy(i);
        this.line = r.start.line, this.column = r.start.column, this.endLine = r.end.line, this.endColumn = r.end.column;
      }
      for (let r in i) this[r] = i[r];
    }
    toString() {
      return this.node ? this.node.error(this.text, {
        index: this.index,
        plugin: this.plugin,
        word: this.word
      }).message : this.plugin ? this.plugin + ": " + this.text : this.text;
    }
  }
  return jt = e, e.default = e, jt;
}
var qt, $s;
function Qr() {
  if ($s) return qt;
  $s = 1;
  let e = vn();
  class t {
    constructor(i, r, a) {
      this.processor = i, this.messages = [], this.root = r, this.opts = a, this.css = void 0, this.map = void 0;
    }
    toString() {
      return this.css;
    }
    warn(i, r = {}) {
      r.plugin || this.lastPlugin && this.lastPlugin.postcssPlugin && (r.plugin = this.lastPlugin.postcssPlugin);
      let a = new e(i, r);
      return this.messages.push(a), a;
    }
    warnings() {
      return this.messages.filter((i) => i.type === "warning");
    }
    get content() {
      return this.css;
    }
  }
  return qt = t, t.default = t, qt;
}
var Ht, Fs;
function ga() {
  if (Fs) return Ht;
  Fs = 1;
  const e = 39, t = 34, s = 92, i = 47, r = 10, a = 32, f = 12, d = 9, u = 13, p = 91, n = 93, h = 40, l = 41, o = 123, m = 125, c = 59, g = 42, v = 58, b = 64, S = /[\t\n\f\r "#'()/;[\\\]{}]/g, x = /[\t\n\f\r !"#'():;@[\\\]{}]|\/(?=\*)/g, y = /.[\r\n"'(/\\]/, w = /[\da-f]/i;
  return Ht = function(O, I = {}) {
    let E = O.css.valueOf(), k = I.ignoreErrors, N, R, ue, se, $, U, G, X, J, F, we = E.length, M = 0, pe = [], ae = [];
    function Fe() {
      return M;
    }
    function Z(L) {
      throw O.error("Unclosed " + L, M);
    }
    function ce() {
      return ae.length === 0 && M >= we;
    }
    function xe(L) {
      if (ae.length) return ae.pop();
      if (M >= we) return;
      let Y = L ? L.ignoreUnclosed : !1;
      switch (N = E.charCodeAt(M), N) {
        case r:
        case a:
        case d:
        case u:
        case f: {
          R = M;
          do
            R += 1, N = E.charCodeAt(R);
          while (N === a || N === r || N === d || N === u || N === f);
          F = ["space", E.slice(M, R)], M = R - 1;
          break;
        }
        case p:
        case n:
        case o:
        case m:
        case v:
        case c:
        case l: {
          let B = String.fromCharCode(N);
          F = [B, B, M];
          break;
        }
        case h: {
          if (X = pe.length ? pe.pop()[1] : "", J = E.charCodeAt(M + 1), X === "url" && J !== e && J !== t && J !== a && J !== r && J !== d && J !== f && J !== u) {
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
            R = E.indexOf(")", M + 1), se = E.slice(M, R + 1), R === -1 || y.test(se) ? F = ["(", "(", M] : (F = ["brackets", se, M, R], M = R);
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
          if (N = E.charCodeAt(R + 1), $ && N !== i && N !== a && N !== r && N !== d && N !== u && N !== f && (R += 1, w.test(E.charAt(R)))) {
            for (; w.test(E.charAt(R + 1)); )
              R += 1;
            E.charCodeAt(R + 1) === a && (R += 1);
          }
          F = ["word", E.slice(M, R + 1), M, R], M = R;
          break;
        }
        default: {
          N === i && E.charCodeAt(M + 1) === g ? (R = E.indexOf("*/", M + 2) + 1, R === 0 && (k || Y ? R = E.length : Z("comment")), F = ["comment", E.slice(M, R + 1), M, R], M = R) : (x.lastIndex = M + 1, x.test(E), x.lastIndex === 0 ? R = E.length - 1 : R = x.lastIndex - 2, F = ["word", E.slice(M, R + 1), M, R], pe.push(F), M = R);
          break;
        }
      }
      return M++, F;
    }
    function be(L) {
      ae.push(L);
    }
    return {
      back: be,
      endOfFile: ce,
      nextToken: xe,
      position: Fe
    };
  }, Ht;
}
var Vt, Bs;
function Zr() {
  if (Bs) return Vt;
  Bs = 1;
  let e = Oe();
  class t extends e {
    constructor(i) {
      super(i), this.type = "atrule";
    }
    append(...i) {
      return this.proxyOf.nodes || (this.nodes = []), super.append(...i);
    }
    prepend(...i) {
      return this.proxyOf.nodes || (this.nodes = []), super.prepend(...i);
    }
  }
  return Vt = t, t.default = t, e.registerAtRule(t), Vt;
}
var Gt, zs;
function Ve() {
  if (zs) return Gt;
  zs = 1;
  let e = Oe(), t, s;
  class i extends e {
    constructor(a) {
      super(a), this.type = "root", this.nodes || (this.nodes = []);
    }
    normalize(a, f, d) {
      let u = super.normalize(a);
      if (f) {
        if (d === "prepend")
          this.nodes.length > 1 ? f.raws.before = this.nodes[1].raws.before : delete f.raws.before;
        else if (this.first !== f)
          for (let p of u)
            p.raws.before = f.raws.before;
      }
      return u;
    }
    removeChild(a, f) {
      let d = this.index(a);
      return !f && d === 0 && this.nodes.length > 1 && (this.nodes[1].raws.before = this.nodes[d].raws.before), super.removeChild(a);
    }
    toResult(a = {}) {
      return new t(new s(), this, a).stringify();
    }
  }
  return i.registerLazyResult = (r) => {
    t = r;
  }, i.registerProcessor = (r) => {
    s = r;
  }, Gt = i, i.default = i, e.registerRoot(i), Gt;
}
var Jt, Ws;
function Cn() {
  if (Ws) return Jt;
  Ws = 1;
  let e = {
    comma(t) {
      return e.split(t, [","], !0);
    },
    space(t) {
      let s = [" ", `
`, "	"];
      return e.split(t, s);
    },
    split(t, s, i) {
      let r = [], a = "", f = !1, d = 0, u = !1, p = "", n = !1;
      for (let h of t)
        n ? n = !1 : h === "\\" ? n = !0 : u ? h === p && (u = !1) : h === '"' || h === "'" ? (u = !0, p = h) : h === "(" ? d += 1 : h === ")" ? d > 0 && (d -= 1) : d === 0 && s.includes(h) && (f = !0), f ? (a !== "" && r.push(a.trim()), a = "", f = !1) : a += h;
      return (i || a !== "") && r.push(a.trim()), r;
    }
  };
  return Jt = e, e.default = e, Jt;
}
var Yt, js;
function es() {
  if (js) return Yt;
  js = 1;
  let e = Oe(), t = Cn();
  class s extends e {
    constructor(r) {
      super(r), this.type = "rule", this.nodes || (this.nodes = []);
    }
    get selectors() {
      return t.comma(this.selector);
    }
    set selectors(r) {
      let a = this.selector ? this.selector.match(/,\s*/) : null, f = a ? a[0] : "," + this.raw("between", "beforeOpen");
      this.selector = r.join(f);
    }
  }
  return Yt = s, s.default = s, e.registerRule(s), Yt;
}
var Kt, qs;
function ya() {
  if (qs) return Kt;
  qs = 1;
  let e = wt(), t = ga(), s = St(), i = Zr(), r = Ve(), a = es();
  const f = {
    empty: !0,
    space: !0
  };
  function d(p) {
    for (let n = p.length - 1; n >= 0; n--) {
      let h = p[n], l = h[3] || h[2];
      if (l) return l;
    }
  }
  class u {
    constructor(n) {
      this.input = n, this.root = new r(), this.current = this.root, this.spaces = "", this.semicolon = !1, this.createTokenizer(), this.root.source = { input: n, start: { column: 1, line: 1, offset: 0 } };
    }
    atrule(n) {
      let h = new i();
      h.name = n[1].slice(1), h.name === "" && this.unnamedAtrule(h, n), this.init(h, n[2]);
      let l, o, m, c = !1, g = !1, v = [], b = [];
      for (; !this.tokenizer.endOfFile(); ) {
        if (n = this.tokenizer.nextToken(), l = n[0], l === "(" || l === "[" ? b.push(l === "(" ? ")" : "]") : l === "{" && b.length > 0 ? b.push("}") : l === b[b.length - 1] && b.pop(), b.length === 0)
          if (l === ";") {
            h.source.end = this.getPosition(n[2]), h.source.end.offset++, this.semicolon = !0;
            break;
          } else if (l === "{") {
            g = !0;
            break;
          } else if (l === "}") {
            if (v.length > 0) {
              for (m = v.length - 1, o = v[m]; o && o[0] === "space"; )
                o = v[--m];
              o && (h.source.end = this.getPosition(o[3] || o[2]), h.source.end.offset++);
            }
            this.end(n);
            break;
          } else
            v.push(n);
        else
          v.push(n);
        if (this.tokenizer.endOfFile()) {
          c = !0;
          break;
        }
      }
      h.raws.between = this.spacesAndCommentsFromEnd(v), v.length ? (h.raws.afterName = this.spacesAndCommentsFromStart(v), this.raw(h, "params", v), c && (n = v[v.length - 1], h.source.end = this.getPosition(n[3] || n[2]), h.source.end.offset++, this.spaces = h.raws.between, h.raws.between = "")) : (h.raws.afterName = "", h.params = ""), g && (h.nodes = [], this.current = h);
    }
    checkMissedSemicolon(n) {
      let h = this.colon(n);
      if (h === !1) return;
      let l = 0, o;
      for (let m = h - 1; m >= 0 && (o = n[m], !(o[0] !== "space" && (l += 1, l === 2))); m--)
        ;
      throw this.input.error(
        "Missed semicolon",
        o[0] === "word" ? o[3] + 1 : o[2]
      );
    }
    colon(n) {
      let h = 0, l, o, m;
      for (let [c, g] of n.entries()) {
        if (l = g, o = l[0], o === "(" && (h += 1), o === ")" && (h -= 1), h === 0 && o === ":")
          if (!m)
            this.doubleColon(l);
          else {
            if (m[0] === "word" && m[1] === "progid")
              continue;
            return c;
          }
        m = l;
      }
      return !1;
    }
    comment(n) {
      let h = new s();
      this.init(h, n[2]), h.source.end = this.getPosition(n[3] || n[2]), h.source.end.offset++;
      let l = n[1].slice(2, -2);
      if (/^\s*$/.test(l))
        h.text = "", h.raws.left = l, h.raws.right = "";
      else {
        let o = l.match(/^(\s*)([^]*\S)(\s*)$/);
        h.text = o[2], h.raws.left = o[1], h.raws.right = o[3];
      }
    }
    createTokenizer() {
      this.tokenizer = t(this.input);
    }
    decl(n, h) {
      let l = new e();
      this.init(l, n[0][2]);
      let o = n[n.length - 1];
      for (o[0] === ";" && (this.semicolon = !0, n.pop()), l.source.end = this.getPosition(
        o[3] || o[2] || d(n)
      ), l.source.end.offset++; n[0][0] !== "word"; )
        n.length === 1 && this.unknownWord(n), l.raws.before += n.shift()[1];
      for (l.source.start = this.getPosition(n[0][2]), l.prop = ""; n.length; ) {
        let b = n[0][0];
        if (b === ":" || b === "space" || b === "comment")
          break;
        l.prop += n.shift()[1];
      }
      l.raws.between = "";
      let m;
      for (; n.length; )
        if (m = n.shift(), m[0] === ":") {
          l.raws.between += m[1];
          break;
        } else
          m[0] === "word" && /\w/.test(m[1]) && this.unknownWord([m]), l.raws.between += m[1];
      (l.prop[0] === "_" || l.prop[0] === "*") && (l.raws.before += l.prop[0], l.prop = l.prop.slice(1));
      let c = [], g;
      for (; n.length && (g = n[0][0], !(g !== "space" && g !== "comment")); )
        c.push(n.shift());
      this.precheckMissedSemicolon(n);
      for (let b = n.length - 1; b >= 0; b--) {
        if (m = n[b], m[1].toLowerCase() === "!important") {
          l.important = !0;
          let S = this.stringFrom(n, b);
          S = this.spacesFromEnd(n) + S, S !== " !important" && (l.raws.important = S);
          break;
        } else if (m[1].toLowerCase() === "important") {
          let S = n.slice(0), x = "";
          for (let y = b; y > 0; y--) {
            let w = S[y][0];
            if (x.trim().indexOf("!") === 0 && w !== "space")
              break;
            x = S.pop()[1] + x;
          }
          x.trim().indexOf("!") === 0 && (l.important = !0, l.raws.important = x, n = S);
        }
        if (m[0] !== "space" && m[0] !== "comment")
          break;
      }
      n.some((b) => b[0] !== "space" && b[0] !== "comment") && (l.raws.between += c.map((b) => b[1]).join(""), c = []), this.raw(l, "value", c.concat(n), h), l.value.includes(":") && !h && this.checkMissedSemicolon(n);
    }
    doubleColon(n) {
      throw this.input.error(
        "Double colon",
        { offset: n[2] },
        { offset: n[2] + n[1].length }
      );
    }
    emptyRule(n) {
      let h = new a();
      this.init(h, n[2]), h.selector = "", h.raws.between = "", this.current = h;
    }
    end(n) {
      this.current.nodes && this.current.nodes.length && (this.current.raws.semicolon = this.semicolon), this.semicolon = !1, this.current.raws.after = (this.current.raws.after || "") + this.spaces, this.spaces = "", this.current.parent ? (this.current.source.end = this.getPosition(n[2]), this.current.source.end.offset++, this.current = this.current.parent) : this.unexpectedClose(n);
    }
    endFile() {
      this.current.parent && this.unclosedBlock(), this.current.nodes && this.current.nodes.length && (this.current.raws.semicolon = this.semicolon), this.current.raws.after = (this.current.raws.after || "") + this.spaces, this.root.source.end = this.getPosition(this.tokenizer.position());
    }
    freeSemicolon(n) {
      if (this.spaces += n[1], this.current.nodes) {
        let h = this.current.nodes[this.current.nodes.length - 1];
        h && h.type === "rule" && !h.raws.ownSemicolon && (h.raws.ownSemicolon = this.spaces, this.spaces = "");
      }
    }
    // Helpers
    getPosition(n) {
      let h = this.input.fromOffset(n);
      return {
        column: h.col,
        line: h.line,
        offset: n
      };
    }
    init(n, h) {
      this.current.push(n), n.source = {
        input: this.input,
        start: this.getPosition(h)
      }, n.raws.before = this.spaces, this.spaces = "", n.type !== "comment" && (this.semicolon = !1);
    }
    other(n) {
      let h = !1, l = null, o = !1, m = null, c = [], g = n[1].startsWith("--"), v = [], b = n;
      for (; b; ) {
        if (l = b[0], v.push(b), l === "(" || l === "[")
          m || (m = b), c.push(l === "(" ? ")" : "]");
        else if (g && o && l === "{")
          m || (m = b), c.push("}");
        else if (c.length === 0)
          if (l === ";")
            if (o) {
              this.decl(v, g);
              return;
            } else
              break;
          else if (l === "{") {
            this.rule(v);
            return;
          } else if (l === "}") {
            this.tokenizer.back(v.pop()), h = !0;
            break;
          } else l === ":" && (o = !0);
        else l === c[c.length - 1] && (c.pop(), c.length === 0 && (m = null));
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
      let n;
      for (; !this.tokenizer.endOfFile(); )
        switch (n = this.tokenizer.nextToken(), n[0]) {
          case "space":
            this.spaces += n[1];
            break;
          case ";":
            this.freeSemicolon(n);
            break;
          case "}":
            this.end(n);
            break;
          case "comment":
            this.comment(n);
            break;
          case "at-word":
            this.atrule(n);
            break;
          case "{":
            this.emptyRule(n);
            break;
          default:
            this.other(n);
            break;
        }
      this.endFile();
    }
    precheckMissedSemicolon() {
    }
    raw(n, h, l, o) {
      let m, c, g = l.length, v = "", b = !0, S, x;
      for (let y = 0; y < g; y += 1)
        m = l[y], c = m[0], c === "space" && y === g - 1 && !o ? b = !1 : c === "comment" ? (x = l[y - 1] ? l[y - 1][0] : "empty", S = l[y + 1] ? l[y + 1][0] : "empty", !f[x] && !f[S] ? v.slice(-1) === "," ? b = !1 : v += m[1] : b = !1) : v += m[1];
      if (!b) {
        let y = l.reduce((w, C) => w + C[1], "");
        n.raws[h] = { raw: y, value: v };
      }
      n[h] = v;
    }
    rule(n) {
      n.pop();
      let h = new a();
      this.init(h, n[0][2]), h.raws.between = this.spacesAndCommentsFromEnd(n), this.raw(h, "selector", n), this.current = h;
    }
    spacesAndCommentsFromEnd(n) {
      let h, l = "";
      for (; n.length && (h = n[n.length - 1][0], !(h !== "space" && h !== "comment")); )
        l = n.pop()[1] + l;
      return l;
    }
    // Errors
    spacesAndCommentsFromStart(n) {
      let h, l = "";
      for (; n.length && (h = n[0][0], !(h !== "space" && h !== "comment")); )
        l += n.shift()[1];
      return l;
    }
    spacesFromEnd(n) {
      let h, l = "";
      for (; n.length && (h = n[n.length - 1][0], h === "space"); )
        l = n.pop()[1] + l;
      return l;
    }
    stringFrom(n, h) {
      let l = "";
      for (let o = h; o < n.length; o++)
        l += n[o][1];
      return n.splice(h, n.length - h), l;
    }
    unclosedBlock() {
      let n = this.current.source.start;
      throw this.input.error("Unclosed block", n.line, n.column);
    }
    unclosedBracket(n) {
      throw this.input.error(
        "Unclosed bracket",
        { offset: n[2] },
        { offset: n[2] + 1 }
      );
    }
    unexpectedClose(n) {
      throw this.input.error(
        "Unexpected }",
        { offset: n[2] },
        { offset: n[2] + 1 }
      );
    }
    unknownWord(n) {
      throw this.input.error(
        "Unknown word",
        { offset: n[0][2] },
        { offset: n[0][2] + n[0][1].length }
      );
    }
    unnamedAtrule(n, h) {
      throw this.input.error(
        "At-rule without name",
        { offset: h[2] },
        { offset: h[2] + h[1].length }
      );
    }
  }
  return Kt = u, Kt;
}
var Xt, Hs;
function ts() {
  if (Hs) return Xt;
  Hs = 1;
  let e = Oe(), t = ya(), s = bt();
  function i(r, a) {
    let f = new s(r, a), d = new t(f);
    try {
      d.parse();
    } catch (u) {
      throw process.env.NODE_ENV !== "production" && u.name === "CssSyntaxError" && a && a.from && (/\.scss$/i.test(a.from) ? u.message += `
You tried to parse SCSS with the standard CSS parser; try again with the postcss-scss parser` : /\.sass/i.test(a.from) ? u.message += `
You tried to parse Sass with the standard CSS parser; try again with the postcss-sass parser` : /\.less$/i.test(a.from) && (u.message += `
You tried to parse Less with the standard CSS parser; try again with the postcss-less parser`)), u;
    }
    return d.root;
  }
  return Xt = i, i.default = i, e.registerParse(i), Xt;
}
var Qt, Vs;
function xn() {
  if (Vs) return Qt;
  Vs = 1;
  let { isClean: e, my: t } = Kr(), s = bn(), i = gt(), r = Oe(), a = Xr(), f = Sn(), d = Qr(), u = ts(), p = Ve();
  const n = {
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
  }, l = {
    Once: !0,
    postcssPlugin: !0,
    prepare: !0
  }, o = 0;
  function m(x) {
    return typeof x == "object" && typeof x.then == "function";
  }
  function c(x) {
    let y = !1, w = n[x.type];
    return x.type === "decl" ? y = x.prop.toLowerCase() : x.type === "atrule" && (y = x.name.toLowerCase()), y && x.append ? [
      w,
      w + "-" + y,
      o,
      w + "Exit",
      w + "Exit-" + y
    ] : y ? [w, w + "-" + y, w + "Exit", w + "Exit-" + y] : x.append ? [w, o, w + "Exit"] : [w, w + "Exit"];
  }
  function g(x) {
    let y;
    return x.type === "document" ? y = ["Document", o, "DocumentExit"] : x.type === "root" ? y = ["Root", o, "RootExit"] : y = c(x), {
      eventIndex: 0,
      events: y,
      iterator: 0,
      node: x,
      visitorIndex: 0,
      visitors: []
    };
  }
  function v(x) {
    return x[e] = !1, x.nodes && x.nodes.forEach((y) => v(y)), x;
  }
  let b = {};
  class S {
    constructor(y, w, C) {
      this.stringified = !1, this.processed = !1;
      let O;
      if (typeof w == "object" && w !== null && (w.type === "root" || w.type === "document"))
        O = v(w);
      else if (w instanceof S || w instanceof d)
        O = v(w.root), w.map && (typeof C.map > "u" && (C.map = {}), C.map.inline || (C.map.inline = !1), C.map.prev = w.map);
      else {
        let I = u;
        C.syntax && (I = C.syntax.parse), C.parser && (I = C.parser), I.parse && (I = I.parse);
        try {
          O = I(w, C);
        } catch (E) {
          this.processed = !0, this.error = E;
        }
        O && !O[t] && r.rebuild(O);
      }
      this.result = new d(y, O, C), this.helpers = { ...b, postcss: b, result: this.result }, this.plugins = this.processor.plugins.map((I) => typeof I == "object" && I.prepare ? { ...I, ...I.prepare(this.result) } : I);
    }
    async() {
      return this.error ? Promise.reject(this.error) : this.processed ? Promise.resolve(this.result) : (this.processing || (this.processing = this.runAsync()), this.processing);
    }
    catch(y) {
      return this.async().catch(y);
    }
    finally(y) {
      return this.async().then(y, y);
    }
    getAsyncError() {
      throw new Error("Use process(css).then(cb) to work with async plugins");
    }
    handleError(y, w) {
      let C = this.result.lastPlugin;
      try {
        if (w && w.addToError(y), this.error = y, y.name === "CssSyntaxError" && !y.plugin)
          y.plugin = C.postcssPlugin, y.setMessage();
        else if (C.postcssVersion && process.env.NODE_ENV !== "production") {
          let O = C.postcssPlugin, I = C.postcssVersion, E = this.result.processor.version, k = I.split("."), N = E.split(".");
          (k[0] !== N[0] || parseInt(k[1]) > parseInt(N[1])) && console.error(
            "Unknown error from PostCSS plugin. Your current PostCSS version is " + E + ", but " + O + " uses " + I + ". Perhaps this is the source of the error below."
          );
        }
      } catch (O) {
        console && console.error && console.error(O);
      }
      return y;
    }
    prepareVisitors() {
      this.listeners = {};
      let y = (w, C, O) => {
        this.listeners[C] || (this.listeners[C] = []), this.listeners[C].push([w, O]);
      };
      for (let w of this.plugins)
        if (typeof w == "object")
          for (let C in w) {
            if (!h[C] && /^[A-Z]/.test(C))
              throw new Error(
                `Unknown event ${C} in ${w.postcssPlugin}. Try to update PostCSS (${this.processor.version} now).`
              );
            if (!l[C])
              if (typeof w[C] == "object")
                for (let O in w[C])
                  O === "*" ? y(w, C, w[C][O]) : y(
                    w,
                    C + "-" + O.toLowerCase(),
                    w[C][O]
                  );
              else typeof w[C] == "function" && y(w, C, w[C]);
          }
      this.hasListener = Object.keys(this.listeners).length > 0;
    }
    async runAsync() {
      this.plugin = 0;
      for (let y = 0; y < this.plugins.length; y++) {
        let w = this.plugins[y], C = this.runOnRoot(w);
        if (m(C))
          try {
            await C;
          } catch (O) {
            throw this.handleError(O);
          }
      }
      if (this.prepareVisitors(), this.hasListener) {
        let y = this.result.root;
        for (; !y[e]; ) {
          y[e] = !0;
          let w = [g(y)];
          for (; w.length > 0; ) {
            let C = this.visitTick(w);
            if (m(C))
              try {
                await C;
              } catch (O) {
                let I = w[w.length - 1].node;
                throw this.handleError(O, I);
              }
          }
        }
        if (this.listeners.OnceExit)
          for (let [w, C] of this.listeners.OnceExit) {
            this.result.lastPlugin = w;
            try {
              if (y.type === "document") {
                let O = y.nodes.map(
                  (I) => C(I, this.helpers)
                );
                await Promise.all(O);
              } else
                await C(y, this.helpers);
            } catch (O) {
              throw this.handleError(O);
            }
          }
      }
      return this.processed = !0, this.stringify();
    }
    runOnRoot(y) {
      this.result.lastPlugin = y;
      try {
        if (typeof y == "object" && y.Once) {
          if (this.result.root.type === "document") {
            let w = this.result.root.nodes.map(
              (C) => y.Once(C, this.helpers)
            );
            return m(w[0]) ? Promise.all(w) : w;
          }
          return y.Once(this.result.root, this.helpers);
        } else if (typeof y == "function")
          return y(this.result.root, this.result);
      } catch (w) {
        throw this.handleError(w);
      }
    }
    stringify() {
      if (this.error) throw this.error;
      if (this.stringified) return this.result;
      this.stringified = !0, this.sync();
      let y = this.result.opts, w = i;
      y.syntax && (w = y.syntax.stringify), y.stringifier && (w = y.stringifier), w.stringify && (w = w.stringify);
      let O = new s(w, this.result.root, this.result.opts).generate();
      return this.result.css = O[0], this.result.map = O[1], this.result;
    }
    sync() {
      if (this.error) throw this.error;
      if (this.processed) return this.result;
      if (this.processed = !0, this.processing)
        throw this.getAsyncError();
      for (let y of this.plugins) {
        let w = this.runOnRoot(y);
        if (m(w))
          throw this.getAsyncError();
      }
      if (this.prepareVisitors(), this.hasListener) {
        let y = this.result.root;
        for (; !y[e]; )
          y[e] = !0, this.walkSync(y);
        if (this.listeners.OnceExit)
          if (y.type === "document")
            for (let w of y.nodes)
              this.visitSync(this.listeners.OnceExit, w);
          else
            this.visitSync(this.listeners.OnceExit, y);
      }
      return this.result;
    }
    then(y, w) {
      return process.env.NODE_ENV !== "production" && ("from" in this.opts || f(
        "Without `from` option PostCSS could generate wrong source map and will not find Browserslist config. Set it to CSS file path or to `undefined` to prevent this warning."
      )), this.async().then(y, w);
    }
    toString() {
      return this.css;
    }
    visitSync(y, w) {
      for (let [C, O] of y) {
        this.result.lastPlugin = C;
        let I;
        try {
          I = O(w, this.helpers);
        } catch (E) {
          throw this.handleError(E, w.proxyOf);
        }
        if (w.type !== "root" && w.type !== "document" && !w.parent)
          return !0;
        if (m(I))
          throw this.getAsyncError();
      }
    }
    visitTick(y) {
      let w = y[y.length - 1], { node: C, visitors: O } = w;
      if (C.type !== "root" && C.type !== "document" && !C.parent) {
        y.pop();
        return;
      }
      if (O.length > 0 && w.visitorIndex < O.length) {
        let [E, k] = O[w.visitorIndex];
        w.visitorIndex += 1, w.visitorIndex === O.length && (w.visitors = [], w.visitorIndex = 0), this.result.lastPlugin = E;
        try {
          return k(C.toProxy(), this.helpers);
        } catch (N) {
          throw this.handleError(N, C);
        }
      }
      if (w.iterator !== 0) {
        let E = w.iterator, k;
        for (; k = C.nodes[C.indexes[E]]; )
          if (C.indexes[E] += 1, !k[e]) {
            k[e] = !0, y.push(g(k));
            return;
          }
        w.iterator = 0, delete C.indexes[E];
      }
      let I = w.events;
      for (; w.eventIndex < I.length; ) {
        let E = I[w.eventIndex];
        if (w.eventIndex += 1, E === o) {
          C.nodes && C.nodes.length && (C[e] = !0, w.iterator = C.getIterator());
          return;
        } else if (this.listeners[E]) {
          w.visitors = this.listeners[E];
          return;
        }
      }
      y.pop();
    }
    walkSync(y) {
      y[e] = !0;
      let w = c(y);
      for (let C of w)
        if (C === o)
          y.nodes && y.each((O) => {
            O[e] || this.walkSync(O);
          });
        else {
          let O = this.listeners[C];
          if (O && this.visitSync(O, y.toProxy()))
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
  }, Qt = S, S.default = S, p.registerLazyResult(S), a.registerLazyResult(S), Qt;
}
var Zt, Gs;
function wa() {
  if (Gs) return Zt;
  Gs = 1;
  let e = bn(), t = gt(), s = Sn(), i = ts();
  const r = Qr();
  class a {
    constructor(d, u, p) {
      u = u.toString(), this.stringified = !1, this._processor = d, this._css = u, this._opts = p, this._map = void 0;
      let n, h = t;
      this.result = new r(this._processor, n, this._opts), this.result.css = u;
      let l = this;
      Object.defineProperty(this.result, "root", {
        get() {
          return l.root;
        }
      });
      let o = new e(h, n, this._opts, u);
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
    then(d, u) {
      return process.env.NODE_ENV !== "production" && ("from" in this._opts || s(
        "Without `from` option PostCSS could generate wrong source map and will not find Browserslist config. Set it to CSS file path or to `undefined` to prevent this warning."
      )), this.async().then(d, u);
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
      let d, u = i;
      try {
        d = u(this._css, this._opts);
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
  return Zt = a, a.default = a, Zt;
}
var er, Js;
function ba() {
  if (Js) return er;
  Js = 1;
  let e = wa(), t = xn(), s = Xr(), i = Ve();
  class r {
    constructor(f = []) {
      this.version = "8.4.38", this.plugins = this.normalize(f);
    }
    normalize(f) {
      let d = [];
      for (let u of f)
        if (u.postcss === !0 ? u = u() : u.postcss && (u = u.postcss), typeof u == "object" && Array.isArray(u.plugins))
          d = d.concat(u.plugins);
        else if (typeof u == "object" && u.postcssPlugin)
          d.push(u);
        else if (typeof u == "function")
          d.push(u);
        else if (typeof u == "object" && (u.parse || u.stringify)) {
          if (process.env.NODE_ENV !== "production")
            throw new Error(
              "PostCSS syntaxes cannot be used as plugins. Instead, please use one of the syntax/parser/stringifier options as outlined in your PostCSS runner documentation."
            );
        } else
          throw new Error(u + " is not a PostCSS plugin");
      return d;
    }
    process(f, d = {}) {
      return !this.plugins.length && !d.parser && !d.stringifier && !d.syntax ? new e(this, f, d) : new t(this, f, d);
    }
    use(f) {
      return this.plugins = this.plugins.concat(this.normalize([f])), this;
    }
  }
  return er = r, r.default = r, i.registerProcessor(r), s.registerProcessor(r), er;
}
var tr, Ys;
function Sa() {
  if (Ys) return tr;
  Ys = 1;
  let e = wt(), t = wn(), s = St(), i = Zr(), r = bt(), a = Ve(), f = es();
  function d(u, p) {
    if (Array.isArray(u)) return u.map((l) => d(l));
    let { inputs: n, ...h } = u;
    if (n) {
      p = [];
      for (let l of n) {
        let o = { ...l, __proto__: r.prototype };
        o.map && (o.map = {
          ...o.map,
          __proto__: t.prototype
        }), p.push(o);
      }
    }
    if (h.nodes && (h.nodes = u.nodes.map((l) => d(l, p))), h.source) {
      let { inputId: l, ...o } = h.source;
      h.source = o, l != null && (h.source.input = p[l]);
    }
    if (h.type === "root")
      return new a(h);
    if (h.type === "decl")
      return new e(h);
    if (h.type === "rule")
      return new f(h);
    if (h.type === "comment")
      return new s(h);
    if (h.type === "atrule")
      return new i(h);
    throw new Error("Unknown node type: " + u.type);
  }
  return tr = d, d.default = d, tr;
}
var rr, Ks;
function va() {
  if (Ks) return rr;
  Ks = 1;
  let e = Yr(), t = wt(), s = xn(), i = Oe(), r = ba(), a = gt(), f = Sa(), d = Xr(), u = vn(), p = St(), n = Zr(), h = Qr(), l = bt(), o = ts(), m = Cn(), c = es(), g = Ve(), v = yt();
  function b(...S) {
    return S.length === 1 && Array.isArray(S[0]) && (S = S[0]), new r(S);
  }
  return b.plugin = function(x, y) {
    let w = !1;
    function C(...I) {
      console && console.warn && !w && (w = !0, console.warn(
        x + `: postcss.plugin was deprecated. Migration guide:
https://evilmartians.com/chronicles/postcss-8-plugin-migration`
      ), process.env.LANG && process.env.LANG.startsWith("cn") && console.warn(
        x + `: 里面 postcss.plugin 被弃用. 迁移指南:
https://www.w3ctech.com/topic/2226`
      ));
      let E = y(...I);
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
  }, b.stringify = a, b.parse = o, b.fromJSON = f, b.list = m, b.comment = (S) => new p(S), b.atRule = (S) => new n(S), b.decl = (S) => new t(S), b.rule = (S) => new c(S), b.root = (S) => new g(S), b.document = (S) => new d(S), b.CssSyntaxError = e, b.Declaration = t, b.Container = i, b.Processor = r, b.Document = d, b.Comment = p, b.Warning = u, b.AtRule = n, b.Result = h, b.Input = l, b.Rule = c, b.Root = g, b.Node = v, s.registerPostcss(b), rr = b, b.default = b, rr;
}
var Ca = va();
const j = /* @__PURE__ */ ca(Ca);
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
var xa = Object.defineProperty, Ra = (e, t, s) => t in e ? xa(e, t, { enumerable: !0, configurable: !0, writable: !0, value: s }) : e[t] = s, le = (e, t, s) => Ra(e, typeof t != "symbol" ? t + "" : t, s);
Date.now().toString();
function Oa(e) {
  return e && e.__esModule && Object.prototype.hasOwnProperty.call(e, "default") ? e.default : e;
}
function Ea(e) {
  if (e.__esModule) return e;
  var t = e.default;
  if (typeof t == "function") {
    var s = function i() {
      return this instanceof i ? Reflect.construct(t, arguments, this.constructor) : t.apply(this, arguments);
    };
    s.prototype = t.prototype;
  } else s = {};
  return Object.defineProperty(s, "__esModule", { value: !0 }), Object.keys(e).forEach(function(i) {
    var r = Object.getOwnPropertyDescriptor(e, i);
    Object.defineProperty(s, i, r.get ? r : {
      enumerable: !0,
      get: function() {
        return e[i];
      }
    });
  }), s;
}
var tt = { exports: {} }, Xs;
function Ma() {
  if (Xs) return tt.exports;
  Xs = 1;
  var e = String, t = function() {
    return { isColorSupported: !1, reset: e, bold: e, dim: e, italic: e, underline: e, inverse: e, hidden: e, strikethrough: e, black: e, red: e, green: e, yellow: e, blue: e, magenta: e, cyan: e, white: e, gray: e, bgBlack: e, bgRed: e, bgGreen: e, bgYellow: e, bgBlue: e, bgMagenta: e, bgCyan: e, bgWhite: e };
  };
  return tt.exports = t(), tt.exports.createColors = t, tt.exports;
}
const Ia = {}, Aa = /* @__PURE__ */ Object.freeze(/* @__PURE__ */ Object.defineProperty({
  __proto__: null,
  default: Ia
}, Symbol.toStringTag, { value: "Module" })), de = /* @__PURE__ */ Ea(Aa);
var sr, Qs;
function rs() {
  if (Qs) return sr;
  Qs = 1;
  let e = /* @__PURE__ */ Ma(), t = de;
  class s extends Error {
    constructor(r, a, f, d, u, p) {
      super(r), this.name = "CssSyntaxError", this.reason = r, u && (this.file = u), d && (this.source = d), p && (this.plugin = p), typeof a < "u" && typeof f < "u" && (typeof a == "number" ? (this.line = a, this.column = f) : (this.line = a.line, this.column = a.column, this.endLine = f.line, this.endColumn = f.column)), this.setMessage(), Error.captureStackTrace && Error.captureStackTrace(this, s);
    }
    setMessage() {
      this.message = this.plugin ? this.plugin + ": " : "", this.message += this.file ? this.file : "<css input>", typeof this.line < "u" && (this.message += ":" + this.line + ":" + this.column), this.message += ": " + this.reason;
    }
    showSourceCode(r) {
      if (!this.source) return "";
      let a = this.source;
      r == null && (r = e.isColorSupported), t && r && (a = t(a));
      let f = a.split(/\r?\n/), d = Math.max(this.line - 3, 0), u = Math.min(this.line + 2, f.length), p = String(u).length, n, h;
      if (r) {
        let { bold: l, gray: o, red: m } = e.createColors(!0);
        n = (c) => l(m(c)), h = (c) => o(c);
      } else
        n = h = (l) => l;
      return f.slice(d, u).map((l, o) => {
        let m = d + 1 + o, c = " " + (" " + m).slice(-p) + " | ";
        if (m === this.line) {
          let g = h(c.replace(/\d/g, " ")) + l.slice(0, this.column - 1).replace(/[^\t]/g, " ");
          return n(">") + h(c) + l + `
 ` + g + n("^");
        }
        return " " + h(c) + l;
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
  return sr = s, s.default = s, sr;
}
var rt = {}, Zs;
function ss() {
  return Zs || (Zs = 1, rt.isClean = Symbol("isClean"), rt.my = Symbol("my")), rt;
}
var ir, ei;
function Rn() {
  if (ei) return ir;
  ei = 1;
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
  function t(i) {
    return i[0].toUpperCase() + i.slice(1);
  }
  class s {
    constructor(r) {
      this.builder = r;
    }
    atrule(r, a) {
      let f = "@" + r.name, d = r.params ? this.rawValue(r, "params") : "";
      if (typeof r.raws.afterName < "u" ? f += r.raws.afterName : d && (f += " "), r.nodes)
        this.block(r, f + d);
      else {
        let u = (r.raws.between || "") + (a ? ";" : "");
        this.builder(f + d + u, r);
      }
    }
    beforeAfter(r, a) {
      let f;
      r.type === "decl" ? f = this.raw(r, null, "beforeDecl") : r.type === "comment" ? f = this.raw(r, null, "beforeComment") : a === "before" ? f = this.raw(r, null, "beforeRule") : f = this.raw(r, null, "beforeClose");
      let d = r.parent, u = 0;
      for (; d && d.type !== "root"; )
        u += 1, d = d.parent;
      if (f.includes(`
`)) {
        let p = this.raw(r, null, "indent");
        if (p.length)
          for (let n = 0; n < u; n++) f += p;
      }
      return f;
    }
    block(r, a) {
      let f = this.raw(r, "between", "beforeOpen");
      this.builder(a + f + "{", r, "start");
      let d;
      r.nodes && r.nodes.length ? (this.body(r), d = this.raw(r, "after")) : d = this.raw(r, "after", "emptyBody"), d && this.builder(d), this.builder("}", r, "end");
    }
    body(r) {
      let a = r.nodes.length - 1;
      for (; a > 0 && r.nodes[a].type === "comment"; )
        a -= 1;
      let f = this.raw(r, "semicolon");
      for (let d = 0; d < r.nodes.length; d++) {
        let u = r.nodes[d], p = this.raw(u, "before");
        p && this.builder(p), this.stringify(u, a !== d || f);
      }
    }
    comment(r) {
      let a = this.raw(r, "left", "commentLeft"), f = this.raw(r, "right", "commentRight");
      this.builder("/*" + a + r.text + f + "*/", r);
    }
    decl(r, a) {
      let f = this.raw(r, "between", "colon"), d = r.prop + f + this.rawValue(r, "value");
      r.important && (d += r.raws.important || " !important"), a && (d += ";"), this.builder(d, r);
    }
    document(r) {
      this.body(r);
    }
    raw(r, a, f) {
      let d;
      if (f || (f = a), a && (d = r.raws[a], typeof d < "u"))
        return d;
      let u = r.parent;
      if (f === "before" && (!u || u.type === "root" && u.first === r || u && u.type === "document"))
        return "";
      if (!u) return e[f];
      let p = r.root();
      if (p.rawCache || (p.rawCache = {}), typeof p.rawCache[f] < "u")
        return p.rawCache[f];
      if (f === "before" || f === "after")
        return this.beforeAfter(r, f);
      {
        let n = "raw" + t(f);
        this[n] ? d = this[n](p, r) : p.walk((h) => {
          if (d = h.raws[a], typeof d < "u") return !1;
        });
      }
      return typeof d > "u" && (d = e[f]), p.rawCache[f] = d, d;
    }
    rawBeforeClose(r) {
      let a;
      return r.walk((f) => {
        if (f.nodes && f.nodes.length > 0 && typeof f.raws.after < "u")
          return a = f.raws.after, a.includes(`
`) && (a = a.replace(/[^\n]+$/, "")), !1;
      }), a && (a = a.replace(/\S/g, "")), a;
    }
    rawBeforeComment(r, a) {
      let f;
      return r.walkComments((d) => {
        if (typeof d.raws.before < "u")
          return f = d.raws.before, f.includes(`
`) && (f = f.replace(/[^\n]+$/, "")), !1;
      }), typeof f > "u" ? f = this.raw(a, null, "beforeDecl") : f && (f = f.replace(/\S/g, "")), f;
    }
    rawBeforeDecl(r, a) {
      let f;
      return r.walkDecls((d) => {
        if (typeof d.raws.before < "u")
          return f = d.raws.before, f.includes(`
`) && (f = f.replace(/[^\n]+$/, "")), !1;
      }), typeof f > "u" ? f = this.raw(a, null, "beforeRule") : f && (f = f.replace(/\S/g, "")), f;
    }
    rawBeforeOpen(r) {
      let a;
      return r.walk((f) => {
        if (f.type !== "decl" && (a = f.raws.between, typeof a < "u"))
          return !1;
      }), a;
    }
    rawBeforeRule(r) {
      let a;
      return r.walk((f) => {
        if (f.nodes && (f.parent !== r || r.first !== f) && typeof f.raws.before < "u")
          return a = f.raws.before, a.includes(`
`) && (a = a.replace(/[^\n]+$/, "")), !1;
      }), a && (a = a.replace(/\S/g, "")), a;
    }
    rawColon(r) {
      let a;
      return r.walkDecls((f) => {
        if (typeof f.raws.between < "u")
          return a = f.raws.between.replace(/[^\s:]/g, ""), !1;
      }), a;
    }
    rawEmptyBody(r) {
      let a;
      return r.walk((f) => {
        if (f.nodes && f.nodes.length === 0 && (a = f.raws.after, typeof a < "u"))
          return !1;
      }), a;
    }
    rawIndent(r) {
      if (r.raws.indent) return r.raws.indent;
      let a;
      return r.walk((f) => {
        let d = f.parent;
        if (d && d !== r && d.parent && d.parent === r && typeof f.raws.before < "u") {
          let u = f.raws.before.split(`
`);
          return a = u[u.length - 1], a = a.replace(/\S/g, ""), !1;
        }
      }), a;
    }
    rawSemicolon(r) {
      let a;
      return r.walk((f) => {
        if (f.nodes && f.nodes.length && f.last.type === "decl" && (a = f.raws.semicolon, typeof a < "u"))
          return !1;
      }), a;
    }
    rawValue(r, a) {
      let f = r[a], d = r.raws[a];
      return d && d.value === f ? d.raw : f;
    }
    root(r) {
      this.body(r), r.raws.after && this.builder(r.raws.after);
    }
    rule(r) {
      this.block(r, this.rawValue(r, "selector")), r.raws.ownSemicolon && this.builder(r.raws.ownSemicolon, r, "end");
    }
    stringify(r, a) {
      if (!this[r.type])
        throw new Error(
          "Unknown AST node type " + r.type + ". Maybe you need to change PostCSS stringifier."
        );
      this[r.type](r, a);
    }
  }
  return ir = s, s.default = s, ir;
}
var nr, ti;
function vt() {
  if (ti) return nr;
  ti = 1;
  let e = Rn();
  function t(s, i) {
    new e(i).stringify(s);
  }
  return nr = t, t.default = t, nr;
}
var or, ri;
function Ct() {
  if (ri) return or;
  ri = 1;
  let { isClean: e, my: t } = ss(), s = rs(), i = Rn(), r = vt();
  function a(d, u) {
    let p = new d.constructor();
    for (let n in d) {
      if (!Object.prototype.hasOwnProperty.call(d, n) || n === "proxyCache") continue;
      let h = d[n], l = typeof h;
      n === "parent" && l === "object" ? u && (p[n] = u) : n === "source" ? p[n] = h : Array.isArray(h) ? p[n] = h.map((o) => a(o, p)) : (l === "object" && h !== null && (h = a(h)), p[n] = h);
    }
    return p;
  }
  class f {
    constructor(u = {}) {
      this.raws = {}, this[e] = !1, this[t] = !0;
      for (let p in u)
        if (p === "nodes") {
          this.nodes = [];
          for (let n of u[p])
            typeof n.clone == "function" ? this.append(n.clone()) : this.append(n);
        } else
          this[p] = u[p];
    }
    addToError(u) {
      if (u.postcssNode = this, u.stack && this.source && /\n\s{4}at /.test(u.stack)) {
        let p = this.source;
        u.stack = u.stack.replace(
          /\n\s{4}at /,
          `$&${p.input.from}:${p.start.line}:${p.start.column}$&`
        );
      }
      return u;
    }
    after(u) {
      return this.parent.insertAfter(this, u), this;
    }
    assign(u = {}) {
      for (let p in u)
        this[p] = u[p];
      return this;
    }
    before(u) {
      return this.parent.insertBefore(this, u), this;
    }
    cleanRaws(u) {
      delete this.raws.before, delete this.raws.after, u || delete this.raws.between;
    }
    clone(u = {}) {
      let p = a(this);
      for (let n in u)
        p[n] = u[n];
      return p;
    }
    cloneAfter(u = {}) {
      let p = this.clone(u);
      return this.parent.insertAfter(this, p), p;
    }
    cloneBefore(u = {}) {
      let p = this.clone(u);
      return this.parent.insertBefore(this, p), p;
    }
    error(u, p = {}) {
      if (this.source) {
        let { end: n, start: h } = this.rangeBy(p);
        return this.source.input.error(
          u,
          { column: h.column, line: h.line },
          { column: n.column, line: n.line },
          p
        );
      }
      return new s(u);
    }
    getProxyProcessor() {
      return {
        get(u, p) {
          return p === "proxyOf" ? u : p === "root" ? () => u.root().toProxy() : u[p];
        },
        set(u, p, n) {
          return u[p] === n || (u[p] = n, (p === "prop" || p === "value" || p === "name" || p === "params" || p === "important" || /* c8 ignore next */
          p === "text") && u.markDirty()), !0;
        }
      };
    }
    markDirty() {
      if (this[e]) {
        this[e] = !1;
        let u = this;
        for (; u = u.parent; )
          u[e] = !1;
      }
    }
    next() {
      if (!this.parent) return;
      let u = this.parent.index(this);
      return this.parent.nodes[u + 1];
    }
    positionBy(u, p) {
      let n = this.source.start;
      if (u.index)
        n = this.positionInside(u.index, p);
      else if (u.word) {
        p = this.toString();
        let h = p.indexOf(u.word);
        h !== -1 && (n = this.positionInside(h, p));
      }
      return n;
    }
    positionInside(u, p) {
      let n = p || this.toString(), h = this.source.start.column, l = this.source.start.line;
      for (let o = 0; o < u; o++)
        n[o] === `
` ? (h = 1, l += 1) : h += 1;
      return { column: h, line: l };
    }
    prev() {
      if (!this.parent) return;
      let u = this.parent.index(this);
      return this.parent.nodes[u - 1];
    }
    rangeBy(u) {
      let p = {
        column: this.source.start.column,
        line: this.source.start.line
      }, n = this.source.end ? {
        column: this.source.end.column + 1,
        line: this.source.end.line
      } : {
        column: p.column + 1,
        line: p.line
      };
      if (u.word) {
        let h = this.toString(), l = h.indexOf(u.word);
        l !== -1 && (p = this.positionInside(l, h), n = this.positionInside(l + u.word.length, h));
      } else
        u.start ? p = {
          column: u.start.column,
          line: u.start.line
        } : u.index && (p = this.positionInside(u.index)), u.end ? n = {
          column: u.end.column,
          line: u.end.line
        } : typeof u.endIndex == "number" ? n = this.positionInside(u.endIndex) : u.index && (n = this.positionInside(u.index + 1));
      return (n.line < p.line || n.line === p.line && n.column <= p.column) && (n = { column: p.column + 1, line: p.line }), { end: n, start: p };
    }
    raw(u, p) {
      return new i().raw(this, u, p);
    }
    remove() {
      return this.parent && this.parent.removeChild(this), this.parent = void 0, this;
    }
    replaceWith(...u) {
      if (this.parent) {
        let p = this, n = !1;
        for (let h of u)
          h === this ? n = !0 : n ? (this.parent.insertAfter(p, h), p = h) : this.parent.insertBefore(p, h);
        n || this.remove();
      }
      return this;
    }
    root() {
      let u = this;
      for (; u.parent && u.parent.type !== "document"; )
        u = u.parent;
      return u;
    }
    toJSON(u, p) {
      let n = {}, h = p == null;
      p = p || /* @__PURE__ */ new Map();
      let l = 0;
      for (let o in this) {
        if (!Object.prototype.hasOwnProperty.call(this, o) || o === "parent" || o === "proxyCache") continue;
        let m = this[o];
        if (Array.isArray(m))
          n[o] = m.map((c) => typeof c == "object" && c.toJSON ? c.toJSON(null, p) : c);
        else if (typeof m == "object" && m.toJSON)
          n[o] = m.toJSON(null, p);
        else if (o === "source") {
          let c = p.get(m.input);
          c == null && (c = l, p.set(m.input, l), l++), n[o] = {
            end: m.end,
            inputId: c,
            start: m.start
          };
        } else
          n[o] = m;
      }
      return h && (n.inputs = [...p.keys()].map((o) => o.toJSON())), n;
    }
    toProxy() {
      return this.proxyCache || (this.proxyCache = new Proxy(this, this.getProxyProcessor())), this.proxyCache;
    }
    toString(u = r) {
      u.stringify && (u = u.stringify);
      let p = "";
      return u(this, (n) => {
        p += n;
      }), p;
    }
    warn(u, p, n) {
      let h = { node: this };
      for (let l in n) h[l] = n[l];
      return u.warn(p, h);
    }
    get proxyOf() {
      return this;
    }
  }
  return or = f, f.default = f, or;
}
var ar, si;
function xt() {
  if (si) return ar;
  si = 1;
  let e = Ct();
  class t extends e {
    constructor(i) {
      i && typeof i.value < "u" && typeof i.value != "string" && (i = { ...i, value: String(i.value) }), super(i), this.type = "decl";
    }
    get variable() {
      return this.prop.startsWith("--") || this.prop[0] === "$";
    }
  }
  return ar = t, t.default = t, ar;
}
var lr, ii;
function Na() {
  if (ii) return lr;
  ii = 1;
  let e = "useandom-26T198340PX75pxJACKVERYMINDBUSHWOLF_GQZbfghjklqvwyzrict";
  return lr = { nanoid: (i = 21) => {
    let r = "", a = i;
    for (; a--; )
      r += e[Math.random() * 64 | 0];
    return r;
  }, customAlphabet: (i, r = 21) => (a = r) => {
    let f = "", d = a;
    for (; d--; )
      f += i[Math.random() * i.length | 0];
    return f;
  } }, lr;
}
var ur, ni;
function On() {
  if (ni) return ur;
  ni = 1;
  let { SourceMapConsumer: e, SourceMapGenerator: t } = de, { existsSync: s, readFileSync: i } = de, { dirname: r, join: a } = de;
  function f(u) {
    return Buffer ? Buffer.from(u, "base64").toString() : window.atob(u);
  }
  class d {
    constructor(p, n) {
      if (n.map === !1) return;
      this.loadAnnotation(p), this.inline = this.startWith(this.annotation, "data:");
      let h = n.map ? n.map.prev : void 0, l = this.loadMap(n.from, h);
      !this.mapFile && n.from && (this.mapFile = n.from), this.mapFile && (this.root = r(this.mapFile)), l && (this.text = l);
    }
    consumer() {
      return this.consumerCache || (this.consumerCache = new e(this.text)), this.consumerCache;
    }
    decodeInline(p) {
      let n = /^data:application\/json;charset=utf-?8;base64,/, h = /^data:application\/json;base64,/, l = /^data:application\/json;charset=utf-?8,/, o = /^data:application\/json,/;
      if (l.test(p) || o.test(p))
        return decodeURIComponent(p.substr(RegExp.lastMatch.length));
      if (n.test(p) || h.test(p))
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
      let n = p.match(/\/\*\s*# sourceMappingURL=/gm);
      if (!n) return;
      let h = p.lastIndexOf(n.pop()), l = p.indexOf("*/", h);
      h > -1 && l > -1 && (this.annotation = this.getAnnotationURL(p.substring(h, l)));
    }
    loadFile(p) {
      if (this.root = r(p), s(p))
        return this.mapFile = p, i(p, "utf-8").toString().trim();
    }
    loadMap(p, n) {
      if (n === !1) return !1;
      if (n) {
        if (typeof n == "string")
          return n;
        if (typeof n == "function") {
          let h = n(p);
          if (h) {
            let l = this.loadFile(h);
            if (!l)
              throw new Error(
                "Unable to load previous source map: " + h.toString()
              );
            return l;
          }
        } else {
          if (n instanceof e)
            return t.fromSourceMap(n).toString();
          if (n instanceof t)
            return n.toString();
          if (this.isMap(n))
            return JSON.stringify(n);
          throw new Error(
            "Unsupported previous source map format: " + n.toString()
          );
        }
      } else {
        if (this.inline)
          return this.decodeInline(this.annotation);
        if (this.annotation) {
          let h = this.annotation;
          return p && (h = a(r(p), h)), this.loadFile(h);
        }
      }
    }
    startWith(p, n) {
      return p ? p.substr(0, n.length) === n : !1;
    }
    withContent() {
      return !!(this.consumer().sourcesContent && this.consumer().sourcesContent.length > 0);
    }
  }
  return ur = d, d.default = d, ur;
}
var cr, oi;
function Rt() {
  if (oi) return cr;
  oi = 1;
  let { SourceMapConsumer: e, SourceMapGenerator: t } = de, { fileURLToPath: s, pathToFileURL: i } = de, { isAbsolute: r, resolve: a } = de, { nanoid: f } = /* @__PURE__ */ Na(), d = de, u = rs(), p = On(), n = Symbol("fromOffsetCache"), h = !!(e && t), l = !!(a && r);
  class o {
    constructor(c, g = {}) {
      if (c === null || typeof c > "u" || typeof c == "object" && !c.toString)
        throw new Error(`PostCSS received ${c} instead of CSS string`);
      if (this.css = c.toString(), this.css[0] === "\uFEFF" || this.css[0] === "￾" ? (this.hasBOM = !0, this.css = this.css.slice(1)) : this.hasBOM = !1, g.from && (!l || /^\w+:\/\//.test(g.from) || r(g.from) ? this.file = g.from : this.file = a(g.from)), l && h) {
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
      let S, x, y;
      if (g && typeof g == "object") {
        let C = g, O = v;
        if (typeof C.offset == "number") {
          let I = this.fromOffset(C.offset);
          g = I.line, v = I.col;
        } else
          g = C.line, v = C.column;
        if (typeof O.offset == "number") {
          let I = this.fromOffset(O.offset);
          x = I.line, y = I.col;
        } else
          x = O.line, y = O.column;
      } else if (!v) {
        let C = this.fromOffset(g);
        g = C.line, v = C.col;
      }
      let w = this.origin(g, v, x, y);
      return w ? S = new u(
        c,
        w.endLine === void 0 ? w.line : { column: w.column, line: w.line },
        w.endLine === void 0 ? w.column : { column: w.endColumn, line: w.endLine },
        w.source,
        w.file,
        b.plugin
      ) : S = new u(
        c,
        x === void 0 ? g : { column: v, line: g },
        x === void 0 ? v : { column: y, line: x },
        this.css,
        this.file,
        b.plugin
      ), S.input = { column: v, endColumn: y, endLine: x, line: g, source: this.css }, this.file && (i && (S.input.url = i(this.file).toString()), S.input.file = this.file), S;
    }
    fromOffset(c) {
      let g, v;
      if (this[n])
        v = this[n];
      else {
        let S = this.css.split(`
`);
        v = new Array(S.length);
        let x = 0;
        for (let y = 0, w = S.length; y < w; y++)
          v[y] = x, x += S[y].length + 1;
        this[n] = v;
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
      return /^\w+:\/\//.test(c) ? c : a(this.map.consumer().sourceRoot || this.map.root || ".", c);
    }
    origin(c, g, v, b) {
      if (!this.map) return !1;
      let S = this.map.consumer(), x = S.originalPositionFor({ column: g, line: c });
      if (!x.source) return !1;
      let y;
      typeof v == "number" && (y = S.originalPositionFor({ column: b, line: v }));
      let w;
      r(x.source) ? w = i(x.source) : w = new URL(
        x.source,
        this.map.consumer().sourceRoot || i(this.map.mapFile)
      );
      let C = {
        column: x.column,
        endColumn: y && y.column,
        endLine: y && y.line,
        line: x.line,
        url: w.toString()
      };
      if (w.protocol === "file:")
        if (s)
          C.file = s(w);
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
  return cr = o, o.default = o, d && d.registerInput && d.registerInput(o), cr;
}
var fr, ai;
function En() {
  if (ai) return fr;
  ai = 1;
  let { SourceMapConsumer: e, SourceMapGenerator: t } = de, { dirname: s, relative: i, resolve: r, sep: a } = de, { pathToFileURL: f } = de, d = Rt(), u = !!(e && t), p = !!(s && r && i && a);
  class n {
    constructor(l, o, m, c) {
      this.stringify = l, this.mapOpts = m.map || {}, this.root = o, this.opts = m, this.css = c, this.originalCSS = c, this.usesFileUrls = !this.mapOpts.from && this.mapOpts.absolute, this.memoizedFileURLs = /* @__PURE__ */ new Map(), this.memoizedPaths = /* @__PURE__ */ new Map(), this.memoizedURLs = /* @__PURE__ */ new Map();
    }
    addAnnotation() {
      let l;
      this.isInline() ? l = "data:application/json;base64," + this.toBase64(this.map.toString()) : typeof this.mapOpts.annotation == "string" ? l = this.mapOpts.annotation : typeof this.mapOpts.annotation == "function" ? l = this.mapOpts.annotation(this.opts.to, this.root) : l = this.outputFile() + ".map";
      let o = `
`;
      this.css.includes(`\r
`) && (o = `\r
`), this.css += o + "/*# sourceMappingURL=" + l + " */";
    }
    applyPrevMaps() {
      for (let l of this.previous()) {
        let o = this.toUrl(this.path(l.file)), m = l.root || s(l.file), c;
        this.mapOpts.sourcesContent === !1 ? (c = new e(l.text), c.sourcesContent && (c.sourcesContent = null)) : c = l.consumer(), this.map.applySourceMap(c, o, this.toUrl(this.path(m)));
      }
    }
    clearAnnotation() {
      if (this.mapOpts.annotation !== !1)
        if (this.root) {
          let l;
          for (let o = this.root.nodes.length - 1; o >= 0; o--)
            l = this.root.nodes[o], l.type === "comment" && l.text.indexOf("# sourceMappingURL=") === 0 && this.root.removeChild(o);
        } else this.css && (this.css = this.css.replace(/\n*?\/\*#[\S\s]*?\*\/$/gm, ""));
    }
    generate() {
      if (this.clearAnnotation(), p && u && this.isMap())
        return this.generateMap();
      {
        let l = "";
        return this.stringify(this.root, (o) => {
          l += o;
        }), [l];
      }
    }
    generateMap() {
      if (this.root)
        this.generateString();
      else if (this.previous().length === 1) {
        let l = this.previous()[0].consumer();
        l.file = this.outputFile(), this.map = t.fromSourceMap(l, {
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
      let l = 1, o = 1, m = "<no source>", c = {
        generated: { column: 0, line: 0 },
        original: { column: 0, line: 0 },
        source: ""
      }, g, v;
      this.stringify(this.root, (b, S, x) => {
        if (this.css += b, S && x !== "end" && (c.generated.line = l, c.generated.column = o - 1, S.source && S.source.start ? (c.source = this.sourcePath(S), c.original.line = S.source.start.line, c.original.column = S.source.start.column - 1, this.map.addMapping(c)) : (c.source = m, c.original.line = 1, c.original.column = 0, this.map.addMapping(c))), g = b.match(/\n/g), g ? (l += g.length, v = b.lastIndexOf(`
`), o = b.length - v) : o += b.length, S && x !== "start") {
          let y = S.parent || { raws: {} };
          (!(S.type === "decl" || S.type === "atrule" && !S.nodes) || S !== y.last || y.raws.semicolon) && (S.source && S.source.end ? (c.source = this.sourcePath(S), c.original.line = S.source.end.line, c.original.column = S.source.end.column - 1, c.generated.line = l, c.generated.column = o - 2, this.map.addMapping(c)) : (c.source = m, c.original.line = 1, c.original.column = 0, c.generated.line = l, c.generated.column = o - 1, this.map.addMapping(c)));
        }
      });
    }
    isAnnotation() {
      return this.isInline() ? !0 : typeof this.mapOpts.annotation < "u" ? this.mapOpts.annotation : this.previous().length ? this.previous().some((l) => l.annotation) : !0;
    }
    isInline() {
      if (typeof this.mapOpts.inline < "u")
        return this.mapOpts.inline;
      let l = this.mapOpts.annotation;
      return typeof l < "u" && l !== !0 ? !1 : this.previous().length ? this.previous().some((o) => o.inline) : !0;
    }
    isMap() {
      return typeof this.opts.map < "u" ? !!this.opts.map : this.previous().length > 0;
    }
    isSourcesContent() {
      return typeof this.mapOpts.sourcesContent < "u" ? this.mapOpts.sourcesContent : this.previous().length ? this.previous().some((l) => l.withContent()) : !0;
    }
    outputFile() {
      return this.opts.to ? this.path(this.opts.to) : this.opts.from ? this.path(this.opts.from) : "to.css";
    }
    path(l) {
      if (this.mapOpts.absolute || l.charCodeAt(0) === 60 || /^\w+:\/\//.test(l)) return l;
      let o = this.memoizedPaths.get(l);
      if (o) return o;
      let m = this.opts.to ? s(this.opts.to) : ".";
      typeof this.mapOpts.annotation == "string" && (m = s(r(m, this.mapOpts.annotation)));
      let c = i(m, l);
      return this.memoizedPaths.set(l, c), c;
    }
    previous() {
      if (!this.previousMaps)
        if (this.previousMaps = [], this.root)
          this.root.walk((l) => {
            if (l.source && l.source.input.map) {
              let o = l.source.input.map;
              this.previousMaps.includes(o) || this.previousMaps.push(o);
            }
          });
        else {
          let l = new d(this.originalCSS, this.opts);
          l.map && this.previousMaps.push(l.map);
        }
      return this.previousMaps;
    }
    setSourcesContent() {
      let l = {};
      if (this.root)
        this.root.walk((o) => {
          if (o.source) {
            let m = o.source.input.from;
            if (m && !l[m]) {
              l[m] = !0;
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
    sourcePath(l) {
      return this.mapOpts.from ? this.toUrl(this.mapOpts.from) : this.usesFileUrls ? this.toFileUrl(l.source.input.from) : this.toUrl(this.path(l.source.input.from));
    }
    toBase64(l) {
      return Buffer ? Buffer.from(l).toString("base64") : window.btoa(unescape(encodeURIComponent(l)));
    }
    toFileUrl(l) {
      let o = this.memoizedFileURLs.get(l);
      if (o) return o;
      if (f) {
        let m = f(l).toString();
        return this.memoizedFileURLs.set(l, m), m;
      } else
        throw new Error(
          "`map.absolute` option is not available in this PostCSS build"
        );
    }
    toUrl(l) {
      let o = this.memoizedURLs.get(l);
      if (o) return o;
      a === "\\" && (l = l.replace(/\\/g, "/"));
      let m = encodeURI(l).replace(/[#?]/g, encodeURIComponent);
      return this.memoizedURLs.set(l, m), m;
    }
  }
  return fr = n, fr;
}
var hr, li;
function Ot() {
  if (li) return hr;
  li = 1;
  let e = Ct();
  class t extends e {
    constructor(i) {
      super(i), this.type = "comment";
    }
  }
  return hr = t, t.default = t, hr;
}
var dr, ui;
function Ee() {
  if (ui) return dr;
  ui = 1;
  let { isClean: e, my: t } = ss(), s = xt(), i = Ot(), r = Ct(), a, f, d, u;
  function p(l) {
    return l.map((o) => (o.nodes && (o.nodes = p(o.nodes)), delete o.source, o));
  }
  function n(l) {
    if (l[e] = !1, l.proxyOf.nodes)
      for (let o of l.proxyOf.nodes)
        n(o);
  }
  class h extends r {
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
        typeof o.value != "string" && (o.value = String(o.value)), o = [new s(o)];
      } else if (o.selector)
        o = [new f(o)];
      else if (o.name)
        o = [new d(o)];
      else if (o.text)
        o = [new i(o)];
      else
        throw new Error("Unknown node type in node creation");
      return o.map((g) => (g[t] || h.rebuild(g), g = g.proxyOf, g.parent && g.parent.removeChild(g), g[e] && n(g), typeof g.raws.before > "u" && m && typeof m.raws.before < "u" && (g.raws.before = m.raws.before.replace(/\S/g, "")), g.parent = this.proxyOf, g));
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
  return h.registerParse = (l) => {
    a = l;
  }, h.registerRule = (l) => {
    f = l;
  }, h.registerAtRule = (l) => {
    d = l;
  }, h.registerRoot = (l) => {
    u = l;
  }, dr = h, h.default = h, h.rebuild = (l) => {
    l.type === "atrule" ? Object.setPrototypeOf(l, d.prototype) : l.type === "rule" ? Object.setPrototypeOf(l, f.prototype) : l.type === "decl" ? Object.setPrototypeOf(l, s.prototype) : l.type === "comment" ? Object.setPrototypeOf(l, i.prototype) : l.type === "root" && Object.setPrototypeOf(l, u.prototype), l[t] = !0, l.nodes && l.nodes.forEach((o) => {
      h.rebuild(o);
    });
  }, dr;
}
var pr, ci;
function is() {
  if (ci) return pr;
  ci = 1;
  let e = Ee(), t, s;
  class i extends e {
    constructor(a) {
      super({ type: "document", ...a }), this.nodes || (this.nodes = []);
    }
    toResult(a = {}) {
      return new t(new s(), this, a).stringify();
    }
  }
  return i.registerLazyResult = (r) => {
    t = r;
  }, i.registerProcessor = (r) => {
    s = r;
  }, pr = i, i.default = i, pr;
}
var mr, fi;
function Mn() {
  if (fi) return mr;
  fi = 1;
  let e = {};
  return mr = function(s) {
    e[s] || (e[s] = !0, typeof console < "u" && console.warn && console.warn(s));
  }, mr;
}
var gr, hi;
function In() {
  if (hi) return gr;
  hi = 1;
  class e {
    constructor(s, i = {}) {
      if (this.type = "warning", this.text = s, i.node && i.node.source) {
        let r = i.node.rangeBy(i);
        this.line = r.start.line, this.column = r.start.column, this.endLine = r.end.line, this.endColumn = r.end.column;
      }
      for (let r in i) this[r] = i[r];
    }
    toString() {
      return this.node ? this.node.error(this.text, {
        index: this.index,
        plugin: this.plugin,
        word: this.word
      }).message : this.plugin ? this.plugin + ": " + this.text : this.text;
    }
  }
  return gr = e, e.default = e, gr;
}
var yr, di;
function ns() {
  if (di) return yr;
  di = 1;
  let e = In();
  class t {
    constructor(i, r, a) {
      this.processor = i, this.messages = [], this.root = r, this.opts = a, this.css = void 0, this.map = void 0;
    }
    toString() {
      return this.css;
    }
    warn(i, r = {}) {
      r.plugin || this.lastPlugin && this.lastPlugin.postcssPlugin && (r.plugin = this.lastPlugin.postcssPlugin);
      let a = new e(i, r);
      return this.messages.push(a), a;
    }
    warnings() {
      return this.messages.filter((i) => i.type === "warning");
    }
    get content() {
      return this.css;
    }
  }
  return yr = t, t.default = t, yr;
}
var wr, pi;
function ka() {
  if (pi) return wr;
  pi = 1;
  const e = 39, t = 34, s = 92, i = 47, r = 10, a = 32, f = 12, d = 9, u = 13, p = 91, n = 93, h = 40, l = 41, o = 123, m = 125, c = 59, g = 42, v = 58, b = 64, S = /[\t\n\f\r "#'()/;[\\\]{}]/g, x = /[\t\n\f\r !"#'():;@[\\\]{}]|\/(?=\*)/g, y = /.[\r\n"'(/\\]/, w = /[\da-f]/i;
  return wr = function(O, I = {}) {
    let E = O.css.valueOf(), k = I.ignoreErrors, N, R, ue, se, $, U, G, X, J, F, we = E.length, M = 0, pe = [], ae = [];
    function Fe() {
      return M;
    }
    function Z(L) {
      throw O.error("Unclosed " + L, M);
    }
    function ce() {
      return ae.length === 0 && M >= we;
    }
    function xe(L) {
      if (ae.length) return ae.pop();
      if (M >= we) return;
      let Y = L ? L.ignoreUnclosed : !1;
      switch (N = E.charCodeAt(M), N) {
        case r:
        case a:
        case d:
        case u:
        case f: {
          R = M;
          do
            R += 1, N = E.charCodeAt(R);
          while (N === a || N === r || N === d || N === u || N === f);
          F = ["space", E.slice(M, R)], M = R - 1;
          break;
        }
        case p:
        case n:
        case o:
        case m:
        case v:
        case c:
        case l: {
          let B = String.fromCharCode(N);
          F = [B, B, M];
          break;
        }
        case h: {
          if (X = pe.length ? pe.pop()[1] : "", J = E.charCodeAt(M + 1), X === "url" && J !== e && J !== t && J !== a && J !== r && J !== d && J !== f && J !== u) {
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
            R = E.indexOf(")", M + 1), se = E.slice(M, R + 1), R === -1 || y.test(se) ? F = ["(", "(", M] : (F = ["brackets", se, M, R], M = R);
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
          if (N = E.charCodeAt(R + 1), $ && N !== i && N !== a && N !== r && N !== d && N !== u && N !== f && (R += 1, w.test(E.charAt(R)))) {
            for (; w.test(E.charAt(R + 1)); )
              R += 1;
            E.charCodeAt(R + 1) === a && (R += 1);
          }
          F = ["word", E.slice(M, R + 1), M, R], M = R;
          break;
        }
        default: {
          N === i && E.charCodeAt(M + 1) === g ? (R = E.indexOf("*/", M + 2) + 1, R === 0 && (k || Y ? R = E.length : Z("comment")), F = ["comment", E.slice(M, R + 1), M, R], M = R) : (x.lastIndex = M + 1, x.test(E), x.lastIndex === 0 ? R = E.length - 1 : R = x.lastIndex - 2, F = ["word", E.slice(M, R + 1), M, R], pe.push(F), M = R);
          break;
        }
      }
      return M++, F;
    }
    function be(L) {
      ae.push(L);
    }
    return {
      back: be,
      endOfFile: ce,
      nextToken: xe,
      position: Fe
    };
  }, wr;
}
var br, mi;
function os() {
  if (mi) return br;
  mi = 1;
  let e = Ee();
  class t extends e {
    constructor(i) {
      super(i), this.type = "atrule";
    }
    append(...i) {
      return this.proxyOf.nodes || (this.nodes = []), super.append(...i);
    }
    prepend(...i) {
      return this.proxyOf.nodes || (this.nodes = []), super.prepend(...i);
    }
  }
  return br = t, t.default = t, e.registerAtRule(t), br;
}
var Sr, gi;
function Ge() {
  if (gi) return Sr;
  gi = 1;
  let e = Ee(), t, s;
  class i extends e {
    constructor(a) {
      super(a), this.type = "root", this.nodes || (this.nodes = []);
    }
    normalize(a, f, d) {
      let u = super.normalize(a);
      if (f) {
        if (d === "prepend")
          this.nodes.length > 1 ? f.raws.before = this.nodes[1].raws.before : delete f.raws.before;
        else if (this.first !== f)
          for (let p of u)
            p.raws.before = f.raws.before;
      }
      return u;
    }
    removeChild(a, f) {
      let d = this.index(a);
      return !f && d === 0 && this.nodes.length > 1 && (this.nodes[1].raws.before = this.nodes[d].raws.before), super.removeChild(a);
    }
    toResult(a = {}) {
      return new t(new s(), this, a).stringify();
    }
  }
  return i.registerLazyResult = (r) => {
    t = r;
  }, i.registerProcessor = (r) => {
    s = r;
  }, Sr = i, i.default = i, e.registerRoot(i), Sr;
}
var vr, yi;
function An() {
  if (yi) return vr;
  yi = 1;
  let e = {
    comma(t) {
      return e.split(t, [","], !0);
    },
    space(t) {
      let s = [" ", `
`, "	"];
      return e.split(t, s);
    },
    split(t, s, i) {
      let r = [], a = "", f = !1, d = 0, u = !1, p = "", n = !1;
      for (let h of t)
        n ? n = !1 : h === "\\" ? n = !0 : u ? h === p && (u = !1) : h === '"' || h === "'" ? (u = !0, p = h) : h === "(" ? d += 1 : h === ")" ? d > 0 && (d -= 1) : d === 0 && s.includes(h) && (f = !0), f ? (a !== "" && r.push(a.trim()), a = "", f = !1) : a += h;
      return (i || a !== "") && r.push(a.trim()), r;
    }
  };
  return vr = e, e.default = e, vr;
}
var Cr, wi;
function as() {
  if (wi) return Cr;
  wi = 1;
  let e = Ee(), t = An();
  class s extends e {
    constructor(r) {
      super(r), this.type = "rule", this.nodes || (this.nodes = []);
    }
    get selectors() {
      return t.comma(this.selector);
    }
    set selectors(r) {
      let a = this.selector ? this.selector.match(/,\s*/) : null, f = a ? a[0] : "," + this.raw("between", "beforeOpen");
      this.selector = r.join(f);
    }
  }
  return Cr = s, s.default = s, e.registerRule(s), Cr;
}
var xr, bi;
function La() {
  if (bi) return xr;
  bi = 1;
  let e = xt(), t = ka(), s = Ot(), i = os(), r = Ge(), a = as();
  const f = {
    empty: !0,
    space: !0
  };
  function d(p) {
    for (let n = p.length - 1; n >= 0; n--) {
      let h = p[n], l = h[3] || h[2];
      if (l) return l;
    }
  }
  class u {
    constructor(n) {
      this.input = n, this.root = new r(), this.current = this.root, this.spaces = "", this.semicolon = !1, this.createTokenizer(), this.root.source = { input: n, start: { column: 1, line: 1, offset: 0 } };
    }
    atrule(n) {
      let h = new i();
      h.name = n[1].slice(1), h.name === "" && this.unnamedAtrule(h, n), this.init(h, n[2]);
      let l, o, m, c = !1, g = !1, v = [], b = [];
      for (; !this.tokenizer.endOfFile(); ) {
        if (n = this.tokenizer.nextToken(), l = n[0], l === "(" || l === "[" ? b.push(l === "(" ? ")" : "]") : l === "{" && b.length > 0 ? b.push("}") : l === b[b.length - 1] && b.pop(), b.length === 0)
          if (l === ";") {
            h.source.end = this.getPosition(n[2]), h.source.end.offset++, this.semicolon = !0;
            break;
          } else if (l === "{") {
            g = !0;
            break;
          } else if (l === "}") {
            if (v.length > 0) {
              for (m = v.length - 1, o = v[m]; o && o[0] === "space"; )
                o = v[--m];
              o && (h.source.end = this.getPosition(o[3] || o[2]), h.source.end.offset++);
            }
            this.end(n);
            break;
          } else
            v.push(n);
        else
          v.push(n);
        if (this.tokenizer.endOfFile()) {
          c = !0;
          break;
        }
      }
      h.raws.between = this.spacesAndCommentsFromEnd(v), v.length ? (h.raws.afterName = this.spacesAndCommentsFromStart(v), this.raw(h, "params", v), c && (n = v[v.length - 1], h.source.end = this.getPosition(n[3] || n[2]), h.source.end.offset++, this.spaces = h.raws.between, h.raws.between = "")) : (h.raws.afterName = "", h.params = ""), g && (h.nodes = [], this.current = h);
    }
    checkMissedSemicolon(n) {
      let h = this.colon(n);
      if (h === !1) return;
      let l = 0, o;
      for (let m = h - 1; m >= 0 && (o = n[m], !(o[0] !== "space" && (l += 1, l === 2))); m--)
        ;
      throw this.input.error(
        "Missed semicolon",
        o[0] === "word" ? o[3] + 1 : o[2]
      );
    }
    colon(n) {
      let h = 0, l, o, m;
      for (let [c, g] of n.entries()) {
        if (l = g, o = l[0], o === "(" && (h += 1), o === ")" && (h -= 1), h === 0 && o === ":")
          if (!m)
            this.doubleColon(l);
          else {
            if (m[0] === "word" && m[1] === "progid")
              continue;
            return c;
          }
        m = l;
      }
      return !1;
    }
    comment(n) {
      let h = new s();
      this.init(h, n[2]), h.source.end = this.getPosition(n[3] || n[2]), h.source.end.offset++;
      let l = n[1].slice(2, -2);
      if (/^\s*$/.test(l))
        h.text = "", h.raws.left = l, h.raws.right = "";
      else {
        let o = l.match(/^(\s*)([^]*\S)(\s*)$/);
        h.text = o[2], h.raws.left = o[1], h.raws.right = o[3];
      }
    }
    createTokenizer() {
      this.tokenizer = t(this.input);
    }
    decl(n, h) {
      let l = new e();
      this.init(l, n[0][2]);
      let o = n[n.length - 1];
      for (o[0] === ";" && (this.semicolon = !0, n.pop()), l.source.end = this.getPosition(
        o[3] || o[2] || d(n)
      ), l.source.end.offset++; n[0][0] !== "word"; )
        n.length === 1 && this.unknownWord(n), l.raws.before += n.shift()[1];
      for (l.source.start = this.getPosition(n[0][2]), l.prop = ""; n.length; ) {
        let b = n[0][0];
        if (b === ":" || b === "space" || b === "comment")
          break;
        l.prop += n.shift()[1];
      }
      l.raws.between = "";
      let m;
      for (; n.length; )
        if (m = n.shift(), m[0] === ":") {
          l.raws.between += m[1];
          break;
        } else
          m[0] === "word" && /\w/.test(m[1]) && this.unknownWord([m]), l.raws.between += m[1];
      (l.prop[0] === "_" || l.prop[0] === "*") && (l.raws.before += l.prop[0], l.prop = l.prop.slice(1));
      let c = [], g;
      for (; n.length && (g = n[0][0], !(g !== "space" && g !== "comment")); )
        c.push(n.shift());
      this.precheckMissedSemicolon(n);
      for (let b = n.length - 1; b >= 0; b--) {
        if (m = n[b], m[1].toLowerCase() === "!important") {
          l.important = !0;
          let S = this.stringFrom(n, b);
          S = this.spacesFromEnd(n) + S, S !== " !important" && (l.raws.important = S);
          break;
        } else if (m[1].toLowerCase() === "important") {
          let S = n.slice(0), x = "";
          for (let y = b; y > 0; y--) {
            let w = S[y][0];
            if (x.trim().indexOf("!") === 0 && w !== "space")
              break;
            x = S.pop()[1] + x;
          }
          x.trim().indexOf("!") === 0 && (l.important = !0, l.raws.important = x, n = S);
        }
        if (m[0] !== "space" && m[0] !== "comment")
          break;
      }
      n.some((b) => b[0] !== "space" && b[0] !== "comment") && (l.raws.between += c.map((b) => b[1]).join(""), c = []), this.raw(l, "value", c.concat(n), h), l.value.includes(":") && !h && this.checkMissedSemicolon(n);
    }
    doubleColon(n) {
      throw this.input.error(
        "Double colon",
        { offset: n[2] },
        { offset: n[2] + n[1].length }
      );
    }
    emptyRule(n) {
      let h = new a();
      this.init(h, n[2]), h.selector = "", h.raws.between = "", this.current = h;
    }
    end(n) {
      this.current.nodes && this.current.nodes.length && (this.current.raws.semicolon = this.semicolon), this.semicolon = !1, this.current.raws.after = (this.current.raws.after || "") + this.spaces, this.spaces = "", this.current.parent ? (this.current.source.end = this.getPosition(n[2]), this.current.source.end.offset++, this.current = this.current.parent) : this.unexpectedClose(n);
    }
    endFile() {
      this.current.parent && this.unclosedBlock(), this.current.nodes && this.current.nodes.length && (this.current.raws.semicolon = this.semicolon), this.current.raws.after = (this.current.raws.after || "") + this.spaces, this.root.source.end = this.getPosition(this.tokenizer.position());
    }
    freeSemicolon(n) {
      if (this.spaces += n[1], this.current.nodes) {
        let h = this.current.nodes[this.current.nodes.length - 1];
        h && h.type === "rule" && !h.raws.ownSemicolon && (h.raws.ownSemicolon = this.spaces, this.spaces = "");
      }
    }
    // Helpers
    getPosition(n) {
      let h = this.input.fromOffset(n);
      return {
        column: h.col,
        line: h.line,
        offset: n
      };
    }
    init(n, h) {
      this.current.push(n), n.source = {
        input: this.input,
        start: this.getPosition(h)
      }, n.raws.before = this.spaces, this.spaces = "", n.type !== "comment" && (this.semicolon = !1);
    }
    other(n) {
      let h = !1, l = null, o = !1, m = null, c = [], g = n[1].startsWith("--"), v = [], b = n;
      for (; b; ) {
        if (l = b[0], v.push(b), l === "(" || l === "[")
          m || (m = b), c.push(l === "(" ? ")" : "]");
        else if (g && o && l === "{")
          m || (m = b), c.push("}");
        else if (c.length === 0)
          if (l === ";")
            if (o) {
              this.decl(v, g);
              return;
            } else
              break;
          else if (l === "{") {
            this.rule(v);
            return;
          } else if (l === "}") {
            this.tokenizer.back(v.pop()), h = !0;
            break;
          } else l === ":" && (o = !0);
        else l === c[c.length - 1] && (c.pop(), c.length === 0 && (m = null));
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
      let n;
      for (; !this.tokenizer.endOfFile(); )
        switch (n = this.tokenizer.nextToken(), n[0]) {
          case "space":
            this.spaces += n[1];
            break;
          case ";":
            this.freeSemicolon(n);
            break;
          case "}":
            this.end(n);
            break;
          case "comment":
            this.comment(n);
            break;
          case "at-word":
            this.atrule(n);
            break;
          case "{":
            this.emptyRule(n);
            break;
          default:
            this.other(n);
            break;
        }
      this.endFile();
    }
    precheckMissedSemicolon() {
    }
    raw(n, h, l, o) {
      let m, c, g = l.length, v = "", b = !0, S, x;
      for (let y = 0; y < g; y += 1)
        m = l[y], c = m[0], c === "space" && y === g - 1 && !o ? b = !1 : c === "comment" ? (x = l[y - 1] ? l[y - 1][0] : "empty", S = l[y + 1] ? l[y + 1][0] : "empty", !f[x] && !f[S] ? v.slice(-1) === "," ? b = !1 : v += m[1] : b = !1) : v += m[1];
      if (!b) {
        let y = l.reduce((w, C) => w + C[1], "");
        n.raws[h] = { raw: y, value: v };
      }
      n[h] = v;
    }
    rule(n) {
      n.pop();
      let h = new a();
      this.init(h, n[0][2]), h.raws.between = this.spacesAndCommentsFromEnd(n), this.raw(h, "selector", n), this.current = h;
    }
    spacesAndCommentsFromEnd(n) {
      let h, l = "";
      for (; n.length && (h = n[n.length - 1][0], !(h !== "space" && h !== "comment")); )
        l = n.pop()[1] + l;
      return l;
    }
    // Errors
    spacesAndCommentsFromStart(n) {
      let h, l = "";
      for (; n.length && (h = n[0][0], !(h !== "space" && h !== "comment")); )
        l += n.shift()[1];
      return l;
    }
    spacesFromEnd(n) {
      let h, l = "";
      for (; n.length && (h = n[n.length - 1][0], h === "space"); )
        l = n.pop()[1] + l;
      return l;
    }
    stringFrom(n, h) {
      let l = "";
      for (let o = h; o < n.length; o++)
        l += n[o][1];
      return n.splice(h, n.length - h), l;
    }
    unclosedBlock() {
      let n = this.current.source.start;
      throw this.input.error("Unclosed block", n.line, n.column);
    }
    unclosedBracket(n) {
      throw this.input.error(
        "Unclosed bracket",
        { offset: n[2] },
        { offset: n[2] + 1 }
      );
    }
    unexpectedClose(n) {
      throw this.input.error(
        "Unexpected }",
        { offset: n[2] },
        { offset: n[2] + 1 }
      );
    }
    unknownWord(n) {
      throw this.input.error(
        "Unknown word",
        { offset: n[0][2] },
        { offset: n[0][2] + n[0][1].length }
      );
    }
    unnamedAtrule(n, h) {
      throw this.input.error(
        "At-rule without name",
        { offset: h[2] },
        { offset: h[2] + h[1].length }
      );
    }
  }
  return xr = u, xr;
}
var Rr, Si;
function ls() {
  if (Si) return Rr;
  Si = 1;
  let e = Ee(), t = La(), s = Rt();
  function i(r, a) {
    let f = new s(r, a), d = new t(f);
    try {
      d.parse();
    } catch (u) {
      throw process.env.NODE_ENV !== "production" && u.name === "CssSyntaxError" && a && a.from && (/\.scss$/i.test(a.from) ? u.message += `
You tried to parse SCSS with the standard CSS parser; try again with the postcss-scss parser` : /\.sass/i.test(a.from) ? u.message += `
You tried to parse Sass with the standard CSS parser; try again with the postcss-sass parser` : /\.less$/i.test(a.from) && (u.message += `
You tried to parse Less with the standard CSS parser; try again with the postcss-less parser`)), u;
    }
    return d.root;
  }
  return Rr = i, i.default = i, e.registerParse(i), Rr;
}
var Or, vi;
function Nn() {
  if (vi) return Or;
  vi = 1;
  let { isClean: e, my: t } = ss(), s = En(), i = vt(), r = Ee(), a = is(), f = Mn(), d = ns(), u = ls(), p = Ge();
  const n = {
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
  }, l = {
    Once: !0,
    postcssPlugin: !0,
    prepare: !0
  }, o = 0;
  function m(x) {
    return typeof x == "object" && typeof x.then == "function";
  }
  function c(x) {
    let y = !1, w = n[x.type];
    return x.type === "decl" ? y = x.prop.toLowerCase() : x.type === "atrule" && (y = x.name.toLowerCase()), y && x.append ? [
      w,
      w + "-" + y,
      o,
      w + "Exit",
      w + "Exit-" + y
    ] : y ? [w, w + "-" + y, w + "Exit", w + "Exit-" + y] : x.append ? [w, o, w + "Exit"] : [w, w + "Exit"];
  }
  function g(x) {
    let y;
    return x.type === "document" ? y = ["Document", o, "DocumentExit"] : x.type === "root" ? y = ["Root", o, "RootExit"] : y = c(x), {
      eventIndex: 0,
      events: y,
      iterator: 0,
      node: x,
      visitorIndex: 0,
      visitors: []
    };
  }
  function v(x) {
    return x[e] = !1, x.nodes && x.nodes.forEach((y) => v(y)), x;
  }
  let b = {};
  class S {
    constructor(y, w, C) {
      this.stringified = !1, this.processed = !1;
      let O;
      if (typeof w == "object" && w !== null && (w.type === "root" || w.type === "document"))
        O = v(w);
      else if (w instanceof S || w instanceof d)
        O = v(w.root), w.map && (typeof C.map > "u" && (C.map = {}), C.map.inline || (C.map.inline = !1), C.map.prev = w.map);
      else {
        let I = u;
        C.syntax && (I = C.syntax.parse), C.parser && (I = C.parser), I.parse && (I = I.parse);
        try {
          O = I(w, C);
        } catch (E) {
          this.processed = !0, this.error = E;
        }
        O && !O[t] && r.rebuild(O);
      }
      this.result = new d(y, O, C), this.helpers = { ...b, postcss: b, result: this.result }, this.plugins = this.processor.plugins.map((I) => typeof I == "object" && I.prepare ? { ...I, ...I.prepare(this.result) } : I);
    }
    async() {
      return this.error ? Promise.reject(this.error) : this.processed ? Promise.resolve(this.result) : (this.processing || (this.processing = this.runAsync()), this.processing);
    }
    catch(y) {
      return this.async().catch(y);
    }
    finally(y) {
      return this.async().then(y, y);
    }
    getAsyncError() {
      throw new Error("Use process(css).then(cb) to work with async plugins");
    }
    handleError(y, w) {
      let C = this.result.lastPlugin;
      try {
        if (w && w.addToError(y), this.error = y, y.name === "CssSyntaxError" && !y.plugin)
          y.plugin = C.postcssPlugin, y.setMessage();
        else if (C.postcssVersion && process.env.NODE_ENV !== "production") {
          let O = C.postcssPlugin, I = C.postcssVersion, E = this.result.processor.version, k = I.split("."), N = E.split(".");
          (k[0] !== N[0] || parseInt(k[1]) > parseInt(N[1])) && console.error(
            "Unknown error from PostCSS plugin. Your current PostCSS version is " + E + ", but " + O + " uses " + I + ". Perhaps this is the source of the error below."
          );
        }
      } catch (O) {
        console && console.error && console.error(O);
      }
      return y;
    }
    prepareVisitors() {
      this.listeners = {};
      let y = (w, C, O) => {
        this.listeners[C] || (this.listeners[C] = []), this.listeners[C].push([w, O]);
      };
      for (let w of this.plugins)
        if (typeof w == "object")
          for (let C in w) {
            if (!h[C] && /^[A-Z]/.test(C))
              throw new Error(
                `Unknown event ${C} in ${w.postcssPlugin}. Try to update PostCSS (${this.processor.version} now).`
              );
            if (!l[C])
              if (typeof w[C] == "object")
                for (let O in w[C])
                  O === "*" ? y(w, C, w[C][O]) : y(
                    w,
                    C + "-" + O.toLowerCase(),
                    w[C][O]
                  );
              else typeof w[C] == "function" && y(w, C, w[C]);
          }
      this.hasListener = Object.keys(this.listeners).length > 0;
    }
    async runAsync() {
      this.plugin = 0;
      for (let y = 0; y < this.plugins.length; y++) {
        let w = this.plugins[y], C = this.runOnRoot(w);
        if (m(C))
          try {
            await C;
          } catch (O) {
            throw this.handleError(O);
          }
      }
      if (this.prepareVisitors(), this.hasListener) {
        let y = this.result.root;
        for (; !y[e]; ) {
          y[e] = !0;
          let w = [g(y)];
          for (; w.length > 0; ) {
            let C = this.visitTick(w);
            if (m(C))
              try {
                await C;
              } catch (O) {
                let I = w[w.length - 1].node;
                throw this.handleError(O, I);
              }
          }
        }
        if (this.listeners.OnceExit)
          for (let [w, C] of this.listeners.OnceExit) {
            this.result.lastPlugin = w;
            try {
              if (y.type === "document") {
                let O = y.nodes.map(
                  (I) => C(I, this.helpers)
                );
                await Promise.all(O);
              } else
                await C(y, this.helpers);
            } catch (O) {
              throw this.handleError(O);
            }
          }
      }
      return this.processed = !0, this.stringify();
    }
    runOnRoot(y) {
      this.result.lastPlugin = y;
      try {
        if (typeof y == "object" && y.Once) {
          if (this.result.root.type === "document") {
            let w = this.result.root.nodes.map(
              (C) => y.Once(C, this.helpers)
            );
            return m(w[0]) ? Promise.all(w) : w;
          }
          return y.Once(this.result.root, this.helpers);
        } else if (typeof y == "function")
          return y(this.result.root, this.result);
      } catch (w) {
        throw this.handleError(w);
      }
    }
    stringify() {
      if (this.error) throw this.error;
      if (this.stringified) return this.result;
      this.stringified = !0, this.sync();
      let y = this.result.opts, w = i;
      y.syntax && (w = y.syntax.stringify), y.stringifier && (w = y.stringifier), w.stringify && (w = w.stringify);
      let O = new s(w, this.result.root, this.result.opts).generate();
      return this.result.css = O[0], this.result.map = O[1], this.result;
    }
    sync() {
      if (this.error) throw this.error;
      if (this.processed) return this.result;
      if (this.processed = !0, this.processing)
        throw this.getAsyncError();
      for (let y of this.plugins) {
        let w = this.runOnRoot(y);
        if (m(w))
          throw this.getAsyncError();
      }
      if (this.prepareVisitors(), this.hasListener) {
        let y = this.result.root;
        for (; !y[e]; )
          y[e] = !0, this.walkSync(y);
        if (this.listeners.OnceExit)
          if (y.type === "document")
            for (let w of y.nodes)
              this.visitSync(this.listeners.OnceExit, w);
          else
            this.visitSync(this.listeners.OnceExit, y);
      }
      return this.result;
    }
    then(y, w) {
      return process.env.NODE_ENV !== "production" && ("from" in this.opts || f(
        "Without `from` option PostCSS could generate wrong source map and will not find Browserslist config. Set it to CSS file path or to `undefined` to prevent this warning."
      )), this.async().then(y, w);
    }
    toString() {
      return this.css;
    }
    visitSync(y, w) {
      for (let [C, O] of y) {
        this.result.lastPlugin = C;
        let I;
        try {
          I = O(w, this.helpers);
        } catch (E) {
          throw this.handleError(E, w.proxyOf);
        }
        if (w.type !== "root" && w.type !== "document" && !w.parent)
          return !0;
        if (m(I))
          throw this.getAsyncError();
      }
    }
    visitTick(y) {
      let w = y[y.length - 1], { node: C, visitors: O } = w;
      if (C.type !== "root" && C.type !== "document" && !C.parent) {
        y.pop();
        return;
      }
      if (O.length > 0 && w.visitorIndex < O.length) {
        let [E, k] = O[w.visitorIndex];
        w.visitorIndex += 1, w.visitorIndex === O.length && (w.visitors = [], w.visitorIndex = 0), this.result.lastPlugin = E;
        try {
          return k(C.toProxy(), this.helpers);
        } catch (N) {
          throw this.handleError(N, C);
        }
      }
      if (w.iterator !== 0) {
        let E = w.iterator, k;
        for (; k = C.nodes[C.indexes[E]]; )
          if (C.indexes[E] += 1, !k[e]) {
            k[e] = !0, y.push(g(k));
            return;
          }
        w.iterator = 0, delete C.indexes[E];
      }
      let I = w.events;
      for (; w.eventIndex < I.length; ) {
        let E = I[w.eventIndex];
        if (w.eventIndex += 1, E === o) {
          C.nodes && C.nodes.length && (C[e] = !0, w.iterator = C.getIterator());
          return;
        } else if (this.listeners[E]) {
          w.visitors = this.listeners[E];
          return;
        }
      }
      y.pop();
    }
    walkSync(y) {
      y[e] = !0;
      let w = c(y);
      for (let C of w)
        if (C === o)
          y.nodes && y.each((O) => {
            O[e] || this.walkSync(O);
          });
        else {
          let O = this.listeners[C];
          if (O && this.visitSync(O, y.toProxy()))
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
  }, Or = S, S.default = S, p.registerLazyResult(S), a.registerLazyResult(S), Or;
}
var Er, Ci;
function Pa() {
  if (Ci) return Er;
  Ci = 1;
  let e = En(), t = vt(), s = Mn(), i = ls();
  const r = ns();
  class a {
    constructor(d, u, p) {
      u = u.toString(), this.stringified = !1, this._processor = d, this._css = u, this._opts = p, this._map = void 0;
      let n, h = t;
      this.result = new r(this._processor, n, this._opts), this.result.css = u;
      let l = this;
      Object.defineProperty(this.result, "root", {
        get() {
          return l.root;
        }
      });
      let o = new e(h, n, this._opts, u);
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
    then(d, u) {
      return process.env.NODE_ENV !== "production" && ("from" in this._opts || s(
        "Without `from` option PostCSS could generate wrong source map and will not find Browserslist config. Set it to CSS file path or to `undefined` to prevent this warning."
      )), this.async().then(d, u);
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
      let d, u = i;
      try {
        d = u(this._css, this._opts);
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
  return Er = a, a.default = a, Er;
}
var Mr, xi;
function Ta() {
  if (xi) return Mr;
  xi = 1;
  let e = Pa(), t = Nn(), s = is(), i = Ge();
  class r {
    constructor(f = []) {
      this.version = "8.4.38", this.plugins = this.normalize(f);
    }
    normalize(f) {
      let d = [];
      for (let u of f)
        if (u.postcss === !0 ? u = u() : u.postcss && (u = u.postcss), typeof u == "object" && Array.isArray(u.plugins))
          d = d.concat(u.plugins);
        else if (typeof u == "object" && u.postcssPlugin)
          d.push(u);
        else if (typeof u == "function")
          d.push(u);
        else if (typeof u == "object" && (u.parse || u.stringify)) {
          if (process.env.NODE_ENV !== "production")
            throw new Error(
              "PostCSS syntaxes cannot be used as plugins. Instead, please use one of the syntax/parser/stringifier options as outlined in your PostCSS runner documentation."
            );
        } else
          throw new Error(u + " is not a PostCSS plugin");
      return d;
    }
    process(f, d = {}) {
      return !this.plugins.length && !d.parser && !d.stringifier && !d.syntax ? new e(this, f, d) : new t(this, f, d);
    }
    use(f) {
      return this.plugins = this.plugins.concat(this.normalize([f])), this;
    }
  }
  return Mr = r, r.default = r, i.registerProcessor(r), s.registerProcessor(r), Mr;
}
var Ir, Ri;
function _a() {
  if (Ri) return Ir;
  Ri = 1;
  let e = xt(), t = On(), s = Ot(), i = os(), r = Rt(), a = Ge(), f = as();
  function d(u, p) {
    if (Array.isArray(u)) return u.map((l) => d(l));
    let { inputs: n, ...h } = u;
    if (n) {
      p = [];
      for (let l of n) {
        let o = { ...l, __proto__: r.prototype };
        o.map && (o.map = {
          ...o.map,
          __proto__: t.prototype
        }), p.push(o);
      }
    }
    if (h.nodes && (h.nodes = u.nodes.map((l) => d(l, p))), h.source) {
      let { inputId: l, ...o } = h.source;
      h.source = o, l != null && (h.source.input = p[l]);
    }
    if (h.type === "root")
      return new a(h);
    if (h.type === "decl")
      return new e(h);
    if (h.type === "rule")
      return new f(h);
    if (h.type === "comment")
      return new s(h);
    if (h.type === "atrule")
      return new i(h);
    throw new Error("Unknown node type: " + u.type);
  }
  return Ir = d, d.default = d, Ir;
}
var Ar, Oi;
function Da() {
  if (Oi) return Ar;
  Oi = 1;
  let e = rs(), t = xt(), s = Nn(), i = Ee(), r = Ta(), a = vt(), f = _a(), d = is(), u = In(), p = Ot(), n = os(), h = ns(), l = Rt(), o = ls(), m = An(), c = as(), g = Ge(), v = Ct();
  function b(...S) {
    return S.length === 1 && Array.isArray(S[0]) && (S = S[0]), new r(S);
  }
  return b.plugin = function(x, y) {
    let w = !1;
    function C(...I) {
      console && console.warn && !w && (w = !0, console.warn(
        x + `: postcss.plugin was deprecated. Migration guide:
https://evilmartians.com/chronicles/postcss-8-plugin-migration`
      ), process.env.LANG && process.env.LANG.startsWith("cn") && console.warn(
        x + `: 里面 postcss.plugin 被弃用. 迁移指南:
https://www.w3ctech.com/topic/2226`
      ));
      let E = y(...I);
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
  }, b.stringify = a, b.parse = o, b.fromJSON = f, b.list = m, b.comment = (S) => new p(S), b.atRule = (S) => new n(S), b.decl = (S) => new t(S), b.rule = (S) => new c(S), b.root = (S) => new g(S), b.document = (S) => new d(S), b.CssSyntaxError = e, b.Declaration = t, b.Container = i, b.Processor = r, b.Document = d, b.Comment = p, b.Warning = u, b.AtRule = n, b.Result = h, b.Input = l, b.Rule = c, b.Root = g, b.Node = v, s.registerPostcss(b), Ar = b, b.default = b, Ar;
}
var Ua = Da();
const q = /* @__PURE__ */ Oa(Ua);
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
class us {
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
    if (t instanceof us) {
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
const Ei = {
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
}, Mi = {
  Node: ["contains", "getRootNode"],
  ShadowRoot: ["getSelection"],
  Element: [],
  MutationObserver: ["constructor"]
}, st = {}, kn = {}, $a = () => !!globalThis.Zone;
function cs(e) {
  if (st[e])
    return st[e];
  const t = globalThis[e], s = t.prototype, i = e in Ei ? Ei[e] : void 0, r = !!(i && // @ts-expect-error 2345
  i.every(
    (d) => {
      var u, p;
      return !!((p = (u = Object.getOwnPropertyDescriptor(s, d)) == null ? void 0 : u.get) != null && p.toString().includes("[native code]"));
    }
  )), a = e in Mi ? Mi[e] : void 0, f = !!(a && a.every(
    // @ts-expect-error 2345
    (d) => {
      var u;
      return typeof s[d] == "function" && ((u = s[d]) == null ? void 0 : u.toString().includes("[native code]"));
    }
  ));
  if (r && f && !$a())
    return st[e] = t.prototype, t.prototype;
  try {
    const d = document.createElement("iframe");
    d.style.display = "none", document.body.appendChild(d);
    const u = d.contentWindow;
    if (!u) return t.prototype;
    const p = u[e].prototype;
    if (!p)
      return d.remove(), s;
    const n = navigator.userAgent;
    return n.includes("Safari") && !n.includes("Chrome") ? (d.classList.add("rr-block"), d.setAttribute("__rrwebUntaintedMutationObserver", ""), kn[e] = () => d.remove()) : d.remove(), st[e] = p;
  } catch {
    return s;
  }
}
const Nr = {};
function oe(e, t, s) {
  var i, r;
  const a = (i = Nr[e]) == null ? void 0 : i[s];
  if (a) return a.call(t);
  const f = cs(e), d = (r = Object.getOwnPropertyDescriptor(
    f,
    s
  )) == null ? void 0 : r.get;
  return d ? ((Nr[e] || (Nr[e] = {}))[s] = d, d.call(t)) : t[s];
}
const kr = {};
function Ln(e, t, s) {
  const i = `${e}.${String(s)}`;
  if (kr[i])
    return kr[i].bind(
      t
    );
  const a = cs(e)[s];
  return typeof a != "function" ? t[s] : (kr[i] = a, a.bind(t));
}
function Fa(e) {
  return oe("Node", e, "ownerDocument");
}
function Ba(e) {
  return oe("Node", e, "childNodes");
}
function za(e) {
  return oe("Node", e, "parentNode");
}
function Wa(e) {
  return oe("Node", e, "parentElement");
}
function ja(e) {
  return oe("Node", e, "textContent");
}
function qa(e) {
  return oe("Node", e, "firstChild");
}
function Ha(e) {
  return oe("Node", e, "lastChild");
}
function Va(e) {
  return oe("Node", e, "nextSibling");
}
function Ga(e) {
  return oe("Node", e, "previousSibling");
}
function Ja(e, t) {
  return Ln("Node", e, "contains")(t);
}
function Ya(e) {
  return Ln("Node", e, "getRootNode")();
}
function Ka(e) {
  return !e || !("host" in e) ? null : oe("ShadowRoot", e, "host");
}
function Xa(e) {
  return e.styleSheets;
}
function Qa(e) {
  return !e || !("shadowRoot" in e) ? null : oe("Element", e, "shadowRoot");
}
function Za(e, t) {
  return oe("Element", e, "querySelector")(t);
}
function el(e, t) {
  return oe("Element", e, "querySelectorAll")(t);
}
function Pn() {
  return [
    cs("MutationObserver").constructor,
    kn.MutationObserver ?? (() => {
    })
  ];
}
let qe = Date.now;
/* @__PURE__ */ /[1-9][0-9]{12}/.test(Date.now().toString()) || (qe = () => (/* @__PURE__ */ new Date()).getTime());
function Me(e, t, s) {
  try {
    if (!(t in e))
      return () => {
      };
    const i = e[t], r = s(i);
    return typeof r == "function" && (r.prototype = r.prototype || {}, Object.defineProperties(r, {
      __rrweb_original__: {
        enumerable: !1,
        value: i
      }
    })), e[t] = r, () => {
      e[t] = i;
    };
  } catch {
    return () => {
    };
  }
}
const P = {
  ownerDocument: Fa,
  childNodes: Ba,
  parentNode: za,
  parentElement: Wa,
  textContent: ja,
  firstChild: qa,
  lastChild: Ha,
  nextSibling: Va,
  previousSibling: Ga,
  contains: Ja,
  getRootNode: Ya,
  host: Ka,
  styleSheets: Xa,
  shadowRoot: Qa,
  querySelector: Za,
  querySelectorAll: el,
  nowTimestamp: qe,
  mutationObserverCtor: Pn,
  patch: Me
};
function ee(e, t, s = document) {
  const i = { capture: !0, passive: !0 };
  return s.addEventListener(e, t, i), () => s.removeEventListener(e, t, i);
}
const ke = `Please stop import mirror directly. Instead of that,\r
now you can use replayer.getMirror() to access the mirror instance of a replayer,\r
or you can use record.mirror to access the mirror instance during recording.`;
let Ii = {
  map: {},
  getId() {
    return console.error(ke), -1;
  },
  getNode() {
    return console.error(ke), null;
  },
  removeNodeFromMap() {
    console.error(ke);
  },
  has() {
    return console.error(ke), !1;
  },
  reset() {
    console.error(ke);
  }
};
typeof window < "u" && window.Proxy && window.Reflect && (Ii = new Proxy(Ii, {
  get(e, t, s) {
    return t === "map" && console.error(ke), Reflect.get(e, t, s);
  }
}));
function He(e, t, s = {}) {
  let i = null, r = 0;
  return function(...a) {
    const f = Date.now();
    !r && s.leading === !1 && (r = f);
    const d = t - (f - r), u = this;
    d <= 0 || d > t ? (i && (clearTimeout(i), i = null), r = f, e.apply(u, a)) : !i && s.trailing !== !1 && (i = setTimeout(() => {
      r = s.leading === !1 ? 0 : Date.now(), i = null, e.apply(u, a);
    }, d));
  };
}
function Et(e, t, s, i, r = window) {
  const a = r.Object.getOwnPropertyDescriptor(e, t);
  return r.Object.defineProperty(
    e,
    t,
    i ? s : {
      set(f) {
        setTimeout(() => {
          s.set.call(this, f);
        }, 0), a && a.set && a.set.call(this, f);
      }
    }
  ), () => Et(e, t, a || {}, !0);
}
function Tn(e) {
  var t, s, i, r;
  const a = e.document;
  return {
    left: a.scrollingElement ? a.scrollingElement.scrollLeft : e.pageXOffset !== void 0 ? e.pageXOffset : a.documentElement.scrollLeft || a?.body && ((t = P.parentElement(a.body)) == null ? void 0 : t.scrollLeft) || ((s = a?.body) == null ? void 0 : s.scrollLeft) || 0,
    top: a.scrollingElement ? a.scrollingElement.scrollTop : e.pageYOffset !== void 0 ? e.pageYOffset : a?.documentElement.scrollTop || a?.body && ((i = P.parentElement(a.body)) == null ? void 0 : i.scrollTop) || ((r = a?.body) == null ? void 0 : r.scrollTop) || 0
  };
}
function _n() {
  return window.innerHeight || document.documentElement && document.documentElement.clientHeight || document.body && document.body.clientHeight;
}
function Dn() {
  return window.innerWidth || document.documentElement && document.documentElement.clientWidth || document.body && document.body.clientWidth;
}
function Un(e) {
  return e ? e.nodeType === e.ELEMENT_NODE ? e : P.parentElement(e) : null;
}
function te(e, t, s, i) {
  if (!e)
    return !1;
  const r = Un(e);
  if (!r)
    return !1;
  try {
    if (typeof t == "string") {
      if (r.classList.contains(t) || i && r.closest("." + t) !== null) return !0;
    } else if (dt(r, t, i)) return !0;
  } catch {
  }
  return !!(s && (r.matches(s) || i && r.closest(s) !== null));
}
function tl(e, t) {
  return t.getId(e) !== -1;
}
function Lr(e, t, s) {
  return e.tagName === "TITLE" && s.headTitleMutations ? !0 : t.getId(e) === ht;
}
function $n(e, t) {
  if (Be(e))
    return !1;
  const s = t.getId(e);
  if (!t.has(s))
    return !0;
  const i = P.parentNode(e);
  return i && i.nodeType === e.DOCUMENT_NODE ? !1 : i ? $n(i, t) : !0;
}
function Fr(e) {
  return !!e.changedTouches;
}
function rl(e = window) {
  "NodeList" in e && !e.NodeList.prototype.forEach && (e.NodeList.prototype.forEach = Array.prototype.forEach), "DOMTokenList" in e && !e.DOMTokenList.prototype.forEach && (e.DOMTokenList.prototype.forEach = Array.prototype.forEach);
}
function Fn(e, t) {
  return !!(e.nodeName === "IFRAME" && t.getMeta(e));
}
function Bn(e, t) {
  return !!(e.nodeName === "LINK" && e.nodeType === e.ELEMENT_NODE && e.getAttribute && e.getAttribute("rel") === "stylesheet" && t.getMeta(e));
}
function Br(e) {
  return e ? e instanceof us && "shadowRoot" in e ? !!e.shadowRoot : !!P.shadowRoot(e) : !1;
}
class sl {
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
    let i;
    return s === void 0 ? i = this.id++ : i = s, this.styleIDMap.set(t, i), this.idStyleMap.set(i, t), i;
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
function zn(e) {
  var t;
  let s = null;
  return "getRootNode" in e && ((t = P.getRootNode(e)) == null ? void 0 : t.nodeType) === Node.DOCUMENT_FRAGMENT_NODE && P.host(P.getRootNode(e)) && (s = P.host(P.getRootNode(e))), s;
}
function il(e) {
  let t = e, s;
  for (; s = zn(t); )
    t = s;
  return t;
}
function nl(e) {
  const t = P.ownerDocument(e);
  if (!t) return !1;
  const s = il(e);
  return P.contains(t, s);
}
function Wn(e) {
  const t = P.ownerDocument(e);
  return t ? P.contains(t, e) || nl(e) : !1;
}
var D = /* @__PURE__ */ ((e) => (e[e.DomContentLoaded = 0] = "DomContentLoaded", e[e.Load = 1] = "Load", e[e.FullSnapshot = 2] = "FullSnapshot", e[e.IncrementalSnapshot = 3] = "IncrementalSnapshot", e[e.Meta = 4] = "Meta", e[e.Custom = 5] = "Custom", e[e.Plugin = 6] = "Plugin", e[e.Asset = 7] = "Asset", e))(D || {}), T = /* @__PURE__ */ ((e) => (e[e.Mutation = 0] = "Mutation", e[e.MouseMove = 1] = "MouseMove", e[e.MouseInteraction = 2] = "MouseInteraction", e[e.Scroll = 3] = "Scroll", e[e.ViewportResize = 4] = "ViewportResize", e[e.Input = 5] = "Input", e[e.TouchMove = 6] = "TouchMove", e[e.MediaInteraction = 7] = "MediaInteraction", e[e.StyleSheetRule = 8] = "StyleSheetRule", e[e.CanvasMutation = 9] = "CanvasMutation", e[e.Font = 10] = "Font", e[e.Log = 11] = "Log", e[e.Drag = 12] = "Drag", e[e.StyleDeclaration = 13] = "StyleDeclaration", e[e.Selection = 14] = "Selection", e[e.AdoptedStyleSheet = 15] = "AdoptedStyleSheet", e[e.CustomElement = 16] = "CustomElement", e))(T || {}), re = /* @__PURE__ */ ((e) => (e[e.MouseUp = 0] = "MouseUp", e[e.MouseDown = 1] = "MouseDown", e[e.Click = 2] = "Click", e[e.ContextMenu = 3] = "ContextMenu", e[e.DblClick = 4] = "DblClick", e[e.Focus = 5] = "Focus", e[e.Blur = 6] = "Blur", e[e.TouchStart = 7] = "TouchStart", e[e.TouchMove_Departed = 8] = "TouchMove_Departed", e[e.TouchEnd = 9] = "TouchEnd", e[e.TouchCancel = 10] = "TouchCancel", e))(re || {}), ye = /* @__PURE__ */ ((e) => (e[e.Mouse = 0] = "Mouse", e[e.Pen = 1] = "Pen", e[e.Touch = 2] = "Touch", e))(ye || {}), Ue = /* @__PURE__ */ ((e) => (e[e["2D"] = 0] = "2D", e[e.WebGL = 1] = "WebGL", e[e.WebGL2 = 2] = "WebGL2", e))(Ue || {}), Le = /* @__PURE__ */ ((e) => (e[e.Play = 0] = "Play", e[e.Pause = 1] = "Pause", e[e.Seeked = 2] = "Seeked", e[e.VolumeChange = 3] = "VolumeChange", e[e.RateChange = 4] = "RateChange", e))(Le || {}), jn = /* @__PURE__ */ ((e) => (e[e.Document = 0] = "Document", e[e.DocumentType = 1] = "DocumentType", e[e.Element = 2] = "Element", e[e.Text = 3] = "Text", e[e.CDATA = 4] = "CDATA", e[e.Comment = 5] = "Comment", e))(jn || {});
const Ai = (e, t) => `${e}@${t}`;
class ol {
  constructor() {
    A(this, "frozen", !1), A(this, "locked", !1), A(this, "texts", []), A(this, "attributes", []), A(this, "attributeMap", /* @__PURE__ */ new WeakMap()), A(this, "removes", []), A(this, "mapRemoves", []), A(this, "movedMap", {}), A(this, "addedSet", /* @__PURE__ */ new Set()), A(this, "movedSet", /* @__PURE__ */ new Set()), A(this, "droppedSet", /* @__PURE__ */ new Set()), A(this, "removesSubTreeCache", /* @__PURE__ */ new Set()), A(this, "mutationCb"), A(this, "blockClass"), A(this, "blockSelector"), A(this, "maskTextClass"), A(this, "maskTextSelector"), A(this, "inlineStylesheet"), A(this, "maskInputOptions"), A(this, "maskTextFn"), A(this, "maskInputFn"), A(this, "keepIframeSrcFn"), A(this, "recordCanvas"), A(this, "inlineImages"), A(this, "slimDOMOptions"), A(this, "dataURLOptions"), A(this, "doc"), A(this, "mirror"), A(this, "iframeManager"), A(this, "stylesheetManager"), A(this, "shadowDomManager"), A(this, "canvasManager"), A(this, "processedNodeManager"), A(this, "unattachedDoc"), A(this, "processMutations", (t) => {
      t.forEach(this.processMutation), this.emit();
    }), A(this, "emit", () => {
      if (this.frozen || this.locked)
        return;
      const t = [], s = /* @__PURE__ */ new Set();
      for (; this.mapRemoves.length; )
        this.mirror.removeNodeFromMap(this.mapRemoves.shift());
      for (const l of this.movedSet) {
        const o = P.parentNode(l);
        this.removesSubTreeCache.has(o) && !this.movedSet.has(o) || this.addedSet.add(l);
      }
      let i = null, r = null, a = -1, f = null, d = !1;
      const u = /* @__PURE__ */ new Set(), p = this.addedSet.values();
      let n = p.next();
      for (; this.addedSet.size; ) {
        if (i !== null && this.addedSet.has(P.previousSibling(i)))
          f = i, i = P.previousSibling(i);
        else {
          for (this.addedSet.has(n.value) || (n = p.next()), i = n.value; ; ) {
            if (r = P.parentNode(i), this.addedSet.has(r)) {
              i = r;
              continue;
            }
            break;
          }
          if (u.has(r))
            r = null;
          else if (r) {
            if (Wn(r) ? (d = Ni(this.droppedSet, r) || this.removesSubTreeCache.has(r), d && Ni(this.movedSet, i) && (d = !1)) : d = !0, this.addedSet.has(P.lastChild(r)))
              i = P.lastChild(r), f = null;
            else
              for (; ; ) {
                if (f = P.nextSibling(i), this.addedSet.has(f)) {
                  i = f;
                  continue;
                }
                break;
              }
            if (a = Be(r) ? this.mirror.getId(zn(i)) : this.mirror.getId(r), a === -1 && r.nodeType === Node.DOCUMENT_FRAGMENT_NODE) {
              const c = P.host(r);
              a = this.mirror.getId(c);
            }
          }
        }
        if (this.addedSet.delete(i), !r || a === -1) {
          u.add(i);
          continue;
        } else if (d) {
          this.droppedSet.add(i);
          continue;
        }
        let l = !1;
        if (i.nodeType === Node.TEXT_NODE) {
          const c = r.tagName;
          if (c === "TEXTAREA")
            continue;
          c === "STYLE" && s.has(a) && (l = !0);
        }
        let o = f ? this.mirror.getId(f) : null;
        for (; o === ht; )
          f = f && P.nextSibling(f), o = f && this.mirror.getId(f);
        if (o === -1) {
          console.warn(
            "Couldn't record new node. Couldn't find mirror id for nextSibling:",
            f
          ), i = null;
          continue;
        }
        const m = _e(i, {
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
            Fn(c, this.mirror) && this.iframeManager.addIframe(c), Bn(c, this.mirror) && this.stylesheetManager.trackLinkElement(
              c
            ), Br(i) && this.shadowDomManager.addShadowRoot(
              P.shadowRoot(i),
              this.doc
            );
          },
          onIframeLoad: (c, g) => {
            this.iframeManager.attachIframe(c, g), this.shadowDomManager.observeAttachShadow(c);
          },
          onStylesheetLoad: (c, g) => {
            this.stylesheetManager.attachLinkElement(c, g);
          },
          cssCaptured: l
        });
        m && (t.push({
          parentId: a,
          nextId: o,
          node: m
        }), s.add(m.id));
      }
      const h = {
        texts: this.texts.map((l) => {
          const o = l.node, m = P.parentNode(o);
          return m && m.tagName === "TEXTAREA" && this.genTextAreaValueMutation(m), {
            id: this.mirror.getId(o),
            value: l.value
          };
        }).filter((l) => !s.has(l.id)).filter((l) => this.mirror.has(l.id)),
        attributes: this.attributes.map((l) => {
          const { attributes: o } = l;
          if (typeof o.style == "string") {
            const m = JSON.stringify(l.styleDiff), c = JSON.stringify(l._unchangedStyles);
            m.length < o.style.length && (m + c).split("var(").length === o.style.split("var(").length && (o.style = l.styleDiff);
          }
          return {
            id: this.mirror.getId(l.node),
            attributes: o
          };
        }).filter((l) => !s.has(l.id)).filter((l) => this.mirror.has(l.id)),
        removes: this.removes,
        adds: t
      };
      !h.texts.length && !h.attributes.length && !h.removes.length && !h.adds.length || (this.texts = [], this.attributes = [], this.attributeMap = /* @__PURE__ */ new WeakMap(), this.removes = [], this.addedSet = /* @__PURE__ */ new Set(), this.movedSet = /* @__PURE__ */ new Set(), this.droppedSet = /* @__PURE__ */ new Set(), this.removesSubTreeCache = /* @__PURE__ */ new Set(), this.movedMap = {}, this.mutationCb(h));
    }), A(this, "genTextAreaValueMutation", (t) => {
      let s = this.attributeMap.get(t);
      s || (s = {
        node: t,
        attributes: {},
        styleDiff: {},
        _unchangedStyles: {}
      }, this.attributes.push(s), this.attributeMap.set(t, s));
      const i = Array.from(
        P.childNodes(t),
        (r) => P.textContent(r) || ""
      ).join("");
      s.attributes.value = ut({
        element: t,
        maskInputOptions: this.maskInputOptions,
        tagName: t.tagName,
        type: ct(t),
        value: i,
        maskInputFn: this.maskInputFn
      });
    }), A(this, "processMutation", (t) => {
      if (!Lr(t.target, this.mirror, this.slimDOMOptions))
        switch (t.type) {
          case "characterData": {
            const s = P.textContent(t.target);
            !te(t.target, this.blockClass, this.blockSelector, !1) && s !== t.oldValue && this.texts.push({
              value: mn(
                t.target,
                this.maskTextClass,
                this.maskTextSelector,
                !0
                // checkAncestors
              ) && s ? this.maskTextFn ? this.maskTextFn(s, Un(t.target)) : s.replace(/[\S]/g, "*") : s,
              node: t.target
            });
            break;
          }
          case "attributes": {
            const s = t.target, i = Ce(s.tagName);
            let r = t.attributeName, a = t.target.getAttribute(r);
            if (r === "value") {
              const d = ct(s);
              a = ut({
                element: s,
                maskInputOptions: this.maskInputOptions,
                tagName: s.tagName,
                type: d,
                value: a,
                maskInputFn: this.maskInputFn
              });
            }
            if (te(t.target, this.blockClass, this.blockSelector, !1) || a === t.oldValue)
              return;
            let f = this.attributeMap.get(t.target);
            if (i === "iframe" && r === "src" && !this.keepIframeSrcFn(a))
              if (!s.contentDocument)
                r = "rr_src";
              else
                return;
            if (f || (f = {
              node: t.target,
              attributes: {},
              styleDiff: {},
              _unchangedStyles: {}
            }, this.attributes.push(f), this.attributeMap.set(t.target, f)), r === "type" && i === "input" && (t.oldValue || "").toLowerCase() === "password" && s.setAttribute("data-rr-is-password", "true"), !pn(i, r))
              if (f.attributes[r] = dn(
                this.doc,
                i,
                Ce(r),
                a
              ), r === "style") {
                if (!this.unattachedDoc)
                  try {
                    this.unattachedDoc = document.implementation.createHTMLDocument();
                  } catch {
                    this.unattachedDoc = this.doc;
                  }
                const d = this.unattachedDoc.createElement("span");
                t.oldValue && d.setAttribute("style", t.oldValue);
                for (const u of Array.from(s.style)) {
                  const p = s.style.getPropertyValue(u), n = s.style.getPropertyPriority(u);
                  p !== d.style.getPropertyValue(u) || n !== d.style.getPropertyPriority(u) ? n === "" ? f.styleDiff[u] = p : f.styleDiff[u] = [p, n] : f._unchangedStyles[u] = [p, n];
                }
                for (const u of Array.from(d.style))
                  s.style.getPropertyValue(u) === "" && (f.styleDiff[u] = !1);
              } else r === "open" && s.tagName === "DIALOG" && (s.matches("dialog:modal") ? f.attributes.rr_open_mode = "modal" : f.attributes.rr_open_mode = "non-modal");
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
              const i = this.mirror.getId(s), r = Be(t.target) ? this.mirror.getId(P.host(t.target)) : this.mirror.getId(t.target);
              te(t.target, this.blockClass, this.blockSelector, !1) || Lr(s, this.mirror, this.slimDOMOptions) || !tl(s, this.mirror) || (this.addedSet.has(s) ? (zr(this.addedSet, s), this.droppedSet.add(s)) : this.addedSet.has(t.target) && i === -1 || $n(t.target, this.mirror) || (this.movedSet.has(s) && this.movedMap[Ai(i, r)] ? zr(this.movedSet, s) : (this.removes.push({
                parentId: r,
                id: i,
                isShadow: Be(t.target) && ze(t.target) ? !0 : void 0
              }), al(s, this.removesSubTreeCache))), this.mapRemoves.push(s));
            });
            break;
          }
        }
    }), A(this, "genAdds", (t, s) => {
      if (!this.processedNodeManager.inOtherBuffer(t, this) && !(this.addedSet.has(t) || this.movedSet.has(t))) {
        if (this.mirror.hasNode(t)) {
          if (Lr(t, this.mirror, this.slimDOMOptions))
            return;
          this.movedSet.add(t);
          let i = null;
          s && this.mirror.hasNode(s) && (i = this.mirror.getId(s)), i && i !== -1 && (this.movedMap[Ai(this.mirror.getId(t), i)] = !0);
        } else
          this.addedSet.add(t), this.droppedSet.delete(t);
        te(t, this.blockClass, this.blockSelector, !1) || (P.childNodes(t).forEach((i) => this.genAdds(i)), Br(t) && P.childNodes(P.shadowRoot(t)).forEach((i) => {
          this.processedNodeManager.add(i, this), this.genAdds(i, t);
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
function zr(e, t) {
  e.delete(t), P.childNodes(t).forEach((s) => zr(e, s));
}
function al(e, t) {
  const s = [e];
  for (; s.length; ) {
    const i = s.pop();
    t.has(i) || (t.add(i), P.childNodes(i).forEach((r) => s.push(r)));
  }
}
function Ni(e, t) {
  return e.size === 0 ? !1 : qn(e, t);
}
function qn(e, t) {
  if (e.has(t))
    return !0;
  const s = P.parentNode(t);
  return s ? qn(e, s) : !1;
}
let We;
function ll(e) {
  We = e;
}
function ul() {
  We = void 0;
}
const _ = (e) => We ? (...s) => {
  try {
    return e(...s);
  } catch (i) {
    if (We && We(i) === !0)
      return;
    throw i;
  }
} : e, Re = [];
function Je(e) {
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
function Hn(e, t) {
  const s = new ol();
  Re.push(s), s.init(e);
  const [i, r] = Pn(), a = new i(
    _(s.processMutations.bind(s))
  );
  return a.observe(t, {
    attributes: !0,
    attributeOldValue: !0,
    characterData: !0,
    characterDataOldValue: !0,
    childList: !0,
    subtree: !0
  }), [a, r];
}
function cl({
  mousemoveCb: e,
  sampling: t,
  doc: s,
  mirror: i
}) {
  if (t.mousemove === !1)
    return () => {
    };
  const r = typeof t.mousemove == "number" ? t.mousemove : 50, a = typeof t.mousemoveCallback == "number" ? t.mousemoveCallback : 500;
  let f = [], d;
  const u = He(
    _(
      (h) => {
        const l = Date.now() - d;
        e(
          f.map((o) => (o.timeOffset -= l, o)),
          h
        ), f = [], d = null;
      }
    ),
    a
  ), p = _(
    He(
      _((h) => {
        const l = Je(h), { clientX: o, clientY: m } = Fr(h) ? h.changedTouches[0] : h;
        d || (d = qe()), f.push({
          x: o,
          y: m,
          id: i.getId(l),
          timeOffset: qe() - d
        }), u(
          typeof DragEvent < "u" && h instanceof DragEvent ? T.Drag : h instanceof MouseEvent ? T.MouseMove : T.TouchMove
        );
      }),
      r,
      {
        trailing: !1
      }
    )
  ), n = [
    ee("mousemove", p, s),
    ee("touchmove", p, s),
    ee("drag", p, s)
  ];
  return _(() => {
    n.forEach((h) => h());
  });
}
function fl({
  mouseInteractionCb: e,
  doc: t,
  mirror: s,
  blockClass: i,
  blockSelector: r,
  sampling: a
}) {
  if (a.mouseInteraction === !1)
    return () => {
    };
  const f = a.mouseInteraction === !0 || a.mouseInteraction === void 0 ? {} : a.mouseInteraction, d = [];
  let u = null;
  const p = (n) => (h) => {
    const l = Je(h);
    if (te(l, i, r, !0))
      return;
    let o = null, m = n;
    if ("pointerType" in h) {
      switch (h.pointerType) {
        case "mouse":
          o = ye.Mouse;
          break;
        case "touch":
          o = ye.Touch;
          break;
        case "pen":
          o = ye.Pen;
          break;
      }
      o === ye.Touch ? re[n] === re.MouseDown ? m = "TouchStart" : re[n] === re.MouseUp && (m = "TouchEnd") : ye.Pen;
    } else Fr(h) && (o = ye.Touch);
    o !== null ? (u = o, (m.startsWith("Touch") && o === ye.Touch || m.startsWith("Mouse") && o === ye.Mouse) && (o = null)) : re[n] === re.Click && (o = u, u = null);
    const c = Fr(h) ? h.changedTouches[0] : h;
    if (!c)
      return;
    const g = s.getId(l), { clientX: v, clientY: b } = c;
    _(e)({
      type: re[m],
      id: g,
      x: v,
      y: b,
      ...o !== null && { pointerType: o }
    });
  };
  return Object.keys(re).filter(
    (n) => Number.isNaN(Number(n)) && !n.endsWith("_Departed") && f[n] !== !1
  ).forEach((n) => {
    let h = Ce(n);
    const l = p(n);
    if (window.PointerEvent)
      switch (re[n]) {
        case re.MouseDown:
        case re.MouseUp:
          h = h.replace(
            "mouse",
            "pointer"
          );
          break;
        case re.TouchStart:
        case re.TouchEnd:
          return;
      }
    d.push(ee(h, l, t));
  }), _(() => {
    d.forEach((n) => n());
  });
}
function Vn({
  scrollCb: e,
  doc: t,
  mirror: s,
  blockClass: i,
  blockSelector: r,
  sampling: a
}) {
  const f = _(
    He(
      _((d) => {
        const u = Je(d);
        if (!u || te(u, i, r, !0))
          return;
        const p = s.getId(u);
        if (u === t && t.defaultView) {
          const n = Tn(t.defaultView);
          e({
            id: p,
            x: n.left,
            y: n.top
          });
        } else
          e({
            id: p,
            x: u.scrollLeft,
            y: u.scrollTop
          });
      }),
      a.scroll || 100
    )
  );
  return ee("scroll", f, t);
}
function hl({ viewportResizeCb: e }, { win: t }) {
  let s = -1, i = -1;
  const r = _(
    He(
      _(() => {
        const a = _n(), f = Dn();
        (s !== a || i !== f) && (e({
          width: Number(f),
          height: Number(a)
        }), s = a, i = f);
      }),
      200
    )
  );
  return ee("resize", r, t);
}
const dl = ["INPUT", "TEXTAREA", "SELECT"], ki = /* @__PURE__ */ new WeakMap();
function pl({
  inputCb: e,
  doc: t,
  mirror: s,
  blockClass: i,
  blockSelector: r,
  ignoreClass: a,
  ignoreSelector: f,
  maskInputOptions: d,
  maskInputFn: u,
  sampling: p,
  userTriggeredOnInput: n
}) {
  function h(b) {
    let S = Je(b);
    const x = b.isTrusted, y = S && S.tagName;
    if (S && y === "OPTION" && (S = P.parentElement(S)), !S || !y || dl.indexOf(y) < 0 || te(S, i, r, !0) || S.classList.contains(a) || f && S.matches(f))
      return;
    let w = S.value, C = !1;
    const O = ct(S) || "";
    O === "radio" || O === "checkbox" ? C = S.checked : (d[y.toLowerCase()] || d[O]) && (w = ut({
      element: S,
      maskInputOptions: d,
      tagName: y,
      type: O,
      value: w,
      maskInputFn: u
    })), l(
      S,
      n ? { text: w, isChecked: C, userTriggered: x } : { text: w, isChecked: C }
    );
    const I = S.name;
    O === "radio" && I && C && t.querySelectorAll(`input[type="radio"][name="${I}"]`).forEach((E) => {
      if (E !== S) {
        const k = E.value;
        l(
          E,
          n ? { text: k, isChecked: !C, userTriggered: !1 } : { text: k, isChecked: !C }
        );
      }
    });
  }
  function l(b, S) {
    const x = ki.get(b);
    if (!x || x.text !== S.text || x.isChecked !== S.isChecked) {
      ki.set(b, S);
      const y = s.getId(b);
      _(e)({
        ...S,
        id: y
      });
    }
  }
  const m = (p.input === "last" ? ["change"] : ["input", "change"]).map(
    (b) => ee(b, _(h), t)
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
      (b) => Et(
        b[0],
        b[1],
        {
          set() {
            _(h)({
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
  ), _(() => {
    m.forEach((b) => b());
  });
}
function pt(e) {
  const t = [];
  function s(i, r) {
    if (it("CSSGroupingRule") && i.parentRule instanceof CSSGroupingRule || it("CSSMediaRule") && i.parentRule instanceof CSSMediaRule || it("CSSSupportsRule") && i.parentRule instanceof CSSSupportsRule || it("CSSConditionRule") && i.parentRule instanceof CSSConditionRule) {
      const f = Array.from(
        i.parentRule.cssRules
      ).indexOf(i);
      return r.unshift(f), s(i.parentRule, r);
    } else if (i.parentStyleSheet) {
      const f = Array.from(i.parentStyleSheet.cssRules).indexOf(i);
      r.unshift(f);
    }
    return r;
  }
  return s(e, t);
}
function Se(e, t, s) {
  let i, r;
  return e ? (e.ownerNode ? i = t.getId(e.ownerNode) : r = s.getId(e), {
    styleId: r,
    id: i
  }) : {};
}
function ml({ styleSheetRuleCb: e, mirror: t, stylesheetManager: s }, { win: i }) {
  if (!i.CSSStyleSheet || !i.CSSStyleSheet.prototype)
    return () => {
    };
  const r = i.CSSStyleSheet.prototype.insertRule;
  i.CSSStyleSheet.prototype.insertRule = new Proxy(r, {
    apply: _(
      (n, h, l) => {
        const [o, m] = l, { id: c, styleId: g } = Se(
          h,
          t,
          s.styleMirror
        );
        return (c && c !== -1 || g && g !== -1) && e({
          id: c,
          styleId: g,
          adds: [{ rule: o, index: m }]
        }), n.apply(h, l);
      }
    )
  }), i.CSSStyleSheet.prototype.addRule = function(n, h, l = this.cssRules.length) {
    const o = `${n} { ${h} }`;
    return i.CSSStyleSheet.prototype.insertRule.apply(this, [o, l]);
  };
  const a = i.CSSStyleSheet.prototype.deleteRule;
  i.CSSStyleSheet.prototype.deleteRule = new Proxy(a, {
    apply: _(
      (n, h, l) => {
        const [o] = l, { id: m, styleId: c } = Se(
          h,
          t,
          s.styleMirror
        );
        return (m && m !== -1 || c && c !== -1) && e({
          id: m,
          styleId: c,
          removes: [{ index: o }]
        }), n.apply(h, l);
      }
    )
  }), i.CSSStyleSheet.prototype.removeRule = function(n) {
    return i.CSSStyleSheet.prototype.deleteRule.apply(this, [n]);
  };
  let f;
  i.CSSStyleSheet.prototype.replace && (f = i.CSSStyleSheet.prototype.replace, i.CSSStyleSheet.prototype.replace = new Proxy(f, {
    apply: _(
      (n, h, l) => {
        const [o] = l, { id: m, styleId: c } = Se(
          h,
          t,
          s.styleMirror
        );
        return (m && m !== -1 || c && c !== -1) && e({
          id: m,
          styleId: c,
          replace: o
        }), n.apply(h, l);
      }
    )
  }));
  let d;
  i.CSSStyleSheet.prototype.replaceSync && (d = i.CSSStyleSheet.prototype.replaceSync, i.CSSStyleSheet.prototype.replaceSync = new Proxy(d, {
    apply: _(
      (n, h, l) => {
        const [o] = l, { id: m, styleId: c } = Se(
          h,
          t,
          s.styleMirror
        );
        return (m && m !== -1 || c && c !== -1) && e({
          id: m,
          styleId: c,
          replaceSync: o
        }), n.apply(h, l);
      }
    )
  }));
  const u = {};
  nt("CSSGroupingRule") ? u.CSSGroupingRule = i.CSSGroupingRule : (nt("CSSMediaRule") && (u.CSSMediaRule = i.CSSMediaRule), nt("CSSConditionRule") && (u.CSSConditionRule = i.CSSConditionRule), nt("CSSSupportsRule") && (u.CSSSupportsRule = i.CSSSupportsRule));
  const p = {};
  return Object.entries(u).forEach(([n, h]) => {
    p[n] = {
      // eslint-disable-next-line @typescript-eslint/unbound-method
      insertRule: h.prototype.insertRule,
      // eslint-disable-next-line @typescript-eslint/unbound-method
      deleteRule: h.prototype.deleteRule
    }, h.prototype.insertRule = new Proxy(
      p[n].insertRule,
      {
        apply: _(
          (l, o, m) => {
            const [c, g] = m, { id: v, styleId: b } = Se(
              o.parentStyleSheet,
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
                    ...pt(o),
                    g || 0
                    // defaults to 0
                  ]
                }
              ]
            }), l.apply(o, m);
          }
        )
      }
    ), h.prototype.deleteRule = new Proxy(
      p[n].deleteRule,
      {
        apply: _(
          (l, o, m) => {
            const [c] = m, { id: g, styleId: v } = Se(
              o.parentStyleSheet,
              t,
              s.styleMirror
            );
            return (g && g !== -1 || v && v !== -1) && e({
              id: g,
              styleId: v,
              removes: [
                { index: [...pt(o), c] }
              ]
            }), l.apply(o, m);
          }
        )
      }
    );
  }), _(() => {
    i.CSSStyleSheet.prototype.insertRule = r, i.CSSStyleSheet.prototype.deleteRule = a, f && (i.CSSStyleSheet.prototype.replace = f), d && (i.CSSStyleSheet.prototype.replaceSync = d), Object.entries(u).forEach(([n, h]) => {
      h.prototype.insertRule = p[n].insertRule, h.prototype.deleteRule = p[n].deleteRule;
    });
  });
}
function Gn({
  mirror: e,
  stylesheetManager: t
}, s) {
  var i, r, a;
  let f = null;
  s.nodeName === "#document" ? f = e.getId(s) : f = e.getId(P.host(s));
  const d = s.nodeName === "#document" ? (i = s.defaultView) == null ? void 0 : i.Document : (a = (r = s.ownerDocument) == null ? void 0 : r.defaultView) == null ? void 0 : a.ShadowRoot, u = d?.prototype ? Object.getOwnPropertyDescriptor(
    d?.prototype,
    "adoptedStyleSheets"
  ) : void 0;
  return f === null || f === -1 || !d || !u ? () => {
  } : (Object.defineProperty(s, "adoptedStyleSheets", {
    configurable: u.configurable,
    enumerable: u.enumerable,
    get() {
      var p;
      return (p = u.get) == null ? void 0 : p.call(this);
    },
    set(p) {
      var n;
      const h = (n = u.set) == null ? void 0 : n.call(this, p);
      if (f !== null && f !== -1)
        try {
          t.adoptStyleSheets(p, f);
        } catch {
        }
      return h;
    }
  }), _(() => {
    Object.defineProperty(s, "adoptedStyleSheets", {
      configurable: u.configurable,
      enumerable: u.enumerable,
      // eslint-disable-next-line @typescript-eslint/unbound-method
      get: u.get,
      // eslint-disable-next-line @typescript-eslint/unbound-method
      set: u.set
    });
  }));
}
function gl({
  styleDeclarationCb: e,
  mirror: t,
  ignoreCSSAttributes: s,
  stylesheetManager: i
}, { win: r }) {
  const a = r.CSSStyleDeclaration.prototype.setProperty;
  r.CSSStyleDeclaration.prototype.setProperty = new Proxy(a, {
    apply: _(
      (d, u, p) => {
        var n;
        const [h, l, o] = p;
        if (s.has(h))
          return a.apply(u, [h, l, o]);
        const { id: m, styleId: c } = Se(
          (n = u.parentRule) == null ? void 0 : n.parentStyleSheet,
          t,
          i.styleMirror
        );
        return (m && m !== -1 || c && c !== -1) && e({
          id: m,
          styleId: c,
          set: {
            property: h,
            value: l,
            priority: o
          },
          // eslint-disable-next-line @typescript-eslint/no-non-null-assertion
          index: pt(u.parentRule)
        }), d.apply(u, p);
      }
    )
  });
  const f = r.CSSStyleDeclaration.prototype.removeProperty;
  return r.CSSStyleDeclaration.prototype.removeProperty = new Proxy(f, {
    apply: _(
      (d, u, p) => {
        var n;
        const [h] = p;
        if (s.has(h))
          return f.apply(u, [h]);
        const { id: l, styleId: o } = Se(
          (n = u.parentRule) == null ? void 0 : n.parentStyleSheet,
          t,
          i.styleMirror
        );
        return (l && l !== -1 || o && o !== -1) && e({
          id: l,
          styleId: o,
          remove: {
            property: h
          },
          // eslint-disable-next-line @typescript-eslint/no-non-null-assertion
          index: pt(u.parentRule)
        }), d.apply(u, p);
      }
    )
  }), _(() => {
    r.CSSStyleDeclaration.prototype.setProperty = a, r.CSSStyleDeclaration.prototype.removeProperty = f;
  });
}
function yl({
  mediaInteractionCb: e,
  blockClass: t,
  blockSelector: s,
  mirror: i,
  sampling: r,
  doc: a
}) {
  const f = _(
    (u) => He(
      _((p) => {
        const n = Je(p);
        if (!n || te(n, t, s, !0))
          return;
        const { currentTime: h, volume: l, muted: o, playbackRate: m, loop: c } = n;
        e({
          type: u,
          id: i.getId(n),
          currentTime: h,
          volume: l,
          muted: o,
          playbackRate: m,
          loop: c
        });
      }),
      r.media || 500
    )
  ), d = [
    ee("play", f(Le.Play), a),
    ee("pause", f(Le.Pause), a),
    ee("seeked", f(Le.Seeked), a),
    ee("volumechange", f(Le.VolumeChange), a),
    ee("ratechange", f(Le.RateChange), a)
  ];
  return _(() => {
    d.forEach((u) => u());
  });
}
function wl({ fontCb: e, doc: t }) {
  const s = t.defaultView;
  if (!s)
    return () => {
    };
  const i = [], r = /* @__PURE__ */ new WeakMap(), a = s.FontFace;
  s.FontFace = function(u, p, n) {
    const h = new a(u, p, n);
    return r.set(h, {
      family: u,
      buffer: typeof p != "string",
      descriptors: n,
      fontSource: typeof p == "string" ? p : JSON.stringify(Array.from(new Uint8Array(p)))
    }), h;
  };
  const f = Me(
    t.fonts,
    "add",
    function(d) {
      return function(u) {
        return setTimeout(
          _(() => {
            const p = r.get(u);
            p && (e(p), r.delete(u));
          }),
          0
        ), d.apply(this, [u]);
      };
    }
  );
  return i.push(() => {
    s.FontFace = a;
  }), i.push(f), _(() => {
    i.forEach((d) => d());
  });
}
function bl(e) {
  const { doc: t, mirror: s, blockClass: i, blockSelector: r, selectionCb: a } = e;
  let f = !0;
  const d = _(() => {
    const u = t.getSelection();
    if (!u || f && u?.isCollapsed) return;
    f = u.isCollapsed || !1;
    const p = [], n = u.rangeCount || 0;
    for (let h = 0; h < n; h++) {
      const l = u.getRangeAt(h), { startContainer: o, startOffset: m, endContainer: c, endOffset: g } = l;
      te(o, i, r, !0) || te(c, i, r, !0) || p.push({
        start: s.getId(o),
        startOffset: m,
        end: s.getId(c),
        endOffset: g
      });
    }
    a({ ranges: p });
  });
  return d(), ee("selectionchange", d);
}
function Sl({
  doc: e,
  customElementCb: t
}) {
  const s = e.defaultView;
  return !s || !s.customElements ? () => {
  } : Me(
    s.customElements,
    "define",
    function(r) {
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
        return r.apply(this, [a, f, d]);
      };
    }
  );
}
function vl(e, t) {
  const {
    mutationCb: s,
    mousemoveCb: i,
    mouseInteractionCb: r,
    scrollCb: a,
    viewportResizeCb: f,
    inputCb: d,
    mediaInteractionCb: u,
    styleSheetRuleCb: p,
    styleDeclarationCb: n,
    canvasMutationCb: h,
    fontCb: l,
    selectionCb: o,
    customElementCb: m
  } = e;
  e.mutationCb = (...c) => {
    t.mutation && t.mutation(...c), s(...c);
  }, e.mousemoveCb = (...c) => {
    t.mousemove && t.mousemove(...c), i(...c);
  }, e.mouseInteractionCb = (...c) => {
    t.mouseInteraction && t.mouseInteraction(...c), r(...c);
  }, e.scrollCb = (...c) => {
    t.scroll && t.scroll(...c), a(...c);
  }, e.viewportResizeCb = (...c) => {
    t.viewportResize && t.viewportResize(...c), f(...c);
  }, e.inputCb = (...c) => {
    t.input && t.input(...c), d(...c);
  }, e.mediaInteractionCb = (...c) => {
    t.mediaInteaction && t.mediaInteaction(...c), u(...c);
  }, e.styleSheetRuleCb = (...c) => {
    t.styleSheetRule && t.styleSheetRule(...c), p(...c);
  }, e.styleDeclarationCb = (...c) => {
    t.styleDeclaration && t.styleDeclaration(...c), n(...c);
  }, e.canvasMutationCb = (...c) => {
    t.canvasMutation && t.canvasMutation(...c), h(...c);
  }, e.fontCb = (...c) => {
    t.font && t.font(...c), l(...c);
  }, e.selectionCb = (...c) => {
    t.selection && t.selection(...c), o(...c);
  }, e.customElementCb = (...c) => {
    t.customElement && t.customElement(...c), m(...c);
  };
}
function Cl(e, t = {}) {
  const s = e.doc.defaultView;
  if (!s)
    return () => {
    };
  vl(e, t);
  let i, r = () => {
  };
  e.recordDOM && ([i, r] = Hn(e, e.doc));
  const a = cl(e), f = fl(e), d = Vn(e), u = hl(e, {
    win: s
  }), p = pl(e), n = yl(e);
  let h = () => {
  }, l = () => {
  }, o = () => {
  }, m = () => {
  };
  e.recordDOM && (h = ml(e, { win: s }), l = Gn(e, e.doc), o = gl(e, {
    win: s
  }), e.collectFonts && (m = wl(e)));
  const c = bl(e), g = Sl(e), v = [];
  for (const b of e.plugins)
    v.push(
      b.observer(b.callback, s, b.options)
    );
  return _(() => {
    Re.forEach((b) => b.reset()), i?.disconnect(), r(), a(), f(), d(), u(), p(), n(), h(), l(), o(), m(), c(), g(), v.forEach((b) => b());
  });
}
function it(e) {
  return typeof window[e] < "u";
}
function nt(e) {
  return !!(typeof window[e] < "u" && // Note: Generally, this check _shouldn't_ be necessary
  // However, in some scenarios (e.g. jsdom) this can sometimes fail, so we check for it here
  window[e].prototype && "insertRule" in window[e].prototype && "deleteRule" in window[e].prototype);
}
class Li {
  constructor(t) {
    A(this, "iframeIdToRemoteIdMap", /* @__PURE__ */ new WeakMap()), A(this, "iframeRemoteIdToIdMap", /* @__PURE__ */ new WeakMap()), this.generateIdFn = t;
  }
  getId(t, s, i, r) {
    const a = i || this.getIdToRemoteIdMap(t), f = r || this.getRemoteIdToIdMap(t);
    let d = a.get(s);
    return d || (d = this.generateIdFn(), a.set(s, d), f.set(d, s)), d;
  }
  getIds(t, s) {
    const i = this.getIdToRemoteIdMap(t), r = this.getRemoteIdToIdMap(t);
    return s.map(
      (a) => this.getId(t, a, i, r)
    );
  }
  getRemoteId(t, s, i) {
    const r = i || this.getRemoteIdToIdMap(t);
    if (typeof s != "number") return s;
    const a = r.get(s);
    return a || -1;
  }
  getRemoteIds(t, s) {
    const i = this.getRemoteIdToIdMap(t);
    return s.map((r) => this.getRemoteId(t, r, i));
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
class xl {
  constructor(t) {
    A(this, "iframes", /* @__PURE__ */ new WeakMap()), A(this, "crossOriginIframeMap", /* @__PURE__ */ new WeakMap()), A(this, "crossOriginIframeMirror", new Li(hn)), A(this, "crossOriginIframeStyleMirror"), A(this, "crossOriginIframeRootIdMap", /* @__PURE__ */ new WeakMap()), A(this, "mirror"), A(this, "mutationCb"), A(this, "wrappedEmit"), A(this, "loadListener"), A(this, "stylesheetManager"), A(this, "recordCrossOriginIframes"), this.mutationCb = t.mutationCb, this.wrappedEmit = t.wrappedEmit, this.stylesheetManager = t.stylesheetManager, this.recordCrossOriginIframes = t.recordCrossOriginIframes, this.crossOriginIframeStyleMirror = new Li(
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
    var i, r;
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
    }), this.recordCrossOriginIframes && ((i = t.contentWindow) == null || i.addEventListener(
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
    const a = this.transformCrossOriginEvent(
      r,
      s.data.event
    );
    a && this.wrappedEmit(
      a,
      s.data.isCheckout
    );
  }
  transformCrossOriginEvent(t, s) {
    var i;
    switch (s.type) {
      case D.FullSnapshot: {
        this.crossOriginIframeMirror.reset(t), this.crossOriginIframeStyleMirror.reset(t), this.replaceIdOnNode(s.data.node, t);
        const r = s.data.node.id;
        return this.crossOriginIframeRootIdMap.set(t, r), this.patchRootIdOnNode(s.data.node, r), {
          timestamp: s.timestamp,
          type: D.IncrementalSnapshot,
          data: {
            source: T.Mutation,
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
      case D.Meta:
      case D.Load:
      case D.DomContentLoaded:
        return !1;
      case D.Plugin:
        return s;
      case D.Custom:
        return this.replaceIds(
          s.data.payload,
          t,
          ["id", "parentId", "previousId", "nextId"]
        ), s;
      case D.IncrementalSnapshot:
        switch (s.data.source) {
          case T.Mutation:
            return s.data.adds.forEach((r) => {
              this.replaceIds(r, t, [
                "parentId",
                "nextId",
                "previousId"
              ]), this.replaceIdOnNode(r.node, t);
              const a = this.crossOriginIframeRootIdMap.get(t);
              a && this.patchRootIdOnNode(r.node, a);
            }), s.data.removes.forEach((r) => {
              this.replaceIds(r, t, ["parentId", "id"]);
            }), s.data.attributes.forEach((r) => {
              this.replaceIds(r, t, ["id"]);
            }), s.data.texts.forEach((r) => {
              this.replaceIds(r, t, ["id"]);
            }), s;
          case T.Drag:
          case T.TouchMove:
          case T.MouseMove:
            return s.data.positions.forEach((r) => {
              this.replaceIds(r, t, ["id"]);
            }), s;
          case T.ViewportResize:
            return !1;
          case T.MediaInteraction:
          case T.MouseInteraction:
          case T.Scroll:
          case T.CanvasMutation:
          case T.Input:
            return this.replaceIds(s.data, t, ["id"]), s;
          case T.StyleSheetRule:
          case T.StyleDeclaration:
            return this.replaceIds(s.data, t, ["id"]), this.replaceStyleIds(s.data, t, ["styleId"]), s;
          case T.Font:
            return s;
          case T.Selection:
            return s.data.ranges.forEach((r) => {
              this.replaceIds(r, t, ["start", "end"]);
            }), s;
          case T.AdoptedStyleSheet:
            return this.replaceIds(s.data, t, ["id"]), this.replaceStyleIds(s.data, t, ["styleIds"]), (i = s.data.styles) == null || i.forEach((r) => {
              this.replaceStyleIds(r, t, ["styleId"]);
            }), s;
        }
    }
    return !1;
  }
  replace(t, s, i, r) {
    for (const a of r)
      !Array.isArray(s[a]) && typeof s[a] != "number" || (Array.isArray(s[a]) ? s[a] = t.getIds(
        i,
        s[a]
      ) : s[a] = t.getId(i, s[a]));
    return s;
  }
  replaceIds(t, s, i) {
    return this.replace(this.crossOriginIframeMirror, t, s, i);
  }
  replaceStyleIds(t, s, i) {
    return this.replace(this.crossOriginIframeStyleMirror, t, s, i);
  }
  replaceIdOnNode(t, s) {
    this.replaceIds(t, s, ["id", "rootId"]), "childNodes" in t && t.childNodes.forEach((i) => {
      this.replaceIdOnNode(i, s);
    });
  }
  patchRootIdOnNode(t, s) {
    t.type !== jn.Document && !t.rootId && (t.rootId = s), "childNodes" in t && t.childNodes.forEach((i) => {
      this.patchRootIdOnNode(i, s);
    });
  }
}
class Rl {
  constructor(t) {
    A(this, "shadowDoms", /* @__PURE__ */ new WeakSet()), A(this, "mutationCb"), A(this, "scrollCb"), A(this, "bypassOptions"), A(this, "mirror"), A(this, "restoreHandlers", []), this.mutationCb = t.mutationCb, this.scrollCb = t.scrollCb, this.bypassOptions = t.bypassOptions, this.mirror = t.mirror, this.init();
  }
  init() {
    this.reset(), this.patchAttachShadow(Element, document);
  }
  addShadowRoot(t, s) {
    if (!ze(t) || this.shadowDoms.has(t)) return;
    this.shadowDoms.add(t);
    const [i] = Hn(
      {
        ...this.bypassOptions,
        doc: s,
        mutationCb: this.mutationCb,
        mirror: this.mirror,
        shadowDomManager: this
      },
      t
    );
    this.restoreHandlers.push(() => i.disconnect()), this.restoreHandlers.push(
      Vn({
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
        this.mirror.getId(P.host(t))
      ), this.restoreHandlers.push(
        Gn(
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
    const i = this;
    this.restoreHandlers.push(
      Me(
        t.prototype,
        "attachShadow",
        function(r) {
          return function(a) {
            const f = r.call(this, a), d = P.shadowRoot(this);
            return d && Wn(this) && i.addShadowRoot(d, s), f;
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
var De = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789+/", Ol = typeof Uint8Array > "u" ? [] : new Uint8Array(256);
for (var ot = 0; ot < De.length; ot++)
  Ol[De.charCodeAt(ot)] = ot;
var El = function(e) {
  var t = new Uint8Array(e), s, i = t.length, r = "";
  for (s = 0; s < i; s += 3)
    r += De[t[s] >> 2], r += De[(t[s] & 3) << 4 | t[s + 1] >> 4], r += De[(t[s + 1] & 15) << 2 | t[s + 2] >> 6], r += De[t[s + 2] & 63];
  return i % 3 === 2 ? r = r.substring(0, r.length - 1) + "=" : i % 3 === 1 && (r = r.substring(0, r.length - 2) + "=="), r;
};
const Pi = /* @__PURE__ */ new Map();
function Ml(e, t) {
  let s = Pi.get(e);
  return s || (s = /* @__PURE__ */ new Map(), Pi.set(e, s)), s.has(t) || s.set(t, []), s.get(t);
}
const Jn = (e, t, s) => {
  if (!e || !(Kn(e, t) || typeof e == "object"))
    return;
  const i = e.constructor.name, r = Ml(s, i);
  let a = r.indexOf(e);
  return a === -1 && (a = r.length, r.push(e)), a;
};
function at(e, t, s) {
  if (e instanceof Array)
    return e.map((i) => at(i, t, s));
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
    const i = e.constructor.name, r = El(e);
    return {
      rr_type: i,
      base64: r
    };
  } else {
    if (e instanceof DataView)
      return {
        rr_type: e.constructor.name,
        args: [
          at(e.buffer, t, s),
          e.byteOffset,
          e.byteLength
        ]
      };
    if (e instanceof HTMLImageElement) {
      const i = e.constructor.name, { src: r } = e;
      return {
        rr_type: i,
        src: r
      };
    } else if (e instanceof HTMLCanvasElement) {
      const i = "HTMLImageElement", r = e.toDataURL();
      return {
        rr_type: i,
        src: r
      };
    } else {
      if (e instanceof ImageData)
        return {
          rr_type: e.constructor.name,
          args: [at(e.data, t, s), e.width, e.height]
        };
      if (Kn(e, t) || typeof e == "object") {
        const i = e.constructor.name, r = Jn(e, t, s);
        return {
          rr_type: i,
          index: r
        };
      }
    }
  }
  return e;
}
const Yn = (e, t, s) => e.map((i) => at(i, t, s)), Kn = (e, t) => !![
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
function Il(e, t, s, i) {
  const r = [], a = Object.getOwnPropertyNames(
    t.CanvasRenderingContext2D.prototype
  );
  for (const f of a)
    try {
      if (typeof t.CanvasRenderingContext2D.prototype[f] != "function")
        continue;
      const d = Me(
        t.CanvasRenderingContext2D.prototype,
        f,
        function(u) {
          return function(...p) {
            return te(this.canvas, s, i, !0) || setTimeout(() => {
              const n = Yn(p, t, this);
              e(this.canvas, {
                type: Ue["2D"],
                property: f,
                args: n
              });
            }, 0), u.apply(this, p);
          };
        }
      );
      r.push(d);
    } catch {
      const d = Et(
        t.CanvasRenderingContext2D.prototype,
        f,
        {
          set(u) {
            e(this.canvas, {
              type: Ue["2D"],
              property: f,
              args: [u],
              setter: !0
            });
          }
        }
      );
      r.push(d);
    }
  return () => {
    r.forEach((f) => f());
  };
}
function Al(e) {
  return e === "experimental-webgl" ? "webgl" : e;
}
function Ti(e, t, s, i) {
  const r = [];
  try {
    const a = Me(
      e.HTMLCanvasElement.prototype,
      "getContext",
      function(f) {
        return function(d, ...u) {
          if (!te(this, t, s, !0)) {
            const p = Al(d);
            if ("__context" in this || (this.__context = p), i && ["webgl", "webgl2"].includes(p))
              if (u[0] && typeof u[0] == "object") {
                const n = u[0];
                n.preserveDrawingBuffer || (n.preserveDrawingBuffer = !0);
              } else
                u.splice(0, 1, {
                  preserveDrawingBuffer: !0
                });
          }
          return f.apply(this, [d, ...u]);
        };
      }
    );
    r.push(a);
  } catch {
    console.error("failed to patch HTMLCanvasElement.prototype.getContext");
  }
  return () => {
    r.forEach((a) => a());
  };
}
function _i(e, t, s, i, r, a) {
  const f = [], d = Object.getOwnPropertyNames(e);
  for (const u of d)
    if (
      //prop.startsWith('get') ||  // e.g. getProgramParameter, but too risky
      ![
        "isContextLost",
        "canvas",
        "drawingBufferWidth",
        "drawingBufferHeight"
      ].includes(u)
    )
      try {
        if (typeof e[u] != "function")
          continue;
        const p = Me(
          e,
          u,
          function(n) {
            return function(...h) {
              const l = n.apply(this, h);
              if (Jn(l, a, this), "tagName" in this.canvas && !te(this.canvas, i, r, !0)) {
                const o = Yn(h, a, this), m = {
                  type: t,
                  property: u,
                  args: o
                };
                s(this.canvas, m);
              }
              return l;
            };
          }
        );
        f.push(p);
      } catch {
        const p = Et(e, u, {
          set(n) {
            s(this.canvas, {
              type: t,
              property: u,
              args: [n],
              setter: !0
            });
          }
        });
        f.push(p);
      }
  return f;
}
function Nl(e, t, s, i) {
  const r = [];
  return typeof t.WebGLRenderingContext < "u" && r.push(
    ..._i(
      t.WebGLRenderingContext.prototype,
      Ue.WebGL,
      e,
      s,
      i,
      t
    )
  ), typeof t.WebGL2RenderingContext < "u" && r.push(
    ..._i(
      t.WebGL2RenderingContext.prototype,
      Ue.WebGL2,
      e,
      s,
      i,
      t
    )
  ), () => {
    r.forEach((a) => a());
  };
}
const Xn = `(function() {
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
`, Di = typeof self < "u" && self.Blob && new Blob([Xn], { type: "text/javascript;charset=utf-8" });
function kl(e) {
  let t;
  try {
    if (t = Di && (self.URL || self.webkitURL).createObjectURL(Di), !t) throw "";
    const s = new Worker(t, {
      name: e?.name
    });
    return s.addEventListener("error", () => {
      (self.URL || self.webkitURL).revokeObjectURL(t);
    }), s;
  } catch {
    return new Worker(
      "data:text/javascript;charset=utf-8," + encodeURIComponent(Xn),
      {
        name: e?.name
      }
    );
  } finally {
    t && (self.URL || self.webkitURL).revokeObjectURL(t);
  }
}
class Ll {
  constructor(t) {
    A(this, "pendingCanvasMutations", /* @__PURE__ */ new Map()), A(this, "rafStamps", { latestId: 0, invokeId: null }), A(this, "mirror"), A(this, "mutationCb"), A(this, "resetObservers"), A(this, "frozen", !1), A(this, "locked", !1), A(this, "processMutation", (u, p) => {
      (this.rafStamps.invokeId && this.rafStamps.latestId !== this.rafStamps.invokeId || !this.rafStamps.invokeId) && (this.rafStamps.invokeId = this.rafStamps.latestId), this.pendingCanvasMutations.has(u) || this.pendingCanvasMutations.set(u, []), this.pendingCanvasMutations.get(u).push(p);
    });
    const {
      sampling: s = "all",
      win: i,
      blockClass: r,
      blockSelector: a,
      recordCanvas: f,
      dataURLOptions: d
    } = t;
    this.mutationCb = t.mutationCb, this.mirror = t.mirror, f && s === "all" && this.initCanvasMutationObserver(i, r, a), f && typeof s == "number" && this.initCanvasFPSObserver(s, i, r, a, {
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
  initCanvasFPSObserver(t, s, i, r, a) {
    const f = Ti(
      s,
      i,
      r,
      !0
    ), d = /* @__PURE__ */ new Map(), u = new kl();
    u.onmessage = (m) => {
      const { id: c } = m.data;
      if (d.set(c, !1), !("base64" in m.data)) return;
      const { base64: g, type: v, width: b, height: S } = m.data;
      this.mutationCb({
        id: c,
        type: Ue["2D"],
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
    let n = 0, h;
    const l = () => {
      const m = [];
      return s.document.querySelectorAll("canvas").forEach((c) => {
        te(c, i, r, !0) || m.push(c);
      }), m;
    }, o = (m) => {
      if (n && m - n < p) {
        h = requestAnimationFrame(o);
        return;
      }
      n = m, l().forEach(async (c) => {
        var g;
        const v = this.mirror.getId(c);
        if (d.get(v) || c.width === 0 || c.height === 0) return;
        if (d.set(v, !0), ["webgl", "webgl2"].includes(c.__context)) {
          const S = c.getContext(c.__context);
          ((g = S?.getContextAttributes()) == null ? void 0 : g.preserveDrawingBuffer) === !1 && S.clear(S.COLOR_BUFFER_BIT);
        }
        const b = await createImageBitmap(c);
        u.postMessage(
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
  initCanvasMutationObserver(t, s, i) {
    this.startRAFTimestamping(), this.startPendingCanvasMutationFlusher();
    const r = Ti(
      t,
      s,
      i,
      !1
    ), a = Il(
      this.processMutation.bind(this),
      t,
      s,
      i
    ), f = Nl(
      this.processMutation.bind(this),
      t,
      s,
      i
    );
    this.resetObservers = () => {
      r(), a(), f();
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
        const i = this.mirror.getId(s);
        this.flushPendingCanvasMutationFor(s, i);
      }
    ), requestAnimationFrame(() => this.flushPendingCanvasMutations());
  }
  flushPendingCanvasMutationFor(t, s) {
    if (this.frozen || this.locked)
      return;
    const i = this.pendingCanvasMutations.get(t);
    if (!i || s === -1) return;
    const r = i.map((f) => {
      const { type: d, ...u } = f;
      return u;
    }), { type: a } = i[0];
    this.mutationCb({ id: s, type: a, commands: r }), this.pendingCanvasMutations.delete(t);
  }
}
class Pl {
  constructor(t) {
    A(this, "trackedLinkElements", /* @__PURE__ */ new WeakSet()), A(this, "mutationCb"), A(this, "adoptedStyleSheetCb"), A(this, "styleMirror", new sl()), this.mutationCb = t.mutationCb, this.adoptedStyleSheetCb = t.adoptedStyleSheetCb;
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
    const i = {
      id: s,
      styleIds: []
    }, r = [];
    for (const a of t) {
      let f;
      this.styleMirror.has(a) ? f = this.styleMirror.getId(a) : (f = this.styleMirror.add(a), r.push({
        styleId: f,
        rules: Array.from(a.rules || CSSRule, (d, u) => ({
          rule: ln(d, a.href),
          index: u
        }))
      })), i.styleIds.push(f);
    }
    r.length > 0 && (i.styles = r), this.adoptedStyleSheetCb(i);
  }
  reset() {
    this.styleMirror.reset(), this.trackedLinkElements = /* @__PURE__ */ new WeakSet();
  }
  // TODO: take snapshot on stylesheet reload by applying event listener
  trackStylesheetInLinkElement(t) {
  }
}
class Tl {
  constructor() {
    A(this, "nodeMap", /* @__PURE__ */ new WeakMap()), A(this, "active", !1);
  }
  inOtherBuffer(t, s) {
    const i = this.nodeMap.get(t);
    return i && Array.from(i).some((r) => r !== s);
  }
  add(t, s) {
    this.active || (this.active = !0, requestAnimationFrame(() => {
      this.nodeMap = /* @__PURE__ */ new WeakMap(), this.active = !1;
    })), this.nodeMap.set(t, (this.nodeMap.get(t) || /* @__PURE__ */ new Set()).add(s));
  }
  destroy() {
  }
}
let V, lt, Pr, mt = !1;
try {
  if (Array.from([1], (e) => e * 2)[0] !== 2) {
    const e = document.createElement("iframe");
    document.body.appendChild(e), Array.from = ((ms = e.contentWindow) == null ? void 0 : ms.Array.from) || Array.from, document.body.removeChild(e);
  }
} catch (e) {
  console.debug("Unable to override Array.from", e);
}
const fe = Uo();
function me(e = {}) {
  const {
    emit: t,
    checkoutEveryNms: s,
    checkoutEveryNth: i,
    blockClass: r = "rr-block",
    blockSelector: a = null,
    ignoreClass: f = "rr-ignore",
    ignoreSelector: d = null,
    maskTextClass: u = "rr-mask",
    maskTextSelector: p = null,
    inlineStylesheet: n = !0,
    maskAllInputs: h,
    maskInputOptions: l,
    slimDOMOptions: o,
    maskInputFn: m,
    maskTextFn: c,
    hooks: g,
    packFn: v,
    sampling: b = {},
    dataURLOptions: S = {},
    mousemoveWait: x,
    recordDOM: y = !0,
    recordCanvas: w = !1,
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
  ll(se);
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
  const G = h === !0 ? {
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
  } : l !== void 0 ? l : { password: !0 }, X = gn(o);
  rl();
  let J, F = 0;
  const we = (L) => {
    for (const Y of N || [])
      Y.eventProcessor && (L = Y.eventProcessor(L));
    return v && // Disable packing events which will be emitted to parent frames.
    !U && (L = v(L)), L;
  };
  V = (L, Y) => {
    var B;
    const H = L;
    if (H.timestamp = qe(), (B = Re[0]) != null && B.isFrozen() && H.type !== D.FullSnapshot && !(H.type === D.IncrementalSnapshot && H.data.source === T.Mutation) && Re.forEach((ie) => ie.unfreeze()), $)
      t?.(we(H), Y);
    else if (U) {
      const ie = {
        type: "rrweb",
        event: we(H),
        origin: window.location.origin,
        isCheckout: Y
      };
      window.parent.postMessage(ie, "*");
    }
    if (H.type === D.FullSnapshot)
      J = H, F = 0;
    else if (H.type === D.IncrementalSnapshot) {
      if (H.data.source === T.Mutation && H.data.isAttachIframe)
        return;
      F++;
      const ie = i && F >= i, z = s && H.timestamp - J.timestamp > s;
      (ie || z) && lt(!0);
    }
  };
  const M = (L) => {
    V({
      type: D.IncrementalSnapshot,
      data: {
        source: T.Mutation,
        ...L
      }
    });
  }, pe = (L) => V({
    type: D.IncrementalSnapshot,
    data: {
      source: T.Scroll,
      ...L
    }
  }), ae = (L) => V({
    type: D.IncrementalSnapshot,
    data: {
      source: T.CanvasMutation,
      ...L
    }
  }), Fe = (L) => V({
    type: D.IncrementalSnapshot,
    data: {
      source: T.AdoptedStyleSheet,
      ...L
    }
  }), Z = new Pl({
    mutationCb: M,
    adoptedStyleSheetCb: Fe
  }), ce = new xl({
    mirror: fe,
    mutationCb: M,
    stylesheetManager: Z,
    recordCrossOriginIframes: C,
    wrappedEmit: V
  });
  for (const L of N || [])
    L.getMirror && L.getMirror({
      nodeMirror: fe,
      crossOriginIframeMirror: ce.crossOriginIframeMirror,
      crossOriginIframeStyleMirror: ce.crossOriginIframeStyleMirror
    });
  const xe = new Tl();
  Pr = new Ll({
    recordCanvas: w,
    mutationCb: ae,
    win: window,
    blockClass: r,
    blockSelector: a,
    mirror: fe,
    sampling: b.canvas,
    dataURLOptions: S
  });
  const be = new Rl({
    mutationCb: M,
    scrollCb: pe,
    bypassOptions: {
      blockClass: r,
      blockSelector: a,
      maskTextClass: u,
      maskTextSelector: p,
      inlineStylesheet: n,
      maskInputOptions: G,
      dataURLOptions: S,
      maskTextFn: c,
      maskInputFn: m,
      recordCanvas: w,
      inlineImages: k,
      sampling: b,
      slimDOMOptions: X,
      iframeManager: ce,
      stylesheetManager: Z,
      canvasManager: Pr,
      keepIframeSrcFn: R,
      processedNodeManager: xe
    },
    mirror: fe
  });
  lt = (L = !1) => {
    if (!y)
      return;
    V(
      {
        type: D.Meta,
        data: {
          href: window.location.href,
          width: Dn(),
          height: _n()
        }
      },
      L
    ), Z.reset(), be.init(), Re.forEach((B) => B.lock());
    const Y = ua(document, {
      mirror: fe,
      blockClass: r,
      blockSelector: a,
      maskTextClass: u,
      maskTextSelector: p,
      inlineStylesheet: n,
      maskAllInputs: G,
      maskTextFn: c,
      maskInputFn: m,
      slimDOM: X,
      dataURLOptions: S,
      recordCanvas: w,
      inlineImages: k,
      onSerialize: (B) => {
        Fn(B, fe) && ce.addIframe(B), Bn(B, fe) && Z.trackLinkElement(B), Br(B) && be.addShadowRoot(P.shadowRoot(B), document);
      },
      onIframeLoad: (B, H) => {
        ce.attachIframe(B, H), be.observeAttachShadow(B);
      },
      onStylesheetLoad: (B, H) => {
        Z.attachLinkElement(B, H);
      },
      keepIframeSrcFn: R
    });
    if (!Y)
      return console.warn("Failed to snapshot the document");
    V(
      {
        type: D.FullSnapshot,
        data: {
          node: Y,
          initialOffset: Tn(window)
        }
      },
      L
    ), Re.forEach((B) => B.unlock()), document.adoptedStyleSheets && document.adoptedStyleSheets.length > 0 && Z.adoptStyleSheets(
      document.adoptedStyleSheets,
      fe.getId(document)
    );
  };
  try {
    const L = [], Y = (H) => {
      var ie;
      return _(Cl)(
        {
          mutationCb: M,
          mousemoveCb: (z, Mt) => V({
            type: D.IncrementalSnapshot,
            data: {
              source: Mt,
              positions: z
            }
          }),
          mouseInteractionCb: (z) => V({
            type: D.IncrementalSnapshot,
            data: {
              source: T.MouseInteraction,
              ...z
            }
          }),
          scrollCb: pe,
          viewportResizeCb: (z) => V({
            type: D.IncrementalSnapshot,
            data: {
              source: T.ViewportResize,
              ...z
            }
          }),
          inputCb: (z) => V({
            type: D.IncrementalSnapshot,
            data: {
              source: T.Input,
              ...z
            }
          }),
          mediaInteractionCb: (z) => V({
            type: D.IncrementalSnapshot,
            data: {
              source: T.MediaInteraction,
              ...z
            }
          }),
          styleSheetRuleCb: (z) => V({
            type: D.IncrementalSnapshot,
            data: {
              source: T.StyleSheetRule,
              ...z
            }
          }),
          styleDeclarationCb: (z) => V({
            type: D.IncrementalSnapshot,
            data: {
              source: T.StyleDeclaration,
              ...z
            }
          }),
          canvasMutationCb: ae,
          fontCb: (z) => V({
            type: D.IncrementalSnapshot,
            data: {
              source: T.Font,
              ...z
            }
          }),
          selectionCb: (z) => {
            V({
              type: D.IncrementalSnapshot,
              data: {
                source: T.Selection,
                ...z
              }
            });
          },
          customElementCb: (z) => {
            V({
              type: D.IncrementalSnapshot,
              data: {
                source: T.CustomElement,
                ...z
              }
            });
          },
          blockClass: r,
          ignoreClass: f,
          ignoreSelector: d,
          maskTextClass: u,
          maskTextSelector: p,
          maskInputOptions: G,
          inlineStylesheet: n,
          sampling: b,
          recordDOM: y,
          recordCanvas: w,
          inlineImages: k,
          userTriggeredOnInput: I,
          collectFonts: E,
          doc: H,
          maskInputFn: m,
          maskTextFn: c,
          keepIframeSrcFn: R,
          blockSelector: a,
          slimDOMOptions: X,
          dataURLOptions: S,
          mirror: fe,
          iframeManager: ce,
          stylesheetManager: Z,
          shadowDomManager: be,
          processedNodeManager: xe,
          canvasManager: Pr,
          ignoreCSSAttributes: ue,
          plugins: ((ie = N?.filter((z) => z.observer)) == null ? void 0 : ie.map((z) => ({
            observer: z.observer,
            options: z.options,
            callback: (Mt) => V({
              type: D.Plugin,
              data: {
                plugin: z.name,
                payload: Mt
              }
            })
          }))) || []
        },
        g
      );
    };
    ce.addLoadListener((H) => {
      try {
        L.push(Y(H.contentDocument));
      } catch (ie) {
        console.warn(ie);
      }
    });
    const B = () => {
      lt(), L.push(Y(document)), mt = !0;
    };
    return ["interactive", "complete"].includes(document.readyState) ? B() : (L.push(
      ee("DOMContentLoaded", () => {
        V({
          type: D.DomContentLoaded,
          data: {}
        }), O === "DOMContentLoaded" && B();
      })
    ), L.push(
      ee(
        "load",
        () => {
          V({
            type: D.Load,
            data: {}
          }), O === "load" && B();
        },
        window
      )
    )), () => {
      L.forEach((H) => {
        try {
          H();
        } catch (ie) {
          String(ie).toLowerCase().includes("cross-origin") || console.warn(ie);
        }
      }), xe.destroy(), mt = !1, ul();
    };
  } catch (L) {
    console.warn(L);
  }
}
me.addCustomEvent = (e, t) => {
  if (!mt)
    throw new Error("please add custom event after start recording");
  V({
    type: D.Custom,
    data: {
      tag: e,
      payload: t
    }
  });
};
me.freezePage = () => {
  Re.forEach((e) => e.freeze());
};
me.takeFullSnapshot = (e) => {
  if (!mt)
    throw new Error("please take full snapshot after start recording");
  lt(e);
};
me.mirror = fe;
var Ui;
(function(e) {
  e[e.NotStarted = 0] = "NotStarted", e[e.Running = 1] = "Running", e[e.Stopped = 2] = "Stopped";
})(Ui || (Ui = {}));
const { addCustomEvent: uc } = me, { freezePage: cc } = me, { takeFullSnapshot: fc } = me, _l = "off";
function Dl(e) {
  const t = {
    "tamp.masking.level": e.maskingLevel,
    "tamp.identity.mode": _l
  }, s = e.environment?.trim(), i = e.version?.trim();
  s && (t["deployment.environment"] = s), i && (t["service.version"] = i);
  const r = Math.round(e.viewportWidth ?? 0), a = Math.round(e.viewportHeight ?? 0);
  return r > 0 && a > 0 && (t["browser.viewport"] = `${r}x${a}`), t;
}
const Ul = "tamp.console", $l = "tamp.network";
function Fl(e) {
  return e.replace(/[^/]/g, "*");
}
function Ye(e, t, s = !1) {
  try {
    const i = new URL(e, t);
    if (i.protocol !== "http:" && i.protocol !== "https:") return zl(i);
    const r = s ? Fl(i.pathname) : i.pathname;
    return i.origin === t ? r : `${i.origin}${r}`;
  } catch {
    return "(invalid url)";
  }
}
const Bl = /^([\w.+-]+\/[\w.+-]+)\s*[;,]/;
function zl(e) {
  if (e.protocol === "data:") {
    const t = Bl.exec(e.pathname)?.[1];
    return t ? `data:${t.toLowerCase()}` : "data:";
  }
  return e.origin === "null" ? e.protocol : e.protocol === "blob:" ? `blob:${e.origin}` : e.origin;
}
const Wl = ["/ingest/replay", "/ingest/client"];
function jl(e, t, s = []) {
  try {
    const i = new URL(e, t);
    return i.origin === t && Wl.some((r) => i.pathname.startsWith(r)) ? !1 : !s.some((r) => {
      try {
        const a = new URL(r, t);
        return i.origin === a.origin && i.pathname.startsWith(a.pathname);
      } catch {
        return !1;
      }
    });
  } catch {
    return !0;
  }
}
function ql(e, t) {
  try {
    const s = new URL(e, t);
    return s.origin === t && s.pathname.startsWith("/api/");
  } catch {
    return !1;
  }
}
function $i(e) {
  return Array.from(e, (t) => t.toString(16).padStart(2, "0")).join("");
}
function Hl(e = (t) => crypto.getRandomValues(new Uint8Array(t))) {
  let t = $i(e(16)), s = $i(e(8));
  return /^0+$/.test(t) && (t = "0".repeat(31) + "1"), /^0+$/.test(s) && (s = "0".repeat(15) + "1"), { header: `00-${t}-${s}-01`, traceId: t };
}
const Vl = /^[\da-f]{2}-([\da-f]{32})-[\da-f]{16}-[\da-f]{2}$/i;
function Gl(e, t, s) {
  const i = e.fetch, r = s.now ?? (() => performance.now()), a = s.mint ?? (() => Hl()), f = async (d, u) => {
    const p = d instanceof Request ? d : new URL(String(d), s.base ?? s.origin), n = new Request(p, u);
    if (!jl(n.url, s.origin, s.unrecorded)) return i(n);
    let h = n.headers.get("traceparent")?.match(Vl)?.[1]?.toLowerCase();
    if (!h && ql(n.url, s.origin)) {
      const m = a();
      n.headers.set("traceparent", m.header), h = m.traceId;
    }
    const l = { method: n.method.toUpperCase(), url: Ye(n.url, s.origin, s.maskPaths), traceId: h }, o = r();
    try {
      const m = await i(n);
      return Fi(t, { ...l, status: m.status, durationMs: Math.max(0, r() - o) }), m;
    } catch (m) {
      throw Fi(t, { ...l, status: 0, durationMs: Math.max(0, r() - o) }), m;
    }
  };
  return e.fetch = f, () => {
    e.fetch === f && (e.fetch = i);
  };
}
function Fi(e, t) {
  try {
    e(t);
  } catch {
  }
}
const Jl = ["log", "info", "warn", "error", "debug"], Yl = 200, Kl = 500, Xl = String.raw`[\w.-]*?(?:password|passwd|secret|token|api[_-]?key|authorization|sess(?:ion)?[_-]?id|sid)`, Bi = /^(?:Basic|Bearer|Digest|Negotiate|NTLM)\s+/i, Ql = new RegExp(
  String.raw`(?<![\w.-])(["']?)(${Xl})\1(\s*[:=]\s*)(?:"((?:[^"\\]|\\.)*)"|'([^']*)'|((?:Basic|Bearer|Digest|Negotiate|NTLM)\s+)?([^\s,;"'&}\]]+))`,
  "gi"
);
function Zl(e, t, s, i, r, a, f) {
  const d = `${t}${s}${t}${i}`;
  return r !== void 0 ? `${d}"${r.match(Bi)?.[0] ?? ""}[masked]"` : a !== void 0 ? `${d}'${a.match(Bi)?.[0] ?? ""}[masked]'` : `${d}${f ?? ""}[masked]`;
}
const eu = [
  [/\b(https?:\/\/[^\s?#"']+)\?[^\s#"']*/gi, "$1?[query]"],
  [/\bBearer\s+[^\s"']+/gi, "Bearer [token]"],
  [/\beyJ[\w-]+\.[\w-]+\.[\w-]+/g, "[token]"],
  [/[\w.+-]+@[\w-]+(?:\.[\w-]+)+/g, "[email]"],
  [/\b(?:\d[ -]?){12,18}\d\b/g, "[number]"],
  [/[A-Za-z0-9+/_=-]{32,}/g, "[token]"]
];
function $e(e) {
  let t = e.replace(Ql, Zl);
  for (const [s, i] of eu) t = t.replace(s, i);
  return t;
}
function zi(e, t) {
  return e.length > t ? e.slice(0, t - 1) + "…" : e;
}
function tu(e) {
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
function ru(e) {
  return zi(e.map((t) => zi($e(tu(t)), Yl)).join(" "), Kl);
}
function su(e, t) {
  const s = /* @__PURE__ */ new Map();
  let i = !1;
  for (const r of Jl) {
    const a = e[r];
    typeof a == "function" && (s.set(r, a), e[r] = (...f) => {
      if (!i) {
        i = !0;
        try {
          t(r, ru(f));
        } catch {
        } finally {
          i = !1;
        }
      }
      a.apply(e, f);
    });
  }
  return () => {
    for (const [r, a] of s) e[r] = a;
  };
}
const Wi = 'url("data:,")', ji = '"data:,"', iu = /* @__PURE__ */ new Set(["url", "src"]), nu = /* @__PURE__ */ new Set(["image-set", "-webkit-image-set", "image"]), ou = /* @__PURE__ */ new Set(["var", "attr"]);
function je(e) {
  return !e.includes("(") && !e.includes("@") ? e : Qn(e, !1);
}
function Qn(e, t) {
  const s = e.length;
  let i = "", r = 0, a = 0;
  const f = (d, u, p) => {
    i += e.slice(r, d) + p, r = u;
  };
  for (; a < s; ) {
    const d = e[a];
    if (d === '"' || d === "'") {
      const u = Wr(e, a);
      t && f(a, u, ji), a = u;
    } else if (d === "/" && e[a + 1] === "*") {
      const u = e.indexOf("*/", a + 2);
      a = u < 0 ? s : u + 2;
    } else if (d === "@") {
      const [u, p] = qi(e, a + 1);
      if (a = p, Hi(u).toLowerCase() === "import") {
        const n = lu(e, a);
        (e[n] === '"' || e[n] === "'") && (a = Wr(e, n), f(n, a, Wi));
      }
    } else if (fu(e, a)) {
      const u = a, [p, n] = qi(e, a);
      if (a = n, e[a] !== "(") continue;
      const h = Hi(p).toLowerCase(), l = iu.has(h) ? Wi : t && ou.has(h) ? ji : null;
      if (l === null && !nu.has(h)) continue;
      const o = au(e, a + 1), m = o < 0 ? s : o;
      if (l !== null)
        f(u, m, l);
      else {
        const c = e.slice(a + 1, o < 0 ? s : o - 1);
        f(a + 1, m, Qn(c, !0) + (o < 0 ? "" : ")"));
      }
      a = m;
    } else
      a++;
  }
  return r === 0 ? e : i + e.slice(r);
}
function Wr(e, t) {
  const s = e[t];
  let i = t + 1;
  for (; i < e.length; ) {
    const r = e[i];
    if (r === "\\") i += 2;
    else {
      if (r === s) return i + 1;
      if (r === `
`) return i;
      i++;
    }
  }
  return e.length;
}
function au(e, t) {
  let s = 1, i = t;
  for (; i < e.length; ) {
    const r = e[i];
    if (r === '"' || r === "'") {
      i = Wr(e, i);
      continue;
    }
    if (r === "\\") i++;
    else if (r === "(") s++;
    else if (r === ")" && --s === 0) return i + 1;
    i++;
  }
  return -1;
}
function lu(e, t) {
  let s = t;
  for (; ; ) {
    for (; s < e.length && uu(e.charCodeAt(s)); ) s++;
    if (e[s] !== "/" || e[s + 1] !== "*") return s;
    const i = e.indexOf("*/", s + 2);
    s = i < 0 ? e.length : i + 2;
  }
}
const uu = (e) => e === 32 || e === 9 || e === 10 || e === 12 || e === 13, Zn = (e) => e >= 65 && e <= 90 || e >= 97 && e <= 122 || e === 95 || e >= 128, cu = (e) => Zn(e) || e === 45 || e >= 48 && e <= 57, eo = (e, t) => e[t] === "\\" && t + 1 < e.length && e[t + 1] !== `
`;
function fu(e, t) {
  const s = e.charCodeAt(t);
  return Zn(s) || s === 45 || eo(e, t);
}
function qi(e, t) {
  let s = t;
  for (; s < e.length; )
    if (cu(e.charCodeAt(s)))
      s++;
    else if (eo(e, s)) {
      const i = /^[\da-fA-F]{1,6}\s?/.exec(e.slice(s + 1, s + 8));
      s += 1 + (i ? i[0].length : 1);
    } else
      break;
  return [e.slice(t, s), s];
}
function Hi(e) {
  return e.includes("\\") ? e.replace(/\\([\da-fA-F]{1,6})\s?|\\([\s\S])/g, (t, s, i) => {
    if (s === void 0) return i;
    const r = parseInt(s, 16);
    return r === 0 || r > 1114111 || r >= 55296 && r <= 57343 ? "�" : String.fromCodePoint(r);
  }) : e;
}
const jr = ["inputs", "default", "strict"], fs = "default", hu = "tamp-mask", du = "tamp-ignore", pu = /^(?:tamp|rr)-mask$/, mu = /^(?:tamp|rr)-block$/, gu = `.${hu}, .rr-mask`, yu = "img, picture, video, audio, canvas, svg, iframe, object, embed";
function to(e) {
  if (typeof e != "string") return null;
  const t = e.trim().toLowerCase();
  return jr.includes(t) ? t : null;
}
function wu(e, t) {
  return jr.indexOf(e) >= jr.indexOf(t) ? e : t;
}
function Ie(e) {
  return e.replace(/\S/g, "*");
}
function bu(e) {
  try {
    return !!e?.closest?.(gu);
  } catch {
    return !1;
  }
}
const Su = (e, t) => bu(t) ? Ie(e) : $e(e);
function vu(e) {
  const t = {
    maskAllInputs: !0,
    maskTextClass: pu,
    blockClass: mu,
    ignoreClass: du,
    ignoreSelector: ".rr-ignore",
    recordCanvas: !1,
    inlineImages: !1,
    collectFonts: !1
  };
  switch (e) {
    case "strict":
      return { ...t, maskTextSelector: "*", maskTextFn: (s) => Ie(s), blockSelector: yu };
    case "default":
      return { ...t, maskTextSelector: "*", maskTextFn: Su };
    case "inputs":
      return t;
  }
}
const Cu = /* @__PURE__ */ new Set([
  "title",
  "alt",
  "placeholder",
  "label",
  "aria-label",
  "aria-description",
  "aria-placeholder",
  "aria-roledescription",
  "aria-valuetext"
]), hs = 2, ds = 3, ps = 0, xu = 8, Ru = 10, Ou = 13, Eu = 15, ro = 2, so = 3, Mu = 5;
function io(e, t, s) {
  let i = null;
  for (const [r, a] of Object.entries(e))
    typeof a == "string" && t.has(r.toLowerCase()) && (i ?? (i = { ...e }), i[r] = s(a));
  return i ?? e;
}
function qr(e, t, s) {
  if (!e || typeof e != "object") return e;
  const i = e.type === ro && e.attributes ? io(e.attributes, t, s) : e.attributes, r = Array.isArray(e.childNodes) ? e.childNodes.map((a) => qr(a, t, s)) : e.childNodes;
  return i === e.attributes && r === e.childNodes ? e : { ...e, attributes: i, childNodes: r };
}
function Iu(e) {
  const t = Cu, s = $e;
  if (e.type === hs && e.data.node)
    return { ...e, data: { ...e.data, node: qr(e.data.node, t, s) } };
  if (e.type === ds && e.data.source === ps) {
    const i = { ...e.data };
    return Array.isArray(i.adds) && (i.adds = i.adds.map((r) => ({ ...r, node: qr(r.node, t, s) }))), Array.isArray(i.attributes) && (i.attributes = i.attributes.map(
      (r) => r.attributes ? { ...r, attributes: io(r.attributes, t, s) } : r
    )), { ...e, data: i };
  }
  return e;
}
const Ke = (e) => typeof e == "number" || typeof e == "boolean" ? e : void 0, Vi = (e) => typeof e == "string" ? e : Ke(e), ge = (e) => (t) => typeof t == "string" ? e.test(t) ? t : Ie(t) : Ke(t), Au = (e) => typeof e == "string" ? "" : Ke(e), Gi = (e) => typeof e == "string" ? je(e) : !e || typeof e != "object" || Array.isArray(e) ? Ke(e) : Object.fromEntries(
  Object.entries(e).map(([t, s]) => [
    t,
    typeof s == "string" ? je(s) : Array.isArray(s) ? [je(String(s[0] ?? "")), s[1]] : s
  ])
), Ji = /^[+-]?(?:\d+(?:\.\d*)?|\.\d+)(?:px|%|\*)?$/i, Tr = /^[a-z][\w+./ -]{0,127}$/i, Nu = /^(?:true|false|mixed|undefined|page|step|location|date|time|grammar|spelling)$/i, ku = [
  // The page's selectors match on these, so its stylesheets lay the replay out as they laid out the page.
  ["class", Vi],
  ["id", Vi],
  // Inline style and recorded stylesheet text, URLs neutralized.
  ["style", Gi],
  ["_cssText", Gi],
  // Keywords that change how an element renders: input and list types, link relations, ARIA roles (selectors).
  ["rel", ge(Tr)],
  ["type", ge(Tr)],
  ["role", ge(Tr)],
  // Sizes and table structure.
  ...["width", "height", "colspan", "rowspan", "span", "cols", "rows", "size", "tabindex"].map((e) => [e, ge(Ji)]),
  // Text direction and language change layout (bidi, hyphenation, :lang() selectors).
  ["dir", ge(/^(?:ltr|rtl|auto)$/i)],
  ["lang", ge(/^[a-z]{1,8}(?:-[a-z\d]{1,8})*$/i)],
  // Boolean state: what is shown, open, checked or disabled.
  ...["hidden", "disabled", "checked", "selected", "open", "multiple", "readonly"].map((e) => [e, Au]),
  // ARIA state from a closed vocabulary: menus and tabs are commonly shown and hidden by selectors on these.
  ...["expanded", "hidden", "selected", "checked", "pressed", "current", "disabled", "invalid", "busy", "modal", "readonly", "required"].map(
    (e) => [`aria-${e}`, ge(Nu)]
  ),
  // rrweb's replay internals: a blocked element's placeholder size, scroll positions, a dialog's modality.
  ...["rr_width", "rr_height", "rr_scrollLeft", "rr_scrollTop"].map((e) => [e, ge(Ji)]),
  ["rr_open_mode", ge(/^(?:modal|non-modal)$/)]
], Yi = new Map(ku.map(([e, t]) => [e.toLowerCase(), t])), Lu = /* @__PURE__ */ new Set([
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
function Pu(e) {
  if (typeof e != "string") return;
  const t = e.trim();
  if (t === "") return "";
  try {
    const s = new URL(t);
    return s.origin === "null" ? s.protocol : `${s.origin}/`;
  } catch {
    return;
  }
}
function no(e, t = !1) {
  const s = {};
  for (const [i, r] of Object.entries(e)) {
    const a = i.toLowerCase();
    let f;
    r === null ? f = null : Yi.has(a) ? f = Yi.get(a)(r) : a === "href" ? f = t ? void 0 : Pu(r) : Lu.has(a) || a.startsWith("rr_") || a.startsWith("on") ? f = void 0 : f = typeof r == "string" ? Ie(r) : Ke(r), f !== void 0 && (s[i] = f);
  }
  return s;
}
function Hr(e, t) {
  if (!e || typeof e != "object") return e;
  const s = { ...e };
  if (e.type === ro && e.attributes) {
    const i = String(e.tagName ?? "").toLowerCase() === "link";
    i && typeof e.id == "number" && t.links.add(e.id), s.attributes = no(e.attributes, i);
  } else e.type === so && typeof e.textContent == "string" ? s.textContent = je(e.textContent) : e.type === Mu && typeof e.textContent == "string" && (s.textContent = Ie(e.textContent));
  return Array.isArray(e.childNodes) && (s.childNodes = e.childNodes.map((i) => Hr(i, t))), s;
}
const Pe = (e) => typeof e == "string" ? je(e) : e, Ki = (e) => e && typeof e == "object" ? { ...e, rule: Pe(e.rule) } : e;
function Ne(e, t, s) {
  Array.isArray(e[t]) && (e[t] = e[t].map(s));
}
function Tu(e, t) {
  if (e.type === hs && e.data.node)
    return { ...e, data: { ...e.data, node: Hr(e.data.node, t) } };
  if (e.type !== ds) return e;
  const s = { ...e.data };
  switch (s.source) {
    case ps:
      Ne(s, "adds", (i) => ({ ...i, node: Hr(i.node, t) })), Ne(
        s,
        "attributes",
        (i) => i.attributes ? { ...i, attributes: no(i.attributes, t.links.has(i.id)) } : i
      ), Ne(s, "texts", (i) => ({ ...i, value: Pe(i.value) }));
      break;
    case xu:
      Ne(s, "adds", Ki), "replace" in s && (s.replace = Pe(s.replace)), "replaceSync" in s && (s.replaceSync = Pe(s.replaceSync));
      break;
    case Ou:
      if (s.set && typeof s.set == "object") {
        const i = s.set;
        s.set = { ...i, value: Pe(i.value) };
      }
      break;
    case Eu:
      Ne(s, "styles", (i) => {
        const r = { ...i };
        return Ne(r, "rules", Ki), r;
      });
      break;
    case Ru:
      "fontSource" in s && (s.fontSource = Pe(s.fontSource));
      break;
    default:
      return e;
  }
  return { ...e, data: s };
}
function Xi(e) {
  const t = e;
  return t && typeof t == "object" && t.data ? t : null;
}
function Qi(e, t) {
  const s = /* @__PURE__ */ new Set(), i = (r, a) => {
    if (!r || typeof r != "object") return r;
    if (r.type === so && typeof r.id == "number")
      return r.isShadow !== !0 ? (s.delete(r.id), r) : (s.add(r.id), a && typeof r.textContent == "string" && r.textContent ? { ...r, textContent: e(r.textContent) } : r);
    if (!Array.isArray(r.childNodes)) return r;
    const f = r.childNodes.map((d) => i(d, a));
    return f.some((d, u) => d !== r.childNodes[u]) ? { ...r, childNodes: f } : r;
  };
  return (r) => {
    if (r.type === hs && r.data.node) {
      const d = i(r.data.node, t);
      return d === r.data.node ? r : { ...r, data: { ...r.data, node: d } };
    }
    if (r.type !== ds || r.data.source !== ps) return r;
    if (Array.isArray(r.data.removes))
      for (const d of r.data.removes) typeof d?.id == "number" && s.delete(d.id);
    const a = Zi(r.data.adds, (d) => {
      const u = i(d?.node, !0);
      return u === d?.node ? d : { ...d, node: u };
    }), f = Zi(
      r.data.texts,
      (d) => typeof d?.id == "number" && s.has(d.id) && typeof d.value == "string" && d.value ? { ...d, value: e(d.value) } : d
    );
    return a === r.data.adds && f === r.data.texts ? r : { ...r, data: { ...r.data, adds: a, texts: f } };
  };
}
function Zi(e, t) {
  if (!Array.isArray(e)) return e;
  const s = e.map(t);
  return s.some((i, r) => i !== e[r]) ? s : e;
}
function _u(e) {
  if (e === "inputs") return (i) => i;
  if (e === "default") {
    const i = Qi($e, !1);
    return (r) => {
      const a = Xi(r);
      return a ? i(Iu(a)) : r;
    };
  }
  const t = { links: /* @__PURE__ */ new Set() }, s = Qi(Ie, !0);
  return (i) => {
    const r = Xi(i);
    return r ? s(Tu(r, t)) : i;
  };
}
function Du(e, t) {
  return t === "strict" ? Ie(e) : e;
}
async function Uu(e, t, s, i = (...r) => fetch(...r)) {
  if (e === "strict") return "strict";
  try {
    const r = await i(t, { headers: { "X-Tamp-Project-Key": s } });
    if (!r.ok) return "strict";
    const a = await r.json(), f = to(a?.minimumMaskingLevel);
    return f ? wu(e, f) : "strict";
  } catch {
    return "strict";
  }
}
const $u = "/ingest/replay", Fu = 5e3, Bu = 4;
function zu(e, t) {
  const s = e;
  return s?.type === Bu && typeof s.data?.href == "string" ? { ...s, data: { ...s.data, href: Ye(s.data.href, location.origin, t) } } : e;
}
function Wu(e, t = {}, s = {}) {
  const i = s.sessionId ?? crypto.randomUUID(), r = s.ingestUrl ?? $u, a = s.policyUrl ?? `${r}/policy`;
  let f = [], d = {}, u = !1, p = !1, n = null;
  async function h(c = !1) {
    if (f.length === 0) return;
    const g = f;
    f = [];
    const v = JSON.stringify({
      sessionId: i,
      startUrl: Ye(location.href, location.origin, u),
      userAgent: navigator.userAgent,
      attributes: d,
      events: g
    });
    try {
      (await fetch(r, {
        method: "POST",
        headers: { "Content-Type": "application/json", "X-Tamp-Project-Key": e },
        body: v,
        keepalive: c
      }))?.status === 403 && l();
    } catch {
      f = g.concat(f);
    }
  }
  function l() {
    n?.(), n = null, f = [];
  }
  function o(c) {
    d = Dl({
      ...t,
      maskingLevel: c,
      viewportWidth: window.innerWidth,
      viewportHeight: window.innerHeight
    }), u = c === "strict";
    const g = _u(c), v = me({
      emit(y) {
        f.push(g(zu(y, u)));
      },
      ...vu(c)
    }), b = [
      Gl(globalThis, (y) => me.addCustomEvent($l, y), {
        origin: location.origin,
        base: location.href,
        unrecorded: [r, ...s.unrecorded ?? []],
        maskPaths: u
      }),
      su(
        console,
        (y, w) => me.addCustomEvent(Ul, { level: y, message: Du(w, c) })
      )
    ], S = window.setInterval(() => void h(), Fu), x = () => void h(!0);
    window.addEventListener("beforeunload", x), n = () => {
      window.clearInterval(S), window.removeEventListener("beforeunload", x);
      for (const y of b) y();
      v?.();
    };
  }
  const m = Uu(s.maskingLevel ?? fs, a, e).then((c) => p ? null : (o(c), c));
  return {
    sessionId: i,
    ready: m,
    stop() {
      p = !0, n?.(), n = null, h(!0);
    }
  };
}
const ju = 5e3, _r = 25, Dr = 100, qu = 1e3, Hu = 8e3, Vu = 2048;
function en(e, t) {
  return e.length > t ? e.slice(0, t - 1) + "…" : e;
}
function Vr(e) {
  if (e instanceof Error) return e.message || e.name;
  if (typeof e == "string") return e;
  if (e === void 0) return "undefined";
  try {
    return JSON.stringify(e) ?? String(e);
  } catch {
    return String(e);
  }
}
function Gu(e, t, s) {
  const i = {
    kind: e.kind?.trim() || "script",
    level: e.level === "warn" ? "warn" : "error",
    message: en($e(e.message || "Unknown error"), qu),
    atUnixMs: s
  };
  e.stack && (i.stack = en($e(e.stack), Hu)), e.url && (i.url = Ye(e.url, t));
  const r = typeof e.type == "string" ? e.type.trim() : "";
  return r && r.length <= Vu && (i.exceptionType = r), i;
}
function Ju(e, t) {
  const s = e.target;
  if (s && s !== t) {
    const r = typeof s.src == "string" && s.src ? s.src : typeof s.href == "string" && s.href ? s.href : null;
    if (r)
      return { kind: "script", message: `Failed to load ${typeof s.tagName == "string" ? s.tagName.toLowerCase() : "resource"}`, url: r };
  }
  if (e.error === void 0 && !e.message) return null;
  const i = e.error;
  return {
    kind: "script",
    message: i instanceof Error ? Vr(i) : e.message || Vr(i),
    stack: i instanceof Error ? i.stack ?? null : null,
    url: e.filename || null
  };
}
function Yu(e) {
  return { kind: "unhandled", message: Vr(e), stack: e instanceof Error ? e.stack ?? null : null };
}
function Ku(e) {
  const t = e.now ?? (() => Date.now()), s = e.send ?? ((c, g) => globalThis.fetch(c, g));
  let i = [], r = !1;
  const a = {};
  e.serviceName && (a.serviceName = e.serviceName), e.serviceVersion && (a.serviceVersion = e.serviceVersion), e.environment && (a.deploymentEnvironment = e.environment);
  function f(c) {
    if (!r) {
      try {
        const g = Gu(c, e.origin, t());
        i.push(g.url && c.url ? { event: g, maskedUrl: Ye(c.url, e.origin, !0) } : { event: g });
      } catch {
        return;
      }
      i.length > Dr && (i = i.slice(-Dr)), i.length >= _r && d();
    }
  }
  async function d(c = !1) {
    if (i.length === 0) return;
    const g = i.slice(0, _r);
    i = i.slice(_r);
    const v = e.maskingLevel ? (e.maskingLevel() ?? "strict") === "strict" : !1, b = g.map((S) => v && S.maskedUrl !== void 0 ? { ...S.event, url: S.maskedUrl } : S.event);
    try {
      await s(e.ingestUrl, {
        method: "POST",
        headers: { "Content-Type": "application/json", "X-Tamp-Project-Key": e.projectKey },
        body: JSON.stringify({ sessionId: e.sessionId(), userAgent: e.userAgent, ...a, events: b }),
        keepalive: c
      });
    } catch {
      i = g.concat(i).slice(0, Dr);
    }
  }
  const u = (c) => {
    const g = Ju(c, e.target);
    g && f(g);
  }, p = (c) => f(Yu(c.reason)), n = () => void d(!0), h = () => {
    e.doc?.visibilityState === "hidden" && d(!0);
  };
  e.target.addEventListener("error", u, !0), e.target.addEventListener("unhandledrejection", p), e.target.addEventListener("pagehide", n), e.doc?.addEventListener("visibilitychange", h);
  const l = e.setInterval ?? ((c, g) => globalThis.setInterval(c, g)), o = e.clearInterval ?? ((c) => globalThis.clearInterval(c)), m = l(() => void d(), ju);
  return {
    report: f,
    flush: d,
    pending: () => i.length,
    stop() {
      r || (r = !0, o(m), e.target.removeEventListener("error", u, !0), e.target.removeEventListener("unhandledrejection", p), e.target.removeEventListener("pagehide", n), e.doc?.removeEventListener("visibilitychange", h), d(!0));
    }
  };
}
const Xu = "tamp_session_id", tn = "tamp.observer.session", Qu = /^[A-Za-z0-9._-]{8,128}$/;
function Zu(e) {
  return typeof e == "string" && Qu.test(e);
}
function ec(e, t = () => crypto.randomUUID()) {
  try {
    const i = e?.getItem(tn);
    if (Zu(i)) return i;
  } catch {
  }
  const s = t();
  try {
    e?.setItem(tn, s);
  } catch {
  }
  return s;
}
function tc(e, t) {
  return `${Xu}=${encodeURIComponent(e)}; Path=/; SameSite=Lax${t ? "; Secure" : ""}`;
}
function rn(e, t, s) {
  try {
    e.cookie = tc(t, s);
  } catch {
  }
}
const Ur = Symbol.for("tamp.observer.browser");
function ve() {
  const e = globalThis;
  return e[Ur] ?? (e[Ur] = { sessionId: null, recording: null, maskingLevel: null, errors: null, unlisten: null });
}
function rc(e) {
  if (!e || typeof e != "object") return null;
  const t = e, s = typeof t.projectKey == "string" ? t.projectKey.trim() : "";
  if (!s || typeof t.endpoint != "string") return null;
  const i = (r) => typeof r == "string" && r.trim() ? r.trim() : null;
  return {
    projectKey: s,
    endpoint: t.endpoint.trim().replace(/\/+$/, ""),
    serviceName: i(t.serviceName),
    environment: i(t.environment),
    version: i(t.version),
    replay: t.replay !== !1,
    errors: t.errors !== !1,
    // Absent means the default; a value that is present but unknown fails closed rather than open.
    maskingLevel: t.maskingLevel === void 0 || t.maskingLevel === null ? fs : to(t.maskingLevel) ?? "strict"
  };
}
function sc() {
  try {
    return globalThis.sessionStorage ?? null;
  } catch {
    return null;
  }
}
function oo(e) {
  const t = ve();
  if (t.sessionId) return t.sessionId;
  const s = rc(e);
  if (!s) return null;
  const i = ec(sc()), r = location.protocol === "https:";
  rn(document, i, r);
  const a = () => {
    document.visibilityState !== "hidden" && rn(document, i, r);
  };
  document.addEventListener("visibilitychange", a), window.addEventListener("focus", a);
  const f = `${s.endpoint}/ingest/replay`, d = `${s.endpoint}/ingest/client`;
  if (t.sessionId = i, t.maskingLevel = s.replay ? null : s.maskingLevel ?? fs, t.unlisten = () => {
    document.removeEventListener("visibilitychange", a), window.removeEventListener("focus", a);
  }, s.errors && (t.errors = Ku({
    target: window,
    doc: document,
    ingestUrl: d,
    projectKey: s.projectKey,
    sessionId: () => ve().sessionId,
    origin: location.origin,
    userAgent: navigator.userAgent,
    serviceName: s.serviceName,
    serviceVersion: s.version,
    environment: s.environment,
    maskingLevel: () => ve().maskingLevel
  })), s.replay) {
    t.recording = Wu(
      s.projectKey,
      { environment: s.environment, version: s.version },
      { sessionId: i, ingestUrl: f, unrecorded: [d], maskingLevel: s.maskingLevel }
    );
    const u = t.recording;
    u.ready.then(
      (p) => {
        p && ve().recording === u && (ve().maskingLevel = p);
      },
      () => {
      }
      // Recording failed to start: the level stays unknown, so error paths stay masked.
    );
  }
  return i;
}
function ic() {
  const e = ve();
  e.recording?.stop(), e.errors?.stop(), e.unlisten?.(), e.recording = null, e.maskingLevel = null, e.errors = null, e.unlisten = null, e.sessionId = null;
}
function nc() {
  return ve().sessionId;
}
function oc(e) {
  !e || typeof e.message != "string" || ve().errors?.report(e);
}
const ac = "tamp-observer-config";
function lc(e) {
  const s = e.getElementById(ac)?.textContent?.trim();
  if (!s) return null;
  try {
    return JSON.parse(s);
  } catch {
    return null;
  }
}
function ao(e = document) {
  try {
    return oo(lc(e));
  } catch {
    return null;
  }
}
function hc() {
  ao();
}
function dc() {
  ao();
}
globalThis.TampObserver = { start: oo, stop: ic, sessionId: nc, reportError: oc };
export {
  ac as CONFIG_ELEMENT_ID,
  ao as autoStart,
  dc as beforeStart,
  hc as beforeWebStart,
  lc as readConfig,
  oc as reportError,
  nc as sessionId,
  oo as start,
  ic as stop
};
