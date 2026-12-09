var no = Object.defineProperty, oo = (e, t, r) => t in e ? no(e, t, { enumerable: !0, configurable: !0, writable: !0, value: r }) : e[t] = r, A = (e, t, r) => oo(e, typeof t != "symbol" ? t + "" : t, r), fs, ao = Object.defineProperty, lo = (e, t, r) => t in e ? ao(e, t, { enumerable: !0, configurable: !0, writable: !0, value: r }) : e[t] = r, hs = (e, t, r) => lo(e, typeof t != "symbol" ? t + "" : t, r), K = /* @__PURE__ */ ((e) => (e[e.Document = 0] = "Document", e[e.DocumentType = 1] = "DocumentType", e[e.Element = 2] = "Element", e[e.Text = 3] = "Text", e[e.CDATA = 4] = "CDATA", e[e.Comment = 5] = "Comment", e))(K || {});
const ps = {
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
}, ds = {
  Node: ["contains", "getRootNode"],
  ShadowRoot: ["getSelection"],
  Element: [],
  MutationObserver: ["constructor"]
}, Ke = {}, Xi = {}, uo = () => !!globalThis.Zone;
function Gr(e) {
  if (Ke[e])
    return Ke[e];
  const t = globalThis[e], r = t.prototype, i = e in ps ? ps[e] : void 0, s = !!(i && // @ts-expect-error 2345
  i.every(
    (m) => {
      var u, p;
      return !!((p = (u = Object.getOwnPropertyDescriptor(r, m)) == null ? void 0 : u.get) != null && p.toString().includes("[native code]"));
    }
  )), l = e in ds ? ds[e] : void 0, f = !!(l && l.every(
    // @ts-expect-error 2345
    (m) => {
      var u;
      return typeof r[m] == "function" && ((u = r[m]) == null ? void 0 : u.toString().includes("[native code]"));
    }
  ));
  if (s && f && !uo())
    return Ke[e] = t.prototype, t.prototype;
  try {
    const m = document.createElement("iframe");
    m.style.display = "none", document.body.appendChild(m);
    const u = m.contentWindow;
    if (!u) return t.prototype;
    const p = u[e].prototype;
    if (!p)
      return m.remove(), r;
    const n = navigator.userAgent;
    return n.includes("Safari") && !n.includes("Chrome") ? (m.classList.add("rr-block"), m.setAttribute("__rrwebUntaintedMutationObserver", ""), Xi[e] = () => m.remove()) : m.remove(), Ke[e] = p;
  } catch {
    return r;
  }
}
const It = {};
function ne(e, t, r) {
  var i, s;
  const l = (i = It[e]) == null ? void 0 : i[r];
  if (l) return l.call(t);
  const f = Gr(e), m = (s = Object.getOwnPropertyDescriptor(
    f,
    r
  )) == null ? void 0 : s.get;
  return m ? ((It[e] || (It[e] = {}))[r] = m, m.call(t)) : t[r];
}
const At = {};
function Qi(e, t, r) {
  const i = `${e}.${String(r)}`;
  if (At[i])
    return At[i].bind(
      t
    );
  const l = Gr(e)[r];
  return typeof l != "function" ? t[r] : (At[i] = l, l.bind(t));
}
function co(e) {
  return ne("Node", e, "ownerDocument");
}
function fo(e) {
  return ne("Node", e, "childNodes");
}
function ho(e) {
  return ne("Node", e, "parentNode");
}
function po(e) {
  return ne("Node", e, "parentElement");
}
function mo(e) {
  return ne("Node", e, "textContent");
}
function go(e) {
  return ne("Node", e, "firstChild");
}
function yo(e) {
  return ne("Node", e, "lastChild");
}
function wo(e) {
  return ne("Node", e, "nextSibling");
}
function bo(e) {
  return ne("Node", e, "previousSibling");
}
function So(e, t) {
  return Qi("Node", e, "contains")(t);
}
function vo(e) {
  return Qi("Node", e, "getRootNode")();
}
function Co(e) {
  return !e || !("host" in e) ? null : ne("ShadowRoot", e, "host");
}
function Ro(e) {
  return e.styleSheets;
}
function xo(e) {
  return !e || !("shadowRoot" in e) ? null : ne("Element", e, "shadowRoot");
}
function Oo(e, t) {
  return ne("Element", e, "querySelector")(t);
}
function Eo(e, t) {
  return ne("Element", e, "querySelectorAll")(t);
}
function Mo() {
  return [
    Gr("MutationObserver").constructor,
    Xi.MutationObserver ?? (() => {
    })
  ];
}
let Zi = Date.now;
/* @__PURE__ */ /[1-9][0-9]{12}/.test(Date.now().toString()) || (Zi = () => (/* @__PURE__ */ new Date()).getTime());
function Io(e, t, r) {
  try {
    if (!(t in e))
      return () => {
      };
    const i = e[t], s = r(i);
    return typeof s == "function" && (s.prototype = s.prototype || {}, Object.defineProperties(s, {
      __rrweb_original__: {
        enumerable: !1,
        value: i
      }
    })), e[t] = s, () => {
      e[t] = i;
    };
  } catch {
    return () => {
    };
  }
}
const Q = {
  ownerDocument: co,
  childNodes: fo,
  parentNode: ho,
  parentElement: po,
  textContent: mo,
  firstChild: go,
  lastChild: yo,
  nextSibling: wo,
  previousSibling: bo,
  contains: So,
  getRootNode: vo,
  host: Co,
  styleSheets: Ro,
  shadowRoot: xo,
  querySelector: Oo,
  querySelectorAll: Eo,
  nowTimestamp: Zi,
  mutationObserverCtor: Mo,
  patch: Io
};
function en(e) {
  return e.nodeType === e.ELEMENT_NODE;
}
function $e(e) {
  const t = (
    // anchor and textarea elements also have a `host` property
    // but only shadow roots have a `mode` property
    e && "host" in e && "mode" in e && Q.host(e) || null
  );
  return !!(t && "shadowRoot" in t && Q.shadowRoot(t) === e);
}
function Fe(e) {
  return Object.prototype.toString.call(e) === "[object ShadowRoot]";
}
function Ao(e) {
  return e.includes(" background-clip: text;") && !e.includes(" -webkit-background-clip: text;") && (e = e.replace(
    /\sbackground-clip:\s*text;/g,
    " -webkit-background-clip: text; background-clip: text;"
  )), e;
}
function No(e) {
  const { cssText: t } = e;
  if (t.split('"').length < 3) return t;
  const r = ["@import", `url(${JSON.stringify(e.href)})`];
  return e.layerName === "" ? r.push("layer") : e.layerName && r.push(`layer(${e.layerName})`), e.supportsText && r.push(`supports(${e.supportsText})`), e.media.length && r.push(e.media.mediaText), r.join(" ") + ";";
}
function $r(e) {
  try {
    const t = e.rules || e.cssRules;
    if (!t)
      return null;
    let r = e.href;
    !r && e.ownerNode && (r = e.ownerNode.baseURI);
    const i = Array.from(
      t,
      (s) => tn(s, r)
    ).join("");
    return Ao(i);
  } catch {
    return null;
  }
}
function tn(e, t) {
  if (Lo(e)) {
    let r;
    try {
      r = // for same-origin stylesheets,
      // we can access the imported stylesheet rules directly
      $r(e.styleSheet) || // work around browser issues with the raw string `@import url(...)` statement
      No(e);
    } catch {
      r = e.cssText;
    }
    return e.styleSheet.href ? ct(r, e.styleSheet.href) : r;
  } else {
    let r = e.cssText;
    return Po(e) && e.selectorText.includes(":") && (r = ko(r)), t ? ct(r, t) : r;
  }
}
function ko(e) {
  const t = /(\[(?:[\w-]+)[^\\])(:(?:[\w-]+)\])/gm;
  return e.replace(t, "$1\\$2");
}
function Lo(e) {
  return "styleSheet" in e;
}
function Po(e) {
  return "selectorText" in e;
}
class rn {
  constructor() {
    hs(this, "idNodeMap", /* @__PURE__ */ new Map()), hs(this, "nodeMetaMap", /* @__PURE__ */ new WeakMap());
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
      (i) => this.removeNodeFromMap(i)
    );
  }
  has(t) {
    return this.idNodeMap.has(t);
  }
  hasNode(t) {
    return this.nodeMetaMap.has(t);
  }
  add(t, r) {
    const i = r.id;
    this.idNodeMap.set(i, t), this.nodeMetaMap.set(t, r);
  }
  replace(t, r) {
    const i = this.getNode(t);
    if (i) {
      const s = this.nodeMetaMap.get(i);
      s && this.nodeMetaMap.set(r, s);
    }
    this.idNodeMap.set(t, r);
  }
  reset() {
    this.idNodeMap = /* @__PURE__ */ new Map(), this.nodeMetaMap = /* @__PURE__ */ new WeakMap();
  }
}
function To() {
  return new rn();
}
function lt({
  element: e,
  maskInputOptions: t,
  tagName: r,
  type: i,
  value: s,
  maskInputFn: l
}) {
  let f = s || "";
  const m = i && ve(i);
  return (t[r.toLowerCase()] || m && t[m]) && (l ? f = l(f, e) : f = "*".repeat(f.length)), f;
}
function ve(e) {
  return e.toLowerCase();
}
const ms = "__rrweb_original__";
function _o(e) {
  const t = e.getContext("2d");
  if (!t) return !0;
  const r = 50;
  for (let i = 0; i < e.width; i += r)
    for (let s = 0; s < e.height; s += r) {
      const l = t.getImageData, f = ms in l ? l[ms] : l;
      if (new Uint32Array(
        // eslint-disable-next-line @typescript-eslint/no-unsafe-argument, @typescript-eslint/no-unsafe-member-access
        f.call(
          t,
          i,
          s,
          Math.min(r, e.width - i),
          Math.min(r, e.height - s)
        ).data.buffer
      ).some((u) => u !== 0)) return !1;
    }
  return !0;
}
function ut(e) {
  const t = e.type;
  return e.hasAttribute("data-rr-is-password") ? "password" : t ? (
    // eslint-disable-next-line @typescript-eslint/no-unnecessary-type-assertion
    ve(t)
  ) : null;
}
function sn(e, t) {
  let r;
  try {
    r = new URL(e, t ?? window.location.href);
  } catch {
    return null;
  }
  const i = /\.([0-9a-z]+)(?:$)/i, s = r.pathname.match(i);
  return s?.[1] ?? null;
}
function Do(e) {
  let t = "";
  return e.indexOf("//") > -1 ? t = e.split("/").slice(0, 3).join("/") : t = e.split("/")[0], t = t.split("?")[0], t;
}
const Uo = /url\((?:(')([^']*)'|(")(.*?)"|([^)]*))\)/gm, $o = /^(?:[a-z+]+:)?\/\//i, Fo = /^www\..*/i, Bo = /^(data:)([^,]*),(.*)/i;
function ct(e, t) {
  return (e || "").replace(
    Uo,
    (r, i, s, l, f, m) => {
      const u = s || f || m, p = i || l || "";
      if (!u)
        return r;
      if ($o.test(u) || Fo.test(u))
        return `url(${p}${u}${p})`;
      if (Bo.test(u))
        return `url(${p}${u}${p})`;
      if (u[0] === "/")
        return `url(${p}${Do(t) + u}${p})`;
      const n = u.split("#")[0], h = u.substring(n.length), a = t.split("#")[0].split("/"), o = n.split("/");
      a.pop();
      for (const d of o)
        d !== "." && (d === ".." ? a.pop() : a.push(d));
      return `url(${p}${a.join("/")}${h}${p})`;
    }
  );
}
const nn = "(?:/\\*[^*]*\\*/)|[\\s;]", zo = new RegExp(`${nn}|\\b(0)px?`, "g"), Wo = new RegExp(nn, "g");
function Xe(e, t = !1) {
  return t ? e.replace(Wo, "") : e.replace(zo, "$1");
}
function jo(e, t, r = !1) {
  const i = Array.from(t.childNodes), s = [];
  let l = 0;
  if (i.length > 1 && e && typeof e == "string") {
    let f = Xe(e, r);
    const m = f.length / e.length;
    for (let u = 1; u < i.length; u++)
      if (i[u].textContent && typeof i[u].textContent == "string") {
        const p = Xe(
          i[u].textContent,
          r
        ), n = 100;
        let h = 3;
        for (; h < p.length && // keep consuming css identifiers (to get a decent chunk more quickly)
        (p[h].match(/[a-zA-Z0-9]/) || // substring needs to be unique to this section
        p.indexOf(p.substring(0, h), 1) !== -1); h++)
          ;
        for (; h < p.length; h++) {
          let a = p.substring(0, h), o = f.split(a), d = -1;
          if (o.length === 2)
            d = o[0].length;
          else if (o.length > 2 && o[0] === "" && i[u - 1].textContent !== "")
            d = f.indexOf(a, 1);
          else if (o.length === 1) {
            if (a = a.substring(
              0,
              a.length - 1
            ), o = f.split(a), o.length <= 1)
              return s.push(e), s;
            h = n + 1;
          } else h === p.length - 1 && (d = f.indexOf(a));
          if (o.length >= 2 && h > n) {
            const c = i[u - 1].textContent;
            if (c && typeof c == "string") {
              const g = Xe(c).length;
              d = f.indexOf(a, g);
            }
            d === -1 && (d = o[0].length);
          }
          if (d !== -1) {
            let c = Math.floor(d / m);
            for (; c > 0 && c < e.length; ) {
              if (l += 1, l > 50 * i.length)
                return s.push(e), s;
              const g = Xe(
                e.substring(0, c),
                r
              );
              if (g.length === d) {
                s.push(e.substring(0, c)), e = e.substring(c), f = f.substring(d);
                break;
              } else g.length < d ? c += Math.max(
                1,
                Math.floor((d - g.length) / m)
              ) : c -= Math.max(
                1,
                Math.floor((g.length - d) * m)
              );
            }
            break;
          }
        }
      }
  }
  return s.push(e), s;
}
function qo(e, t) {
  return jo(e, t).join("/* rr_split */");
}
let Ho = 1;
const Vo = new RegExp("[^a-z0-9-_:]"), ft = -2;
function on() {
  return Ho++;
}
function Go(e) {
  if (e instanceof HTMLFormElement)
    return "form";
  const t = ve(e.tagName);
  return Vo.test(t) ? "div" : t;
}
let Me, gs;
const Jo = /^[^ \t\n\r\u000c]+/, Yo = /^[, \t\n\r\u000c]+/;
function Ko(e, t) {
  if (t.trim() === "")
    return t;
  let r = 0;
  function i(l) {
    let f;
    const m = l.exec(t.substring(r));
    return m ? (f = m[0], r += f.length, f) : "";
  }
  const s = [];
  for (; i(Yo), !(r >= t.length); ) {
    let l = i(Jo);
    if (l.slice(-1) === ",")
      l = Le(e, l.substring(0, l.length - 1)), s.push(l);
    else {
      let f = "";
      l = Le(e, l);
      let m = !1;
      for (; ; ) {
        const u = t.charAt(r);
        if (u === "") {
          s.push((l + f).trim());
          break;
        } else if (m)
          u === ")" && (m = !1);
        else if (u === ",") {
          r += 1, s.push((l + f).trim());
          break;
        } else u === "(" && (m = !0);
        f += u, r += 1;
      }
    }
  }
  return s.join(", ");
}
const ys = /* @__PURE__ */ new WeakMap();
function Le(e, t) {
  return !t || t.trim() === "" ? t : Jr(e, t);
}
function Xo(e) {
  return !!(e.tagName === "svg" || e.ownerSVGElement);
}
function Jr(e, t) {
  let r = ys.get(e);
  if (r || (r = e.createElement("a"), ys.set(e, r)), !t)
    t = "";
  else if (t.startsWith("blob:") || t.startsWith("data:"))
    return t;
  return r.setAttribute("href", t), r.href;
}
function an(e, t, r, i) {
  return i && (r === "src" || r === "href" && !(t === "use" && i[0] === "#") || r === "xlink:href" && i[0] !== "#" || r === "background" && ["table", "td", "th"].includes(t) ? Le(e, i) : r === "srcset" ? Ko(e, i) : r === "style" ? ct(i, Jr(e)) : t === "object" && r === "data" ? Le(e, i) : i);
}
function ln(e, t, r) {
  return ["video", "audio"].includes(e) && ve(t) === "autoplay";
}
function Qo(e, t, r) {
  try {
    if (typeof t == "string") {
      if (e.classList.contains(t))
        return !0;
    } else
      for (let i = e.classList.length; i--; ) {
        const s = e.classList[i];
        if (t.test(s))
          return !0;
      }
    if (r)
      return e.matches(r);
  } catch {
  }
  return !1;
}
function ht(e, t, r) {
  if (!e) return !1;
  if (e.nodeType !== e.ELEMENT_NODE)
    return r ? ht(Q.parentNode(e), t, r) : !1;
  for (let i = e.classList.length; i--; ) {
    const s = e.classList[i];
    if (t.test(s))
      return !0;
  }
  return r ? ht(Q.parentNode(e), t, r) : !1;
}
function un(e, t, r, i) {
  let s;
  if (en(e)) {
    if (s = e, !Q.childNodes(s).length)
      return !1;
  } else {
    if (Q.parentElement(e) === null)
      return !1;
    s = Q.parentElement(e);
  }
  try {
    if (typeof t == "string") {
      if (i) {
        if (s.closest(`.${t}`)) return !0;
      } else if (s.classList.contains(t)) return !0;
    } else if (ht(s, t, i)) return !0;
    if (r) {
      if (i) {
        if (s.closest(r)) return !0;
      } else if (s.matches(r)) return !0;
    }
  } catch {
  }
  return !1;
}
function Zo(e, t, r) {
  const i = e.contentWindow;
  if (!i)
    return;
  let s = !1, l;
  try {
    l = i.document.readyState;
  } catch {
    return;
  }
  if (l !== "complete") {
    const m = setTimeout(() => {
      s || (t(), s = !0);
    }, r);
    e.addEventListener("load", () => {
      clearTimeout(m), s = !0, t();
    });
    return;
  }
  const f = "about:blank";
  if (i.location.href !== f || e.src === f || e.src === "")
    return setTimeout(t, 0), e.addEventListener("load", t);
  e.addEventListener("load", t);
}
function ea(e, t, r) {
  let i = !1, s;
  try {
    s = e.sheet;
  } catch {
    return;
  }
  if (s) return;
  const l = setTimeout(() => {
    i || (t(), i = !0);
  }, r);
  e.addEventListener("load", () => {
    clearTimeout(l), i = !0, t();
  });
}
function ta(e, t) {
  const {
    doc: r,
    mirror: i,
    blockClass: s,
    blockSelector: l,
    needsMask: f,
    inlineStylesheet: m,
    maskInputOptions: u = {},
    maskTextFn: p,
    maskInputFn: n,
    dataURLOptions: h = {},
    inlineImages: a,
    recordCanvas: o,
    keepIframeSrcFn: d,
    newlyAddedElement: c = !1,
    cssCaptured: g = !1
  } = t, v = ra(r, i);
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
      return ia(e, {
        doc: r,
        blockClass: s,
        blockSelector: l,
        inlineStylesheet: m,
        maskInputOptions: u,
        maskInputFn: n,
        dataURLOptions: h,
        inlineImages: a,
        recordCanvas: o,
        keepIframeSrcFn: d,
        newlyAddedElement: c,
        rootId: v
      });
    case e.TEXT_NODE:
      return sa(e, {
        doc: r,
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
function ra(e, t) {
  if (!t.hasNode(e)) return;
  const r = t.getId(e);
  return r === 1 ? void 0 : r;
}
function sa(e, t) {
  const { needsMask: r, maskTextFn: i, rootId: s, cssCaptured: l } = t, f = Q.parentNode(e), m = f && f.tagName;
  let u = "";
  const p = m === "STYLE" ? !0 : void 0, n = m === "SCRIPT" ? !0 : void 0;
  return n ? u = "SCRIPT_PLACEHOLDER" : l || (u = Q.textContent(e), p && u && (u = ct(u, Jr(t.doc)))), !p && !n && u && r && (u = i ? i(u, Q.parentElement(e)) : u.replace(/[\S]/g, "*")), {
    type: K.Text,
    textContent: u || "",
    rootId: s
  };
}
function ia(e, t) {
  const {
    doc: r,
    blockClass: i,
    blockSelector: s,
    inlineStylesheet: l,
    maskInputOptions: f = {},
    maskInputFn: m,
    dataURLOptions: u = {},
    inlineImages: p,
    recordCanvas: n,
    keepIframeSrcFn: h,
    newlyAddedElement: a = !1,
    rootId: o
  } = t, d = Qo(e, i, s), c = Go(e);
  let g = {};
  const v = e.attributes.length;
  for (let S = 0; S < v; S++) {
    const R = e.attributes[S];
    ln(c, R.name, R.value) || (g[R.name] = an(
      r,
      c,
      ve(R.name),
      R.value
    ));
  }
  if (c === "link" && l) {
    const S = Array.from(r.styleSheets).find((y) => y.href === e.href);
    let R = null;
    S && (R = $r(S)), R && (delete g.rel, delete g.href, g._cssText = R);
  }
  if (c === "style" && e.sheet) {
    let S = $r(
      e.sheet
    );
    S && (e.childNodes.length > 1 && (S = qo(S, e)), g._cssText = S);
  }
  if (["input", "textarea", "select"].includes(c)) {
    const S = e.value, R = e.checked;
    g.type !== "radio" && g.type !== "checkbox" && g.type !== "submit" && g.type !== "button" && S ? g.value = lt({
      element: e,
      type: ut(e),
      tagName: c,
      value: S,
      maskInputOptions: f,
      maskInputFn: m
    }) : R && (g.checked = R);
  }
  if (c === "option" && (e.selected && !f.select ? g.selected = !0 : delete g.selected), c === "dialog" && e.open && (g.rr_open_mode = e.matches("dialog:modal") ? "modal" : "non-modal"), c === "canvas" && n) {
    if (e.__context === "2d")
      _o(e) || (g.rr_dataURL = e.toDataURL(
        u.type,
        u.quality
      ));
    else if (!("__context" in e)) {
      const S = e.toDataURL(
        u.type,
        u.quality
      ), R = r.createElement("canvas");
      R.width = e.width, R.height = e.height;
      const y = R.toDataURL(
        u.type,
        u.quality
      );
      S !== y && (g.rr_dataURL = S);
    }
  }
  if (c === "img" && p) {
    Me || (Me = r.createElement("canvas"), gs = Me.getContext("2d"));
    const S = e, R = S.currentSrc || S.getAttribute("src") || "<unknown-src>", y = S.crossOrigin, w = () => {
      S.removeEventListener("load", w);
      try {
        Me.width = S.naturalWidth, Me.height = S.naturalHeight, gs.drawImage(S, 0, 0), g.rr_dataURL = Me.toDataURL(
          u.type,
          u.quality
        );
      } catch (C) {
        if (S.crossOrigin !== "anonymous") {
          S.crossOrigin = "anonymous", S.complete && S.naturalWidth !== 0 ? w() : S.addEventListener("load", w);
          return;
        } else
          console.warn(
            `Cannot inline img src=${R}! Error: ${C}`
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
  if (a || (e.scrollLeft && (g.rr_scrollLeft = e.scrollLeft), e.scrollTop && (g.rr_scrollTop = e.scrollTop)), d) {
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
    type: K.Element,
    tagName: c,
    attributes: g,
    childNodes: [],
    isSVG: Xo(e) || void 0,
    needBlock: d,
    rootId: o,
    isCustom: b
  };
}
function W(e) {
  return e == null ? "" : e.toLowerCase();
}
function cn(e) {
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
function na(e, t) {
  if (t.comment && e.type === K.Comment)
    return !0;
  if (e.type === K.Element) {
    if (t.script && // script tag
    (e.tagName === "script" || // (module)preload link
    e.tagName === "link" && (e.attributes.rel === "preload" && e.attributes.as === "script" || e.attributes.rel === "modulepreload") || // prefetch link
    e.tagName === "link" && e.attributes.rel === "prefetch" && typeof e.attributes.href == "string" && sn(e.attributes.href) === "js"))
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
function Pe(e, t) {
  const {
    doc: r,
    mirror: i,
    blockClass: s,
    blockSelector: l,
    maskTextClass: f,
    maskTextSelector: m,
    skipChild: u = !1,
    inlineStylesheet: p = !0,
    maskInputOptions: n = {},
    maskTextFn: h,
    maskInputFn: a,
    slimDOMOptions: o,
    dataURLOptions: d = {},
    inlineImages: c = !1,
    recordCanvas: g = !1,
    onSerialize: v,
    onIframeLoad: b,
    iframeLoadTimeout: S = 5e3,
    onStylesheetLoad: R,
    stylesheetLoadTimeout: y = 5e3,
    keepIframeSrcFn: w = () => !1,
    newlyAddedElement: C = !1,
    cssCaptured: O = !1
  } = t;
  let { needsMask: I } = t, { preserveWhiteSpace: E = !0 } = t;
  I || (I = un(
    e,
    f,
    m,
    I === void 0
  ));
  const k = ta(e, {
    doc: r,
    mirror: i,
    blockClass: s,
    blockSelector: l,
    needsMask: I,
    inlineStylesheet: p,
    maskInputOptions: n,
    maskTextFn: h,
    maskInputFn: a,
    dataURLOptions: d,
    inlineImages: c,
    recordCanvas: g,
    keepIframeSrcFn: w,
    newlyAddedElement: C,
    cssCaptured: O
  });
  if (!k)
    return console.warn(e, "not serialized"), null;
  let N;
  i.hasNode(e) ? N = i.getId(e) : na(k, o) || !E && k.type === K.Text && !k.textContent.replace(/^\s+|\s+$/gm, "").length ? N = ft : N = on();
  const x = Object.assign(k, { id: N });
  if (i.add(e, x), N === ft)
    return null;
  v && v(e);
  let ue = !u;
  if (x.type === K.Element) {
    ue = ue && !x.needBlock, delete x.needBlock;
    const $ = Q.shadowRoot(e);
    $ && Fe($) && (x.isShadowHost = !0);
  }
  if ((x.type === K.Document || x.type === K.Element) && ue) {
    o.headWhitespace && x.type === K.Element && x.tagName === "head" && (E = !1);
    const $ = {
      doc: r,
      mirror: i,
      blockClass: s,
      blockSelector: l,
      needsMask: I,
      maskTextClass: f,
      maskTextSelector: m,
      skipChild: u,
      inlineStylesheet: p,
      maskInputOptions: n,
      maskTextFn: h,
      maskInputFn: a,
      slimDOMOptions: o,
      dataURLOptions: d,
      inlineImages: c,
      recordCanvas: g,
      preserveWhiteSpace: E,
      onSerialize: v,
      onIframeLoad: b,
      iframeLoadTimeout: S,
      onStylesheetLoad: R,
      stylesheetLoadTimeout: y,
      keepIframeSrcFn: w,
      cssCaptured: !1
    };
    if (!(x.type === K.Element && x.tagName === "textarea" && x.attributes.value !== void 0)) {
      x.type === K.Element && x.attributes._cssText !== void 0 && typeof x.attributes._cssText == "string" && ($.cssCaptured = !0);
      for (const G of Array.from(Q.childNodes(e))) {
        const X = Pe(G, $);
        X && x.childNodes.push(X);
      }
    }
    let U = null;
    if (en(e) && (U = Q.shadowRoot(e)))
      for (const G of Array.from(Q.childNodes(U))) {
        const X = Pe(G, $);
        X && (Fe(U) && (X.isShadow = !0), x.childNodes.push(X));
      }
  }
  const se = Q.parentNode(e);
  return se && $e(se) && Fe(se) && (x.isShadow = !0), x.type === K.Element && x.tagName === "iframe" && Zo(
    e,
    () => {
      const $ = e.contentDocument;
      if ($ && b) {
        const U = Pe($, {
          doc: $,
          mirror: i,
          blockClass: s,
          blockSelector: l,
          needsMask: I,
          maskTextClass: f,
          maskTextSelector: m,
          skipChild: !1,
          inlineStylesheet: p,
          maskInputOptions: n,
          maskTextFn: h,
          maskInputFn: a,
          slimDOMOptions: o,
          dataURLOptions: d,
          inlineImages: c,
          recordCanvas: g,
          preserveWhiteSpace: E,
          onSerialize: v,
          onIframeLoad: b,
          iframeLoadTimeout: S,
          onStylesheetLoad: R,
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
  ), x.type === K.Element && x.tagName === "link" && typeof x.attributes.rel == "string" && (x.attributes.rel === "stylesheet" || x.attributes.rel === "preload" && typeof x.attributes.href == "string" && sn(x.attributes.href) === "css") && ea(
    e,
    () => {
      if (R) {
        const $ = Pe(e, {
          doc: r,
          mirror: i,
          blockClass: s,
          blockSelector: l,
          needsMask: I,
          maskTextClass: f,
          maskTextSelector: m,
          skipChild: !1,
          inlineStylesheet: p,
          maskInputOptions: n,
          maskTextFn: h,
          maskInputFn: a,
          slimDOMOptions: o,
          dataURLOptions: d,
          inlineImages: c,
          recordCanvas: g,
          preserveWhiteSpace: E,
          onSerialize: v,
          onIframeLoad: b,
          iframeLoadTimeout: S,
          onStylesheetLoad: R,
          stylesheetLoadTimeout: y,
          keepIframeSrcFn: w
        });
        $ && R(
          e,
          $
        );
      }
    },
    y
  ), x;
}
function oa(e, t) {
  const {
    mirror: r = new rn(),
    blockClass: i = "rr-block",
    blockSelector: s = null,
    maskTextClass: l = "rr-mask",
    maskTextSelector: f = null,
    inlineStylesheet: m = !0,
    inlineImages: u = !1,
    recordCanvas: p = !1,
    maskAllInputs: n = !1,
    maskTextFn: h,
    maskInputFn: a,
    slimDOM: o = !1,
    dataURLOptions: d,
    preserveWhiteSpace: c,
    onSerialize: g,
    onIframeLoad: v,
    iframeLoadTimeout: b,
    onStylesheetLoad: S,
    stylesheetLoadTimeout: R,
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
  } : n, C = cn(o);
  return Pe(e, {
    doc: e,
    mirror: r,
    blockClass: i,
    blockSelector: s,
    maskTextClass: l,
    maskTextSelector: f,
    skipChild: !1,
    inlineStylesheet: m,
    maskInputOptions: w,
    maskTextFn: h,
    maskInputFn: a,
    slimDOMOptions: C,
    dataURLOptions: d,
    inlineImages: u,
    recordCanvas: p,
    preserveWhiteSpace: c,
    onSerialize: g,
    onIframeLoad: v,
    iframeLoadTimeout: b,
    onStylesheetLoad: S,
    stylesheetLoadTimeout: R,
    keepIframeSrcFn: y,
    newlyAddedElement: !1
  });
}
function aa(e) {
  return e && e.__esModule && Object.prototype.hasOwnProperty.call(e, "default") ? e.default : e;
}
function la(e) {
  if (e.__esModule) return e;
  var t = e.default;
  if (typeof t == "function") {
    var r = function i() {
      return this instanceof i ? Reflect.construct(t, arguments, this.constructor) : t.apply(this, arguments);
    };
    r.prototype = t.prototype;
  } else r = {};
  return Object.defineProperty(r, "__esModule", { value: !0 }), Object.keys(e).forEach(function(i) {
    var s = Object.getOwnPropertyDescriptor(e, i);
    Object.defineProperty(r, i, s.get ? s : {
      enumerable: !0,
      get: function() {
        return e[i];
      }
    });
  }), r;
}
var Qe = { exports: {} }, ws;
function ua() {
  if (ws) return Qe.exports;
  ws = 1;
  var e = String, t = function() {
    return { isColorSupported: !1, reset: e, bold: e, dim: e, italic: e, underline: e, inverse: e, hidden: e, strikethrough: e, black: e, red: e, green: e, yellow: e, blue: e, magenta: e, cyan: e, white: e, gray: e, bgBlack: e, bgRed: e, bgGreen: e, bgYellow: e, bgBlue: e, bgMagenta: e, bgCyan: e, bgWhite: e };
  };
  return Qe.exports = t(), Qe.exports.createColors = t, Qe.exports;
}
const ca = {}, fa = /* @__PURE__ */ Object.freeze(/* @__PURE__ */ Object.defineProperty({
  __proto__: null,
  default: ca
}, Symbol.toStringTag, { value: "Module" })), he = /* @__PURE__ */ la(fa);
var Nt, bs;
function Yr() {
  if (bs) return Nt;
  bs = 1;
  let e = /* @__PURE__ */ ua(), t = he;
  class r extends Error {
    constructor(s, l, f, m, u, p) {
      super(s), this.name = "CssSyntaxError", this.reason = s, u && (this.file = u), m && (this.source = m), p && (this.plugin = p), typeof l < "u" && typeof f < "u" && (typeof l == "number" ? (this.line = l, this.column = f) : (this.line = l.line, this.column = l.column, this.endLine = f.line, this.endColumn = f.column)), this.setMessage(), Error.captureStackTrace && Error.captureStackTrace(this, r);
    }
    setMessage() {
      this.message = this.plugin ? this.plugin + ": " : "", this.message += this.file ? this.file : "<css input>", typeof this.line < "u" && (this.message += ":" + this.line + ":" + this.column), this.message += ": " + this.reason;
    }
    showSourceCode(s) {
      if (!this.source) return "";
      let l = this.source;
      s == null && (s = e.isColorSupported), t && s && (l = t(l));
      let f = l.split(/\r?\n/), m = Math.max(this.line - 3, 0), u = Math.min(this.line + 2, f.length), p = String(u).length, n, h;
      if (s) {
        let { bold: a, gray: o, red: d } = e.createColors(!0);
        n = (c) => a(d(c)), h = (c) => o(c);
      } else
        n = h = (a) => a;
      return f.slice(m, u).map((a, o) => {
        let d = m + 1 + o, c = " " + (" " + d).slice(-p) + " | ";
        if (d === this.line) {
          let g = h(c.replace(/\d/g, " ")) + a.slice(0, this.column - 1).replace(/[^\t]/g, " ");
          return n(">") + h(c) + a + `
 ` + g + n("^");
        }
        return " " + h(c) + a;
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
  return Nt = r, r.default = r, Nt;
}
var Ze = {}, Ss;
function Kr() {
  return Ss || (Ss = 1, Ze.isClean = Symbol("isClean"), Ze.my = Symbol("my")), Ze;
}
var kt, vs;
function fn() {
  if (vs) return kt;
  vs = 1;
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
  class r {
    constructor(s) {
      this.builder = s;
    }
    atrule(s, l) {
      let f = "@" + s.name, m = s.params ? this.rawValue(s, "params") : "";
      if (typeof s.raws.afterName < "u" ? f += s.raws.afterName : m && (f += " "), s.nodes)
        this.block(s, f + m);
      else {
        let u = (s.raws.between || "") + (l ? ";" : "");
        this.builder(f + m + u, s);
      }
    }
    beforeAfter(s, l) {
      let f;
      s.type === "decl" ? f = this.raw(s, null, "beforeDecl") : s.type === "comment" ? f = this.raw(s, null, "beforeComment") : l === "before" ? f = this.raw(s, null, "beforeRule") : f = this.raw(s, null, "beforeClose");
      let m = s.parent, u = 0;
      for (; m && m.type !== "root"; )
        u += 1, m = m.parent;
      if (f.includes(`
`)) {
        let p = this.raw(s, null, "indent");
        if (p.length)
          for (let n = 0; n < u; n++) f += p;
      }
      return f;
    }
    block(s, l) {
      let f = this.raw(s, "between", "beforeOpen");
      this.builder(l + f + "{", s, "start");
      let m;
      s.nodes && s.nodes.length ? (this.body(s), m = this.raw(s, "after")) : m = this.raw(s, "after", "emptyBody"), m && this.builder(m), this.builder("}", s, "end");
    }
    body(s) {
      let l = s.nodes.length - 1;
      for (; l > 0 && s.nodes[l].type === "comment"; )
        l -= 1;
      let f = this.raw(s, "semicolon");
      for (let m = 0; m < s.nodes.length; m++) {
        let u = s.nodes[m], p = this.raw(u, "before");
        p && this.builder(p), this.stringify(u, l !== m || f);
      }
    }
    comment(s) {
      let l = this.raw(s, "left", "commentLeft"), f = this.raw(s, "right", "commentRight");
      this.builder("/*" + l + s.text + f + "*/", s);
    }
    decl(s, l) {
      let f = this.raw(s, "between", "colon"), m = s.prop + f + this.rawValue(s, "value");
      s.important && (m += s.raws.important || " !important"), l && (m += ";"), this.builder(m, s);
    }
    document(s) {
      this.body(s);
    }
    raw(s, l, f) {
      let m;
      if (f || (f = l), l && (m = s.raws[l], typeof m < "u"))
        return m;
      let u = s.parent;
      if (f === "before" && (!u || u.type === "root" && u.first === s || u && u.type === "document"))
        return "";
      if (!u) return e[f];
      let p = s.root();
      if (p.rawCache || (p.rawCache = {}), typeof p.rawCache[f] < "u")
        return p.rawCache[f];
      if (f === "before" || f === "after")
        return this.beforeAfter(s, f);
      {
        let n = "raw" + t(f);
        this[n] ? m = this[n](p, s) : p.walk((h) => {
          if (m = h.raws[l], typeof m < "u") return !1;
        });
      }
      return typeof m > "u" && (m = e[f]), p.rawCache[f] = m, m;
    }
    rawBeforeClose(s) {
      let l;
      return s.walk((f) => {
        if (f.nodes && f.nodes.length > 0 && typeof f.raws.after < "u")
          return l = f.raws.after, l.includes(`
`) && (l = l.replace(/[^\n]+$/, "")), !1;
      }), l && (l = l.replace(/\S/g, "")), l;
    }
    rawBeforeComment(s, l) {
      let f;
      return s.walkComments((m) => {
        if (typeof m.raws.before < "u")
          return f = m.raws.before, f.includes(`
`) && (f = f.replace(/[^\n]+$/, "")), !1;
      }), typeof f > "u" ? f = this.raw(l, null, "beforeDecl") : f && (f = f.replace(/\S/g, "")), f;
    }
    rawBeforeDecl(s, l) {
      let f;
      return s.walkDecls((m) => {
        if (typeof m.raws.before < "u")
          return f = m.raws.before, f.includes(`
`) && (f = f.replace(/[^\n]+$/, "")), !1;
      }), typeof f > "u" ? f = this.raw(l, null, "beforeRule") : f && (f = f.replace(/\S/g, "")), f;
    }
    rawBeforeOpen(s) {
      let l;
      return s.walk((f) => {
        if (f.type !== "decl" && (l = f.raws.between, typeof l < "u"))
          return !1;
      }), l;
    }
    rawBeforeRule(s) {
      let l;
      return s.walk((f) => {
        if (f.nodes && (f.parent !== s || s.first !== f) && typeof f.raws.before < "u")
          return l = f.raws.before, l.includes(`
`) && (l = l.replace(/[^\n]+$/, "")), !1;
      }), l && (l = l.replace(/\S/g, "")), l;
    }
    rawColon(s) {
      let l;
      return s.walkDecls((f) => {
        if (typeof f.raws.between < "u")
          return l = f.raws.between.replace(/[^\s:]/g, ""), !1;
      }), l;
    }
    rawEmptyBody(s) {
      let l;
      return s.walk((f) => {
        if (f.nodes && f.nodes.length === 0 && (l = f.raws.after, typeof l < "u"))
          return !1;
      }), l;
    }
    rawIndent(s) {
      if (s.raws.indent) return s.raws.indent;
      let l;
      return s.walk((f) => {
        let m = f.parent;
        if (m && m !== s && m.parent && m.parent === s && typeof f.raws.before < "u") {
          let u = f.raws.before.split(`
`);
          return l = u[u.length - 1], l = l.replace(/\S/g, ""), !1;
        }
      }), l;
    }
    rawSemicolon(s) {
      let l;
      return s.walk((f) => {
        if (f.nodes && f.nodes.length && f.last.type === "decl" && (l = f.raws.semicolon, typeof l < "u"))
          return !1;
      }), l;
    }
    rawValue(s, l) {
      let f = s[l], m = s.raws[l];
      return m && m.value === f ? m.raw : f;
    }
    root(s) {
      this.body(s), s.raws.after && this.builder(s.raws.after);
    }
    rule(s) {
      this.block(s, this.rawValue(s, "selector")), s.raws.ownSemicolon && this.builder(s.raws.ownSemicolon, s, "end");
    }
    stringify(s, l) {
      if (!this[s.type])
        throw new Error(
          "Unknown AST node type " + s.type + ". Maybe you need to change PostCSS stringifier."
        );
      this[s.type](s, l);
    }
  }
  return kt = r, r.default = r, kt;
}
var Lt, Cs;
function mt() {
  if (Cs) return Lt;
  Cs = 1;
  let e = fn();
  function t(r, i) {
    new e(i).stringify(r);
  }
  return Lt = t, t.default = t, Lt;
}
var Pt, Rs;
function gt() {
  if (Rs) return Pt;
  Rs = 1;
  let { isClean: e, my: t } = Kr(), r = Yr(), i = fn(), s = mt();
  function l(m, u) {
    let p = new m.constructor();
    for (let n in m) {
      if (!Object.prototype.hasOwnProperty.call(m, n) || n === "proxyCache") continue;
      let h = m[n], a = typeof h;
      n === "parent" && a === "object" ? u && (p[n] = u) : n === "source" ? p[n] = h : Array.isArray(h) ? p[n] = h.map((o) => l(o, p)) : (a === "object" && h !== null && (h = l(h)), p[n] = h);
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
      let p = l(this);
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
      return new r(u);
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
      let n = p || this.toString(), h = this.source.start.column, a = this.source.start.line;
      for (let o = 0; o < u; o++)
        n[o] === `
` ? (h = 1, a += 1) : h += 1;
      return { column: h, line: a };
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
        let h = this.toString(), a = h.indexOf(u.word);
        a !== -1 && (p = this.positionInside(a, h), n = this.positionInside(a + u.word.length, h));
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
      let a = 0;
      for (let o in this) {
        if (!Object.prototype.hasOwnProperty.call(this, o) || o === "parent" || o === "proxyCache") continue;
        let d = this[o];
        if (Array.isArray(d))
          n[o] = d.map((c) => typeof c == "object" && c.toJSON ? c.toJSON(null, p) : c);
        else if (typeof d == "object" && d.toJSON)
          n[o] = d.toJSON(null, p);
        else if (o === "source") {
          let c = p.get(d.input);
          c == null && (c = a, p.set(d.input, a), a++), n[o] = {
            end: d.end,
            inputId: c,
            start: d.start
          };
        } else
          n[o] = d;
      }
      return h && (n.inputs = [...p.keys()].map((o) => o.toJSON())), n;
    }
    toProxy() {
      return this.proxyCache || (this.proxyCache = new Proxy(this, this.getProxyProcessor())), this.proxyCache;
    }
    toString(u = s) {
      u.stringify && (u = u.stringify);
      let p = "";
      return u(this, (n) => {
        p += n;
      }), p;
    }
    warn(u, p, n) {
      let h = { node: this };
      for (let a in n) h[a] = n[a];
      return u.warn(p, h);
    }
    get proxyOf() {
      return this;
    }
  }
  return Pt = f, f.default = f, Pt;
}
var Tt, xs;
function yt() {
  if (xs) return Tt;
  xs = 1;
  let e = gt();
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
var _t, Os;
function ha() {
  if (Os) return _t;
  Os = 1;
  let e = "useandom-26T198340PX75pxJACKVERYMINDBUSHWOLF_GQZbfghjklqvwyzrict";
  return _t = { nanoid: (i = 21) => {
    let s = "", l = i;
    for (; l--; )
      s += e[Math.random() * 64 | 0];
    return s;
  }, customAlphabet: (i, s = 21) => (l = s) => {
    let f = "", m = l;
    for (; m--; )
      f += i[Math.random() * i.length | 0];
    return f;
  } }, _t;
}
var Dt, Es;
function hn() {
  if (Es) return Dt;
  Es = 1;
  let { SourceMapConsumer: e, SourceMapGenerator: t } = he, { existsSync: r, readFileSync: i } = he, { dirname: s, join: l } = he;
  function f(u) {
    return Buffer ? Buffer.from(u, "base64").toString() : window.atob(u);
  }
  class m {
    constructor(p, n) {
      if (n.map === !1) return;
      this.loadAnnotation(p), this.inline = this.startWith(this.annotation, "data:");
      let h = n.map ? n.map.prev : void 0, a = this.loadMap(n.from, h);
      !this.mapFile && n.from && (this.mapFile = n.from), this.mapFile && (this.root = s(this.mapFile)), a && (this.text = a);
    }
    consumer() {
      return this.consumerCache || (this.consumerCache = new e(this.text)), this.consumerCache;
    }
    decodeInline(p) {
      let n = /^data:application\/json;charset=utf-?8;base64,/, h = /^data:application\/json;base64,/, a = /^data:application\/json;charset=utf-?8,/, o = /^data:application\/json,/;
      if (a.test(p) || o.test(p))
        return decodeURIComponent(p.substr(RegExp.lastMatch.length));
      if (n.test(p) || h.test(p))
        return f(p.substr(RegExp.lastMatch.length));
      let d = p.match(/data:application\/json;([^,]+),/)[1];
      throw new Error("Unsupported source map encoding " + d);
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
      let h = p.lastIndexOf(n.pop()), a = p.indexOf("*/", h);
      h > -1 && a > -1 && (this.annotation = this.getAnnotationURL(p.substring(h, a)));
    }
    loadFile(p) {
      if (this.root = s(p), r(p))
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
            let a = this.loadFile(h);
            if (!a)
              throw new Error(
                "Unable to load previous source map: " + h.toString()
              );
            return a;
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
          return p && (h = l(s(p), h)), this.loadFile(h);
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
  return Dt = m, m.default = m, Dt;
}
var Ut, Ms;
function wt() {
  if (Ms) return Ut;
  Ms = 1;
  let { SourceMapConsumer: e, SourceMapGenerator: t } = he, { fileURLToPath: r, pathToFileURL: i } = he, { isAbsolute: s, resolve: l } = he, { nanoid: f } = /* @__PURE__ */ ha(), m = he, u = Yr(), p = hn(), n = Symbol("fromOffsetCache"), h = !!(e && t), a = !!(l && s);
  class o {
    constructor(c, g = {}) {
      if (c === null || typeof c > "u" || typeof c == "object" && !c.toString)
        throw new Error(`PostCSS received ${c} instead of CSS string`);
      if (this.css = c.toString(), this.css[0] === "\uFEFF" || this.css[0] === "￾" ? (this.hasBOM = !0, this.css = this.css.slice(1)) : this.hasBOM = !1, g.from && (!a || /^\w+:\/\//.test(g.from) || s(g.from) ? this.file = g.from : this.file = l(g.from)), a && h) {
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
      let S, R, y;
      if (g && typeof g == "object") {
        let C = g, O = v;
        if (typeof C.offset == "number") {
          let I = this.fromOffset(C.offset);
          g = I.line, v = I.col;
        } else
          g = C.line, v = C.column;
        if (typeof O.offset == "number") {
          let I = this.fromOffset(O.offset);
          R = I.line, y = I.col;
        } else
          R = O.line, y = O.column;
      } else if (!v) {
        let C = this.fromOffset(g);
        g = C.line, v = C.col;
      }
      let w = this.origin(g, v, R, y);
      return w ? S = new u(
        c,
        w.endLine === void 0 ? w.line : { column: w.column, line: w.line },
        w.endLine === void 0 ? w.column : { column: w.endColumn, line: w.endLine },
        w.source,
        w.file,
        b.plugin
      ) : S = new u(
        c,
        R === void 0 ? g : { column: v, line: g },
        R === void 0 ? v : { column: y, line: R },
        this.css,
        this.file,
        b.plugin
      ), S.input = { column: v, endColumn: y, endLine: R, line: g, source: this.css }, this.file && (i && (S.input.url = i(this.file).toString()), S.input.file = this.file), S;
    }
    fromOffset(c) {
      let g, v;
      if (this[n])
        v = this[n];
      else {
        let S = this.css.split(`
`);
        v = new Array(S.length);
        let R = 0;
        for (let y = 0, w = S.length; y < w; y++)
          v[y] = R, R += S[y].length + 1;
        this[n] = v;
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
      return /^\w+:\/\//.test(c) ? c : l(this.map.consumer().sourceRoot || this.map.root || ".", c);
    }
    origin(c, g, v, b) {
      if (!this.map) return !1;
      let S = this.map.consumer(), R = S.originalPositionFor({ column: g, line: c });
      if (!R.source) return !1;
      let y;
      typeof v == "number" && (y = S.originalPositionFor({ column: b, line: v }));
      let w;
      s(R.source) ? w = i(R.source) : w = new URL(
        R.source,
        this.map.consumer().sourceRoot || i(this.map.mapFile)
      );
      let C = {
        column: R.column,
        endColumn: y && y.column,
        endLine: y && y.line,
        line: R.line,
        url: w.toString()
      };
      if (w.protocol === "file:")
        if (r)
          C.file = r(w);
        else
          throw new Error("file: protocol is not available in this PostCSS build");
      let O = S.sourceContentFor(R.source);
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
  return Ut = o, o.default = o, m && m.registerInput && m.registerInput(o), Ut;
}
var $t, Is;
function pn() {
  if (Is) return $t;
  Is = 1;
  let { SourceMapConsumer: e, SourceMapGenerator: t } = he, { dirname: r, relative: i, resolve: s, sep: l } = he, { pathToFileURL: f } = he, m = wt(), u = !!(e && t), p = !!(r && s && i && l);
  class n {
    constructor(a, o, d, c) {
      this.stringify = a, this.mapOpts = d.map || {}, this.root = o, this.opts = d, this.css = c, this.originalCSS = c, this.usesFileUrls = !this.mapOpts.from && this.mapOpts.absolute, this.memoizedFileURLs = /* @__PURE__ */ new Map(), this.memoizedPaths = /* @__PURE__ */ new Map(), this.memoizedURLs = /* @__PURE__ */ new Map();
    }
    addAnnotation() {
      let a;
      this.isInline() ? a = "data:application/json;base64," + this.toBase64(this.map.toString()) : typeof this.mapOpts.annotation == "string" ? a = this.mapOpts.annotation : typeof this.mapOpts.annotation == "function" ? a = this.mapOpts.annotation(this.opts.to, this.root) : a = this.outputFile() + ".map";
      let o = `
`;
      this.css.includes(`\r
`) && (o = `\r
`), this.css += o + "/*# sourceMappingURL=" + a + " */";
    }
    applyPrevMaps() {
      for (let a of this.previous()) {
        let o = this.toUrl(this.path(a.file)), d = a.root || r(a.file), c;
        this.mapOpts.sourcesContent === !1 ? (c = new e(a.text), c.sourcesContent && (c.sourcesContent = null)) : c = a.consumer(), this.map.applySourceMap(c, o, this.toUrl(this.path(d)));
      }
    }
    clearAnnotation() {
      if (this.mapOpts.annotation !== !1)
        if (this.root) {
          let a;
          for (let o = this.root.nodes.length - 1; o >= 0; o--)
            a = this.root.nodes[o], a.type === "comment" && a.text.indexOf("# sourceMappingURL=") === 0 && this.root.removeChild(o);
        } else this.css && (this.css = this.css.replace(/\n*?\/\*#[\S\s]*?\*\/$/gm, ""));
    }
    generate() {
      if (this.clearAnnotation(), p && u && this.isMap())
        return this.generateMap();
      {
        let a = "";
        return this.stringify(this.root, (o) => {
          a += o;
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
      let a = 1, o = 1, d = "<no source>", c = {
        generated: { column: 0, line: 0 },
        original: { column: 0, line: 0 },
        source: ""
      }, g, v;
      this.stringify(this.root, (b, S, R) => {
        if (this.css += b, S && R !== "end" && (c.generated.line = a, c.generated.column = o - 1, S.source && S.source.start ? (c.source = this.sourcePath(S), c.original.line = S.source.start.line, c.original.column = S.source.start.column - 1, this.map.addMapping(c)) : (c.source = d, c.original.line = 1, c.original.column = 0, this.map.addMapping(c))), g = b.match(/\n/g), g ? (a += g.length, v = b.lastIndexOf(`
`), o = b.length - v) : o += b.length, S && R !== "start") {
          let y = S.parent || { raws: {} };
          (!(S.type === "decl" || S.type === "atrule" && !S.nodes) || S !== y.last || y.raws.semicolon) && (S.source && S.source.end ? (c.source = this.sourcePath(S), c.original.line = S.source.end.line, c.original.column = S.source.end.column - 1, c.generated.line = a, c.generated.column = o - 2, this.map.addMapping(c)) : (c.source = d, c.original.line = 1, c.original.column = 0, c.generated.line = a, c.generated.column = o - 1, this.map.addMapping(c)));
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
      return typeof a < "u" && a !== !0 ? !1 : this.previous().length ? this.previous().some((o) => o.inline) : !0;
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
      let o = this.memoizedPaths.get(a);
      if (o) return o;
      let d = this.opts.to ? r(this.opts.to) : ".";
      typeof this.mapOpts.annotation == "string" && (d = r(s(d, this.mapOpts.annotation)));
      let c = i(d, a);
      return this.memoizedPaths.set(a, c), c;
    }
    previous() {
      if (!this.previousMaps)
        if (this.previousMaps = [], this.root)
          this.root.walk((a) => {
            if (a.source && a.source.input.map) {
              let o = a.source.input.map;
              this.previousMaps.includes(o) || this.previousMaps.push(o);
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
        this.root.walk((o) => {
          if (o.source) {
            let d = o.source.input.from;
            if (d && !a[d]) {
              a[d] = !0;
              let c = this.usesFileUrls ? this.toFileUrl(d) : this.toUrl(this.path(d));
              this.map.setSourceContent(c, o.source.input.css);
            }
          }
        });
      else if (this.css) {
        let o = this.opts.from ? this.toUrl(this.path(this.opts.from)) : "<no source>";
        this.map.setSourceContent(o, this.css);
      }
    }
    sourcePath(a) {
      return this.mapOpts.from ? this.toUrl(this.mapOpts.from) : this.usesFileUrls ? this.toFileUrl(a.source.input.from) : this.toUrl(this.path(a.source.input.from));
    }
    toBase64(a) {
      return Buffer ? Buffer.from(a).toString("base64") : window.btoa(unescape(encodeURIComponent(a)));
    }
    toFileUrl(a) {
      let o = this.memoizedFileURLs.get(a);
      if (o) return o;
      if (f) {
        let d = f(a).toString();
        return this.memoizedFileURLs.set(a, d), d;
      } else
        throw new Error(
          "`map.absolute` option is not available in this PostCSS build"
        );
    }
    toUrl(a) {
      let o = this.memoizedURLs.get(a);
      if (o) return o;
      l === "\\" && (a = a.replace(/\\/g, "/"));
      let d = encodeURI(a).replace(/[#?]/g, encodeURIComponent);
      return this.memoizedURLs.set(a, d), d;
    }
  }
  return $t = n, $t;
}
var Ft, As;
function bt() {
  if (As) return Ft;
  As = 1;
  let e = gt();
  class t extends e {
    constructor(i) {
      super(i), this.type = "comment";
    }
  }
  return Ft = t, t.default = t, Ft;
}
var Bt, Ns;
function xe() {
  if (Ns) return Bt;
  Ns = 1;
  let { isClean: e, my: t } = Kr(), r = yt(), i = bt(), s = gt(), l, f, m, u;
  function p(a) {
    return a.map((o) => (o.nodes && (o.nodes = p(o.nodes)), delete o.source, o));
  }
  function n(a) {
    if (a[e] = !1, a.proxyOf.nodes)
      for (let o of a.proxyOf.nodes)
        n(o);
  }
  class h extends s {
    append(...o) {
      for (let d of o) {
        let c = this.normalize(d, this.last);
        for (let g of c) this.proxyOf.nodes.push(g);
      }
      return this.markDirty(), this;
    }
    cleanRaws(o) {
      if (super.cleanRaws(o), this.nodes)
        for (let d of this.nodes) d.cleanRaws(o);
    }
    each(o) {
      if (!this.proxyOf.nodes) return;
      let d = this.getIterator(), c, g;
      for (; this.indexes[d] < this.proxyOf.nodes.length && (c = this.indexes[d], g = o(this.proxyOf.nodes[c], c), g !== !1); )
        this.indexes[d] += 1;
      return delete this.indexes[d], g;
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
        get(o, d) {
          return d === "proxyOf" ? o : o[d] ? d === "each" || typeof d == "string" && d.startsWith("walk") ? (...c) => o[d](
            ...c.map((g) => typeof g == "function" ? (v, b) => g(v.toProxy(), b) : g)
          ) : d === "every" || d === "some" ? (c) => o[d](
            (g, ...v) => c(g.toProxy(), ...v)
          ) : d === "root" ? () => o.root().toProxy() : d === "nodes" ? o.nodes.map((c) => c.toProxy()) : d === "first" || d === "last" ? o[d].toProxy() : o[d] : o[d];
        },
        set(o, d, c) {
          return o[d] === c || (o[d] = c, (d === "name" || d === "params" || d === "selector") && o.markDirty()), !0;
        }
      };
    }
    index(o) {
      return typeof o == "number" ? o : (o.proxyOf && (o = o.proxyOf), this.proxyOf.nodes.indexOf(o));
    }
    insertAfter(o, d) {
      let c = this.index(o), g = this.normalize(d, this.proxyOf.nodes[c]).reverse();
      c = this.index(o);
      for (let b of g) this.proxyOf.nodes.splice(c + 1, 0, b);
      let v;
      for (let b in this.indexes)
        v = this.indexes[b], c < v && (this.indexes[b] = v + g.length);
      return this.markDirty(), this;
    }
    insertBefore(o, d) {
      let c = this.index(o), g = c === 0 ? "prepend" : !1, v = this.normalize(d, this.proxyOf.nodes[c], g).reverse();
      c = this.index(o);
      for (let S of v) this.proxyOf.nodes.splice(c, 0, S);
      let b;
      for (let S in this.indexes)
        b = this.indexes[S], c <= b && (this.indexes[S] = b + v.length);
      return this.markDirty(), this;
    }
    normalize(o, d) {
      if (typeof o == "string")
        o = p(l(o).nodes);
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
        o = [new m(o)];
      else if (o.text)
        o = [new i(o)];
      else
        throw new Error("Unknown node type in node creation");
      return o.map((g) => (g[t] || h.rebuild(g), g = g.proxyOf, g.parent && g.parent.removeChild(g), g[e] && n(g), typeof g.raws.before > "u" && d && typeof d.raws.before < "u" && (g.raws.before = d.raws.before.replace(/\S/g, "")), g.parent = this.proxyOf, g));
    }
    prepend(...o) {
      o = o.reverse();
      for (let d of o) {
        let c = this.normalize(d, this.first, "prepend").reverse();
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
      let d;
      for (let c in this.indexes)
        d = this.indexes[c], d >= o && (this.indexes[c] = d - 1);
      return this.markDirty(), this;
    }
    replaceValues(o, d, c) {
      return c || (c = d, d = {}), this.walkDecls((g) => {
        d.props && !d.props.includes(g.prop) || d.fast && !g.value.includes(d.fast) || (g.value = g.value.replace(o, c));
      }), this.markDirty(), this;
    }
    some(o) {
      return this.nodes.some(o);
    }
    walk(o) {
      return this.each((d, c) => {
        let g;
        try {
          g = o(d, c);
        } catch (v) {
          throw d.addToError(v);
        }
        return g !== !1 && d.walk && (g = d.walk(o)), g;
      });
    }
    walkAtRules(o, d) {
      return d ? o instanceof RegExp ? this.walk((c, g) => {
        if (c.type === "atrule" && o.test(c.name))
          return d(c, g);
      }) : this.walk((c, g) => {
        if (c.type === "atrule" && c.name === o)
          return d(c, g);
      }) : (d = o, this.walk((c, g) => {
        if (c.type === "atrule")
          return d(c, g);
      }));
    }
    walkComments(o) {
      return this.walk((d, c) => {
        if (d.type === "comment")
          return o(d, c);
      });
    }
    walkDecls(o, d) {
      return d ? o instanceof RegExp ? this.walk((c, g) => {
        if (c.type === "decl" && o.test(c.prop))
          return d(c, g);
      }) : this.walk((c, g) => {
        if (c.type === "decl" && c.prop === o)
          return d(c, g);
      }) : (d = o, this.walk((c, g) => {
        if (c.type === "decl")
          return d(c, g);
      }));
    }
    walkRules(o, d) {
      return d ? o instanceof RegExp ? this.walk((c, g) => {
        if (c.type === "rule" && o.test(c.selector))
          return d(c, g);
      }) : this.walk((c, g) => {
        if (c.type === "rule" && c.selector === o)
          return d(c, g);
      }) : (d = o, this.walk((c, g) => {
        if (c.type === "rule")
          return d(c, g);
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
  return h.registerParse = (a) => {
    l = a;
  }, h.registerRule = (a) => {
    f = a;
  }, h.registerAtRule = (a) => {
    m = a;
  }, h.registerRoot = (a) => {
    u = a;
  }, Bt = h, h.default = h, h.rebuild = (a) => {
    a.type === "atrule" ? Object.setPrototypeOf(a, m.prototype) : a.type === "rule" ? Object.setPrototypeOf(a, f.prototype) : a.type === "decl" ? Object.setPrototypeOf(a, r.prototype) : a.type === "comment" ? Object.setPrototypeOf(a, i.prototype) : a.type === "root" && Object.setPrototypeOf(a, u.prototype), a[t] = !0, a.nodes && a.nodes.forEach((o) => {
      h.rebuild(o);
    });
  }, Bt;
}
var zt, ks;
function Xr() {
  if (ks) return zt;
  ks = 1;
  let e = xe(), t, r;
  class i extends e {
    constructor(l) {
      super({ type: "document", ...l }), this.nodes || (this.nodes = []);
    }
    toResult(l = {}) {
      return new t(new r(), this, l).stringify();
    }
  }
  return i.registerLazyResult = (s) => {
    t = s;
  }, i.registerProcessor = (s) => {
    r = s;
  }, zt = i, i.default = i, zt;
}
var Wt, Ls;
function dn() {
  if (Ls) return Wt;
  Ls = 1;
  let e = {};
  return Wt = function(r) {
    e[r] || (e[r] = !0, typeof console < "u" && console.warn && console.warn(r));
  }, Wt;
}
var jt, Ps;
function mn() {
  if (Ps) return jt;
  Ps = 1;
  class e {
    constructor(r, i = {}) {
      if (this.type = "warning", this.text = r, i.node && i.node.source) {
        let s = i.node.rangeBy(i);
        this.line = s.start.line, this.column = s.start.column, this.endLine = s.end.line, this.endColumn = s.end.column;
      }
      for (let s in i) this[s] = i[s];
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
var qt, Ts;
function Qr() {
  if (Ts) return qt;
  Ts = 1;
  let e = mn();
  class t {
    constructor(i, s, l) {
      this.processor = i, this.messages = [], this.root = s, this.opts = l, this.css = void 0, this.map = void 0;
    }
    toString() {
      return this.css;
    }
    warn(i, s = {}) {
      s.plugin || this.lastPlugin && this.lastPlugin.postcssPlugin && (s.plugin = this.lastPlugin.postcssPlugin);
      let l = new e(i, s);
      return this.messages.push(l), l;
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
var Ht, _s;
function pa() {
  if (_s) return Ht;
  _s = 1;
  const e = 39, t = 34, r = 92, i = 47, s = 10, l = 32, f = 12, m = 9, u = 13, p = 91, n = 93, h = 40, a = 41, o = 123, d = 125, c = 59, g = 42, v = 58, b = 64, S = /[\t\n\f\r "#'()/;[\\\]{}]/g, R = /[\t\n\f\r !"#'():;@[\\\]{}]|\/(?=\*)/g, y = /.[\r\n"'(/\\]/, w = /[\da-f]/i;
  return Ht = function(O, I = {}) {
    let E = O.css.valueOf(), k = I.ignoreErrors, N, x, ue, se, $, U, G, X, J, F, we = E.length, M = 0, de = [], ae = [];
    function Ue() {
      return M;
    }
    function Z(L) {
      throw O.error("Unclosed " + L, M);
    }
    function ce() {
      return ae.length === 0 && M >= we;
    }
    function Ce(L) {
      if (ae.length) return ae.pop();
      if (M >= we) return;
      let Y = L ? L.ignoreUnclosed : !1;
      switch (N = E.charCodeAt(M), N) {
        case s:
        case l:
        case m:
        case u:
        case f: {
          x = M;
          do
            x += 1, N = E.charCodeAt(x);
          while (N === l || N === s || N === m || N === u || N === f);
          F = ["space", E.slice(M, x)], M = x - 1;
          break;
        }
        case p:
        case n:
        case o:
        case d:
        case v:
        case c:
        case a: {
          let B = String.fromCharCode(N);
          F = [B, B, M];
          break;
        }
        case h: {
          if (X = de.length ? de.pop()[1] : "", J = E.charCodeAt(M + 1), X === "url" && J !== e && J !== t && J !== l && J !== s && J !== m && J !== f && J !== u) {
            x = M;
            do {
              if (U = !1, x = E.indexOf(")", x + 1), x === -1)
                if (k || Y) {
                  x = M;
                  break;
                } else
                  Z("bracket");
              for (G = x; E.charCodeAt(G - 1) === r; )
                G -= 1, U = !U;
            } while (U);
            F = ["brackets", E.slice(M, x + 1), M, x], M = x;
          } else
            x = E.indexOf(")", M + 1), se = E.slice(M, x + 1), x === -1 || y.test(se) ? F = ["(", "(", M] : (F = ["brackets", se, M, x], M = x);
          break;
        }
        case e:
        case t: {
          ue = N === e ? "'" : '"', x = M;
          do {
            if (U = !1, x = E.indexOf(ue, x + 1), x === -1)
              if (k || Y) {
                x = M + 1;
                break;
              } else
                Z("string");
            for (G = x; E.charCodeAt(G - 1) === r; )
              G -= 1, U = !U;
          } while (U);
          F = ["string", E.slice(M, x + 1), M, x], M = x;
          break;
        }
        case b: {
          S.lastIndex = M + 1, S.test(E), S.lastIndex === 0 ? x = E.length - 1 : x = S.lastIndex - 2, F = ["at-word", E.slice(M, x + 1), M, x], M = x;
          break;
        }
        case r: {
          for (x = M, $ = !0; E.charCodeAt(x + 1) === r; )
            x += 1, $ = !$;
          if (N = E.charCodeAt(x + 1), $ && N !== i && N !== l && N !== s && N !== m && N !== u && N !== f && (x += 1, w.test(E.charAt(x)))) {
            for (; w.test(E.charAt(x + 1)); )
              x += 1;
            E.charCodeAt(x + 1) === l && (x += 1);
          }
          F = ["word", E.slice(M, x + 1), M, x], M = x;
          break;
        }
        default: {
          N === i && E.charCodeAt(M + 1) === g ? (x = E.indexOf("*/", M + 2) + 1, x === 0 && (k || Y ? x = E.length : Z("comment")), F = ["comment", E.slice(M, x + 1), M, x], M = x) : (R.lastIndex = M + 1, R.test(E), R.lastIndex === 0 ? x = E.length - 1 : x = R.lastIndex - 2, F = ["word", E.slice(M, x + 1), M, x], de.push(F), M = x);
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
      nextToken: Ce,
      position: Ue
    };
  }, Ht;
}
var Vt, Ds;
function Zr() {
  if (Ds) return Vt;
  Ds = 1;
  let e = xe();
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
var Gt, Us;
function Ve() {
  if (Us) return Gt;
  Us = 1;
  let e = xe(), t, r;
  class i extends e {
    constructor(l) {
      super(l), this.type = "root", this.nodes || (this.nodes = []);
    }
    normalize(l, f, m) {
      let u = super.normalize(l);
      if (f) {
        if (m === "prepend")
          this.nodes.length > 1 ? f.raws.before = this.nodes[1].raws.before : delete f.raws.before;
        else if (this.first !== f)
          for (let p of u)
            p.raws.before = f.raws.before;
      }
      return u;
    }
    removeChild(l, f) {
      let m = this.index(l);
      return !f && m === 0 && this.nodes.length > 1 && (this.nodes[1].raws.before = this.nodes[m].raws.before), super.removeChild(l);
    }
    toResult(l = {}) {
      return new t(new r(), this, l).stringify();
    }
  }
  return i.registerLazyResult = (s) => {
    t = s;
  }, i.registerProcessor = (s) => {
    r = s;
  }, Gt = i, i.default = i, e.registerRoot(i), Gt;
}
var Jt, $s;
function gn() {
  if ($s) return Jt;
  $s = 1;
  let e = {
    comma(t) {
      return e.split(t, [","], !0);
    },
    space(t) {
      let r = [" ", `
`, "	"];
      return e.split(t, r);
    },
    split(t, r, i) {
      let s = [], l = "", f = !1, m = 0, u = !1, p = "", n = !1;
      for (let h of t)
        n ? n = !1 : h === "\\" ? n = !0 : u ? h === p && (u = !1) : h === '"' || h === "'" ? (u = !0, p = h) : h === "(" ? m += 1 : h === ")" ? m > 0 && (m -= 1) : m === 0 && r.includes(h) && (f = !0), f ? (l !== "" && s.push(l.trim()), l = "", f = !1) : l += h;
      return (i || l !== "") && s.push(l.trim()), s;
    }
  };
  return Jt = e, e.default = e, Jt;
}
var Yt, Fs;
function es() {
  if (Fs) return Yt;
  Fs = 1;
  let e = xe(), t = gn();
  class r extends e {
    constructor(s) {
      super(s), this.type = "rule", this.nodes || (this.nodes = []);
    }
    get selectors() {
      return t.comma(this.selector);
    }
    set selectors(s) {
      let l = this.selector ? this.selector.match(/,\s*/) : null, f = l ? l[0] : "," + this.raw("between", "beforeOpen");
      this.selector = s.join(f);
    }
  }
  return Yt = r, r.default = r, e.registerRule(r), Yt;
}
var Kt, Bs;
function da() {
  if (Bs) return Kt;
  Bs = 1;
  let e = yt(), t = pa(), r = bt(), i = Zr(), s = Ve(), l = es();
  const f = {
    empty: !0,
    space: !0
  };
  function m(p) {
    for (let n = p.length - 1; n >= 0; n--) {
      let h = p[n], a = h[3] || h[2];
      if (a) return a;
    }
  }
  class u {
    constructor(n) {
      this.input = n, this.root = new s(), this.current = this.root, this.spaces = "", this.semicolon = !1, this.createTokenizer(), this.root.source = { input: n, start: { column: 1, line: 1, offset: 0 } };
    }
    atrule(n) {
      let h = new i();
      h.name = n[1].slice(1), h.name === "" && this.unnamedAtrule(h, n), this.init(h, n[2]);
      let a, o, d, c = !1, g = !1, v = [], b = [];
      for (; !this.tokenizer.endOfFile(); ) {
        if (n = this.tokenizer.nextToken(), a = n[0], a === "(" || a === "[" ? b.push(a === "(" ? ")" : "]") : a === "{" && b.length > 0 ? b.push("}") : a === b[b.length - 1] && b.pop(), b.length === 0)
          if (a === ";") {
            h.source.end = this.getPosition(n[2]), h.source.end.offset++, this.semicolon = !0;
            break;
          } else if (a === "{") {
            g = !0;
            break;
          } else if (a === "}") {
            if (v.length > 0) {
              for (d = v.length - 1, o = v[d]; o && o[0] === "space"; )
                o = v[--d];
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
      let a = 0, o;
      for (let d = h - 1; d >= 0 && (o = n[d], !(o[0] !== "space" && (a += 1, a === 2))); d--)
        ;
      throw this.input.error(
        "Missed semicolon",
        o[0] === "word" ? o[3] + 1 : o[2]
      );
    }
    colon(n) {
      let h = 0, a, o, d;
      for (let [c, g] of n.entries()) {
        if (a = g, o = a[0], o === "(" && (h += 1), o === ")" && (h -= 1), h === 0 && o === ":")
          if (!d)
            this.doubleColon(a);
          else {
            if (d[0] === "word" && d[1] === "progid")
              continue;
            return c;
          }
        d = a;
      }
      return !1;
    }
    comment(n) {
      let h = new r();
      this.init(h, n[2]), h.source.end = this.getPosition(n[3] || n[2]), h.source.end.offset++;
      let a = n[1].slice(2, -2);
      if (/^\s*$/.test(a))
        h.text = "", h.raws.left = a, h.raws.right = "";
      else {
        let o = a.match(/^(\s*)([^]*\S)(\s*)$/);
        h.text = o[2], h.raws.left = o[1], h.raws.right = o[3];
      }
    }
    createTokenizer() {
      this.tokenizer = t(this.input);
    }
    decl(n, h) {
      let a = new e();
      this.init(a, n[0][2]);
      let o = n[n.length - 1];
      for (o[0] === ";" && (this.semicolon = !0, n.pop()), a.source.end = this.getPosition(
        o[3] || o[2] || m(n)
      ), a.source.end.offset++; n[0][0] !== "word"; )
        n.length === 1 && this.unknownWord(n), a.raws.before += n.shift()[1];
      for (a.source.start = this.getPosition(n[0][2]), a.prop = ""; n.length; ) {
        let b = n[0][0];
        if (b === ":" || b === "space" || b === "comment")
          break;
        a.prop += n.shift()[1];
      }
      a.raws.between = "";
      let d;
      for (; n.length; )
        if (d = n.shift(), d[0] === ":") {
          a.raws.between += d[1];
          break;
        } else
          d[0] === "word" && /\w/.test(d[1]) && this.unknownWord([d]), a.raws.between += d[1];
      (a.prop[0] === "_" || a.prop[0] === "*") && (a.raws.before += a.prop[0], a.prop = a.prop.slice(1));
      let c = [], g;
      for (; n.length && (g = n[0][0], !(g !== "space" && g !== "comment")); )
        c.push(n.shift());
      this.precheckMissedSemicolon(n);
      for (let b = n.length - 1; b >= 0; b--) {
        if (d = n[b], d[1].toLowerCase() === "!important") {
          a.important = !0;
          let S = this.stringFrom(n, b);
          S = this.spacesFromEnd(n) + S, S !== " !important" && (a.raws.important = S);
          break;
        } else if (d[1].toLowerCase() === "important") {
          let S = n.slice(0), R = "";
          for (let y = b; y > 0; y--) {
            let w = S[y][0];
            if (R.trim().indexOf("!") === 0 && w !== "space")
              break;
            R = S.pop()[1] + R;
          }
          R.trim().indexOf("!") === 0 && (a.important = !0, a.raws.important = R, n = S);
        }
        if (d[0] !== "space" && d[0] !== "comment")
          break;
      }
      n.some((b) => b[0] !== "space" && b[0] !== "comment") && (a.raws.between += c.map((b) => b[1]).join(""), c = []), this.raw(a, "value", c.concat(n), h), a.value.includes(":") && !h && this.checkMissedSemicolon(n);
    }
    doubleColon(n) {
      throw this.input.error(
        "Double colon",
        { offset: n[2] },
        { offset: n[2] + n[1].length }
      );
    }
    emptyRule(n) {
      let h = new l();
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
      let h = !1, a = null, o = !1, d = null, c = [], g = n[1].startsWith("--"), v = [], b = n;
      for (; b; ) {
        if (a = b[0], v.push(b), a === "(" || a === "[")
          d || (d = b), c.push(a === "(" ? ")" : "]");
        else if (g && o && a === "{")
          d || (d = b), c.push("}");
        else if (c.length === 0)
          if (a === ";")
            if (o) {
              this.decl(v, g);
              return;
            } else
              break;
          else if (a === "{") {
            this.rule(v);
            return;
          } else if (a === "}") {
            this.tokenizer.back(v.pop()), h = !0;
            break;
          } else a === ":" && (o = !0);
        else a === c[c.length - 1] && (c.pop(), c.length === 0 && (d = null));
        b = this.tokenizer.nextToken();
      }
      if (this.tokenizer.endOfFile() && (h = !0), c.length > 0 && this.unclosedBracket(d), h && o) {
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
    raw(n, h, a, o) {
      let d, c, g = a.length, v = "", b = !0, S, R;
      for (let y = 0; y < g; y += 1)
        d = a[y], c = d[0], c === "space" && y === g - 1 && !o ? b = !1 : c === "comment" ? (R = a[y - 1] ? a[y - 1][0] : "empty", S = a[y + 1] ? a[y + 1][0] : "empty", !f[R] && !f[S] ? v.slice(-1) === "," ? b = !1 : v += d[1] : b = !1) : v += d[1];
      if (!b) {
        let y = a.reduce((w, C) => w + C[1], "");
        n.raws[h] = { raw: y, value: v };
      }
      n[h] = v;
    }
    rule(n) {
      n.pop();
      let h = new l();
      this.init(h, n[0][2]), h.raws.between = this.spacesAndCommentsFromEnd(n), this.raw(h, "selector", n), this.current = h;
    }
    spacesAndCommentsFromEnd(n) {
      let h, a = "";
      for (; n.length && (h = n[n.length - 1][0], !(h !== "space" && h !== "comment")); )
        a = n.pop()[1] + a;
      return a;
    }
    // Errors
    spacesAndCommentsFromStart(n) {
      let h, a = "";
      for (; n.length && (h = n[0][0], !(h !== "space" && h !== "comment")); )
        a += n.shift()[1];
      return a;
    }
    spacesFromEnd(n) {
      let h, a = "";
      for (; n.length && (h = n[n.length - 1][0], h === "space"); )
        a = n.pop()[1] + a;
      return a;
    }
    stringFrom(n, h) {
      let a = "";
      for (let o = h; o < n.length; o++)
        a += n[o][1];
      return n.splice(h, n.length - h), a;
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
var Xt, zs;
function ts() {
  if (zs) return Xt;
  zs = 1;
  let e = xe(), t = da(), r = wt();
  function i(s, l) {
    let f = new r(s, l), m = new t(f);
    try {
      m.parse();
    } catch (u) {
      throw process.env.NODE_ENV !== "production" && u.name === "CssSyntaxError" && l && l.from && (/\.scss$/i.test(l.from) ? u.message += `
You tried to parse SCSS with the standard CSS parser; try again with the postcss-scss parser` : /\.sass/i.test(l.from) ? u.message += `
You tried to parse Sass with the standard CSS parser; try again with the postcss-sass parser` : /\.less$/i.test(l.from) && (u.message += `
You tried to parse Less with the standard CSS parser; try again with the postcss-less parser`)), u;
    }
    return m.root;
  }
  return Xt = i, i.default = i, e.registerParse(i), Xt;
}
var Qt, Ws;
function yn() {
  if (Ws) return Qt;
  Ws = 1;
  let { isClean: e, my: t } = Kr(), r = pn(), i = mt(), s = xe(), l = Xr(), f = dn(), m = Qr(), u = ts(), p = Ve();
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
  }, a = {
    Once: !0,
    postcssPlugin: !0,
    prepare: !0
  }, o = 0;
  function d(R) {
    return typeof R == "object" && typeof R.then == "function";
  }
  function c(R) {
    let y = !1, w = n[R.type];
    return R.type === "decl" ? y = R.prop.toLowerCase() : R.type === "atrule" && (y = R.name.toLowerCase()), y && R.append ? [
      w,
      w + "-" + y,
      o,
      w + "Exit",
      w + "Exit-" + y
    ] : y ? [w, w + "-" + y, w + "Exit", w + "Exit-" + y] : R.append ? [w, o, w + "Exit"] : [w, w + "Exit"];
  }
  function g(R) {
    let y;
    return R.type === "document" ? y = ["Document", o, "DocumentExit"] : R.type === "root" ? y = ["Root", o, "RootExit"] : y = c(R), {
      eventIndex: 0,
      events: y,
      iterator: 0,
      node: R,
      visitorIndex: 0,
      visitors: []
    };
  }
  function v(R) {
    return R[e] = !1, R.nodes && R.nodes.forEach((y) => v(y)), R;
  }
  let b = {};
  class S {
    constructor(y, w, C) {
      this.stringified = !1, this.processed = !1;
      let O;
      if (typeof w == "object" && w !== null && (w.type === "root" || w.type === "document"))
        O = v(w);
      else if (w instanceof S || w instanceof m)
        O = v(w.root), w.map && (typeof C.map > "u" && (C.map = {}), C.map.inline || (C.map.inline = !1), C.map.prev = w.map);
      else {
        let I = u;
        C.syntax && (I = C.syntax.parse), C.parser && (I = C.parser), I.parse && (I = I.parse);
        try {
          O = I(w, C);
        } catch (E) {
          this.processed = !0, this.error = E;
        }
        O && !O[t] && s.rebuild(O);
      }
      this.result = new m(y, O, C), this.helpers = { ...b, postcss: b, result: this.result }, this.plugins = this.processor.plugins.map((I) => typeof I == "object" && I.prepare ? { ...I, ...I.prepare(this.result) } : I);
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
            if (!a[C])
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
        if (d(C))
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
            if (d(C))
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
            return d(w[0]) ? Promise.all(w) : w;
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
      let O = new r(w, this.result.root, this.result.opts).generate();
      return this.result.css = O[0], this.result.map = O[1], this.result;
    }
    sync() {
      if (this.error) throw this.error;
      if (this.processed) return this.result;
      if (this.processed = !0, this.processing)
        throw this.getAsyncError();
      for (let y of this.plugins) {
        let w = this.runOnRoot(y);
        if (d(w))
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
        if (d(I))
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
  return S.registerPostcss = (R) => {
    b = R;
  }, Qt = S, S.default = S, p.registerLazyResult(S), l.registerLazyResult(S), Qt;
}
var Zt, js;
function ma() {
  if (js) return Zt;
  js = 1;
  let e = pn(), t = mt(), r = dn(), i = ts();
  const s = Qr();
  class l {
    constructor(m, u, p) {
      u = u.toString(), this.stringified = !1, this._processor = m, this._css = u, this._opts = p, this._map = void 0;
      let n, h = t;
      this.result = new s(this._processor, n, this._opts), this.result.css = u;
      let a = this;
      Object.defineProperty(this.result, "root", {
        get() {
          return a.root;
        }
      });
      let o = new e(h, n, this._opts, u);
      if (o.isMap()) {
        let [d, c] = o.generate();
        d && (this.result.css = d), c && (this.result.map = c);
      } else
        o.clearAnnotation(), this.result.css = o.css;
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
    then(m, u) {
      return process.env.NODE_ENV !== "production" && ("from" in this._opts || r(
        "Without `from` option PostCSS could generate wrong source map and will not find Browserslist config. Set it to CSS file path or to `undefined` to prevent this warning."
      )), this.async().then(m, u);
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
      let m, u = i;
      try {
        m = u(this._css, this._opts);
      } catch (p) {
        this.error = p;
      }
      if (this.error)
        throw this.error;
      return this._root = m, m;
    }
    get [Symbol.toStringTag]() {
      return "NoWorkResult";
    }
  }
  return Zt = l, l.default = l, Zt;
}
var er, qs;
function ga() {
  if (qs) return er;
  qs = 1;
  let e = ma(), t = yn(), r = Xr(), i = Ve();
  class s {
    constructor(f = []) {
      this.version = "8.4.38", this.plugins = this.normalize(f);
    }
    normalize(f) {
      let m = [];
      for (let u of f)
        if (u.postcss === !0 ? u = u() : u.postcss && (u = u.postcss), typeof u == "object" && Array.isArray(u.plugins))
          m = m.concat(u.plugins);
        else if (typeof u == "object" && u.postcssPlugin)
          m.push(u);
        else if (typeof u == "function")
          m.push(u);
        else if (typeof u == "object" && (u.parse || u.stringify)) {
          if (process.env.NODE_ENV !== "production")
            throw new Error(
              "PostCSS syntaxes cannot be used as plugins. Instead, please use one of the syntax/parser/stringifier options as outlined in your PostCSS runner documentation."
            );
        } else
          throw new Error(u + " is not a PostCSS plugin");
      return m;
    }
    process(f, m = {}) {
      return !this.plugins.length && !m.parser && !m.stringifier && !m.syntax ? new e(this, f, m) : new t(this, f, m);
    }
    use(f) {
      return this.plugins = this.plugins.concat(this.normalize([f])), this;
    }
  }
  return er = s, s.default = s, i.registerProcessor(s), r.registerProcessor(s), er;
}
var tr, Hs;
function ya() {
  if (Hs) return tr;
  Hs = 1;
  let e = yt(), t = hn(), r = bt(), i = Zr(), s = wt(), l = Ve(), f = es();
  function m(u, p) {
    if (Array.isArray(u)) return u.map((a) => m(a));
    let { inputs: n, ...h } = u;
    if (n) {
      p = [];
      for (let a of n) {
        let o = { ...a, __proto__: s.prototype };
        o.map && (o.map = {
          ...o.map,
          __proto__: t.prototype
        }), p.push(o);
      }
    }
    if (h.nodes && (h.nodes = u.nodes.map((a) => m(a, p))), h.source) {
      let { inputId: a, ...o } = h.source;
      h.source = o, a != null && (h.source.input = p[a]);
    }
    if (h.type === "root")
      return new l(h);
    if (h.type === "decl")
      return new e(h);
    if (h.type === "rule")
      return new f(h);
    if (h.type === "comment")
      return new r(h);
    if (h.type === "atrule")
      return new i(h);
    throw new Error("Unknown node type: " + u.type);
  }
  return tr = m, m.default = m, tr;
}
var rr, Vs;
function wa() {
  if (Vs) return rr;
  Vs = 1;
  let e = Yr(), t = yt(), r = yn(), i = xe(), s = ga(), l = mt(), f = ya(), m = Xr(), u = mn(), p = bt(), n = Zr(), h = Qr(), a = wt(), o = ts(), d = gn(), c = es(), g = Ve(), v = gt();
  function b(...S) {
    return S.length === 1 && Array.isArray(S[0]) && (S = S[0]), new s(S);
  }
  return b.plugin = function(R, y) {
    let w = !1;
    function C(...I) {
      console && console.warn && !w && (w = !0, console.warn(
        R + `: postcss.plugin was deprecated. Migration guide:
https://evilmartians.com/chronicles/postcss-8-plugin-migration`
      ), process.env.LANG && process.env.LANG.startsWith("cn") && console.warn(
        R + `: 里面 postcss.plugin 被弃用. 迁移指南:
https://www.w3ctech.com/topic/2226`
      ));
      let E = y(...I);
      return E.postcssPlugin = R, E.postcssVersion = new s().version, E;
    }
    let O;
    return Object.defineProperty(C, "postcss", {
      get() {
        return O || (O = C()), O;
      }
    }), C.process = function(I, E, k) {
      return b([C(k)]).process(I, E);
    }, C;
  }, b.stringify = l, b.parse = o, b.fromJSON = f, b.list = d, b.comment = (S) => new p(S), b.atRule = (S) => new n(S), b.decl = (S) => new t(S), b.rule = (S) => new c(S), b.root = (S) => new g(S), b.document = (S) => new m(S), b.CssSyntaxError = e, b.Declaration = t, b.Container = i, b.Processor = s, b.Document = m, b.Comment = p, b.Warning = u, b.AtRule = n, b.Result = h, b.Input = a, b.Rule = c, b.Root = g, b.Node = v, r.registerPostcss(b), rr = b, b.default = b, rr;
}
var ba = wa();
const j = /* @__PURE__ */ aa(ba);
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
var Sa = Object.defineProperty, va = (e, t, r) => t in e ? Sa(e, t, { enumerable: !0, configurable: !0, writable: !0, value: r }) : e[t] = r, le = (e, t, r) => va(e, typeof t != "symbol" ? t + "" : t, r);
Date.now().toString();
function Ca(e) {
  return e && e.__esModule && Object.prototype.hasOwnProperty.call(e, "default") ? e.default : e;
}
function Ra(e) {
  if (e.__esModule) return e;
  var t = e.default;
  if (typeof t == "function") {
    var r = function i() {
      return this instanceof i ? Reflect.construct(t, arguments, this.constructor) : t.apply(this, arguments);
    };
    r.prototype = t.prototype;
  } else r = {};
  return Object.defineProperty(r, "__esModule", { value: !0 }), Object.keys(e).forEach(function(i) {
    var s = Object.getOwnPropertyDescriptor(e, i);
    Object.defineProperty(r, i, s.get ? s : {
      enumerable: !0,
      get: function() {
        return e[i];
      }
    });
  }), r;
}
var et = { exports: {} }, Gs;
function xa() {
  if (Gs) return et.exports;
  Gs = 1;
  var e = String, t = function() {
    return { isColorSupported: !1, reset: e, bold: e, dim: e, italic: e, underline: e, inverse: e, hidden: e, strikethrough: e, black: e, red: e, green: e, yellow: e, blue: e, magenta: e, cyan: e, white: e, gray: e, bgBlack: e, bgRed: e, bgGreen: e, bgYellow: e, bgBlue: e, bgMagenta: e, bgCyan: e, bgWhite: e };
  };
  return et.exports = t(), et.exports.createColors = t, et.exports;
}
const Oa = {}, Ea = /* @__PURE__ */ Object.freeze(/* @__PURE__ */ Object.defineProperty({
  __proto__: null,
  default: Oa
}, Symbol.toStringTag, { value: "Module" })), pe = /* @__PURE__ */ Ra(Ea);
var sr, Js;
function rs() {
  if (Js) return sr;
  Js = 1;
  let e = /* @__PURE__ */ xa(), t = pe;
  class r extends Error {
    constructor(s, l, f, m, u, p) {
      super(s), this.name = "CssSyntaxError", this.reason = s, u && (this.file = u), m && (this.source = m), p && (this.plugin = p), typeof l < "u" && typeof f < "u" && (typeof l == "number" ? (this.line = l, this.column = f) : (this.line = l.line, this.column = l.column, this.endLine = f.line, this.endColumn = f.column)), this.setMessage(), Error.captureStackTrace && Error.captureStackTrace(this, r);
    }
    setMessage() {
      this.message = this.plugin ? this.plugin + ": " : "", this.message += this.file ? this.file : "<css input>", typeof this.line < "u" && (this.message += ":" + this.line + ":" + this.column), this.message += ": " + this.reason;
    }
    showSourceCode(s) {
      if (!this.source) return "";
      let l = this.source;
      s == null && (s = e.isColorSupported), t && s && (l = t(l));
      let f = l.split(/\r?\n/), m = Math.max(this.line - 3, 0), u = Math.min(this.line + 2, f.length), p = String(u).length, n, h;
      if (s) {
        let { bold: a, gray: o, red: d } = e.createColors(!0);
        n = (c) => a(d(c)), h = (c) => o(c);
      } else
        n = h = (a) => a;
      return f.slice(m, u).map((a, o) => {
        let d = m + 1 + o, c = " " + (" " + d).slice(-p) + " | ";
        if (d === this.line) {
          let g = h(c.replace(/\d/g, " ")) + a.slice(0, this.column - 1).replace(/[^\t]/g, " ");
          return n(">") + h(c) + a + `
 ` + g + n("^");
        }
        return " " + h(c) + a;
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
  return sr = r, r.default = r, sr;
}
var tt = {}, Ys;
function ss() {
  return Ys || (Ys = 1, tt.isClean = Symbol("isClean"), tt.my = Symbol("my")), tt;
}
var ir, Ks;
function wn() {
  if (Ks) return ir;
  Ks = 1;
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
  class r {
    constructor(s) {
      this.builder = s;
    }
    atrule(s, l) {
      let f = "@" + s.name, m = s.params ? this.rawValue(s, "params") : "";
      if (typeof s.raws.afterName < "u" ? f += s.raws.afterName : m && (f += " "), s.nodes)
        this.block(s, f + m);
      else {
        let u = (s.raws.between || "") + (l ? ";" : "");
        this.builder(f + m + u, s);
      }
    }
    beforeAfter(s, l) {
      let f;
      s.type === "decl" ? f = this.raw(s, null, "beforeDecl") : s.type === "comment" ? f = this.raw(s, null, "beforeComment") : l === "before" ? f = this.raw(s, null, "beforeRule") : f = this.raw(s, null, "beforeClose");
      let m = s.parent, u = 0;
      for (; m && m.type !== "root"; )
        u += 1, m = m.parent;
      if (f.includes(`
`)) {
        let p = this.raw(s, null, "indent");
        if (p.length)
          for (let n = 0; n < u; n++) f += p;
      }
      return f;
    }
    block(s, l) {
      let f = this.raw(s, "between", "beforeOpen");
      this.builder(l + f + "{", s, "start");
      let m;
      s.nodes && s.nodes.length ? (this.body(s), m = this.raw(s, "after")) : m = this.raw(s, "after", "emptyBody"), m && this.builder(m), this.builder("}", s, "end");
    }
    body(s) {
      let l = s.nodes.length - 1;
      for (; l > 0 && s.nodes[l].type === "comment"; )
        l -= 1;
      let f = this.raw(s, "semicolon");
      for (let m = 0; m < s.nodes.length; m++) {
        let u = s.nodes[m], p = this.raw(u, "before");
        p && this.builder(p), this.stringify(u, l !== m || f);
      }
    }
    comment(s) {
      let l = this.raw(s, "left", "commentLeft"), f = this.raw(s, "right", "commentRight");
      this.builder("/*" + l + s.text + f + "*/", s);
    }
    decl(s, l) {
      let f = this.raw(s, "between", "colon"), m = s.prop + f + this.rawValue(s, "value");
      s.important && (m += s.raws.important || " !important"), l && (m += ";"), this.builder(m, s);
    }
    document(s) {
      this.body(s);
    }
    raw(s, l, f) {
      let m;
      if (f || (f = l), l && (m = s.raws[l], typeof m < "u"))
        return m;
      let u = s.parent;
      if (f === "before" && (!u || u.type === "root" && u.first === s || u && u.type === "document"))
        return "";
      if (!u) return e[f];
      let p = s.root();
      if (p.rawCache || (p.rawCache = {}), typeof p.rawCache[f] < "u")
        return p.rawCache[f];
      if (f === "before" || f === "after")
        return this.beforeAfter(s, f);
      {
        let n = "raw" + t(f);
        this[n] ? m = this[n](p, s) : p.walk((h) => {
          if (m = h.raws[l], typeof m < "u") return !1;
        });
      }
      return typeof m > "u" && (m = e[f]), p.rawCache[f] = m, m;
    }
    rawBeforeClose(s) {
      let l;
      return s.walk((f) => {
        if (f.nodes && f.nodes.length > 0 && typeof f.raws.after < "u")
          return l = f.raws.after, l.includes(`
`) && (l = l.replace(/[^\n]+$/, "")), !1;
      }), l && (l = l.replace(/\S/g, "")), l;
    }
    rawBeforeComment(s, l) {
      let f;
      return s.walkComments((m) => {
        if (typeof m.raws.before < "u")
          return f = m.raws.before, f.includes(`
`) && (f = f.replace(/[^\n]+$/, "")), !1;
      }), typeof f > "u" ? f = this.raw(l, null, "beforeDecl") : f && (f = f.replace(/\S/g, "")), f;
    }
    rawBeforeDecl(s, l) {
      let f;
      return s.walkDecls((m) => {
        if (typeof m.raws.before < "u")
          return f = m.raws.before, f.includes(`
`) && (f = f.replace(/[^\n]+$/, "")), !1;
      }), typeof f > "u" ? f = this.raw(l, null, "beforeRule") : f && (f = f.replace(/\S/g, "")), f;
    }
    rawBeforeOpen(s) {
      let l;
      return s.walk((f) => {
        if (f.type !== "decl" && (l = f.raws.between, typeof l < "u"))
          return !1;
      }), l;
    }
    rawBeforeRule(s) {
      let l;
      return s.walk((f) => {
        if (f.nodes && (f.parent !== s || s.first !== f) && typeof f.raws.before < "u")
          return l = f.raws.before, l.includes(`
`) && (l = l.replace(/[^\n]+$/, "")), !1;
      }), l && (l = l.replace(/\S/g, "")), l;
    }
    rawColon(s) {
      let l;
      return s.walkDecls((f) => {
        if (typeof f.raws.between < "u")
          return l = f.raws.between.replace(/[^\s:]/g, ""), !1;
      }), l;
    }
    rawEmptyBody(s) {
      let l;
      return s.walk((f) => {
        if (f.nodes && f.nodes.length === 0 && (l = f.raws.after, typeof l < "u"))
          return !1;
      }), l;
    }
    rawIndent(s) {
      if (s.raws.indent) return s.raws.indent;
      let l;
      return s.walk((f) => {
        let m = f.parent;
        if (m && m !== s && m.parent && m.parent === s && typeof f.raws.before < "u") {
          let u = f.raws.before.split(`
`);
          return l = u[u.length - 1], l = l.replace(/\S/g, ""), !1;
        }
      }), l;
    }
    rawSemicolon(s) {
      let l;
      return s.walk((f) => {
        if (f.nodes && f.nodes.length && f.last.type === "decl" && (l = f.raws.semicolon, typeof l < "u"))
          return !1;
      }), l;
    }
    rawValue(s, l) {
      let f = s[l], m = s.raws[l];
      return m && m.value === f ? m.raw : f;
    }
    root(s) {
      this.body(s), s.raws.after && this.builder(s.raws.after);
    }
    rule(s) {
      this.block(s, this.rawValue(s, "selector")), s.raws.ownSemicolon && this.builder(s.raws.ownSemicolon, s, "end");
    }
    stringify(s, l) {
      if (!this[s.type])
        throw new Error(
          "Unknown AST node type " + s.type + ". Maybe you need to change PostCSS stringifier."
        );
      this[s.type](s, l);
    }
  }
  return ir = r, r.default = r, ir;
}
var nr, Xs;
function St() {
  if (Xs) return nr;
  Xs = 1;
  let e = wn();
  function t(r, i) {
    new e(i).stringify(r);
  }
  return nr = t, t.default = t, nr;
}
var or, Qs;
function vt() {
  if (Qs) return or;
  Qs = 1;
  let { isClean: e, my: t } = ss(), r = rs(), i = wn(), s = St();
  function l(m, u) {
    let p = new m.constructor();
    for (let n in m) {
      if (!Object.prototype.hasOwnProperty.call(m, n) || n === "proxyCache") continue;
      let h = m[n], a = typeof h;
      n === "parent" && a === "object" ? u && (p[n] = u) : n === "source" ? p[n] = h : Array.isArray(h) ? p[n] = h.map((o) => l(o, p)) : (a === "object" && h !== null && (h = l(h)), p[n] = h);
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
      let p = l(this);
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
      return new r(u);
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
      let n = p || this.toString(), h = this.source.start.column, a = this.source.start.line;
      for (let o = 0; o < u; o++)
        n[o] === `
` ? (h = 1, a += 1) : h += 1;
      return { column: h, line: a };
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
        let h = this.toString(), a = h.indexOf(u.word);
        a !== -1 && (p = this.positionInside(a, h), n = this.positionInside(a + u.word.length, h));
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
      let a = 0;
      for (let o in this) {
        if (!Object.prototype.hasOwnProperty.call(this, o) || o === "parent" || o === "proxyCache") continue;
        let d = this[o];
        if (Array.isArray(d))
          n[o] = d.map((c) => typeof c == "object" && c.toJSON ? c.toJSON(null, p) : c);
        else if (typeof d == "object" && d.toJSON)
          n[o] = d.toJSON(null, p);
        else if (o === "source") {
          let c = p.get(d.input);
          c == null && (c = a, p.set(d.input, a), a++), n[o] = {
            end: d.end,
            inputId: c,
            start: d.start
          };
        } else
          n[o] = d;
      }
      return h && (n.inputs = [...p.keys()].map((o) => o.toJSON())), n;
    }
    toProxy() {
      return this.proxyCache || (this.proxyCache = new Proxy(this, this.getProxyProcessor())), this.proxyCache;
    }
    toString(u = s) {
      u.stringify && (u = u.stringify);
      let p = "";
      return u(this, (n) => {
        p += n;
      }), p;
    }
    warn(u, p, n) {
      let h = { node: this };
      for (let a in n) h[a] = n[a];
      return u.warn(p, h);
    }
    get proxyOf() {
      return this;
    }
  }
  return or = f, f.default = f, or;
}
var ar, Zs;
function Ct() {
  if (Zs) return ar;
  Zs = 1;
  let e = vt();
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
var lr, ei;
function Ma() {
  if (ei) return lr;
  ei = 1;
  let e = "useandom-26T198340PX75pxJACKVERYMINDBUSHWOLF_GQZbfghjklqvwyzrict";
  return lr = { nanoid: (i = 21) => {
    let s = "", l = i;
    for (; l--; )
      s += e[Math.random() * 64 | 0];
    return s;
  }, customAlphabet: (i, s = 21) => (l = s) => {
    let f = "", m = l;
    for (; m--; )
      f += i[Math.random() * i.length | 0];
    return f;
  } }, lr;
}
var ur, ti;
function bn() {
  if (ti) return ur;
  ti = 1;
  let { SourceMapConsumer: e, SourceMapGenerator: t } = pe, { existsSync: r, readFileSync: i } = pe, { dirname: s, join: l } = pe;
  function f(u) {
    return Buffer ? Buffer.from(u, "base64").toString() : window.atob(u);
  }
  class m {
    constructor(p, n) {
      if (n.map === !1) return;
      this.loadAnnotation(p), this.inline = this.startWith(this.annotation, "data:");
      let h = n.map ? n.map.prev : void 0, a = this.loadMap(n.from, h);
      !this.mapFile && n.from && (this.mapFile = n.from), this.mapFile && (this.root = s(this.mapFile)), a && (this.text = a);
    }
    consumer() {
      return this.consumerCache || (this.consumerCache = new e(this.text)), this.consumerCache;
    }
    decodeInline(p) {
      let n = /^data:application\/json;charset=utf-?8;base64,/, h = /^data:application\/json;base64,/, a = /^data:application\/json;charset=utf-?8,/, o = /^data:application\/json,/;
      if (a.test(p) || o.test(p))
        return decodeURIComponent(p.substr(RegExp.lastMatch.length));
      if (n.test(p) || h.test(p))
        return f(p.substr(RegExp.lastMatch.length));
      let d = p.match(/data:application\/json;([^,]+),/)[1];
      throw new Error("Unsupported source map encoding " + d);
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
      let h = p.lastIndexOf(n.pop()), a = p.indexOf("*/", h);
      h > -1 && a > -1 && (this.annotation = this.getAnnotationURL(p.substring(h, a)));
    }
    loadFile(p) {
      if (this.root = s(p), r(p))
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
            let a = this.loadFile(h);
            if (!a)
              throw new Error(
                "Unable to load previous source map: " + h.toString()
              );
            return a;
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
          return p && (h = l(s(p), h)), this.loadFile(h);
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
  return ur = m, m.default = m, ur;
}
var cr, ri;
function Rt() {
  if (ri) return cr;
  ri = 1;
  let { SourceMapConsumer: e, SourceMapGenerator: t } = pe, { fileURLToPath: r, pathToFileURL: i } = pe, { isAbsolute: s, resolve: l } = pe, { nanoid: f } = /* @__PURE__ */ Ma(), m = pe, u = rs(), p = bn(), n = Symbol("fromOffsetCache"), h = !!(e && t), a = !!(l && s);
  class o {
    constructor(c, g = {}) {
      if (c === null || typeof c > "u" || typeof c == "object" && !c.toString)
        throw new Error(`PostCSS received ${c} instead of CSS string`);
      if (this.css = c.toString(), this.css[0] === "\uFEFF" || this.css[0] === "￾" ? (this.hasBOM = !0, this.css = this.css.slice(1)) : this.hasBOM = !1, g.from && (!a || /^\w+:\/\//.test(g.from) || s(g.from) ? this.file = g.from : this.file = l(g.from)), a && h) {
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
      let S, R, y;
      if (g && typeof g == "object") {
        let C = g, O = v;
        if (typeof C.offset == "number") {
          let I = this.fromOffset(C.offset);
          g = I.line, v = I.col;
        } else
          g = C.line, v = C.column;
        if (typeof O.offset == "number") {
          let I = this.fromOffset(O.offset);
          R = I.line, y = I.col;
        } else
          R = O.line, y = O.column;
      } else if (!v) {
        let C = this.fromOffset(g);
        g = C.line, v = C.col;
      }
      let w = this.origin(g, v, R, y);
      return w ? S = new u(
        c,
        w.endLine === void 0 ? w.line : { column: w.column, line: w.line },
        w.endLine === void 0 ? w.column : { column: w.endColumn, line: w.endLine },
        w.source,
        w.file,
        b.plugin
      ) : S = new u(
        c,
        R === void 0 ? g : { column: v, line: g },
        R === void 0 ? v : { column: y, line: R },
        this.css,
        this.file,
        b.plugin
      ), S.input = { column: v, endColumn: y, endLine: R, line: g, source: this.css }, this.file && (i && (S.input.url = i(this.file).toString()), S.input.file = this.file), S;
    }
    fromOffset(c) {
      let g, v;
      if (this[n])
        v = this[n];
      else {
        let S = this.css.split(`
`);
        v = new Array(S.length);
        let R = 0;
        for (let y = 0, w = S.length; y < w; y++)
          v[y] = R, R += S[y].length + 1;
        this[n] = v;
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
      return /^\w+:\/\//.test(c) ? c : l(this.map.consumer().sourceRoot || this.map.root || ".", c);
    }
    origin(c, g, v, b) {
      if (!this.map) return !1;
      let S = this.map.consumer(), R = S.originalPositionFor({ column: g, line: c });
      if (!R.source) return !1;
      let y;
      typeof v == "number" && (y = S.originalPositionFor({ column: b, line: v }));
      let w;
      s(R.source) ? w = i(R.source) : w = new URL(
        R.source,
        this.map.consumer().sourceRoot || i(this.map.mapFile)
      );
      let C = {
        column: R.column,
        endColumn: y && y.column,
        endLine: y && y.line,
        line: R.line,
        url: w.toString()
      };
      if (w.protocol === "file:")
        if (r)
          C.file = r(w);
        else
          throw new Error("file: protocol is not available in this PostCSS build");
      let O = S.sourceContentFor(R.source);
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
  return cr = o, o.default = o, m && m.registerInput && m.registerInput(o), cr;
}
var fr, si;
function Sn() {
  if (si) return fr;
  si = 1;
  let { SourceMapConsumer: e, SourceMapGenerator: t } = pe, { dirname: r, relative: i, resolve: s, sep: l } = pe, { pathToFileURL: f } = pe, m = Rt(), u = !!(e && t), p = !!(r && s && i && l);
  class n {
    constructor(a, o, d, c) {
      this.stringify = a, this.mapOpts = d.map || {}, this.root = o, this.opts = d, this.css = c, this.originalCSS = c, this.usesFileUrls = !this.mapOpts.from && this.mapOpts.absolute, this.memoizedFileURLs = /* @__PURE__ */ new Map(), this.memoizedPaths = /* @__PURE__ */ new Map(), this.memoizedURLs = /* @__PURE__ */ new Map();
    }
    addAnnotation() {
      let a;
      this.isInline() ? a = "data:application/json;base64," + this.toBase64(this.map.toString()) : typeof this.mapOpts.annotation == "string" ? a = this.mapOpts.annotation : typeof this.mapOpts.annotation == "function" ? a = this.mapOpts.annotation(this.opts.to, this.root) : a = this.outputFile() + ".map";
      let o = `
`;
      this.css.includes(`\r
`) && (o = `\r
`), this.css += o + "/*# sourceMappingURL=" + a + " */";
    }
    applyPrevMaps() {
      for (let a of this.previous()) {
        let o = this.toUrl(this.path(a.file)), d = a.root || r(a.file), c;
        this.mapOpts.sourcesContent === !1 ? (c = new e(a.text), c.sourcesContent && (c.sourcesContent = null)) : c = a.consumer(), this.map.applySourceMap(c, o, this.toUrl(this.path(d)));
      }
    }
    clearAnnotation() {
      if (this.mapOpts.annotation !== !1)
        if (this.root) {
          let a;
          for (let o = this.root.nodes.length - 1; o >= 0; o--)
            a = this.root.nodes[o], a.type === "comment" && a.text.indexOf("# sourceMappingURL=") === 0 && this.root.removeChild(o);
        } else this.css && (this.css = this.css.replace(/\n*?\/\*#[\S\s]*?\*\/$/gm, ""));
    }
    generate() {
      if (this.clearAnnotation(), p && u && this.isMap())
        return this.generateMap();
      {
        let a = "";
        return this.stringify(this.root, (o) => {
          a += o;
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
      let a = 1, o = 1, d = "<no source>", c = {
        generated: { column: 0, line: 0 },
        original: { column: 0, line: 0 },
        source: ""
      }, g, v;
      this.stringify(this.root, (b, S, R) => {
        if (this.css += b, S && R !== "end" && (c.generated.line = a, c.generated.column = o - 1, S.source && S.source.start ? (c.source = this.sourcePath(S), c.original.line = S.source.start.line, c.original.column = S.source.start.column - 1, this.map.addMapping(c)) : (c.source = d, c.original.line = 1, c.original.column = 0, this.map.addMapping(c))), g = b.match(/\n/g), g ? (a += g.length, v = b.lastIndexOf(`
`), o = b.length - v) : o += b.length, S && R !== "start") {
          let y = S.parent || { raws: {} };
          (!(S.type === "decl" || S.type === "atrule" && !S.nodes) || S !== y.last || y.raws.semicolon) && (S.source && S.source.end ? (c.source = this.sourcePath(S), c.original.line = S.source.end.line, c.original.column = S.source.end.column - 1, c.generated.line = a, c.generated.column = o - 2, this.map.addMapping(c)) : (c.source = d, c.original.line = 1, c.original.column = 0, c.generated.line = a, c.generated.column = o - 1, this.map.addMapping(c)));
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
      return typeof a < "u" && a !== !0 ? !1 : this.previous().length ? this.previous().some((o) => o.inline) : !0;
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
      let o = this.memoizedPaths.get(a);
      if (o) return o;
      let d = this.opts.to ? r(this.opts.to) : ".";
      typeof this.mapOpts.annotation == "string" && (d = r(s(d, this.mapOpts.annotation)));
      let c = i(d, a);
      return this.memoizedPaths.set(a, c), c;
    }
    previous() {
      if (!this.previousMaps)
        if (this.previousMaps = [], this.root)
          this.root.walk((a) => {
            if (a.source && a.source.input.map) {
              let o = a.source.input.map;
              this.previousMaps.includes(o) || this.previousMaps.push(o);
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
        this.root.walk((o) => {
          if (o.source) {
            let d = o.source.input.from;
            if (d && !a[d]) {
              a[d] = !0;
              let c = this.usesFileUrls ? this.toFileUrl(d) : this.toUrl(this.path(d));
              this.map.setSourceContent(c, o.source.input.css);
            }
          }
        });
      else if (this.css) {
        let o = this.opts.from ? this.toUrl(this.path(this.opts.from)) : "<no source>";
        this.map.setSourceContent(o, this.css);
      }
    }
    sourcePath(a) {
      return this.mapOpts.from ? this.toUrl(this.mapOpts.from) : this.usesFileUrls ? this.toFileUrl(a.source.input.from) : this.toUrl(this.path(a.source.input.from));
    }
    toBase64(a) {
      return Buffer ? Buffer.from(a).toString("base64") : window.btoa(unescape(encodeURIComponent(a)));
    }
    toFileUrl(a) {
      let o = this.memoizedFileURLs.get(a);
      if (o) return o;
      if (f) {
        let d = f(a).toString();
        return this.memoizedFileURLs.set(a, d), d;
      } else
        throw new Error(
          "`map.absolute` option is not available in this PostCSS build"
        );
    }
    toUrl(a) {
      let o = this.memoizedURLs.get(a);
      if (o) return o;
      l === "\\" && (a = a.replace(/\\/g, "/"));
      let d = encodeURI(a).replace(/[#?]/g, encodeURIComponent);
      return this.memoizedURLs.set(a, d), d;
    }
  }
  return fr = n, fr;
}
var hr, ii;
function xt() {
  if (ii) return hr;
  ii = 1;
  let e = vt();
  class t extends e {
    constructor(i) {
      super(i), this.type = "comment";
    }
  }
  return hr = t, t.default = t, hr;
}
var pr, ni;
function Oe() {
  if (ni) return pr;
  ni = 1;
  let { isClean: e, my: t } = ss(), r = Ct(), i = xt(), s = vt(), l, f, m, u;
  function p(a) {
    return a.map((o) => (o.nodes && (o.nodes = p(o.nodes)), delete o.source, o));
  }
  function n(a) {
    if (a[e] = !1, a.proxyOf.nodes)
      for (let o of a.proxyOf.nodes)
        n(o);
  }
  class h extends s {
    append(...o) {
      for (let d of o) {
        let c = this.normalize(d, this.last);
        for (let g of c) this.proxyOf.nodes.push(g);
      }
      return this.markDirty(), this;
    }
    cleanRaws(o) {
      if (super.cleanRaws(o), this.nodes)
        for (let d of this.nodes) d.cleanRaws(o);
    }
    each(o) {
      if (!this.proxyOf.nodes) return;
      let d = this.getIterator(), c, g;
      for (; this.indexes[d] < this.proxyOf.nodes.length && (c = this.indexes[d], g = o(this.proxyOf.nodes[c], c), g !== !1); )
        this.indexes[d] += 1;
      return delete this.indexes[d], g;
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
        get(o, d) {
          return d === "proxyOf" ? o : o[d] ? d === "each" || typeof d == "string" && d.startsWith("walk") ? (...c) => o[d](
            ...c.map((g) => typeof g == "function" ? (v, b) => g(v.toProxy(), b) : g)
          ) : d === "every" || d === "some" ? (c) => o[d](
            (g, ...v) => c(g.toProxy(), ...v)
          ) : d === "root" ? () => o.root().toProxy() : d === "nodes" ? o.nodes.map((c) => c.toProxy()) : d === "first" || d === "last" ? o[d].toProxy() : o[d] : o[d];
        },
        set(o, d, c) {
          return o[d] === c || (o[d] = c, (d === "name" || d === "params" || d === "selector") && o.markDirty()), !0;
        }
      };
    }
    index(o) {
      return typeof o == "number" ? o : (o.proxyOf && (o = o.proxyOf), this.proxyOf.nodes.indexOf(o));
    }
    insertAfter(o, d) {
      let c = this.index(o), g = this.normalize(d, this.proxyOf.nodes[c]).reverse();
      c = this.index(o);
      for (let b of g) this.proxyOf.nodes.splice(c + 1, 0, b);
      let v;
      for (let b in this.indexes)
        v = this.indexes[b], c < v && (this.indexes[b] = v + g.length);
      return this.markDirty(), this;
    }
    insertBefore(o, d) {
      let c = this.index(o), g = c === 0 ? "prepend" : !1, v = this.normalize(d, this.proxyOf.nodes[c], g).reverse();
      c = this.index(o);
      for (let S of v) this.proxyOf.nodes.splice(c, 0, S);
      let b;
      for (let S in this.indexes)
        b = this.indexes[S], c <= b && (this.indexes[S] = b + v.length);
      return this.markDirty(), this;
    }
    normalize(o, d) {
      if (typeof o == "string")
        o = p(l(o).nodes);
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
        o = [new m(o)];
      else if (o.text)
        o = [new i(o)];
      else
        throw new Error("Unknown node type in node creation");
      return o.map((g) => (g[t] || h.rebuild(g), g = g.proxyOf, g.parent && g.parent.removeChild(g), g[e] && n(g), typeof g.raws.before > "u" && d && typeof d.raws.before < "u" && (g.raws.before = d.raws.before.replace(/\S/g, "")), g.parent = this.proxyOf, g));
    }
    prepend(...o) {
      o = o.reverse();
      for (let d of o) {
        let c = this.normalize(d, this.first, "prepend").reverse();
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
      let d;
      for (let c in this.indexes)
        d = this.indexes[c], d >= o && (this.indexes[c] = d - 1);
      return this.markDirty(), this;
    }
    replaceValues(o, d, c) {
      return c || (c = d, d = {}), this.walkDecls((g) => {
        d.props && !d.props.includes(g.prop) || d.fast && !g.value.includes(d.fast) || (g.value = g.value.replace(o, c));
      }), this.markDirty(), this;
    }
    some(o) {
      return this.nodes.some(o);
    }
    walk(o) {
      return this.each((d, c) => {
        let g;
        try {
          g = o(d, c);
        } catch (v) {
          throw d.addToError(v);
        }
        return g !== !1 && d.walk && (g = d.walk(o)), g;
      });
    }
    walkAtRules(o, d) {
      return d ? o instanceof RegExp ? this.walk((c, g) => {
        if (c.type === "atrule" && o.test(c.name))
          return d(c, g);
      }) : this.walk((c, g) => {
        if (c.type === "atrule" && c.name === o)
          return d(c, g);
      }) : (d = o, this.walk((c, g) => {
        if (c.type === "atrule")
          return d(c, g);
      }));
    }
    walkComments(o) {
      return this.walk((d, c) => {
        if (d.type === "comment")
          return o(d, c);
      });
    }
    walkDecls(o, d) {
      return d ? o instanceof RegExp ? this.walk((c, g) => {
        if (c.type === "decl" && o.test(c.prop))
          return d(c, g);
      }) : this.walk((c, g) => {
        if (c.type === "decl" && c.prop === o)
          return d(c, g);
      }) : (d = o, this.walk((c, g) => {
        if (c.type === "decl")
          return d(c, g);
      }));
    }
    walkRules(o, d) {
      return d ? o instanceof RegExp ? this.walk((c, g) => {
        if (c.type === "rule" && o.test(c.selector))
          return d(c, g);
      }) : this.walk((c, g) => {
        if (c.type === "rule" && c.selector === o)
          return d(c, g);
      }) : (d = o, this.walk((c, g) => {
        if (c.type === "rule")
          return d(c, g);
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
  return h.registerParse = (a) => {
    l = a;
  }, h.registerRule = (a) => {
    f = a;
  }, h.registerAtRule = (a) => {
    m = a;
  }, h.registerRoot = (a) => {
    u = a;
  }, pr = h, h.default = h, h.rebuild = (a) => {
    a.type === "atrule" ? Object.setPrototypeOf(a, m.prototype) : a.type === "rule" ? Object.setPrototypeOf(a, f.prototype) : a.type === "decl" ? Object.setPrototypeOf(a, r.prototype) : a.type === "comment" ? Object.setPrototypeOf(a, i.prototype) : a.type === "root" && Object.setPrototypeOf(a, u.prototype), a[t] = !0, a.nodes && a.nodes.forEach((o) => {
      h.rebuild(o);
    });
  }, pr;
}
var dr, oi;
function is() {
  if (oi) return dr;
  oi = 1;
  let e = Oe(), t, r;
  class i extends e {
    constructor(l) {
      super({ type: "document", ...l }), this.nodes || (this.nodes = []);
    }
    toResult(l = {}) {
      return new t(new r(), this, l).stringify();
    }
  }
  return i.registerLazyResult = (s) => {
    t = s;
  }, i.registerProcessor = (s) => {
    r = s;
  }, dr = i, i.default = i, dr;
}
var mr, ai;
function vn() {
  if (ai) return mr;
  ai = 1;
  let e = {};
  return mr = function(r) {
    e[r] || (e[r] = !0, typeof console < "u" && console.warn && console.warn(r));
  }, mr;
}
var gr, li;
function Cn() {
  if (li) return gr;
  li = 1;
  class e {
    constructor(r, i = {}) {
      if (this.type = "warning", this.text = r, i.node && i.node.source) {
        let s = i.node.rangeBy(i);
        this.line = s.start.line, this.column = s.start.column, this.endLine = s.end.line, this.endColumn = s.end.column;
      }
      for (let s in i) this[s] = i[s];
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
var yr, ui;
function ns() {
  if (ui) return yr;
  ui = 1;
  let e = Cn();
  class t {
    constructor(i, s, l) {
      this.processor = i, this.messages = [], this.root = s, this.opts = l, this.css = void 0, this.map = void 0;
    }
    toString() {
      return this.css;
    }
    warn(i, s = {}) {
      s.plugin || this.lastPlugin && this.lastPlugin.postcssPlugin && (s.plugin = this.lastPlugin.postcssPlugin);
      let l = new e(i, s);
      return this.messages.push(l), l;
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
var wr, ci;
function Ia() {
  if (ci) return wr;
  ci = 1;
  const e = 39, t = 34, r = 92, i = 47, s = 10, l = 32, f = 12, m = 9, u = 13, p = 91, n = 93, h = 40, a = 41, o = 123, d = 125, c = 59, g = 42, v = 58, b = 64, S = /[\t\n\f\r "#'()/;[\\\]{}]/g, R = /[\t\n\f\r !"#'():;@[\\\]{}]|\/(?=\*)/g, y = /.[\r\n"'(/\\]/, w = /[\da-f]/i;
  return wr = function(O, I = {}) {
    let E = O.css.valueOf(), k = I.ignoreErrors, N, x, ue, se, $, U, G, X, J, F, we = E.length, M = 0, de = [], ae = [];
    function Ue() {
      return M;
    }
    function Z(L) {
      throw O.error("Unclosed " + L, M);
    }
    function ce() {
      return ae.length === 0 && M >= we;
    }
    function Ce(L) {
      if (ae.length) return ae.pop();
      if (M >= we) return;
      let Y = L ? L.ignoreUnclosed : !1;
      switch (N = E.charCodeAt(M), N) {
        case s:
        case l:
        case m:
        case u:
        case f: {
          x = M;
          do
            x += 1, N = E.charCodeAt(x);
          while (N === l || N === s || N === m || N === u || N === f);
          F = ["space", E.slice(M, x)], M = x - 1;
          break;
        }
        case p:
        case n:
        case o:
        case d:
        case v:
        case c:
        case a: {
          let B = String.fromCharCode(N);
          F = [B, B, M];
          break;
        }
        case h: {
          if (X = de.length ? de.pop()[1] : "", J = E.charCodeAt(M + 1), X === "url" && J !== e && J !== t && J !== l && J !== s && J !== m && J !== f && J !== u) {
            x = M;
            do {
              if (U = !1, x = E.indexOf(")", x + 1), x === -1)
                if (k || Y) {
                  x = M;
                  break;
                } else
                  Z("bracket");
              for (G = x; E.charCodeAt(G - 1) === r; )
                G -= 1, U = !U;
            } while (U);
            F = ["brackets", E.slice(M, x + 1), M, x], M = x;
          } else
            x = E.indexOf(")", M + 1), se = E.slice(M, x + 1), x === -1 || y.test(se) ? F = ["(", "(", M] : (F = ["brackets", se, M, x], M = x);
          break;
        }
        case e:
        case t: {
          ue = N === e ? "'" : '"', x = M;
          do {
            if (U = !1, x = E.indexOf(ue, x + 1), x === -1)
              if (k || Y) {
                x = M + 1;
                break;
              } else
                Z("string");
            for (G = x; E.charCodeAt(G - 1) === r; )
              G -= 1, U = !U;
          } while (U);
          F = ["string", E.slice(M, x + 1), M, x], M = x;
          break;
        }
        case b: {
          S.lastIndex = M + 1, S.test(E), S.lastIndex === 0 ? x = E.length - 1 : x = S.lastIndex - 2, F = ["at-word", E.slice(M, x + 1), M, x], M = x;
          break;
        }
        case r: {
          for (x = M, $ = !0; E.charCodeAt(x + 1) === r; )
            x += 1, $ = !$;
          if (N = E.charCodeAt(x + 1), $ && N !== i && N !== l && N !== s && N !== m && N !== u && N !== f && (x += 1, w.test(E.charAt(x)))) {
            for (; w.test(E.charAt(x + 1)); )
              x += 1;
            E.charCodeAt(x + 1) === l && (x += 1);
          }
          F = ["word", E.slice(M, x + 1), M, x], M = x;
          break;
        }
        default: {
          N === i && E.charCodeAt(M + 1) === g ? (x = E.indexOf("*/", M + 2) + 1, x === 0 && (k || Y ? x = E.length : Z("comment")), F = ["comment", E.slice(M, x + 1), M, x], M = x) : (R.lastIndex = M + 1, R.test(E), R.lastIndex === 0 ? x = E.length - 1 : x = R.lastIndex - 2, F = ["word", E.slice(M, x + 1), M, x], de.push(F), M = x);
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
      nextToken: Ce,
      position: Ue
    };
  }, wr;
}
var br, fi;
function os() {
  if (fi) return br;
  fi = 1;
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
  return br = t, t.default = t, e.registerAtRule(t), br;
}
var Sr, hi;
function Ge() {
  if (hi) return Sr;
  hi = 1;
  let e = Oe(), t, r;
  class i extends e {
    constructor(l) {
      super(l), this.type = "root", this.nodes || (this.nodes = []);
    }
    normalize(l, f, m) {
      let u = super.normalize(l);
      if (f) {
        if (m === "prepend")
          this.nodes.length > 1 ? f.raws.before = this.nodes[1].raws.before : delete f.raws.before;
        else if (this.first !== f)
          for (let p of u)
            p.raws.before = f.raws.before;
      }
      return u;
    }
    removeChild(l, f) {
      let m = this.index(l);
      return !f && m === 0 && this.nodes.length > 1 && (this.nodes[1].raws.before = this.nodes[m].raws.before), super.removeChild(l);
    }
    toResult(l = {}) {
      return new t(new r(), this, l).stringify();
    }
  }
  return i.registerLazyResult = (s) => {
    t = s;
  }, i.registerProcessor = (s) => {
    r = s;
  }, Sr = i, i.default = i, e.registerRoot(i), Sr;
}
var vr, pi;
function Rn() {
  if (pi) return vr;
  pi = 1;
  let e = {
    comma(t) {
      return e.split(t, [","], !0);
    },
    space(t) {
      let r = [" ", `
`, "	"];
      return e.split(t, r);
    },
    split(t, r, i) {
      let s = [], l = "", f = !1, m = 0, u = !1, p = "", n = !1;
      for (let h of t)
        n ? n = !1 : h === "\\" ? n = !0 : u ? h === p && (u = !1) : h === '"' || h === "'" ? (u = !0, p = h) : h === "(" ? m += 1 : h === ")" ? m > 0 && (m -= 1) : m === 0 && r.includes(h) && (f = !0), f ? (l !== "" && s.push(l.trim()), l = "", f = !1) : l += h;
      return (i || l !== "") && s.push(l.trim()), s;
    }
  };
  return vr = e, e.default = e, vr;
}
var Cr, di;
function as() {
  if (di) return Cr;
  di = 1;
  let e = Oe(), t = Rn();
  class r extends e {
    constructor(s) {
      super(s), this.type = "rule", this.nodes || (this.nodes = []);
    }
    get selectors() {
      return t.comma(this.selector);
    }
    set selectors(s) {
      let l = this.selector ? this.selector.match(/,\s*/) : null, f = l ? l[0] : "," + this.raw("between", "beforeOpen");
      this.selector = s.join(f);
    }
  }
  return Cr = r, r.default = r, e.registerRule(r), Cr;
}
var Rr, mi;
function Aa() {
  if (mi) return Rr;
  mi = 1;
  let e = Ct(), t = Ia(), r = xt(), i = os(), s = Ge(), l = as();
  const f = {
    empty: !0,
    space: !0
  };
  function m(p) {
    for (let n = p.length - 1; n >= 0; n--) {
      let h = p[n], a = h[3] || h[2];
      if (a) return a;
    }
  }
  class u {
    constructor(n) {
      this.input = n, this.root = new s(), this.current = this.root, this.spaces = "", this.semicolon = !1, this.createTokenizer(), this.root.source = { input: n, start: { column: 1, line: 1, offset: 0 } };
    }
    atrule(n) {
      let h = new i();
      h.name = n[1].slice(1), h.name === "" && this.unnamedAtrule(h, n), this.init(h, n[2]);
      let a, o, d, c = !1, g = !1, v = [], b = [];
      for (; !this.tokenizer.endOfFile(); ) {
        if (n = this.tokenizer.nextToken(), a = n[0], a === "(" || a === "[" ? b.push(a === "(" ? ")" : "]") : a === "{" && b.length > 0 ? b.push("}") : a === b[b.length - 1] && b.pop(), b.length === 0)
          if (a === ";") {
            h.source.end = this.getPosition(n[2]), h.source.end.offset++, this.semicolon = !0;
            break;
          } else if (a === "{") {
            g = !0;
            break;
          } else if (a === "}") {
            if (v.length > 0) {
              for (d = v.length - 1, o = v[d]; o && o[0] === "space"; )
                o = v[--d];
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
      let a = 0, o;
      for (let d = h - 1; d >= 0 && (o = n[d], !(o[0] !== "space" && (a += 1, a === 2))); d--)
        ;
      throw this.input.error(
        "Missed semicolon",
        o[0] === "word" ? o[3] + 1 : o[2]
      );
    }
    colon(n) {
      let h = 0, a, o, d;
      for (let [c, g] of n.entries()) {
        if (a = g, o = a[0], o === "(" && (h += 1), o === ")" && (h -= 1), h === 0 && o === ":")
          if (!d)
            this.doubleColon(a);
          else {
            if (d[0] === "word" && d[1] === "progid")
              continue;
            return c;
          }
        d = a;
      }
      return !1;
    }
    comment(n) {
      let h = new r();
      this.init(h, n[2]), h.source.end = this.getPosition(n[3] || n[2]), h.source.end.offset++;
      let a = n[1].slice(2, -2);
      if (/^\s*$/.test(a))
        h.text = "", h.raws.left = a, h.raws.right = "";
      else {
        let o = a.match(/^(\s*)([^]*\S)(\s*)$/);
        h.text = o[2], h.raws.left = o[1], h.raws.right = o[3];
      }
    }
    createTokenizer() {
      this.tokenizer = t(this.input);
    }
    decl(n, h) {
      let a = new e();
      this.init(a, n[0][2]);
      let o = n[n.length - 1];
      for (o[0] === ";" && (this.semicolon = !0, n.pop()), a.source.end = this.getPosition(
        o[3] || o[2] || m(n)
      ), a.source.end.offset++; n[0][0] !== "word"; )
        n.length === 1 && this.unknownWord(n), a.raws.before += n.shift()[1];
      for (a.source.start = this.getPosition(n[0][2]), a.prop = ""; n.length; ) {
        let b = n[0][0];
        if (b === ":" || b === "space" || b === "comment")
          break;
        a.prop += n.shift()[1];
      }
      a.raws.between = "";
      let d;
      for (; n.length; )
        if (d = n.shift(), d[0] === ":") {
          a.raws.between += d[1];
          break;
        } else
          d[0] === "word" && /\w/.test(d[1]) && this.unknownWord([d]), a.raws.between += d[1];
      (a.prop[0] === "_" || a.prop[0] === "*") && (a.raws.before += a.prop[0], a.prop = a.prop.slice(1));
      let c = [], g;
      for (; n.length && (g = n[0][0], !(g !== "space" && g !== "comment")); )
        c.push(n.shift());
      this.precheckMissedSemicolon(n);
      for (let b = n.length - 1; b >= 0; b--) {
        if (d = n[b], d[1].toLowerCase() === "!important") {
          a.important = !0;
          let S = this.stringFrom(n, b);
          S = this.spacesFromEnd(n) + S, S !== " !important" && (a.raws.important = S);
          break;
        } else if (d[1].toLowerCase() === "important") {
          let S = n.slice(0), R = "";
          for (let y = b; y > 0; y--) {
            let w = S[y][0];
            if (R.trim().indexOf("!") === 0 && w !== "space")
              break;
            R = S.pop()[1] + R;
          }
          R.trim().indexOf("!") === 0 && (a.important = !0, a.raws.important = R, n = S);
        }
        if (d[0] !== "space" && d[0] !== "comment")
          break;
      }
      n.some((b) => b[0] !== "space" && b[0] !== "comment") && (a.raws.between += c.map((b) => b[1]).join(""), c = []), this.raw(a, "value", c.concat(n), h), a.value.includes(":") && !h && this.checkMissedSemicolon(n);
    }
    doubleColon(n) {
      throw this.input.error(
        "Double colon",
        { offset: n[2] },
        { offset: n[2] + n[1].length }
      );
    }
    emptyRule(n) {
      let h = new l();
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
      let h = !1, a = null, o = !1, d = null, c = [], g = n[1].startsWith("--"), v = [], b = n;
      for (; b; ) {
        if (a = b[0], v.push(b), a === "(" || a === "[")
          d || (d = b), c.push(a === "(" ? ")" : "]");
        else if (g && o && a === "{")
          d || (d = b), c.push("}");
        else if (c.length === 0)
          if (a === ";")
            if (o) {
              this.decl(v, g);
              return;
            } else
              break;
          else if (a === "{") {
            this.rule(v);
            return;
          } else if (a === "}") {
            this.tokenizer.back(v.pop()), h = !0;
            break;
          } else a === ":" && (o = !0);
        else a === c[c.length - 1] && (c.pop(), c.length === 0 && (d = null));
        b = this.tokenizer.nextToken();
      }
      if (this.tokenizer.endOfFile() && (h = !0), c.length > 0 && this.unclosedBracket(d), h && o) {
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
    raw(n, h, a, o) {
      let d, c, g = a.length, v = "", b = !0, S, R;
      for (let y = 0; y < g; y += 1)
        d = a[y], c = d[0], c === "space" && y === g - 1 && !o ? b = !1 : c === "comment" ? (R = a[y - 1] ? a[y - 1][0] : "empty", S = a[y + 1] ? a[y + 1][0] : "empty", !f[R] && !f[S] ? v.slice(-1) === "," ? b = !1 : v += d[1] : b = !1) : v += d[1];
      if (!b) {
        let y = a.reduce((w, C) => w + C[1], "");
        n.raws[h] = { raw: y, value: v };
      }
      n[h] = v;
    }
    rule(n) {
      n.pop();
      let h = new l();
      this.init(h, n[0][2]), h.raws.between = this.spacesAndCommentsFromEnd(n), this.raw(h, "selector", n), this.current = h;
    }
    spacesAndCommentsFromEnd(n) {
      let h, a = "";
      for (; n.length && (h = n[n.length - 1][0], !(h !== "space" && h !== "comment")); )
        a = n.pop()[1] + a;
      return a;
    }
    // Errors
    spacesAndCommentsFromStart(n) {
      let h, a = "";
      for (; n.length && (h = n[0][0], !(h !== "space" && h !== "comment")); )
        a += n.shift()[1];
      return a;
    }
    spacesFromEnd(n) {
      let h, a = "";
      for (; n.length && (h = n[n.length - 1][0], h === "space"); )
        a = n.pop()[1] + a;
      return a;
    }
    stringFrom(n, h) {
      let a = "";
      for (let o = h; o < n.length; o++)
        a += n[o][1];
      return n.splice(h, n.length - h), a;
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
  return Rr = u, Rr;
}
var xr, gi;
function ls() {
  if (gi) return xr;
  gi = 1;
  let e = Oe(), t = Aa(), r = Rt();
  function i(s, l) {
    let f = new r(s, l), m = new t(f);
    try {
      m.parse();
    } catch (u) {
      throw process.env.NODE_ENV !== "production" && u.name === "CssSyntaxError" && l && l.from && (/\.scss$/i.test(l.from) ? u.message += `
You tried to parse SCSS with the standard CSS parser; try again with the postcss-scss parser` : /\.sass/i.test(l.from) ? u.message += `
You tried to parse Sass with the standard CSS parser; try again with the postcss-sass parser` : /\.less$/i.test(l.from) && (u.message += `
You tried to parse Less with the standard CSS parser; try again with the postcss-less parser`)), u;
    }
    return m.root;
  }
  return xr = i, i.default = i, e.registerParse(i), xr;
}
var Or, yi;
function xn() {
  if (yi) return Or;
  yi = 1;
  let { isClean: e, my: t } = ss(), r = Sn(), i = St(), s = Oe(), l = is(), f = vn(), m = ns(), u = ls(), p = Ge();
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
  }, a = {
    Once: !0,
    postcssPlugin: !0,
    prepare: !0
  }, o = 0;
  function d(R) {
    return typeof R == "object" && typeof R.then == "function";
  }
  function c(R) {
    let y = !1, w = n[R.type];
    return R.type === "decl" ? y = R.prop.toLowerCase() : R.type === "atrule" && (y = R.name.toLowerCase()), y && R.append ? [
      w,
      w + "-" + y,
      o,
      w + "Exit",
      w + "Exit-" + y
    ] : y ? [w, w + "-" + y, w + "Exit", w + "Exit-" + y] : R.append ? [w, o, w + "Exit"] : [w, w + "Exit"];
  }
  function g(R) {
    let y;
    return R.type === "document" ? y = ["Document", o, "DocumentExit"] : R.type === "root" ? y = ["Root", o, "RootExit"] : y = c(R), {
      eventIndex: 0,
      events: y,
      iterator: 0,
      node: R,
      visitorIndex: 0,
      visitors: []
    };
  }
  function v(R) {
    return R[e] = !1, R.nodes && R.nodes.forEach((y) => v(y)), R;
  }
  let b = {};
  class S {
    constructor(y, w, C) {
      this.stringified = !1, this.processed = !1;
      let O;
      if (typeof w == "object" && w !== null && (w.type === "root" || w.type === "document"))
        O = v(w);
      else if (w instanceof S || w instanceof m)
        O = v(w.root), w.map && (typeof C.map > "u" && (C.map = {}), C.map.inline || (C.map.inline = !1), C.map.prev = w.map);
      else {
        let I = u;
        C.syntax && (I = C.syntax.parse), C.parser && (I = C.parser), I.parse && (I = I.parse);
        try {
          O = I(w, C);
        } catch (E) {
          this.processed = !0, this.error = E;
        }
        O && !O[t] && s.rebuild(O);
      }
      this.result = new m(y, O, C), this.helpers = { ...b, postcss: b, result: this.result }, this.plugins = this.processor.plugins.map((I) => typeof I == "object" && I.prepare ? { ...I, ...I.prepare(this.result) } : I);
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
            if (!a[C])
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
        if (d(C))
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
            if (d(C))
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
            return d(w[0]) ? Promise.all(w) : w;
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
      let O = new r(w, this.result.root, this.result.opts).generate();
      return this.result.css = O[0], this.result.map = O[1], this.result;
    }
    sync() {
      if (this.error) throw this.error;
      if (this.processed) return this.result;
      if (this.processed = !0, this.processing)
        throw this.getAsyncError();
      for (let y of this.plugins) {
        let w = this.runOnRoot(y);
        if (d(w))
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
        if (d(I))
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
  return S.registerPostcss = (R) => {
    b = R;
  }, Or = S, S.default = S, p.registerLazyResult(S), l.registerLazyResult(S), Or;
}
var Er, wi;
function Na() {
  if (wi) return Er;
  wi = 1;
  let e = Sn(), t = St(), r = vn(), i = ls();
  const s = ns();
  class l {
    constructor(m, u, p) {
      u = u.toString(), this.stringified = !1, this._processor = m, this._css = u, this._opts = p, this._map = void 0;
      let n, h = t;
      this.result = new s(this._processor, n, this._opts), this.result.css = u;
      let a = this;
      Object.defineProperty(this.result, "root", {
        get() {
          return a.root;
        }
      });
      let o = new e(h, n, this._opts, u);
      if (o.isMap()) {
        let [d, c] = o.generate();
        d && (this.result.css = d), c && (this.result.map = c);
      } else
        o.clearAnnotation(), this.result.css = o.css;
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
    then(m, u) {
      return process.env.NODE_ENV !== "production" && ("from" in this._opts || r(
        "Without `from` option PostCSS could generate wrong source map and will not find Browserslist config. Set it to CSS file path or to `undefined` to prevent this warning."
      )), this.async().then(m, u);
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
      let m, u = i;
      try {
        m = u(this._css, this._opts);
      } catch (p) {
        this.error = p;
      }
      if (this.error)
        throw this.error;
      return this._root = m, m;
    }
    get [Symbol.toStringTag]() {
      return "NoWorkResult";
    }
  }
  return Er = l, l.default = l, Er;
}
var Mr, bi;
function ka() {
  if (bi) return Mr;
  bi = 1;
  let e = Na(), t = xn(), r = is(), i = Ge();
  class s {
    constructor(f = []) {
      this.version = "8.4.38", this.plugins = this.normalize(f);
    }
    normalize(f) {
      let m = [];
      for (let u of f)
        if (u.postcss === !0 ? u = u() : u.postcss && (u = u.postcss), typeof u == "object" && Array.isArray(u.plugins))
          m = m.concat(u.plugins);
        else if (typeof u == "object" && u.postcssPlugin)
          m.push(u);
        else if (typeof u == "function")
          m.push(u);
        else if (typeof u == "object" && (u.parse || u.stringify)) {
          if (process.env.NODE_ENV !== "production")
            throw new Error(
              "PostCSS syntaxes cannot be used as plugins. Instead, please use one of the syntax/parser/stringifier options as outlined in your PostCSS runner documentation."
            );
        } else
          throw new Error(u + " is not a PostCSS plugin");
      return m;
    }
    process(f, m = {}) {
      return !this.plugins.length && !m.parser && !m.stringifier && !m.syntax ? new e(this, f, m) : new t(this, f, m);
    }
    use(f) {
      return this.plugins = this.plugins.concat(this.normalize([f])), this;
    }
  }
  return Mr = s, s.default = s, i.registerProcessor(s), r.registerProcessor(s), Mr;
}
var Ir, Si;
function La() {
  if (Si) return Ir;
  Si = 1;
  let e = Ct(), t = bn(), r = xt(), i = os(), s = Rt(), l = Ge(), f = as();
  function m(u, p) {
    if (Array.isArray(u)) return u.map((a) => m(a));
    let { inputs: n, ...h } = u;
    if (n) {
      p = [];
      for (let a of n) {
        let o = { ...a, __proto__: s.prototype };
        o.map && (o.map = {
          ...o.map,
          __proto__: t.prototype
        }), p.push(o);
      }
    }
    if (h.nodes && (h.nodes = u.nodes.map((a) => m(a, p))), h.source) {
      let { inputId: a, ...o } = h.source;
      h.source = o, a != null && (h.source.input = p[a]);
    }
    if (h.type === "root")
      return new l(h);
    if (h.type === "decl")
      return new e(h);
    if (h.type === "rule")
      return new f(h);
    if (h.type === "comment")
      return new r(h);
    if (h.type === "atrule")
      return new i(h);
    throw new Error("Unknown node type: " + u.type);
  }
  return Ir = m, m.default = m, Ir;
}
var Ar, vi;
function Pa() {
  if (vi) return Ar;
  vi = 1;
  let e = rs(), t = Ct(), r = xn(), i = Oe(), s = ka(), l = St(), f = La(), m = is(), u = Cn(), p = xt(), n = os(), h = ns(), a = Rt(), o = ls(), d = Rn(), c = as(), g = Ge(), v = vt();
  function b(...S) {
    return S.length === 1 && Array.isArray(S[0]) && (S = S[0]), new s(S);
  }
  return b.plugin = function(R, y) {
    let w = !1;
    function C(...I) {
      console && console.warn && !w && (w = !0, console.warn(
        R + `: postcss.plugin was deprecated. Migration guide:
https://evilmartians.com/chronicles/postcss-8-plugin-migration`
      ), process.env.LANG && process.env.LANG.startsWith("cn") && console.warn(
        R + `: 里面 postcss.plugin 被弃用. 迁移指南:
https://www.w3ctech.com/topic/2226`
      ));
      let E = y(...I);
      return E.postcssPlugin = R, E.postcssVersion = new s().version, E;
    }
    let O;
    return Object.defineProperty(C, "postcss", {
      get() {
        return O || (O = C()), O;
      }
    }), C.process = function(I, E, k) {
      return b([C(k)]).process(I, E);
    }, C;
  }, b.stringify = l, b.parse = o, b.fromJSON = f, b.list = d, b.comment = (S) => new p(S), b.atRule = (S) => new n(S), b.decl = (S) => new t(S), b.rule = (S) => new c(S), b.root = (S) => new g(S), b.document = (S) => new m(S), b.CssSyntaxError = e, b.Declaration = t, b.Container = i, b.Processor = s, b.Document = m, b.Comment = p, b.Warning = u, b.AtRule = n, b.Result = h, b.Input = a, b.Rule = c, b.Root = g, b.Node = v, r.registerPostcss(b), Ar = b, b.default = b, Ar;
}
var Ta = Pa();
const q = /* @__PURE__ */ Ca(Ta);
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
    let r = this.firstChild;
    for (; r; )
      t.push(r), r = r.nextSibling;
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
const Ci = {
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
}, Ri = {
  Node: ["contains", "getRootNode"],
  ShadowRoot: ["getSelection"],
  Element: [],
  MutationObserver: ["constructor"]
}, rt = {}, On = {}, _a = () => !!globalThis.Zone;
function cs(e) {
  if (rt[e])
    return rt[e];
  const t = globalThis[e], r = t.prototype, i = e in Ci ? Ci[e] : void 0, s = !!(i && // @ts-expect-error 2345
  i.every(
    (m) => {
      var u, p;
      return !!((p = (u = Object.getOwnPropertyDescriptor(r, m)) == null ? void 0 : u.get) != null && p.toString().includes("[native code]"));
    }
  )), l = e in Ri ? Ri[e] : void 0, f = !!(l && l.every(
    // @ts-expect-error 2345
    (m) => {
      var u;
      return typeof r[m] == "function" && ((u = r[m]) == null ? void 0 : u.toString().includes("[native code]"));
    }
  ));
  if (s && f && !_a())
    return rt[e] = t.prototype, t.prototype;
  try {
    const m = document.createElement("iframe");
    m.style.display = "none", document.body.appendChild(m);
    const u = m.contentWindow;
    if (!u) return t.prototype;
    const p = u[e].prototype;
    if (!p)
      return m.remove(), r;
    const n = navigator.userAgent;
    return n.includes("Safari") && !n.includes("Chrome") ? (m.classList.add("rr-block"), m.setAttribute("__rrwebUntaintedMutationObserver", ""), On[e] = () => m.remove()) : m.remove(), rt[e] = p;
  } catch {
    return r;
  }
}
const Nr = {};
function oe(e, t, r) {
  var i, s;
  const l = (i = Nr[e]) == null ? void 0 : i[r];
  if (l) return l.call(t);
  const f = cs(e), m = (s = Object.getOwnPropertyDescriptor(
    f,
    r
  )) == null ? void 0 : s.get;
  return m ? ((Nr[e] || (Nr[e] = {}))[r] = m, m.call(t)) : t[r];
}
const kr = {};
function En(e, t, r) {
  const i = `${e}.${String(r)}`;
  if (kr[i])
    return kr[i].bind(
      t
    );
  const l = cs(e)[r];
  return typeof l != "function" ? t[r] : (kr[i] = l, l.bind(t));
}
function Da(e) {
  return oe("Node", e, "ownerDocument");
}
function Ua(e) {
  return oe("Node", e, "childNodes");
}
function $a(e) {
  return oe("Node", e, "parentNode");
}
function Fa(e) {
  return oe("Node", e, "parentElement");
}
function Ba(e) {
  return oe("Node", e, "textContent");
}
function za(e) {
  return oe("Node", e, "firstChild");
}
function Wa(e) {
  return oe("Node", e, "lastChild");
}
function ja(e) {
  return oe("Node", e, "nextSibling");
}
function qa(e) {
  return oe("Node", e, "previousSibling");
}
function Ha(e, t) {
  return En("Node", e, "contains")(t);
}
function Va(e) {
  return En("Node", e, "getRootNode")();
}
function Ga(e) {
  return !e || !("host" in e) ? null : oe("ShadowRoot", e, "host");
}
function Ja(e) {
  return e.styleSheets;
}
function Ya(e) {
  return !e || !("shadowRoot" in e) ? null : oe("Element", e, "shadowRoot");
}
function Ka(e, t) {
  return oe("Element", e, "querySelector")(t);
}
function Xa(e, t) {
  return oe("Element", e, "querySelectorAll")(t);
}
function Mn() {
  return [
    cs("MutationObserver").constructor,
    On.MutationObserver ?? (() => {
    })
  ];
}
let We = Date.now;
/* @__PURE__ */ /[1-9][0-9]{12}/.test(Date.now().toString()) || (We = () => (/* @__PURE__ */ new Date()).getTime());
function Ee(e, t, r) {
  try {
    if (!(t in e))
      return () => {
      };
    const i = e[t], s = r(i);
    return typeof s == "function" && (s.prototype = s.prototype || {}, Object.defineProperties(s, {
      __rrweb_original__: {
        enumerable: !1,
        value: i
      }
    })), e[t] = s, () => {
      e[t] = i;
    };
  } catch {
    return () => {
    };
  }
}
const P = {
  ownerDocument: Da,
  childNodes: Ua,
  parentNode: $a,
  parentElement: Fa,
  textContent: Ba,
  firstChild: za,
  lastChild: Wa,
  nextSibling: ja,
  previousSibling: qa,
  contains: Ha,
  getRootNode: Va,
  host: Ga,
  styleSheets: Ja,
  shadowRoot: Ya,
  querySelector: Ka,
  querySelectorAll: Xa,
  nowTimestamp: We,
  mutationObserverCtor: Mn,
  patch: Ee
};
function ee(e, t, r = document) {
  const i = { capture: !0, passive: !0 };
  return r.addEventListener(e, t, i), () => r.removeEventListener(e, t, i);
}
const Ae = `Please stop import mirror directly. Instead of that,\r
now you can use replayer.getMirror() to access the mirror instance of a replayer,\r
or you can use record.mirror to access the mirror instance during recording.`;
let xi = {
  map: {},
  getId() {
    return console.error(Ae), -1;
  },
  getNode() {
    return console.error(Ae), null;
  },
  removeNodeFromMap() {
    console.error(Ae);
  },
  has() {
    return console.error(Ae), !1;
  },
  reset() {
    console.error(Ae);
  }
};
typeof window < "u" && window.Proxy && window.Reflect && (xi = new Proxy(xi, {
  get(e, t, r) {
    return t === "map" && console.error(Ae), Reflect.get(e, t, r);
  }
}));
function je(e, t, r = {}) {
  let i = null, s = 0;
  return function(...l) {
    const f = Date.now();
    !s && r.leading === !1 && (s = f);
    const m = t - (f - s), u = this;
    m <= 0 || m > t ? (i && (clearTimeout(i), i = null), s = f, e.apply(u, l)) : !i && r.trailing !== !1 && (i = setTimeout(() => {
      s = r.leading === !1 ? 0 : Date.now(), i = null, e.apply(u, l);
    }, m));
  };
}
function Ot(e, t, r, i, s = window) {
  const l = s.Object.getOwnPropertyDescriptor(e, t);
  return s.Object.defineProperty(
    e,
    t,
    i ? r : {
      set(f) {
        setTimeout(() => {
          r.set.call(this, f);
        }, 0), l && l.set && l.set.call(this, f);
      }
    }
  ), () => Ot(e, t, l || {}, !0);
}
function In(e) {
  var t, r, i, s;
  const l = e.document;
  return {
    left: l.scrollingElement ? l.scrollingElement.scrollLeft : e.pageXOffset !== void 0 ? e.pageXOffset : l.documentElement.scrollLeft || l?.body && ((t = P.parentElement(l.body)) == null ? void 0 : t.scrollLeft) || ((r = l?.body) == null ? void 0 : r.scrollLeft) || 0,
    top: l.scrollingElement ? l.scrollingElement.scrollTop : e.pageYOffset !== void 0 ? e.pageYOffset : l?.documentElement.scrollTop || l?.body && ((i = P.parentElement(l.body)) == null ? void 0 : i.scrollTop) || ((s = l?.body) == null ? void 0 : s.scrollTop) || 0
  };
}
function An() {
  return window.innerHeight || document.documentElement && document.documentElement.clientHeight || document.body && document.body.clientHeight;
}
function Nn() {
  return window.innerWidth || document.documentElement && document.documentElement.clientWidth || document.body && document.body.clientWidth;
}
function kn(e) {
  return e ? e.nodeType === e.ELEMENT_NODE ? e : P.parentElement(e) : null;
}
function te(e, t, r, i) {
  if (!e)
    return !1;
  const s = kn(e);
  if (!s)
    return !1;
  try {
    if (typeof t == "string") {
      if (s.classList.contains(t) || i && s.closest("." + t) !== null) return !0;
    } else if (ht(s, t, i)) return !0;
  } catch {
  }
  return !!(r && (s.matches(r) || i && s.closest(r) !== null));
}
function Qa(e, t) {
  return t.getId(e) !== -1;
}
function Lr(e, t, r) {
  return e.tagName === "TITLE" && r.headTitleMutations ? !0 : t.getId(e) === ft;
}
function Ln(e, t) {
  if ($e(e))
    return !1;
  const r = t.getId(e);
  if (!t.has(r))
    return !0;
  const i = P.parentNode(e);
  return i && i.nodeType === e.DOCUMENT_NODE ? !1 : i ? Ln(i, t) : !0;
}
function Fr(e) {
  return !!e.changedTouches;
}
function Za(e = window) {
  "NodeList" in e && !e.NodeList.prototype.forEach && (e.NodeList.prototype.forEach = Array.prototype.forEach), "DOMTokenList" in e && !e.DOMTokenList.prototype.forEach && (e.DOMTokenList.prototype.forEach = Array.prototype.forEach);
}
function Pn(e, t) {
  return !!(e.nodeName === "IFRAME" && t.getMeta(e));
}
function Tn(e, t) {
  return !!(e.nodeName === "LINK" && e.nodeType === e.ELEMENT_NODE && e.getAttribute && e.getAttribute("rel") === "stylesheet" && t.getMeta(e));
}
function Br(e) {
  return e ? e instanceof us && "shadowRoot" in e ? !!e.shadowRoot : !!P.shadowRoot(e) : !1;
}
class el {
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
    let i;
    return r === void 0 ? i = this.id++ : i = r, this.styleIDMap.set(t, i), this.idStyleMap.set(i, t), i;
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
function _n(e) {
  var t;
  let r = null;
  return "getRootNode" in e && ((t = P.getRootNode(e)) == null ? void 0 : t.nodeType) === Node.DOCUMENT_FRAGMENT_NODE && P.host(P.getRootNode(e)) && (r = P.host(P.getRootNode(e))), r;
}
function tl(e) {
  let t = e, r;
  for (; r = _n(t); )
    t = r;
  return t;
}
function rl(e) {
  const t = P.ownerDocument(e);
  if (!t) return !1;
  const r = tl(e);
  return P.contains(t, r);
}
function Dn(e) {
  const t = P.ownerDocument(e);
  return t ? P.contains(t, e) || rl(e) : !1;
}
var D = /* @__PURE__ */ ((e) => (e[e.DomContentLoaded = 0] = "DomContentLoaded", e[e.Load = 1] = "Load", e[e.FullSnapshot = 2] = "FullSnapshot", e[e.IncrementalSnapshot = 3] = "IncrementalSnapshot", e[e.Meta = 4] = "Meta", e[e.Custom = 5] = "Custom", e[e.Plugin = 6] = "Plugin", e[e.Asset = 7] = "Asset", e))(D || {}), T = /* @__PURE__ */ ((e) => (e[e.Mutation = 0] = "Mutation", e[e.MouseMove = 1] = "MouseMove", e[e.MouseInteraction = 2] = "MouseInteraction", e[e.Scroll = 3] = "Scroll", e[e.ViewportResize = 4] = "ViewportResize", e[e.Input = 5] = "Input", e[e.TouchMove = 6] = "TouchMove", e[e.MediaInteraction = 7] = "MediaInteraction", e[e.StyleSheetRule = 8] = "StyleSheetRule", e[e.CanvasMutation = 9] = "CanvasMutation", e[e.Font = 10] = "Font", e[e.Log = 11] = "Log", e[e.Drag = 12] = "Drag", e[e.StyleDeclaration = 13] = "StyleDeclaration", e[e.Selection = 14] = "Selection", e[e.AdoptedStyleSheet = 15] = "AdoptedStyleSheet", e[e.CustomElement = 16] = "CustomElement", e))(T || {}), re = /* @__PURE__ */ ((e) => (e[e.MouseUp = 0] = "MouseUp", e[e.MouseDown = 1] = "MouseDown", e[e.Click = 2] = "Click", e[e.ContextMenu = 3] = "ContextMenu", e[e.DblClick = 4] = "DblClick", e[e.Focus = 5] = "Focus", e[e.Blur = 6] = "Blur", e[e.TouchStart = 7] = "TouchStart", e[e.TouchMove_Departed = 8] = "TouchMove_Departed", e[e.TouchEnd = 9] = "TouchEnd", e[e.TouchCancel = 10] = "TouchCancel", e))(re || {}), ye = /* @__PURE__ */ ((e) => (e[e.Mouse = 0] = "Mouse", e[e.Pen = 1] = "Pen", e[e.Touch = 2] = "Touch", e))(ye || {}), _e = /* @__PURE__ */ ((e) => (e[e["2D"] = 0] = "2D", e[e.WebGL = 1] = "WebGL", e[e.WebGL2 = 2] = "WebGL2", e))(_e || {}), Ne = /* @__PURE__ */ ((e) => (e[e.Play = 0] = "Play", e[e.Pause = 1] = "Pause", e[e.Seeked = 2] = "Seeked", e[e.VolumeChange = 3] = "VolumeChange", e[e.RateChange = 4] = "RateChange", e))(Ne || {}), Un = /* @__PURE__ */ ((e) => (e[e.Document = 0] = "Document", e[e.DocumentType = 1] = "DocumentType", e[e.Element = 2] = "Element", e[e.Text = 3] = "Text", e[e.CDATA = 4] = "CDATA", e[e.Comment = 5] = "Comment", e))(Un || {});
const Oi = (e, t) => `${e}@${t}`;
class sl {
  constructor() {
    A(this, "frozen", !1), A(this, "locked", !1), A(this, "texts", []), A(this, "attributes", []), A(this, "attributeMap", /* @__PURE__ */ new WeakMap()), A(this, "removes", []), A(this, "mapRemoves", []), A(this, "movedMap", {}), A(this, "addedSet", /* @__PURE__ */ new Set()), A(this, "movedSet", /* @__PURE__ */ new Set()), A(this, "droppedSet", /* @__PURE__ */ new Set()), A(this, "removesSubTreeCache", /* @__PURE__ */ new Set()), A(this, "mutationCb"), A(this, "blockClass"), A(this, "blockSelector"), A(this, "maskTextClass"), A(this, "maskTextSelector"), A(this, "inlineStylesheet"), A(this, "maskInputOptions"), A(this, "maskTextFn"), A(this, "maskInputFn"), A(this, "keepIframeSrcFn"), A(this, "recordCanvas"), A(this, "inlineImages"), A(this, "slimDOMOptions"), A(this, "dataURLOptions"), A(this, "doc"), A(this, "mirror"), A(this, "iframeManager"), A(this, "stylesheetManager"), A(this, "shadowDomManager"), A(this, "canvasManager"), A(this, "processedNodeManager"), A(this, "unattachedDoc"), A(this, "processMutations", (t) => {
      t.forEach(this.processMutation), this.emit();
    }), A(this, "emit", () => {
      if (this.frozen || this.locked)
        return;
      const t = [], r = /* @__PURE__ */ new Set();
      for (; this.mapRemoves.length; )
        this.mirror.removeNodeFromMap(this.mapRemoves.shift());
      for (const a of this.movedSet) {
        const o = P.parentNode(a);
        this.removesSubTreeCache.has(o) && !this.movedSet.has(o) || this.addedSet.add(a);
      }
      let i = null, s = null, l = -1, f = null, m = !1;
      const u = /* @__PURE__ */ new Set(), p = this.addedSet.values();
      let n = p.next();
      for (; this.addedSet.size; ) {
        if (i !== null && this.addedSet.has(P.previousSibling(i)))
          f = i, i = P.previousSibling(i);
        else {
          for (this.addedSet.has(n.value) || (n = p.next()), i = n.value; ; ) {
            if (s = P.parentNode(i), this.addedSet.has(s)) {
              i = s;
              continue;
            }
            break;
          }
          if (u.has(s))
            s = null;
          else if (s) {
            if (Dn(s) ? (m = Ei(this.droppedSet, s) || this.removesSubTreeCache.has(s), m && Ei(this.movedSet, i) && (m = !1)) : m = !0, this.addedSet.has(P.lastChild(s)))
              i = P.lastChild(s), f = null;
            else
              for (; ; ) {
                if (f = P.nextSibling(i), this.addedSet.has(f)) {
                  i = f;
                  continue;
                }
                break;
              }
            if (l = $e(s) ? this.mirror.getId(_n(i)) : this.mirror.getId(s), l === -1 && s.nodeType === Node.DOCUMENT_FRAGMENT_NODE) {
              const c = P.host(s);
              l = this.mirror.getId(c);
            }
          }
        }
        if (this.addedSet.delete(i), !s || l === -1) {
          u.add(i);
          continue;
        } else if (m) {
          this.droppedSet.add(i);
          continue;
        }
        let a = !1;
        if (i.nodeType === Node.TEXT_NODE) {
          const c = s.tagName;
          if (c === "TEXTAREA")
            continue;
          c === "STYLE" && r.has(l) && (a = !0);
        }
        let o = f ? this.mirror.getId(f) : null;
        for (; o === ft; )
          f = f && P.nextSibling(f), o = f && this.mirror.getId(f);
        if (o === -1) {
          console.warn(
            "Couldn't record new node. Couldn't find mirror id for nextSibling:",
            f
          ), i = null;
          continue;
        }
        const d = Pe(i, {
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
            Pn(c, this.mirror) && this.iframeManager.addIframe(c), Tn(c, this.mirror) && this.stylesheetManager.trackLinkElement(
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
          cssCaptured: a
        });
        d && (t.push({
          parentId: l,
          nextId: o,
          node: d
        }), r.add(d.id));
      }
      const h = {
        texts: this.texts.map((a) => {
          const o = a.node, d = P.parentNode(o);
          return d && d.tagName === "TEXTAREA" && this.genTextAreaValueMutation(d), {
            id: this.mirror.getId(o),
            value: a.value
          };
        }).filter((a) => !r.has(a.id)).filter((a) => this.mirror.has(a.id)),
        attributes: this.attributes.map((a) => {
          const { attributes: o } = a;
          if (typeof o.style == "string") {
            const d = JSON.stringify(a.styleDiff), c = JSON.stringify(a._unchangedStyles);
            d.length < o.style.length && (d + c).split("var(").length === o.style.split("var(").length && (o.style = a.styleDiff);
          }
          return {
            id: this.mirror.getId(a.node),
            attributes: o
          };
        }).filter((a) => !r.has(a.id)).filter((a) => this.mirror.has(a.id)),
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
      const i = Array.from(
        P.childNodes(t),
        (s) => P.textContent(s) || ""
      ).join("");
      r.attributes.value = lt({
        element: t,
        maskInputOptions: this.maskInputOptions,
        tagName: t.tagName,
        type: ut(t),
        value: i,
        maskInputFn: this.maskInputFn
      });
    }), A(this, "processMutation", (t) => {
      if (!Lr(t.target, this.mirror, this.slimDOMOptions))
        switch (t.type) {
          case "characterData": {
            const r = P.textContent(t.target);
            !te(t.target, this.blockClass, this.blockSelector, !1) && r !== t.oldValue && this.texts.push({
              value: un(
                t.target,
                this.maskTextClass,
                this.maskTextSelector,
                !0
                // checkAncestors
              ) && r ? this.maskTextFn ? this.maskTextFn(r, kn(t.target)) : r.replace(/[\S]/g, "*") : r,
              node: t.target
            });
            break;
          }
          case "attributes": {
            const r = t.target, i = ve(r.tagName);
            let s = t.attributeName, l = t.target.getAttribute(s);
            if (s === "value") {
              const m = ut(r);
              l = lt({
                element: r,
                maskInputOptions: this.maskInputOptions,
                tagName: r.tagName,
                type: m,
                value: l,
                maskInputFn: this.maskInputFn
              });
            }
            if (te(t.target, this.blockClass, this.blockSelector, !1) || l === t.oldValue)
              return;
            let f = this.attributeMap.get(t.target);
            if (i === "iframe" && s === "src" && !this.keepIframeSrcFn(l))
              if (!r.contentDocument)
                s = "rr_src";
              else
                return;
            if (f || (f = {
              node: t.target,
              attributes: {},
              styleDiff: {},
              _unchangedStyles: {}
            }, this.attributes.push(f), this.attributeMap.set(t.target, f)), s === "type" && i === "input" && (t.oldValue || "").toLowerCase() === "password" && r.setAttribute("data-rr-is-password", "true"), !ln(i, s))
              if (f.attributes[s] = an(
                this.doc,
                i,
                ve(s),
                l
              ), s === "style") {
                if (!this.unattachedDoc)
                  try {
                    this.unattachedDoc = document.implementation.createHTMLDocument();
                  } catch {
                    this.unattachedDoc = this.doc;
                  }
                const m = this.unattachedDoc.createElement("span");
                t.oldValue && m.setAttribute("style", t.oldValue);
                for (const u of Array.from(r.style)) {
                  const p = r.style.getPropertyValue(u), n = r.style.getPropertyPriority(u);
                  p !== m.style.getPropertyValue(u) || n !== m.style.getPropertyPriority(u) ? n === "" ? f.styleDiff[u] = p : f.styleDiff[u] = [p, n] : f._unchangedStyles[u] = [p, n];
                }
                for (const u of Array.from(m.style))
                  r.style.getPropertyValue(u) === "" && (f.styleDiff[u] = !1);
              } else s === "open" && r.tagName === "DIALOG" && (r.matches("dialog:modal") ? f.attributes.rr_open_mode = "modal" : f.attributes.rr_open_mode = "non-modal");
            break;
          }
          case "childList": {
            if (te(t.target, this.blockClass, this.blockSelector, !0))
              return;
            if (t.target.tagName === "TEXTAREA") {
              this.genTextAreaValueMutation(t.target);
              return;
            }
            t.addedNodes.forEach((r) => this.genAdds(r, t.target)), t.removedNodes.forEach((r) => {
              const i = this.mirror.getId(r), s = $e(t.target) ? this.mirror.getId(P.host(t.target)) : this.mirror.getId(t.target);
              te(t.target, this.blockClass, this.blockSelector, !1) || Lr(r, this.mirror, this.slimDOMOptions) || !Qa(r, this.mirror) || (this.addedSet.has(r) ? (zr(this.addedSet, r), this.droppedSet.add(r)) : this.addedSet.has(t.target) && i === -1 || Ln(t.target, this.mirror) || (this.movedSet.has(r) && this.movedMap[Oi(i, s)] ? zr(this.movedSet, r) : (this.removes.push({
                parentId: s,
                id: i,
                isShadow: $e(t.target) && Fe(t.target) ? !0 : void 0
              }), il(r, this.removesSubTreeCache))), this.mapRemoves.push(r));
            });
            break;
          }
        }
    }), A(this, "genAdds", (t, r) => {
      if (!this.processedNodeManager.inOtherBuffer(t, this) && !(this.addedSet.has(t) || this.movedSet.has(t))) {
        if (this.mirror.hasNode(t)) {
          if (Lr(t, this.mirror, this.slimDOMOptions))
            return;
          this.movedSet.add(t);
          let i = null;
          r && this.mirror.hasNode(r) && (i = this.mirror.getId(r)), i && i !== -1 && (this.movedMap[Oi(this.mirror.getId(t), i)] = !0);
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
function zr(e, t) {
  e.delete(t), P.childNodes(t).forEach((r) => zr(e, r));
}
function il(e, t) {
  const r = [e];
  for (; r.length; ) {
    const i = r.pop();
    t.has(i) || (t.add(i), P.childNodes(i).forEach((s) => r.push(s)));
  }
}
function Ei(e, t) {
  return e.size === 0 ? !1 : $n(e, t);
}
function $n(e, t) {
  if (e.has(t))
    return !0;
  const r = P.parentNode(t);
  return r ? $n(e, r) : !1;
}
let Be;
function nl(e) {
  Be = e;
}
function ol() {
  Be = void 0;
}
const _ = (e) => Be ? (...r) => {
  try {
    return e(...r);
  } catch (i) {
    if (Be && Be(i) === !0)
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
function Fn(e, t) {
  const r = new sl();
  Re.push(r), r.init(e);
  const [i, s] = Mn(), l = new i(
    _(r.processMutations.bind(r))
  );
  return l.observe(t, {
    attributes: !0,
    attributeOldValue: !0,
    characterData: !0,
    characterDataOldValue: !0,
    childList: !0,
    subtree: !0
  }), [l, s];
}
function al({
  mousemoveCb: e,
  sampling: t,
  doc: r,
  mirror: i
}) {
  if (t.mousemove === !1)
    return () => {
    };
  const s = typeof t.mousemove == "number" ? t.mousemove : 50, l = typeof t.mousemoveCallback == "number" ? t.mousemoveCallback : 500;
  let f = [], m;
  const u = je(
    _(
      (h) => {
        const a = Date.now() - m;
        e(
          f.map((o) => (o.timeOffset -= a, o)),
          h
        ), f = [], m = null;
      }
    ),
    l
  ), p = _(
    je(
      _((h) => {
        const a = Je(h), { clientX: o, clientY: d } = Fr(h) ? h.changedTouches[0] : h;
        m || (m = We()), f.push({
          x: o,
          y: d,
          id: i.getId(a),
          timeOffset: We() - m
        }), u(
          typeof DragEvent < "u" && h instanceof DragEvent ? T.Drag : h instanceof MouseEvent ? T.MouseMove : T.TouchMove
        );
      }),
      s,
      {
        trailing: !1
      }
    )
  ), n = [
    ee("mousemove", p, r),
    ee("touchmove", p, r),
    ee("drag", p, r)
  ];
  return _(() => {
    n.forEach((h) => h());
  });
}
function ll({
  mouseInteractionCb: e,
  doc: t,
  mirror: r,
  blockClass: i,
  blockSelector: s,
  sampling: l
}) {
  if (l.mouseInteraction === !1)
    return () => {
    };
  const f = l.mouseInteraction === !0 || l.mouseInteraction === void 0 ? {} : l.mouseInteraction, m = [];
  let u = null;
  const p = (n) => (h) => {
    const a = Je(h);
    if (te(a, i, s, !0))
      return;
    let o = null, d = n;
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
      o === ye.Touch ? re[n] === re.MouseDown ? d = "TouchStart" : re[n] === re.MouseUp && (d = "TouchEnd") : ye.Pen;
    } else Fr(h) && (o = ye.Touch);
    o !== null ? (u = o, (d.startsWith("Touch") && o === ye.Touch || d.startsWith("Mouse") && o === ye.Mouse) && (o = null)) : re[n] === re.Click && (o = u, u = null);
    const c = Fr(h) ? h.changedTouches[0] : h;
    if (!c)
      return;
    const g = r.getId(a), { clientX: v, clientY: b } = c;
    _(e)({
      type: re[d],
      id: g,
      x: v,
      y: b,
      ...o !== null && { pointerType: o }
    });
  };
  return Object.keys(re).filter(
    (n) => Number.isNaN(Number(n)) && !n.endsWith("_Departed") && f[n] !== !1
  ).forEach((n) => {
    let h = ve(n);
    const a = p(n);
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
    m.push(ee(h, a, t));
  }), _(() => {
    m.forEach((n) => n());
  });
}
function Bn({
  scrollCb: e,
  doc: t,
  mirror: r,
  blockClass: i,
  blockSelector: s,
  sampling: l
}) {
  const f = _(
    je(
      _((m) => {
        const u = Je(m);
        if (!u || te(u, i, s, !0))
          return;
        const p = r.getId(u);
        if (u === t && t.defaultView) {
          const n = In(t.defaultView);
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
      l.scroll || 100
    )
  );
  return ee("scroll", f, t);
}
function ul({ viewportResizeCb: e }, { win: t }) {
  let r = -1, i = -1;
  const s = _(
    je(
      _(() => {
        const l = An(), f = Nn();
        (r !== l || i !== f) && (e({
          width: Number(f),
          height: Number(l)
        }), r = l, i = f);
      }),
      200
    )
  );
  return ee("resize", s, t);
}
const cl = ["INPUT", "TEXTAREA", "SELECT"], Mi = /* @__PURE__ */ new WeakMap();
function fl({
  inputCb: e,
  doc: t,
  mirror: r,
  blockClass: i,
  blockSelector: s,
  ignoreClass: l,
  ignoreSelector: f,
  maskInputOptions: m,
  maskInputFn: u,
  sampling: p,
  userTriggeredOnInput: n
}) {
  function h(b) {
    let S = Je(b);
    const R = b.isTrusted, y = S && S.tagName;
    if (S && y === "OPTION" && (S = P.parentElement(S)), !S || !y || cl.indexOf(y) < 0 || te(S, i, s, !0) || S.classList.contains(l) || f && S.matches(f))
      return;
    let w = S.value, C = !1;
    const O = ut(S) || "";
    O === "radio" || O === "checkbox" ? C = S.checked : (m[y.toLowerCase()] || m[O]) && (w = lt({
      element: S,
      maskInputOptions: m,
      tagName: y,
      type: O,
      value: w,
      maskInputFn: u
    })), a(
      S,
      n ? { text: w, isChecked: C, userTriggered: R } : { text: w, isChecked: C }
    );
    const I = S.name;
    O === "radio" && I && C && t.querySelectorAll(`input[type="radio"][name="${I}"]`).forEach((E) => {
      if (E !== S) {
        const k = E.value;
        a(
          E,
          n ? { text: k, isChecked: !C, userTriggered: !1 } : { text: k, isChecked: !C }
        );
      }
    });
  }
  function a(b, S) {
    const R = Mi.get(b);
    if (!R || R.text !== S.text || R.isChecked !== S.isChecked) {
      Mi.set(b, S);
      const y = r.getId(b);
      _(e)({
        ...S,
        id: y
      });
    }
  }
  const d = (p.input === "last" ? ["change"] : ["input", "change"]).map(
    (b) => ee(b, _(h), t)
  ), c = t.defaultView;
  if (!c)
    return () => {
      d.forEach((b) => b());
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
  return g && g.set && d.push(
    ...v.map(
      (b) => Ot(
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
    d.forEach((b) => b());
  });
}
function pt(e) {
  const t = [];
  function r(i, s) {
    if (st("CSSGroupingRule") && i.parentRule instanceof CSSGroupingRule || st("CSSMediaRule") && i.parentRule instanceof CSSMediaRule || st("CSSSupportsRule") && i.parentRule instanceof CSSSupportsRule || st("CSSConditionRule") && i.parentRule instanceof CSSConditionRule) {
      const f = Array.from(
        i.parentRule.cssRules
      ).indexOf(i);
      return s.unshift(f), r(i.parentRule, s);
    } else if (i.parentStyleSheet) {
      const f = Array.from(i.parentStyleSheet.cssRules).indexOf(i);
      s.unshift(f);
    }
    return s;
  }
  return r(e, t);
}
function Se(e, t, r) {
  let i, s;
  return e ? (e.ownerNode ? i = t.getId(e.ownerNode) : s = r.getId(e), {
    styleId: s,
    id: i
  }) : {};
}
function hl({ styleSheetRuleCb: e, mirror: t, stylesheetManager: r }, { win: i }) {
  if (!i.CSSStyleSheet || !i.CSSStyleSheet.prototype)
    return () => {
    };
  const s = i.CSSStyleSheet.prototype.insertRule;
  i.CSSStyleSheet.prototype.insertRule = new Proxy(s, {
    apply: _(
      (n, h, a) => {
        const [o, d] = a, { id: c, styleId: g } = Se(
          h,
          t,
          r.styleMirror
        );
        return (c && c !== -1 || g && g !== -1) && e({
          id: c,
          styleId: g,
          adds: [{ rule: o, index: d }]
        }), n.apply(h, a);
      }
    )
  }), i.CSSStyleSheet.prototype.addRule = function(n, h, a = this.cssRules.length) {
    const o = `${n} { ${h} }`;
    return i.CSSStyleSheet.prototype.insertRule.apply(this, [o, a]);
  };
  const l = i.CSSStyleSheet.prototype.deleteRule;
  i.CSSStyleSheet.prototype.deleteRule = new Proxy(l, {
    apply: _(
      (n, h, a) => {
        const [o] = a, { id: d, styleId: c } = Se(
          h,
          t,
          r.styleMirror
        );
        return (d && d !== -1 || c && c !== -1) && e({
          id: d,
          styleId: c,
          removes: [{ index: o }]
        }), n.apply(h, a);
      }
    )
  }), i.CSSStyleSheet.prototype.removeRule = function(n) {
    return i.CSSStyleSheet.prototype.deleteRule.apply(this, [n]);
  };
  let f;
  i.CSSStyleSheet.prototype.replace && (f = i.CSSStyleSheet.prototype.replace, i.CSSStyleSheet.prototype.replace = new Proxy(f, {
    apply: _(
      (n, h, a) => {
        const [o] = a, { id: d, styleId: c } = Se(
          h,
          t,
          r.styleMirror
        );
        return (d && d !== -1 || c && c !== -1) && e({
          id: d,
          styleId: c,
          replace: o
        }), n.apply(h, a);
      }
    )
  }));
  let m;
  i.CSSStyleSheet.prototype.replaceSync && (m = i.CSSStyleSheet.prototype.replaceSync, i.CSSStyleSheet.prototype.replaceSync = new Proxy(m, {
    apply: _(
      (n, h, a) => {
        const [o] = a, { id: d, styleId: c } = Se(
          h,
          t,
          r.styleMirror
        );
        return (d && d !== -1 || c && c !== -1) && e({
          id: d,
          styleId: c,
          replaceSync: o
        }), n.apply(h, a);
      }
    )
  }));
  const u = {};
  it("CSSGroupingRule") ? u.CSSGroupingRule = i.CSSGroupingRule : (it("CSSMediaRule") && (u.CSSMediaRule = i.CSSMediaRule), it("CSSConditionRule") && (u.CSSConditionRule = i.CSSConditionRule), it("CSSSupportsRule") && (u.CSSSupportsRule = i.CSSSupportsRule));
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
          (a, o, d) => {
            const [c, g] = d, { id: v, styleId: b } = Se(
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
                    ...pt(o),
                    g || 0
                    // defaults to 0
                  ]
                }
              ]
            }), a.apply(o, d);
          }
        )
      }
    ), h.prototype.deleteRule = new Proxy(
      p[n].deleteRule,
      {
        apply: _(
          (a, o, d) => {
            const [c] = d, { id: g, styleId: v } = Se(
              o.parentStyleSheet,
              t,
              r.styleMirror
            );
            return (g && g !== -1 || v && v !== -1) && e({
              id: g,
              styleId: v,
              removes: [
                { index: [...pt(o), c] }
              ]
            }), a.apply(o, d);
          }
        )
      }
    );
  }), _(() => {
    i.CSSStyleSheet.prototype.insertRule = s, i.CSSStyleSheet.prototype.deleteRule = l, f && (i.CSSStyleSheet.prototype.replace = f), m && (i.CSSStyleSheet.prototype.replaceSync = m), Object.entries(u).forEach(([n, h]) => {
      h.prototype.insertRule = p[n].insertRule, h.prototype.deleteRule = p[n].deleteRule;
    });
  });
}
function zn({
  mirror: e,
  stylesheetManager: t
}, r) {
  var i, s, l;
  let f = null;
  r.nodeName === "#document" ? f = e.getId(r) : f = e.getId(P.host(r));
  const m = r.nodeName === "#document" ? (i = r.defaultView) == null ? void 0 : i.Document : (l = (s = r.ownerDocument) == null ? void 0 : s.defaultView) == null ? void 0 : l.ShadowRoot, u = m?.prototype ? Object.getOwnPropertyDescriptor(
    m?.prototype,
    "adoptedStyleSheets"
  ) : void 0;
  return f === null || f === -1 || !m || !u ? () => {
  } : (Object.defineProperty(r, "adoptedStyleSheets", {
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
    Object.defineProperty(r, "adoptedStyleSheets", {
      configurable: u.configurable,
      enumerable: u.enumerable,
      // eslint-disable-next-line @typescript-eslint/unbound-method
      get: u.get,
      // eslint-disable-next-line @typescript-eslint/unbound-method
      set: u.set
    });
  }));
}
function pl({
  styleDeclarationCb: e,
  mirror: t,
  ignoreCSSAttributes: r,
  stylesheetManager: i
}, { win: s }) {
  const l = s.CSSStyleDeclaration.prototype.setProperty;
  s.CSSStyleDeclaration.prototype.setProperty = new Proxy(l, {
    apply: _(
      (m, u, p) => {
        var n;
        const [h, a, o] = p;
        if (r.has(h))
          return l.apply(u, [h, a, o]);
        const { id: d, styleId: c } = Se(
          (n = u.parentRule) == null ? void 0 : n.parentStyleSheet,
          t,
          i.styleMirror
        );
        return (d && d !== -1 || c && c !== -1) && e({
          id: d,
          styleId: c,
          set: {
            property: h,
            value: a,
            priority: o
          },
          // eslint-disable-next-line @typescript-eslint/no-non-null-assertion
          index: pt(u.parentRule)
        }), m.apply(u, p);
      }
    )
  });
  const f = s.CSSStyleDeclaration.prototype.removeProperty;
  return s.CSSStyleDeclaration.prototype.removeProperty = new Proxy(f, {
    apply: _(
      (m, u, p) => {
        var n;
        const [h] = p;
        if (r.has(h))
          return f.apply(u, [h]);
        const { id: a, styleId: o } = Se(
          (n = u.parentRule) == null ? void 0 : n.parentStyleSheet,
          t,
          i.styleMirror
        );
        return (a && a !== -1 || o && o !== -1) && e({
          id: a,
          styleId: o,
          remove: {
            property: h
          },
          // eslint-disable-next-line @typescript-eslint/no-non-null-assertion
          index: pt(u.parentRule)
        }), m.apply(u, p);
      }
    )
  }), _(() => {
    s.CSSStyleDeclaration.prototype.setProperty = l, s.CSSStyleDeclaration.prototype.removeProperty = f;
  });
}
function dl({
  mediaInteractionCb: e,
  blockClass: t,
  blockSelector: r,
  mirror: i,
  sampling: s,
  doc: l
}) {
  const f = _(
    (u) => je(
      _((p) => {
        const n = Je(p);
        if (!n || te(n, t, r, !0))
          return;
        const { currentTime: h, volume: a, muted: o, playbackRate: d, loop: c } = n;
        e({
          type: u,
          id: i.getId(n),
          currentTime: h,
          volume: a,
          muted: o,
          playbackRate: d,
          loop: c
        });
      }),
      s.media || 500
    )
  ), m = [
    ee("play", f(Ne.Play), l),
    ee("pause", f(Ne.Pause), l),
    ee("seeked", f(Ne.Seeked), l),
    ee("volumechange", f(Ne.VolumeChange), l),
    ee("ratechange", f(Ne.RateChange), l)
  ];
  return _(() => {
    m.forEach((u) => u());
  });
}
function ml({ fontCb: e, doc: t }) {
  const r = t.defaultView;
  if (!r)
    return () => {
    };
  const i = [], s = /* @__PURE__ */ new WeakMap(), l = r.FontFace;
  r.FontFace = function(u, p, n) {
    const h = new l(u, p, n);
    return s.set(h, {
      family: u,
      buffer: typeof p != "string",
      descriptors: n,
      fontSource: typeof p == "string" ? p : JSON.stringify(Array.from(new Uint8Array(p)))
    }), h;
  };
  const f = Ee(
    t.fonts,
    "add",
    function(m) {
      return function(u) {
        return setTimeout(
          _(() => {
            const p = s.get(u);
            p && (e(p), s.delete(u));
          }),
          0
        ), m.apply(this, [u]);
      };
    }
  );
  return i.push(() => {
    r.FontFace = l;
  }), i.push(f), _(() => {
    i.forEach((m) => m());
  });
}
function gl(e) {
  const { doc: t, mirror: r, blockClass: i, blockSelector: s, selectionCb: l } = e;
  let f = !0;
  const m = _(() => {
    const u = t.getSelection();
    if (!u || f && u?.isCollapsed) return;
    f = u.isCollapsed || !1;
    const p = [], n = u.rangeCount || 0;
    for (let h = 0; h < n; h++) {
      const a = u.getRangeAt(h), { startContainer: o, startOffset: d, endContainer: c, endOffset: g } = a;
      te(o, i, s, !0) || te(c, i, s, !0) || p.push({
        start: r.getId(o),
        startOffset: d,
        end: r.getId(c),
        endOffset: g
      });
    }
    l({ ranges: p });
  });
  return m(), ee("selectionchange", m);
}
function yl({
  doc: e,
  customElementCb: t
}) {
  const r = e.defaultView;
  return !r || !r.customElements ? () => {
  } : Ee(
    r.customElements,
    "define",
    function(s) {
      return function(l, f, m) {
        try {
          t({
            define: {
              name: l
            }
          });
        } catch {
          console.warn(`Custom element callback failed for ${l}`);
        }
        return s.apply(this, [l, f, m]);
      };
    }
  );
}
function wl(e, t) {
  const {
    mutationCb: r,
    mousemoveCb: i,
    mouseInteractionCb: s,
    scrollCb: l,
    viewportResizeCb: f,
    inputCb: m,
    mediaInteractionCb: u,
    styleSheetRuleCb: p,
    styleDeclarationCb: n,
    canvasMutationCb: h,
    fontCb: a,
    selectionCb: o,
    customElementCb: d
  } = e;
  e.mutationCb = (...c) => {
    t.mutation && t.mutation(...c), r(...c);
  }, e.mousemoveCb = (...c) => {
    t.mousemove && t.mousemove(...c), i(...c);
  }, e.mouseInteractionCb = (...c) => {
    t.mouseInteraction && t.mouseInteraction(...c), s(...c);
  }, e.scrollCb = (...c) => {
    t.scroll && t.scroll(...c), l(...c);
  }, e.viewportResizeCb = (...c) => {
    t.viewportResize && t.viewportResize(...c), f(...c);
  }, e.inputCb = (...c) => {
    t.input && t.input(...c), m(...c);
  }, e.mediaInteractionCb = (...c) => {
    t.mediaInteaction && t.mediaInteaction(...c), u(...c);
  }, e.styleSheetRuleCb = (...c) => {
    t.styleSheetRule && t.styleSheetRule(...c), p(...c);
  }, e.styleDeclarationCb = (...c) => {
    t.styleDeclaration && t.styleDeclaration(...c), n(...c);
  }, e.canvasMutationCb = (...c) => {
    t.canvasMutation && t.canvasMutation(...c), h(...c);
  }, e.fontCb = (...c) => {
    t.font && t.font(...c), a(...c);
  }, e.selectionCb = (...c) => {
    t.selection && t.selection(...c), o(...c);
  }, e.customElementCb = (...c) => {
    t.customElement && t.customElement(...c), d(...c);
  };
}
function bl(e, t = {}) {
  const r = e.doc.defaultView;
  if (!r)
    return () => {
    };
  wl(e, t);
  let i, s = () => {
  };
  e.recordDOM && ([i, s] = Fn(e, e.doc));
  const l = al(e), f = ll(e), m = Bn(e), u = ul(e, {
    win: r
  }), p = fl(e), n = dl(e);
  let h = () => {
  }, a = () => {
  }, o = () => {
  }, d = () => {
  };
  e.recordDOM && (h = hl(e, { win: r }), a = zn(e, e.doc), o = pl(e, {
    win: r
  }), e.collectFonts && (d = ml(e)));
  const c = gl(e), g = yl(e), v = [];
  for (const b of e.plugins)
    v.push(
      b.observer(b.callback, r, b.options)
    );
  return _(() => {
    Re.forEach((b) => b.reset()), i?.disconnect(), s(), l(), f(), m(), u(), p(), n(), h(), a(), o(), d(), c(), g(), v.forEach((b) => b());
  });
}
function st(e) {
  return typeof window[e] < "u";
}
function it(e) {
  return !!(typeof window[e] < "u" && // Note: Generally, this check _shouldn't_ be necessary
  // However, in some scenarios (e.g. jsdom) this can sometimes fail, so we check for it here
  window[e].prototype && "insertRule" in window[e].prototype && "deleteRule" in window[e].prototype);
}
class Ii {
  constructor(t) {
    A(this, "iframeIdToRemoteIdMap", /* @__PURE__ */ new WeakMap()), A(this, "iframeRemoteIdToIdMap", /* @__PURE__ */ new WeakMap()), this.generateIdFn = t;
  }
  getId(t, r, i, s) {
    const l = i || this.getIdToRemoteIdMap(t), f = s || this.getRemoteIdToIdMap(t);
    let m = l.get(r);
    return m || (m = this.generateIdFn(), l.set(r, m), f.set(m, r)), m;
  }
  getIds(t, r) {
    const i = this.getIdToRemoteIdMap(t), s = this.getRemoteIdToIdMap(t);
    return r.map(
      (l) => this.getId(t, l, i, s)
    );
  }
  getRemoteId(t, r, i) {
    const s = i || this.getRemoteIdToIdMap(t);
    if (typeof r != "number") return r;
    const l = s.get(r);
    return l || -1;
  }
  getRemoteIds(t, r) {
    const i = this.getRemoteIdToIdMap(t);
    return r.map((s) => this.getRemoteId(t, s, i));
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
class Sl {
  constructor(t) {
    A(this, "iframes", /* @__PURE__ */ new WeakMap()), A(this, "crossOriginIframeMap", /* @__PURE__ */ new WeakMap()), A(this, "crossOriginIframeMirror", new Ii(on)), A(this, "crossOriginIframeStyleMirror"), A(this, "crossOriginIframeRootIdMap", /* @__PURE__ */ new WeakMap()), A(this, "mirror"), A(this, "mutationCb"), A(this, "wrappedEmit"), A(this, "loadListener"), A(this, "stylesheetManager"), A(this, "recordCrossOriginIframes"), this.mutationCb = t.mutationCb, this.wrappedEmit = t.wrappedEmit, this.stylesheetManager = t.stylesheetManager, this.recordCrossOriginIframes = t.recordCrossOriginIframes, this.crossOriginIframeStyleMirror = new Ii(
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
    var i, s;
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
    }), this.recordCrossOriginIframes && ((i = t.contentWindow) == null || i.addEventListener(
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
    const l = this.transformCrossOriginEvent(
      s,
      r.data.event
    );
    l && this.wrappedEmit(
      l,
      r.data.isCheckout
    );
  }
  transformCrossOriginEvent(t, r) {
    var i;
    switch (r.type) {
      case D.FullSnapshot: {
        this.crossOriginIframeMirror.reset(t), this.crossOriginIframeStyleMirror.reset(t), this.replaceIdOnNode(r.data.node, t);
        const s = r.data.node.id;
        return this.crossOriginIframeRootIdMap.set(t, s), this.patchRootIdOnNode(r.data.node, s), {
          timestamp: r.timestamp,
          type: D.IncrementalSnapshot,
          data: {
            source: T.Mutation,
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
      case D.Meta:
      case D.Load:
      case D.DomContentLoaded:
        return !1;
      case D.Plugin:
        return r;
      case D.Custom:
        return this.replaceIds(
          r.data.payload,
          t,
          ["id", "parentId", "previousId", "nextId"]
        ), r;
      case D.IncrementalSnapshot:
        switch (r.data.source) {
          case T.Mutation:
            return r.data.adds.forEach((s) => {
              this.replaceIds(s, t, [
                "parentId",
                "nextId",
                "previousId"
              ]), this.replaceIdOnNode(s.node, t);
              const l = this.crossOriginIframeRootIdMap.get(t);
              l && this.patchRootIdOnNode(s.node, l);
            }), r.data.removes.forEach((s) => {
              this.replaceIds(s, t, ["parentId", "id"]);
            }), r.data.attributes.forEach((s) => {
              this.replaceIds(s, t, ["id"]);
            }), r.data.texts.forEach((s) => {
              this.replaceIds(s, t, ["id"]);
            }), r;
          case T.Drag:
          case T.TouchMove:
          case T.MouseMove:
            return r.data.positions.forEach((s) => {
              this.replaceIds(s, t, ["id"]);
            }), r;
          case T.ViewportResize:
            return !1;
          case T.MediaInteraction:
          case T.MouseInteraction:
          case T.Scroll:
          case T.CanvasMutation:
          case T.Input:
            return this.replaceIds(r.data, t, ["id"]), r;
          case T.StyleSheetRule:
          case T.StyleDeclaration:
            return this.replaceIds(r.data, t, ["id"]), this.replaceStyleIds(r.data, t, ["styleId"]), r;
          case T.Font:
            return r;
          case T.Selection:
            return r.data.ranges.forEach((s) => {
              this.replaceIds(s, t, ["start", "end"]);
            }), r;
          case T.AdoptedStyleSheet:
            return this.replaceIds(r.data, t, ["id"]), this.replaceStyleIds(r.data, t, ["styleIds"]), (i = r.data.styles) == null || i.forEach((s) => {
              this.replaceStyleIds(s, t, ["styleId"]);
            }), r;
        }
    }
    return !1;
  }
  replace(t, r, i, s) {
    for (const l of s)
      !Array.isArray(r[l]) && typeof r[l] != "number" || (Array.isArray(r[l]) ? r[l] = t.getIds(
        i,
        r[l]
      ) : r[l] = t.getId(i, r[l]));
    return r;
  }
  replaceIds(t, r, i) {
    return this.replace(this.crossOriginIframeMirror, t, r, i);
  }
  replaceStyleIds(t, r, i) {
    return this.replace(this.crossOriginIframeStyleMirror, t, r, i);
  }
  replaceIdOnNode(t, r) {
    this.replaceIds(t, r, ["id", "rootId"]), "childNodes" in t && t.childNodes.forEach((i) => {
      this.replaceIdOnNode(i, r);
    });
  }
  patchRootIdOnNode(t, r) {
    t.type !== Un.Document && !t.rootId && (t.rootId = r), "childNodes" in t && t.childNodes.forEach((i) => {
      this.patchRootIdOnNode(i, r);
    });
  }
}
class vl {
  constructor(t) {
    A(this, "shadowDoms", /* @__PURE__ */ new WeakSet()), A(this, "mutationCb"), A(this, "scrollCb"), A(this, "bypassOptions"), A(this, "mirror"), A(this, "restoreHandlers", []), this.mutationCb = t.mutationCb, this.scrollCb = t.scrollCb, this.bypassOptions = t.bypassOptions, this.mirror = t.mirror, this.init();
  }
  init() {
    this.reset(), this.patchAttachShadow(Element, document);
  }
  addShadowRoot(t, r) {
    if (!Fe(t) || this.shadowDoms.has(t)) return;
    this.shadowDoms.add(t);
    const [i] = Fn(
      {
        ...this.bypassOptions,
        doc: r,
        mutationCb: this.mutationCb,
        mirror: this.mirror,
        shadowDomManager: this
      },
      t
    );
    this.restoreHandlers.push(() => i.disconnect()), this.restoreHandlers.push(
      Bn({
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
        zn(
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
    const i = this;
    this.restoreHandlers.push(
      Ee(
        t.prototype,
        "attachShadow",
        function(s) {
          return function(l) {
            const f = s.call(this, l), m = P.shadowRoot(this);
            return m && Dn(this) && i.addShadowRoot(m, r), f;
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
var Te = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789+/", Cl = typeof Uint8Array > "u" ? [] : new Uint8Array(256);
for (var nt = 0; nt < Te.length; nt++)
  Cl[Te.charCodeAt(nt)] = nt;
var Rl = function(e) {
  var t = new Uint8Array(e), r, i = t.length, s = "";
  for (r = 0; r < i; r += 3)
    s += Te[t[r] >> 2], s += Te[(t[r] & 3) << 4 | t[r + 1] >> 4], s += Te[(t[r + 1] & 15) << 2 | t[r + 2] >> 6], s += Te[t[r + 2] & 63];
  return i % 3 === 2 ? s = s.substring(0, s.length - 1) + "=" : i % 3 === 1 && (s = s.substring(0, s.length - 2) + "=="), s;
};
const Ai = /* @__PURE__ */ new Map();
function xl(e, t) {
  let r = Ai.get(e);
  return r || (r = /* @__PURE__ */ new Map(), Ai.set(e, r)), r.has(t) || r.set(t, []), r.get(t);
}
const Wn = (e, t, r) => {
  if (!e || !(qn(e, t) || typeof e == "object"))
    return;
  const i = e.constructor.name, s = xl(r, i);
  let l = s.indexOf(e);
  return l === -1 && (l = s.length, s.push(e)), l;
};
function ot(e, t, r) {
  if (e instanceof Array)
    return e.map((i) => ot(i, t, r));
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
    const i = e.constructor.name, s = Rl(e);
    return {
      rr_type: i,
      base64: s
    };
  } else {
    if (e instanceof DataView)
      return {
        rr_type: e.constructor.name,
        args: [
          ot(e.buffer, t, r),
          e.byteOffset,
          e.byteLength
        ]
      };
    if (e instanceof HTMLImageElement) {
      const i = e.constructor.name, { src: s } = e;
      return {
        rr_type: i,
        src: s
      };
    } else if (e instanceof HTMLCanvasElement) {
      const i = "HTMLImageElement", s = e.toDataURL();
      return {
        rr_type: i,
        src: s
      };
    } else {
      if (e instanceof ImageData)
        return {
          rr_type: e.constructor.name,
          args: [ot(e.data, t, r), e.width, e.height]
        };
      if (qn(e, t) || typeof e == "object") {
        const i = e.constructor.name, s = Wn(e, t, r);
        return {
          rr_type: i,
          index: s
        };
      }
    }
  }
  return e;
}
const jn = (e, t, r) => e.map((i) => ot(i, t, r)), qn = (e, t) => !![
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
function Ol(e, t, r, i) {
  const s = [], l = Object.getOwnPropertyNames(
    t.CanvasRenderingContext2D.prototype
  );
  for (const f of l)
    try {
      if (typeof t.CanvasRenderingContext2D.prototype[f] != "function")
        continue;
      const m = Ee(
        t.CanvasRenderingContext2D.prototype,
        f,
        function(u) {
          return function(...p) {
            return te(this.canvas, r, i, !0) || setTimeout(() => {
              const n = jn(p, t, this);
              e(this.canvas, {
                type: _e["2D"],
                property: f,
                args: n
              });
            }, 0), u.apply(this, p);
          };
        }
      );
      s.push(m);
    } catch {
      const m = Ot(
        t.CanvasRenderingContext2D.prototype,
        f,
        {
          set(u) {
            e(this.canvas, {
              type: _e["2D"],
              property: f,
              args: [u],
              setter: !0
            });
          }
        }
      );
      s.push(m);
    }
  return () => {
    s.forEach((f) => f());
  };
}
function El(e) {
  return e === "experimental-webgl" ? "webgl" : e;
}
function Ni(e, t, r, i) {
  const s = [];
  try {
    const l = Ee(
      e.HTMLCanvasElement.prototype,
      "getContext",
      function(f) {
        return function(m, ...u) {
          if (!te(this, t, r, !0)) {
            const p = El(m);
            if ("__context" in this || (this.__context = p), i && ["webgl", "webgl2"].includes(p))
              if (u[0] && typeof u[0] == "object") {
                const n = u[0];
                n.preserveDrawingBuffer || (n.preserveDrawingBuffer = !0);
              } else
                u.splice(0, 1, {
                  preserveDrawingBuffer: !0
                });
          }
          return f.apply(this, [m, ...u]);
        };
      }
    );
    s.push(l);
  } catch {
    console.error("failed to patch HTMLCanvasElement.prototype.getContext");
  }
  return () => {
    s.forEach((l) => l());
  };
}
function ki(e, t, r, i, s, l) {
  const f = [], m = Object.getOwnPropertyNames(e);
  for (const u of m)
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
        const p = Ee(
          e,
          u,
          function(n) {
            return function(...h) {
              const a = n.apply(this, h);
              if (Wn(a, l, this), "tagName" in this.canvas && !te(this.canvas, i, s, !0)) {
                const o = jn(h, l, this), d = {
                  type: t,
                  property: u,
                  args: o
                };
                r(this.canvas, d);
              }
              return a;
            };
          }
        );
        f.push(p);
      } catch {
        const p = Ot(e, u, {
          set(n) {
            r(this.canvas, {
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
function Ml(e, t, r, i) {
  const s = [];
  return typeof t.WebGLRenderingContext < "u" && s.push(
    ...ki(
      t.WebGLRenderingContext.prototype,
      _e.WebGL,
      e,
      r,
      i,
      t
    )
  ), typeof t.WebGL2RenderingContext < "u" && s.push(
    ...ki(
      t.WebGL2RenderingContext.prototype,
      _e.WebGL2,
      e,
      r,
      i,
      t
    )
  ), () => {
    s.forEach((l) => l());
  };
}
const Hn = `(function() {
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
`, Li = typeof self < "u" && self.Blob && new Blob([Hn], { type: "text/javascript;charset=utf-8" });
function Il(e) {
  let t;
  try {
    if (t = Li && (self.URL || self.webkitURL).createObjectURL(Li), !t) throw "";
    const r = new Worker(t, {
      name: e?.name
    });
    return r.addEventListener("error", () => {
      (self.URL || self.webkitURL).revokeObjectURL(t);
    }), r;
  } catch {
    return new Worker(
      "data:text/javascript;charset=utf-8," + encodeURIComponent(Hn),
      {
        name: e?.name
      }
    );
  } finally {
    t && (self.URL || self.webkitURL).revokeObjectURL(t);
  }
}
class Al {
  constructor(t) {
    A(this, "pendingCanvasMutations", /* @__PURE__ */ new Map()), A(this, "rafStamps", { latestId: 0, invokeId: null }), A(this, "mirror"), A(this, "mutationCb"), A(this, "resetObservers"), A(this, "frozen", !1), A(this, "locked", !1), A(this, "processMutation", (u, p) => {
      (this.rafStamps.invokeId && this.rafStamps.latestId !== this.rafStamps.invokeId || !this.rafStamps.invokeId) && (this.rafStamps.invokeId = this.rafStamps.latestId), this.pendingCanvasMutations.has(u) || this.pendingCanvasMutations.set(u, []), this.pendingCanvasMutations.get(u).push(p);
    });
    const {
      sampling: r = "all",
      win: i,
      blockClass: s,
      blockSelector: l,
      recordCanvas: f,
      dataURLOptions: m
    } = t;
    this.mutationCb = t.mutationCb, this.mirror = t.mirror, f && r === "all" && this.initCanvasMutationObserver(i, s, l), f && typeof r == "number" && this.initCanvasFPSObserver(r, i, s, l, {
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
  initCanvasFPSObserver(t, r, i, s, l) {
    const f = Ni(
      r,
      i,
      s,
      !0
    ), m = /* @__PURE__ */ new Map(), u = new Il();
    u.onmessage = (d) => {
      const { id: c } = d.data;
      if (m.set(c, !1), !("base64" in d.data)) return;
      const { base64: g, type: v, width: b, height: S } = d.data;
      this.mutationCb({
        id: c,
        type: _e["2D"],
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
    const a = () => {
      const d = [];
      return r.document.querySelectorAll("canvas").forEach((c) => {
        te(c, i, s, !0) || d.push(c);
      }), d;
    }, o = (d) => {
      if (n && d - n < p) {
        h = requestAnimationFrame(o);
        return;
      }
      n = d, a().forEach(async (c) => {
        var g;
        const v = this.mirror.getId(c);
        if (m.get(v) || c.width === 0 || c.height === 0) return;
        if (m.set(v, !0), ["webgl", "webgl2"].includes(c.__context)) {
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
            dataURLOptions: l.dataURLOptions
          },
          [b]
        );
      }), h = requestAnimationFrame(o);
    };
    h = requestAnimationFrame(o), this.resetObservers = () => {
      f(), cancelAnimationFrame(h);
    };
  }
  initCanvasMutationObserver(t, r, i) {
    this.startRAFTimestamping(), this.startPendingCanvasMutationFlusher();
    const s = Ni(
      t,
      r,
      i,
      !1
    ), l = Ol(
      this.processMutation.bind(this),
      t,
      r,
      i
    ), f = Ml(
      this.processMutation.bind(this),
      t,
      r,
      i
    );
    this.resetObservers = () => {
      s(), l(), f();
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
        const i = this.mirror.getId(r);
        this.flushPendingCanvasMutationFor(r, i);
      }
    ), requestAnimationFrame(() => this.flushPendingCanvasMutations());
  }
  flushPendingCanvasMutationFor(t, r) {
    if (this.frozen || this.locked)
      return;
    const i = this.pendingCanvasMutations.get(t);
    if (!i || r === -1) return;
    const s = i.map((f) => {
      const { type: m, ...u } = f;
      return u;
    }), { type: l } = i[0];
    this.mutationCb({ id: r, type: l, commands: s }), this.pendingCanvasMutations.delete(t);
  }
}
class Nl {
  constructor(t) {
    A(this, "trackedLinkElements", /* @__PURE__ */ new WeakSet()), A(this, "mutationCb"), A(this, "adoptedStyleSheetCb"), A(this, "styleMirror", new el()), this.mutationCb = t.mutationCb, this.adoptedStyleSheetCb = t.adoptedStyleSheetCb;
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
    const i = {
      id: r,
      styleIds: []
    }, s = [];
    for (const l of t) {
      let f;
      this.styleMirror.has(l) ? f = this.styleMirror.getId(l) : (f = this.styleMirror.add(l), s.push({
        styleId: f,
        rules: Array.from(l.rules || CSSRule, (m, u) => ({
          rule: tn(m, l.href),
          index: u
        }))
      })), i.styleIds.push(f);
    }
    s.length > 0 && (i.styles = s), this.adoptedStyleSheetCb(i);
  }
  reset() {
    this.styleMirror.reset(), this.trackedLinkElements = /* @__PURE__ */ new WeakSet();
  }
  // TODO: take snapshot on stylesheet reload by applying event listener
  trackStylesheetInLinkElement(t) {
  }
}
class kl {
  constructor() {
    A(this, "nodeMap", /* @__PURE__ */ new WeakMap()), A(this, "active", !1);
  }
  inOtherBuffer(t, r) {
    const i = this.nodeMap.get(t);
    return i && Array.from(i).some((s) => s !== r);
  }
  add(t, r) {
    this.active || (this.active = !0, requestAnimationFrame(() => {
      this.nodeMap = /* @__PURE__ */ new WeakMap(), this.active = !1;
    })), this.nodeMap.set(t, (this.nodeMap.get(t) || /* @__PURE__ */ new Set()).add(r));
  }
  destroy() {
  }
}
let V, at, Pr, dt = !1;
try {
  if (Array.from([1], (e) => e * 2)[0] !== 2) {
    const e = document.createElement("iframe");
    document.body.appendChild(e), Array.from = ((fs = e.contentWindow) == null ? void 0 : fs.Array.from) || Array.from, document.body.removeChild(e);
  }
} catch (e) {
  console.debug("Unable to override Array.from", e);
}
const fe = To();
function me(e = {}) {
  const {
    emit: t,
    checkoutEveryNms: r,
    checkoutEveryNth: i,
    blockClass: s = "rr-block",
    blockSelector: l = null,
    ignoreClass: f = "rr-ignore",
    ignoreSelector: m = null,
    maskTextClass: u = "rr-mask",
    maskTextSelector: p = null,
    inlineStylesheet: n = !0,
    maskAllInputs: h,
    maskInputOptions: a,
    slimDOMOptions: o,
    maskInputFn: d,
    maskTextFn: c,
    hooks: g,
    packFn: v,
    sampling: b = {},
    dataURLOptions: S = {},
    mousemoveWait: R,
    recordDOM: y = !0,
    recordCanvas: w = !1,
    recordCrossOriginIframes: C = !1,
    recordAfter: O = e.recordAfter === "DOMContentLoaded" ? e.recordAfter : "load",
    userTriggeredOnInput: I = !1,
    collectFonts: E = !1,
    inlineImages: k = !1,
    plugins: N,
    keepIframeSrcFn: x = () => !1,
    ignoreCSSAttributes: ue = /* @__PURE__ */ new Set([]),
    errorHandler: se
  } = e;
  nl(se);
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
  R !== void 0 && b.mousemove === void 0 && (b.mousemove = R), fe.reset();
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
  } : a !== void 0 ? a : { password: !0 }, X = cn(o);
  Za();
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
    if (H.timestamp = We(), (B = Re[0]) != null && B.isFrozen() && H.type !== D.FullSnapshot && !(H.type === D.IncrementalSnapshot && H.data.source === T.Mutation) && Re.forEach((ie) => ie.unfreeze()), $)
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
      const ie = i && F >= i, z = r && H.timestamp - J.timestamp > r;
      (ie || z) && at(!0);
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
  }, de = (L) => V({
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
  }), Ue = (L) => V({
    type: D.IncrementalSnapshot,
    data: {
      source: T.AdoptedStyleSheet,
      ...L
    }
  }), Z = new Nl({
    mutationCb: M,
    adoptedStyleSheetCb: Ue
  }), ce = new Sl({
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
  const Ce = new kl();
  Pr = new Al({
    recordCanvas: w,
    mutationCb: ae,
    win: window,
    blockClass: s,
    blockSelector: l,
    mirror: fe,
    sampling: b.canvas,
    dataURLOptions: S
  });
  const be = new vl({
    mutationCb: M,
    scrollCb: de,
    bypassOptions: {
      blockClass: s,
      blockSelector: l,
      maskTextClass: u,
      maskTextSelector: p,
      inlineStylesheet: n,
      maskInputOptions: G,
      dataURLOptions: S,
      maskTextFn: c,
      maskInputFn: d,
      recordCanvas: w,
      inlineImages: k,
      sampling: b,
      slimDOMOptions: X,
      iframeManager: ce,
      stylesheetManager: Z,
      canvasManager: Pr,
      keepIframeSrcFn: x,
      processedNodeManager: Ce
    },
    mirror: fe
  });
  at = (L = !1) => {
    if (!y)
      return;
    V(
      {
        type: D.Meta,
        data: {
          href: window.location.href,
          width: Nn(),
          height: An()
        }
      },
      L
    ), Z.reset(), be.init(), Re.forEach((B) => B.lock());
    const Y = oa(document, {
      mirror: fe,
      blockClass: s,
      blockSelector: l,
      maskTextClass: u,
      maskTextSelector: p,
      inlineStylesheet: n,
      maskAllInputs: G,
      maskTextFn: c,
      maskInputFn: d,
      slimDOM: X,
      dataURLOptions: S,
      recordCanvas: w,
      inlineImages: k,
      onSerialize: (B) => {
        Pn(B, fe) && ce.addIframe(B), Tn(B, fe) && Z.trackLinkElement(B), Br(B) && be.addShadowRoot(P.shadowRoot(B), document);
      },
      onIframeLoad: (B, H) => {
        ce.attachIframe(B, H), be.observeAttachShadow(B);
      },
      onStylesheetLoad: (B, H) => {
        Z.attachLinkElement(B, H);
      },
      keepIframeSrcFn: x
    });
    if (!Y)
      return console.warn("Failed to snapshot the document");
    V(
      {
        type: D.FullSnapshot,
        data: {
          node: Y,
          initialOffset: In(window)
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
      return _(bl)(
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
          scrollCb: de,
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
          blockClass: s,
          ignoreClass: f,
          ignoreSelector: m,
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
          maskInputFn: d,
          maskTextFn: c,
          keepIframeSrcFn: x,
          blockSelector: l,
          slimDOMOptions: X,
          dataURLOptions: S,
          mirror: fe,
          iframeManager: ce,
          stylesheetManager: Z,
          shadowDomManager: be,
          processedNodeManager: Ce,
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
      at(), L.push(Y(document)), dt = !0;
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
      }), Ce.destroy(), dt = !1, ol();
    };
  } catch (L) {
    console.warn(L);
  }
}
me.addCustomEvent = (e, t) => {
  if (!dt)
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
  if (!dt)
    throw new Error("please take full snapshot after start recording");
  at(e);
};
me.mirror = fe;
var Pi;
(function(e) {
  e[e.NotStarted = 0] = "NotStarted", e[e.Running = 1] = "Running", e[e.Stopped = 2] = "Stopped";
})(Pi || (Pi = {}));
const { addCustomEvent: nc } = me, { freezePage: oc } = me, { takeFullSnapshot: ac } = me, Ll = "off";
function Pl(e) {
  const t = {
    "tamp.masking.level": e.maskingLevel,
    "tamp.identity.mode": Ll
  }, r = e.environment?.trim(), i = e.version?.trim();
  r && (t["deployment.environment"] = r), i && (t["service.version"] = i);
  const s = Math.round(e.viewportWidth ?? 0), l = Math.round(e.viewportHeight ?? 0);
  return s > 0 && l > 0 && (t["browser.viewport"] = `${s}x${l}`), t;
}
const Tl = "tamp.console", _l = "tamp.network";
function Dl(e) {
  return e.replace(/[^/]/g, "*");
}
function Et(e, t, r = !1) {
  try {
    const i = new URL(e, t), s = r ? Dl(i.pathname) : i.pathname;
    return i.origin === t ? s : `${i.origin}${s}`;
  } catch {
    return "(invalid url)";
  }
}
const Ul = ["/ingest/replay", "/ingest/client"];
function $l(e, t, r = []) {
  try {
    const i = new URL(e, t);
    return i.origin === t && Ul.some((s) => i.pathname.startsWith(s)) ? !1 : !r.some((s) => {
      try {
        const l = new URL(s, t);
        return i.origin === l.origin && i.pathname.startsWith(l.pathname);
      } catch {
        return !1;
      }
    });
  } catch {
    return !0;
  }
}
function Fl(e, t) {
  try {
    const r = new URL(e, t);
    return r.origin === t && r.pathname.startsWith("/api/");
  } catch {
    return !1;
  }
}
function Ti(e) {
  return Array.from(e, (t) => t.toString(16).padStart(2, "0")).join("");
}
function Bl(e = (t) => crypto.getRandomValues(new Uint8Array(t))) {
  let t = Ti(e(16)), r = Ti(e(8));
  return /^0+$/.test(t) && (t = "0".repeat(31) + "1"), /^0+$/.test(r) && (r = "0".repeat(15) + "1"), { header: `00-${t}-${r}-01`, traceId: t };
}
const zl = /^[\da-f]{2}-([\da-f]{32})-[\da-f]{16}-[\da-f]{2}$/i;
function Wl(e, t, r) {
  const i = e.fetch, s = r.now ?? (() => performance.now()), l = r.mint ?? (() => Bl()), f = async (m, u) => {
    const p = m instanceof Request ? m : new URL(String(m), r.base ?? r.origin), n = new Request(p, u);
    if (!$l(n.url, r.origin, r.unrecorded)) return i(n);
    let h = n.headers.get("traceparent")?.match(zl)?.[1]?.toLowerCase();
    if (!h && Fl(n.url, r.origin)) {
      const d = l();
      n.headers.set("traceparent", d.header), h = d.traceId;
    }
    const a = { method: n.method.toUpperCase(), url: Et(n.url, r.origin, r.maskPaths), traceId: h }, o = s();
    try {
      const d = await i(n);
      return _i(t, { ...a, status: d.status, durationMs: Math.max(0, s() - o) }), d;
    } catch (d) {
      throw _i(t, { ...a, status: 0, durationMs: Math.max(0, s() - o) }), d;
    }
  };
  return e.fetch = f, () => {
    e.fetch === f && (e.fetch = i);
  };
}
function _i(e, t) {
  try {
    e(t);
  } catch {
  }
}
const jl = ["log", "info", "warn", "error", "debug"], ql = 200, Hl = 500, Vl = String.raw`[\w.-]*?(?:password|passwd|secret|token|api[_-]?key|authorization|sess(?:ion)?[_-]?id|sid)`, Di = /^(?:Basic|Bearer|Digest|Negotiate|NTLM)\s+/i, Gl = new RegExp(
  String.raw`(?<![\w.-])(["']?)(${Vl})\1(\s*[:=]\s*)(?:"((?:[^"\\]|\\.)*)"|'([^']*)'|((?:Basic|Bearer|Digest|Negotiate|NTLM)\s+)?([^\s,;"'&}\]]+))`,
  "gi"
);
function Jl(e, t, r, i, s, l, f) {
  const m = `${t}${r}${t}${i}`;
  return s !== void 0 ? `${m}"${s.match(Di)?.[0] ?? ""}[masked]"` : l !== void 0 ? `${m}'${l.match(Di)?.[0] ?? ""}[masked]'` : `${m}${f ?? ""}[masked]`;
}
const Yl = [
  [/\b(https?:\/\/[^\s?#"']+)\?[^\s#"']*/gi, "$1?[query]"],
  [/\bBearer\s+[^\s"']+/gi, "Bearer [token]"],
  [/\beyJ[\w-]+\.[\w-]+\.[\w-]+/g, "[token]"],
  [/[\w.+-]+@[\w-]+(?:\.[\w-]+)+/g, "[email]"],
  [/\b(?:\d[ -]?){12,18}\d\b/g, "[number]"],
  [/[A-Za-z0-9+/_=-]{32,}/g, "[token]"]
];
function qe(e) {
  let t = e.replace(Gl, Jl);
  for (const [r, i] of Yl) t = t.replace(r, i);
  return t;
}
function Ui(e, t) {
  return e.length > t ? e.slice(0, t - 1) + "…" : e;
}
function Kl(e) {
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
function Xl(e) {
  return Ui(e.map((t) => Ui(qe(Kl(t)), ql)).join(" "), Hl);
}
function Ql(e, t) {
  const r = /* @__PURE__ */ new Map();
  let i = !1;
  for (const s of jl) {
    const l = e[s];
    typeof l == "function" && (r.set(s, l), e[s] = (...f) => {
      if (!i) {
        i = !0;
        try {
          t(s, Xl(f));
        } catch {
        } finally {
          i = !1;
        }
      }
      l.apply(e, f);
    });
  }
  return () => {
    for (const [s, l] of r) e[s] = l;
  };
}
const $i = 'url("data:,")', Fi = '"data:,"', Zl = /* @__PURE__ */ new Set(["url", "src"]), eu = /* @__PURE__ */ new Set(["image-set", "-webkit-image-set", "image"]), tu = /* @__PURE__ */ new Set(["var", "attr"]);
function ze(e) {
  return !e.includes("(") && !e.includes("@") ? e : Vn(e, !1);
}
function Vn(e, t) {
  const r = e.length;
  let i = "", s = 0, l = 0;
  const f = (m, u, p) => {
    i += e.slice(s, m) + p, s = u;
  };
  for (; l < r; ) {
    const m = e[l];
    if (m === '"' || m === "'") {
      const u = Wr(e, l);
      t && f(l, u, Fi), l = u;
    } else if (m === "/" && e[l + 1] === "*") {
      const u = e.indexOf("*/", l + 2);
      l = u < 0 ? r : u + 2;
    } else if (m === "@") {
      const [u, p] = Bi(e, l + 1);
      if (l = p, zi(u).toLowerCase() === "import") {
        const n = su(e, l);
        (e[n] === '"' || e[n] === "'") && (l = Wr(e, n), f(n, l, $i));
      }
    } else if (ou(e, l)) {
      const u = l, [p, n] = Bi(e, l);
      if (l = n, e[l] !== "(") continue;
      const h = zi(p).toLowerCase(), a = Zl.has(h) ? $i : t && tu.has(h) ? Fi : null;
      if (a === null && !eu.has(h)) continue;
      const o = ru(e, l + 1), d = o < 0 ? r : o;
      if (a !== null)
        f(u, d, a);
      else {
        const c = e.slice(l + 1, o < 0 ? r : o - 1);
        f(l + 1, d, Vn(c, !0) + (o < 0 ? "" : ")"));
      }
      l = d;
    } else
      l++;
  }
  return s === 0 ? e : i + e.slice(s);
}
function Wr(e, t) {
  const r = e[t];
  let i = t + 1;
  for (; i < e.length; ) {
    const s = e[i];
    if (s === "\\") i += 2;
    else {
      if (s === r) return i + 1;
      if (s === `
`) return i;
      i++;
    }
  }
  return e.length;
}
function ru(e, t) {
  let r = 1, i = t;
  for (; i < e.length; ) {
    const s = e[i];
    if (s === '"' || s === "'") {
      i = Wr(e, i);
      continue;
    }
    if (s === "\\") i++;
    else if (s === "(") r++;
    else if (s === ")" && --r === 0) return i + 1;
    i++;
  }
  return -1;
}
function su(e, t) {
  let r = t;
  for (; ; ) {
    for (; r < e.length && iu(e.charCodeAt(r)); ) r++;
    if (e[r] !== "/" || e[r + 1] !== "*") return r;
    const i = e.indexOf("*/", r + 2);
    r = i < 0 ? e.length : i + 2;
  }
}
const iu = (e) => e === 32 || e === 9 || e === 10 || e === 12 || e === 13, Gn = (e) => e >= 65 && e <= 90 || e >= 97 && e <= 122 || e === 95 || e >= 128, nu = (e) => Gn(e) || e === 45 || e >= 48 && e <= 57, Jn = (e, t) => e[t] === "\\" && t + 1 < e.length && e[t + 1] !== `
`;
function ou(e, t) {
  const r = e.charCodeAt(t);
  return Gn(r) || r === 45 || Jn(e, t);
}
function Bi(e, t) {
  let r = t;
  for (; r < e.length; )
    if (nu(e.charCodeAt(r)))
      r++;
    else if (Jn(e, r)) {
      const i = /^[\da-fA-F]{1,6}\s?/.exec(e.slice(r + 1, r + 8));
      r += 1 + (i ? i[0].length : 1);
    } else
      break;
  return [e.slice(t, r), r];
}
function zi(e) {
  return e.includes("\\") ? e.replace(/\\([\da-fA-F]{1,6})\s?|\\([\s\S])/g, (t, r, i) => {
    if (r === void 0) return i;
    const s = parseInt(r, 16);
    return s === 0 || s > 1114111 || s >= 55296 && s <= 57343 ? "�" : String.fromCodePoint(s);
  }) : e;
}
const jr = ["inputs", "default", "strict"], Yn = "default", au = "tamp-mask", lu = "tamp-ignore", uu = /^(?:tamp|rr)-mask$/, cu = /^(?:tamp|rr)-block$/, fu = `.${au}, .rr-mask`, hu = "img, picture, video, audio, canvas, svg, iframe, object, embed";
function Kn(e) {
  if (typeof e != "string") return null;
  const t = e.trim().toLowerCase();
  return jr.includes(t) ? t : null;
}
function pu(e, t) {
  return jr.indexOf(e) >= jr.indexOf(t) ? e : t;
}
function De(e) {
  return e.replace(/\S/g, "*");
}
function du(e) {
  try {
    return !!e?.closest?.(fu);
  } catch {
    return !1;
  }
}
const mu = (e, t) => du(t) ? De(e) : qe(e);
function gu(e) {
  const t = {
    maskAllInputs: !0,
    maskTextClass: uu,
    blockClass: cu,
    ignoreClass: lu,
    ignoreSelector: ".rr-ignore",
    recordCanvas: !1,
    inlineImages: !1,
    collectFonts: !1
  };
  switch (e) {
    case "strict":
      return { ...t, maskTextSelector: "*", maskTextFn: (r) => De(r), blockSelector: hu };
    case "default":
      return { ...t, maskTextSelector: "*", maskTextFn: mu };
    case "inputs":
      return t;
  }
}
const yu = /* @__PURE__ */ new Set([
  "title",
  "alt",
  "placeholder",
  "label",
  "aria-label",
  "aria-description",
  "aria-placeholder",
  "aria-roledescription",
  "aria-valuetext"
]), Xn = 2, Qn = 3, Zn = 0, wu = 8, bu = 10, Su = 13, vu = 15, eo = 2, Cu = 3, Ru = 5;
function to(e, t, r) {
  let i = null;
  for (const [s, l] of Object.entries(e))
    typeof l == "string" && t.has(s.toLowerCase()) && (i ?? (i = { ...e }), i[s] = r(l));
  return i ?? e;
}
function qr(e, t, r) {
  if (!e || typeof e != "object") return e;
  const i = e.type === eo && e.attributes ? to(e.attributes, t, r) : e.attributes, s = Array.isArray(e.childNodes) ? e.childNodes.map((l) => qr(l, t, r)) : e.childNodes;
  return i === e.attributes && s === e.childNodes ? e : { ...e, attributes: i, childNodes: s };
}
function xu(e) {
  const t = yu, r = qe;
  if (e.type === Xn && e.data.node)
    return { ...e, data: { ...e.data, node: qr(e.data.node, t, r) } };
  if (e.type === Qn && e.data.source === Zn) {
    const i = { ...e.data };
    return Array.isArray(i.adds) && (i.adds = i.adds.map((s) => ({ ...s, node: qr(s.node, t, r) }))), Array.isArray(i.attributes) && (i.attributes = i.attributes.map(
      (s) => s.attributes ? { ...s, attributes: to(s.attributes, t, r) } : s
    )), { ...e, data: i };
  }
  return e;
}
const Ye = (e) => typeof e == "number" || typeof e == "boolean" ? e : void 0, Wi = (e) => typeof e == "string" ? e : Ye(e), ge = (e) => (t) => typeof t == "string" ? e.test(t) ? t : De(t) : Ye(t), Ou = (e) => typeof e == "string" ? "" : Ye(e), ji = (e) => typeof e == "string" ? ze(e) : !e || typeof e != "object" || Array.isArray(e) ? Ye(e) : Object.fromEntries(
  Object.entries(e).map(([t, r]) => [
    t,
    typeof r == "string" ? ze(r) : Array.isArray(r) ? [ze(String(r[0] ?? "")), r[1]] : r
  ])
), qi = /^[+-]?(?:\d+(?:\.\d*)?|\.\d+)(?:px|%|\*)?$/i, Tr = /^[a-z][\w+./ -]{0,127}$/i, Eu = /^(?:true|false|mixed|undefined|page|step|location|date|time|grammar|spelling)$/i, Mu = [
  // The page's selectors match on these, so its stylesheets lay the replay out as they laid out the page.
  ["class", Wi],
  ["id", Wi],
  // Inline style and recorded stylesheet text, URLs neutralized.
  ["style", ji],
  ["_cssText", ji],
  // Keywords that change how an element renders: input and list types, link relations, ARIA roles (selectors).
  ["rel", ge(Tr)],
  ["type", ge(Tr)],
  ["role", ge(Tr)],
  // Sizes and table structure.
  ...["width", "height", "colspan", "rowspan", "span", "cols", "rows", "size", "tabindex"].map((e) => [e, ge(qi)]),
  // Text direction and language change layout (bidi, hyphenation, :lang() selectors).
  ["dir", ge(/^(?:ltr|rtl|auto)$/i)],
  ["lang", ge(/^[a-z]{1,8}(?:-[a-z\d]{1,8})*$/i)],
  // Boolean state: what is shown, open, checked or disabled.
  ...["hidden", "disabled", "checked", "selected", "open", "multiple", "readonly"].map((e) => [e, Ou]),
  // ARIA state from a closed vocabulary: menus and tabs are commonly shown and hidden by selectors on these.
  ...["expanded", "hidden", "selected", "checked", "pressed", "current", "disabled", "invalid", "busy", "modal", "readonly", "required"].map(
    (e) => [`aria-${e}`, ge(Eu)]
  ),
  // rrweb's replay internals: a blocked element's placeholder size, scroll positions, a dialog's modality.
  ...["rr_width", "rr_height", "rr_scrollLeft", "rr_scrollTop"].map((e) => [e, ge(qi)]),
  ["rr_open_mode", ge(/^(?:modal|non-modal)$/)]
], Hi = new Map(Mu.map(([e, t]) => [e.toLowerCase(), t])), Iu = /* @__PURE__ */ new Set([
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
function Au(e) {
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
function ro(e, t = !1) {
  const r = {};
  for (const [i, s] of Object.entries(e)) {
    const l = i.toLowerCase();
    let f;
    s === null ? f = null : Hi.has(l) ? f = Hi.get(l)(s) : l === "href" ? f = t ? void 0 : Au(s) : Iu.has(l) || l.startsWith("rr_") || l.startsWith("on") ? f = void 0 : f = typeof s == "string" ? De(s) : Ye(s), f !== void 0 && (r[i] = f);
  }
  return r;
}
function Hr(e, t) {
  if (!e || typeof e != "object") return e;
  const r = { ...e };
  if (e.type === eo && e.attributes) {
    const i = String(e.tagName ?? "").toLowerCase() === "link";
    i && typeof e.id == "number" && t.links.add(e.id), r.attributes = ro(e.attributes, i);
  } else e.type === Cu && typeof e.textContent == "string" ? r.textContent = ze(e.textContent) : e.type === Ru && typeof e.textContent == "string" && (r.textContent = De(e.textContent));
  return Array.isArray(e.childNodes) && (r.childNodes = e.childNodes.map((i) => Hr(i, t))), r;
}
const ke = (e) => typeof e == "string" ? ze(e) : e, Vi = (e) => e && typeof e == "object" ? { ...e, rule: ke(e.rule) } : e;
function Ie(e, t, r) {
  Array.isArray(e[t]) && (e[t] = e[t].map(r));
}
function Nu(e, t) {
  if (e.type === Xn && e.data.node)
    return { ...e, data: { ...e.data, node: Hr(e.data.node, t) } };
  if (e.type !== Qn) return e;
  const r = { ...e.data };
  switch (r.source) {
    case Zn:
      Ie(r, "adds", (i) => ({ ...i, node: Hr(i.node, t) })), Ie(
        r,
        "attributes",
        (i) => i.attributes ? { ...i, attributes: ro(i.attributes, t.links.has(i.id)) } : i
      ), Ie(r, "texts", (i) => ({ ...i, value: ke(i.value) }));
      break;
    case wu:
      Ie(r, "adds", Vi), "replace" in r && (r.replace = ke(r.replace)), "replaceSync" in r && (r.replaceSync = ke(r.replaceSync));
      break;
    case Su:
      if (r.set && typeof r.set == "object") {
        const i = r.set;
        r.set = { ...i, value: ke(i.value) };
      }
      break;
    case vu:
      Ie(r, "styles", (i) => {
        const s = { ...i };
        return Ie(s, "rules", Vi), s;
      });
      break;
    case bu:
      "fontSource" in r && (r.fontSource = ke(r.fontSource));
      break;
    default:
      return e;
  }
  return { ...e, data: r };
}
function Gi(e) {
  const t = e;
  return t && typeof t == "object" && t.data ? t : null;
}
function ku(e) {
  if (e === "inputs") return (r) => r;
  if (e === "default")
    return (r) => {
      const i = Gi(r);
      return i ? xu(i) : r;
    };
  const t = { links: /* @__PURE__ */ new Set() };
  return (r) => {
    const i = Gi(r);
    return i ? Nu(i, t) : r;
  };
}
function Lu(e, t) {
  return t === "strict" ? De(e) : e;
}
async function Pu(e, t, r, i = (...s) => fetch(...s)) {
  if (e === "strict") return "strict";
  try {
    const s = await i(t, { headers: { "X-Tamp-Project-Key": r } });
    if (!s.ok) return "strict";
    const l = await s.json(), f = Kn(l?.minimumMaskingLevel);
    return f ? pu(e, f) : "strict";
  } catch {
    return "strict";
  }
}
const Tu = "/ingest/replay", _u = 5e3, Du = 4;
function Uu(e, t) {
  const r = e;
  return r?.type === Du && typeof r.data?.href == "string" ? { ...r, data: { ...r.data, href: Et(r.data.href, location.origin, t) } } : e;
}
function $u(e, t = {}, r = {}) {
  const i = r.sessionId ?? crypto.randomUUID(), s = r.ingestUrl ?? Tu, l = r.policyUrl ?? `${s}/policy`;
  let f = [], m = {}, u = !1, p = !1, n = null;
  async function h(c = !1) {
    if (f.length === 0) return;
    const g = f;
    f = [];
    const v = JSON.stringify({
      sessionId: i,
      startUrl: Et(location.href, location.origin, u),
      userAgent: navigator.userAgent,
      attributes: m,
      events: g
    });
    try {
      (await fetch(s, {
        method: "POST",
        headers: { "Content-Type": "application/json", "X-Tamp-Project-Key": e },
        body: v,
        keepalive: c
      }))?.status === 403 && a();
    } catch {
      f = g.concat(f);
    }
  }
  function a() {
    n?.(), n = null, f = [];
  }
  function o(c) {
    m = Pl({
      ...t,
      maskingLevel: c,
      viewportWidth: window.innerWidth,
      viewportHeight: window.innerHeight
    }), u = c === "strict";
    const g = ku(c), v = me({
      emit(y) {
        f.push(g(Uu(y, u)));
      },
      ...gu(c)
    }), b = [
      Wl(globalThis, (y) => me.addCustomEvent(_l, y), {
        origin: location.origin,
        base: location.href,
        unrecorded: [s, ...r.unrecorded ?? []],
        maskPaths: u
      }),
      Ql(
        console,
        (y, w) => me.addCustomEvent(Tl, { level: y, message: Lu(w, c) })
      )
    ], S = window.setInterval(() => void h(), _u), R = () => void h(!0);
    window.addEventListener("beforeunload", R), n = () => {
      window.clearInterval(S), window.removeEventListener("beforeunload", R);
      for (const y of b) y();
      v?.();
    };
  }
  const d = Pu(r.maskingLevel ?? Yn, l, e).then((c) => p ? null : (o(c), c));
  return {
    sessionId: i,
    ready: d,
    stop() {
      p = !0, n?.(), n = null, h(!0);
    }
  };
}
const Fu = 5e3, _r = 25, Dr = 100, Bu = 1e3, zu = 8e3, Wu = 2048;
function Ji(e, t) {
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
function ju(e, t, r) {
  const i = {
    kind: e.kind?.trim() || "script",
    level: e.level === "warn" ? "warn" : "error",
    message: Ji(qe(e.message || "Unknown error"), Bu),
    atUnixMs: r
  };
  e.stack && (i.stack = Ji(qe(e.stack), zu)), e.url && (i.url = Et(e.url, t));
  const s = typeof e.type == "string" ? e.type.trim() : "";
  return s && s.length <= Wu && (i.exceptionType = s), i;
}
function qu(e, t) {
  const r = e.target;
  if (r && r !== t) {
    const s = typeof r.src == "string" && r.src ? r.src : typeof r.href == "string" && r.href ? r.href : null;
    if (s)
      return { kind: "script", message: `Failed to load ${typeof r.tagName == "string" ? r.tagName.toLowerCase() : "resource"}`, url: s };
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
function Hu(e) {
  return { kind: "unhandled", message: Vr(e), stack: e instanceof Error ? e.stack ?? null : null };
}
function Vu(e) {
  const t = e.now ?? (() => Date.now()), r = e.send ?? ((c, g) => globalThis.fetch(c, g));
  let i = [], s = !1;
  const l = {};
  e.serviceName && (l.serviceName = e.serviceName), e.serviceVersion && (l.serviceVersion = e.serviceVersion), e.environment && (l.deploymentEnvironment = e.environment);
  function f(c) {
    if (!s) {
      try {
        i.push(ju(c, e.origin, t()));
      } catch {
        return;
      }
      i.length > Dr && (i = i.slice(-Dr)), i.length >= _r && m();
    }
  }
  async function m(c = !1) {
    if (i.length === 0) return;
    const g = i.slice(0, _r);
    i = i.slice(_r);
    try {
      await r(e.ingestUrl, {
        method: "POST",
        headers: { "Content-Type": "application/json", "X-Tamp-Project-Key": e.projectKey },
        body: JSON.stringify({ sessionId: e.sessionId(), userAgent: e.userAgent, ...l, events: g }),
        keepalive: c
      });
    } catch {
      i = g.concat(i).slice(0, Dr);
    }
  }
  const u = (c) => {
    const g = qu(c, e.target);
    g && f(g);
  }, p = (c) => f(Hu(c.reason)), n = () => void m(!0), h = () => {
    e.doc?.visibilityState === "hidden" && m(!0);
  };
  e.target.addEventListener("error", u, !0), e.target.addEventListener("unhandledrejection", p), e.target.addEventListener("pagehide", n), e.doc?.addEventListener("visibilitychange", h);
  const a = e.setInterval ?? ((c, g) => globalThis.setInterval(c, g)), o = e.clearInterval ?? ((c) => globalThis.clearInterval(c)), d = a(() => void m(), Fu);
  return {
    report: f,
    flush: m,
    pending: () => i.length,
    stop() {
      s || (s = !0, o(d), e.target.removeEventListener("error", u, !0), e.target.removeEventListener("unhandledrejection", p), e.target.removeEventListener("pagehide", n), e.doc?.removeEventListener("visibilitychange", h), m(!0));
    }
  };
}
const Gu = "tamp_session_id", Yi = "tamp.observer.session", Ju = /^[A-Za-z0-9._-]{8,128}$/;
function Yu(e) {
  return typeof e == "string" && Ju.test(e);
}
function Ku(e, t = () => crypto.randomUUID()) {
  try {
    const i = e?.getItem(Yi);
    if (Yu(i)) return i;
  } catch {
  }
  const r = t();
  try {
    e?.setItem(Yi, r);
  } catch {
  }
  return r;
}
function Xu(e, t) {
  return `${Gu}=${encodeURIComponent(e)}; Path=/; SameSite=Lax${t ? "; Secure" : ""}`;
}
function Ki(e, t, r) {
  try {
    e.cookie = Xu(t, r);
  } catch {
  }
}
const Ur = Symbol.for("tamp.observer.browser");
function He() {
  const e = globalThis;
  return e[Ur] ?? (e[Ur] = { sessionId: null, recording: null, errors: null, unlisten: null });
}
function Qu(e) {
  if (!e || typeof e != "object") return null;
  const t = e, r = typeof t.projectKey == "string" ? t.projectKey.trim() : "";
  if (!r || typeof t.endpoint != "string") return null;
  const i = (s) => typeof s == "string" && s.trim() ? s.trim() : null;
  return {
    projectKey: r,
    endpoint: t.endpoint.trim().replace(/\/+$/, ""),
    serviceName: i(t.serviceName),
    environment: i(t.environment),
    version: i(t.version),
    replay: t.replay !== !1,
    errors: t.errors !== !1,
    // Absent means the default; a value that is present but unknown fails closed rather than open.
    maskingLevel: t.maskingLevel === void 0 || t.maskingLevel === null ? Yn : Kn(t.maskingLevel) ?? "strict"
  };
}
function Zu() {
  try {
    return globalThis.sessionStorage ?? null;
  } catch {
    return null;
  }
}
function so(e) {
  const t = He();
  if (t.sessionId) return t.sessionId;
  const r = Qu(e);
  if (!r) return null;
  const i = Ku(Zu()), s = location.protocol === "https:";
  Ki(document, i, s);
  const l = () => {
    document.visibilityState !== "hidden" && Ki(document, i, s);
  };
  document.addEventListener("visibilitychange", l), window.addEventListener("focus", l);
  const f = `${r.endpoint}/ingest/replay`, m = `${r.endpoint}/ingest/client`;
  return t.sessionId = i, t.unlisten = () => {
    document.removeEventListener("visibilitychange", l), window.removeEventListener("focus", l);
  }, r.errors && (t.errors = Vu({
    target: window,
    doc: document,
    ingestUrl: m,
    projectKey: r.projectKey,
    sessionId: () => He().sessionId,
    origin: location.origin,
    userAgent: navigator.userAgent,
    serviceName: r.serviceName,
    serviceVersion: r.version,
    environment: r.environment
  })), r.replay && (t.recording = $u(
    r.projectKey,
    { environment: r.environment, version: r.version },
    { sessionId: i, ingestUrl: f, unrecorded: [m], maskingLevel: r.maskingLevel }
  )), i;
}
function ec() {
  const e = He();
  e.recording?.stop(), e.errors?.stop(), e.unlisten?.(), e.recording = null, e.errors = null, e.unlisten = null, e.sessionId = null;
}
function tc() {
  return He().sessionId;
}
function rc(e) {
  !e || typeof e.message != "string" || He().errors?.report(e);
}
const sc = "tamp-observer-config";
function ic(e) {
  const r = e.getElementById(sc)?.textContent?.trim();
  if (!r) return null;
  try {
    return JSON.parse(r);
  } catch {
    return null;
  }
}
function io(e = document) {
  try {
    return so(ic(e));
  } catch {
    return null;
  }
}
function lc() {
  io();
}
function uc() {
  io();
}
globalThis.TampObserver = { start: so, stop: ec, sessionId: tc, reportError: rc };
export {
  sc as CONFIG_ELEMENT_ID,
  io as autoStart,
  uc as beforeStart,
  lc as beforeWebStart,
  ic as readConfig,
  rc as reportError,
  tc as sessionId,
  so as start,
  ec as stop
};
