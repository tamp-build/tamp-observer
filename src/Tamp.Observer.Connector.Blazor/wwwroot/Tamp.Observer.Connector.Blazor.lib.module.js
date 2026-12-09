var _n = Object.defineProperty, Tn = (e, t, s) => t in e ? _n(e, t, { enumerable: !0, configurable: !0, writable: !0, value: s }) : e[t] = s, A = (e, t, s) => Tn(e, typeof t != "symbol" ? t + "" : t, s), ss, Dn = Object.defineProperty, Un = (e, t, s) => t in e ? Dn(e, t, { enumerable: !0, configurable: !0, writable: !0, value: s }) : e[t] = s, is = (e, t, s) => Un(e, typeof t != "symbol" ? t + "" : t, s), K = /* @__PURE__ */ ((e) => (e[e.Document = 0] = "Document", e[e.DocumentType = 1] = "DocumentType", e[e.Element = 2] = "Element", e[e.Text = 3] = "Text", e[e.CDATA = 4] = "CDATA", e[e.Comment = 5] = "Comment", e))(K || {});
const ns = {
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
}, os = {
  Node: ["contains", "getRootNode"],
  ShadowRoot: ["getSelection"],
  Element: [],
  MutationObserver: ["constructor"]
}, je = {}, Li = {}, $n = () => !!globalThis.Zone;
function Fr(e) {
  if (je[e])
    return je[e];
  const t = globalThis[e], s = t.prototype, n = e in ns ? ns[e] : void 0, r = !!(n && // @ts-expect-error 2345
  n.every(
    (m) => {
      var l, d;
      return !!((d = (l = Object.getOwnPropertyDescriptor(s, m)) == null ? void 0 : l.get) != null && d.toString().includes("[native code]"));
    }
  )), u = e in os ? os[e] : void 0, f = !!(u && u.every(
    // @ts-expect-error 2345
    (m) => {
      var l;
      return typeof s[m] == "function" && ((l = s[m]) == null ? void 0 : l.toString().includes("[native code]"));
    }
  ));
  if (r && f && !$n())
    return je[e] = t.prototype, t.prototype;
  try {
    const m = document.createElement("iframe");
    m.style.display = "none", document.body.appendChild(m);
    const l = m.contentWindow;
    if (!l) return t.prototype;
    const d = l[e].prototype;
    if (!d)
      return m.remove(), s;
    const i = navigator.userAgent;
    return i.includes("Safari") && !i.includes("Chrome") ? (m.classList.add("rr-block"), m.setAttribute("__rrwebUntaintedMutationObserver", ""), Li[e] = () => m.remove()) : m.remove(), je[e] = d;
  } catch {
    return s;
  }
}
const xt = {};
function ne(e, t, s) {
  var n, r;
  const u = (n = xt[e]) == null ? void 0 : n[s];
  if (u) return u.call(t);
  const f = Fr(e), m = (r = Object.getOwnPropertyDescriptor(
    f,
    s
  )) == null ? void 0 : r.get;
  return m ? ((xt[e] || (xt[e] = {}))[s] = m, m.call(t)) : t[s];
}
const Rt = {};
function _i(e, t, s) {
  const n = `${e}.${String(s)}`;
  if (Rt[n])
    return Rt[n].bind(
      t
    );
  const u = Fr(e)[s];
  return typeof u != "function" ? t[s] : (Rt[n] = u, u.bind(t));
}
function Fn(e) {
  return ne("Node", e, "ownerDocument");
}
function Bn(e) {
  return ne("Node", e, "childNodes");
}
function zn(e) {
  return ne("Node", e, "parentNode");
}
function Wn(e) {
  return ne("Node", e, "parentElement");
}
function qn(e) {
  return ne("Node", e, "textContent");
}
function jn(e) {
  return ne("Node", e, "firstChild");
}
function Hn(e) {
  return ne("Node", e, "lastChild");
}
function Vn(e) {
  return ne("Node", e, "nextSibling");
}
function Gn(e) {
  return ne("Node", e, "previousSibling");
}
function Jn(e, t) {
  return _i("Node", e, "contains")(t);
}
function Yn(e) {
  return _i("Node", e, "getRootNode")();
}
function Kn(e) {
  return !e || !("host" in e) ? null : ne("ShadowRoot", e, "host");
}
function Xn(e) {
  return e.styleSheets;
}
function Qn(e) {
  return !e || !("shadowRoot" in e) ? null : ne("Element", e, "shadowRoot");
}
function Zn(e, t) {
  return ne("Element", e, "querySelector")(t);
}
function eo(e, t) {
  return ne("Element", e, "querySelectorAll")(t);
}
function to() {
  return [
    Fr("MutationObserver").constructor,
    Li.MutationObserver ?? (() => {
    })
  ];
}
let Ti = Date.now;
/* @__PURE__ */ /[1-9][0-9]{12}/.test(Date.now().toString()) || (Ti = () => (/* @__PURE__ */ new Date()).getTime());
function ro(e, t, s) {
  try {
    if (!(t in e))
      return () => {
      };
    const n = e[t], r = s(n);
    return typeof r == "function" && (r.prototype = r.prototype || {}, Object.defineProperties(r, {
      __rrweb_original__: {
        enumerable: !1,
        value: n
      }
    })), e[t] = r, () => {
      e[t] = n;
    };
  } catch {
    return () => {
    };
  }
}
const Q = {
  ownerDocument: Fn,
  childNodes: Bn,
  parentNode: zn,
  parentElement: Wn,
  textContent: qn,
  firstChild: jn,
  lastChild: Hn,
  nextSibling: Vn,
  previousSibling: Gn,
  contains: Jn,
  getRootNode: Yn,
  host: Kn,
  styleSheets: Xn,
  shadowRoot: Qn,
  querySelector: Zn,
  querySelectorAll: eo,
  nowTimestamp: Ti,
  mutationObserverCtor: to,
  patch: ro
};
function Di(e) {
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
function Te(e) {
  return Object.prototype.toString.call(e) === "[object ShadowRoot]";
}
function so(e) {
  return e.includes(" background-clip: text;") && !e.includes(" -webkit-background-clip: text;") && (e = e.replace(
    /\sbackground-clip:\s*text;/g,
    " -webkit-background-clip: text; background-clip: text;"
  )), e;
}
function io(e) {
  const { cssText: t } = e;
  if (t.split('"').length < 3) return t;
  const s = ["@import", `url(${JSON.stringify(e.href)})`];
  return e.layerName === "" ? s.push("layer") : e.layerName && s.push(`layer(${e.layerName})`), e.supportsText && s.push(`supports(${e.supportsText})`), e.media.length && s.push(e.media.mediaText), s.join(" ") + ";";
}
function Pr(e) {
  try {
    const t = e.rules || e.cssRules;
    if (!t)
      return null;
    let s = e.href;
    !s && e.ownerNode && (s = e.ownerNode.baseURI);
    const n = Array.from(
      t,
      (r) => Ui(r, s)
    ).join("");
    return so(n);
  } catch {
    return null;
  }
}
function Ui(e, t) {
  if (oo(e)) {
    let s;
    try {
      s = // for same-origin stylesheets,
      // we can access the imported stylesheet rules directly
      Pr(e.styleSheet) || // work around browser issues with the raw string `@import url(...)` statement
      io(e);
    } catch {
      s = e.cssText;
    }
    return e.styleSheet.href ? it(s, e.styleSheet.href) : s;
  } else {
    let s = e.cssText;
    return ao(e) && e.selectorText.includes(":") && (s = no(s)), t ? it(s, t) : s;
  }
}
function no(e) {
  const t = /(\[(?:[\w-]+)[^\\])(:(?:[\w-]+)\])/gm;
  return e.replace(t, "$1\\$2");
}
function oo(e) {
  return "styleSheet" in e;
}
function ao(e) {
  return "selectorText" in e;
}
class $i {
  constructor() {
    is(this, "idNodeMap", /* @__PURE__ */ new Map()), is(this, "nodeMetaMap", /* @__PURE__ */ new WeakMap());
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
      (n) => this.removeNodeFromMap(n)
    );
  }
  has(t) {
    return this.idNodeMap.has(t);
  }
  hasNode(t) {
    return this.nodeMetaMap.has(t);
  }
  add(t, s) {
    const n = s.id;
    this.idNodeMap.set(n, t), this.nodeMetaMap.set(t, s);
  }
  replace(t, s) {
    const n = this.getNode(t);
    if (n) {
      const r = this.nodeMetaMap.get(n);
      r && this.nodeMetaMap.set(s, r);
    }
    this.idNodeMap.set(t, s);
  }
  reset() {
    this.idNodeMap = /* @__PURE__ */ new Map(), this.nodeMetaMap = /* @__PURE__ */ new WeakMap();
  }
}
function lo() {
  return new $i();
}
function rt({
  element: e,
  maskInputOptions: t,
  tagName: s,
  type: n,
  value: r,
  maskInputFn: u
}) {
  let f = r || "";
  const m = n && Se(n);
  return (t[s.toLowerCase()] || m && t[m]) && (u ? f = u(f, e) : f = "*".repeat(f.length)), f;
}
function Se(e) {
  return e.toLowerCase();
}
const as = "__rrweb_original__";
function uo(e) {
  const t = e.getContext("2d");
  if (!t) return !0;
  const s = 50;
  for (let n = 0; n < e.width; n += s)
    for (let r = 0; r < e.height; r += s) {
      const u = t.getImageData, f = as in u ? u[as] : u;
      if (new Uint32Array(
        // eslint-disable-next-line @typescript-eslint/no-unsafe-argument, @typescript-eslint/no-unsafe-member-access
        f.call(
          t,
          n,
          r,
          Math.min(s, e.width - n),
          Math.min(s, e.height - r)
        ).data.buffer
      ).some((l) => l !== 0)) return !1;
    }
  return !0;
}
function st(e) {
  const t = e.type;
  return e.hasAttribute("data-rr-is-password") ? "password" : t ? (
    // eslint-disable-next-line @typescript-eslint/no-unnecessary-type-assertion
    Se(t)
  ) : null;
}
function Fi(e, t) {
  let s;
  try {
    s = new URL(e, t ?? window.location.href);
  } catch {
    return null;
  }
  const n = /\.([0-9a-z]+)(?:$)/i, r = s.pathname.match(n);
  return r?.[1] ?? null;
}
function co(e) {
  let t = "";
  return e.indexOf("//") > -1 ? t = e.split("/").slice(0, 3).join("/") : t = e.split("/")[0], t = t.split("?")[0], t;
}
const fo = /url\((?:(')([^']*)'|(")(.*?)"|([^)]*))\)/gm, ho = /^(?:[a-z+]+:)?\/\//i, po = /^www\..*/i, mo = /^(data:)([^,]*),(.*)/i;
function it(e, t) {
  return (e || "").replace(
    fo,
    (s, n, r, u, f, m) => {
      const l = r || f || m, d = n || u || "";
      if (!l)
        return s;
      if (ho.test(l) || po.test(l))
        return `url(${d}${l}${d})`;
      if (mo.test(l))
        return `url(${d}${l}${d})`;
      if (l[0] === "/")
        return `url(${d}${co(t) + l}${d})`;
      const i = l.split("#")[0], h = l.substring(i.length), a = t.split("#")[0].split("/"), o = i.split("/");
      a.pop();
      for (const p of o)
        p !== "." && (p === ".." ? a.pop() : a.push(p));
      return `url(${d}${a.join("/")}${h}${d})`;
    }
  );
}
const Bi = "(?:/\\*[^*]*\\*/)|[\\s;]", go = new RegExp(`${Bi}|\\b(0)px?`, "g"), yo = new RegExp(Bi, "g");
function He(e, t = !1) {
  return t ? e.replace(yo, "") : e.replace(go, "$1");
}
function wo(e, t, s = !1) {
  const n = Array.from(t.childNodes), r = [];
  let u = 0;
  if (n.length > 1 && e && typeof e == "string") {
    let f = He(e, s);
    const m = f.length / e.length;
    for (let l = 1; l < n.length; l++)
      if (n[l].textContent && typeof n[l].textContent == "string") {
        const d = He(
          n[l].textContent,
          s
        ), i = 100;
        let h = 3;
        for (; h < d.length && // keep consuming css identifiers (to get a decent chunk more quickly)
        (d[h].match(/[a-zA-Z0-9]/) || // substring needs to be unique to this section
        d.indexOf(d.substring(0, h), 1) !== -1); h++)
          ;
        for (; h < d.length; h++) {
          let a = d.substring(0, h), o = f.split(a), p = -1;
          if (o.length === 2)
            p = o[0].length;
          else if (o.length > 2 && o[0] === "" && n[l - 1].textContent !== "")
            p = f.indexOf(a, 1);
          else if (o.length === 1) {
            if (a = a.substring(
              0,
              a.length - 1
            ), o = f.split(a), o.length <= 1)
              return r.push(e), r;
            h = i + 1;
          } else h === d.length - 1 && (p = f.indexOf(a));
          if (o.length >= 2 && h > i) {
            const c = n[l - 1].textContent;
            if (c && typeof c == "string") {
              const g = He(c).length;
              p = f.indexOf(a, g);
            }
            p === -1 && (p = o[0].length);
          }
          if (p !== -1) {
            let c = Math.floor(p / m);
            for (; c > 0 && c < e.length; ) {
              if (u += 1, u > 50 * n.length)
                return r.push(e), r;
              const g = He(
                e.substring(0, c),
                s
              );
              if (g.length === p) {
                r.push(e.substring(0, c)), e = e.substring(c), f = f.substring(p);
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
function bo(e, t) {
  return wo(e, t).join("/* rr_split */");
}
let So = 1;
const vo = new RegExp("[^a-z0-9-_:]"), nt = -2;
function zi() {
  return So++;
}
function Co(e) {
  if (e instanceof HTMLFormElement)
    return "form";
  const t = Se(e.tagName);
  return vo.test(t) ? "div" : t;
}
let Ee, ls;
const xo = /^[^ \t\n\r\u000c]+/, Ro = /^[, \t\n\r\u000c]+/;
function Oo(e, t) {
  if (t.trim() === "")
    return t;
  let s = 0;
  function n(u) {
    let f;
    const m = u.exec(t.substring(s));
    return m ? (f = m[0], s += f.length, f) : "";
  }
  const r = [];
  for (; n(Ro), !(s >= t.length); ) {
    let u = n(xo);
    if (u.slice(-1) === ",")
      u = Ae(e, u.substring(0, u.length - 1)), r.push(u);
    else {
      let f = "";
      u = Ae(e, u);
      let m = !1;
      for (; ; ) {
        const l = t.charAt(s);
        if (l === "") {
          r.push((u + f).trim());
          break;
        } else if (m)
          l === ")" && (m = !1);
        else if (l === ",") {
          s += 1, r.push((u + f).trim());
          break;
        } else l === "(" && (m = !0);
        f += l, s += 1;
      }
    }
  }
  return r.join(", ");
}
const us = /* @__PURE__ */ new WeakMap();
function Ae(e, t) {
  return !t || t.trim() === "" ? t : Br(e, t);
}
function Eo(e) {
  return !!(e.tagName === "svg" || e.ownerSVGElement);
}
function Br(e, t) {
  let s = us.get(e);
  if (s || (s = e.createElement("a"), us.set(e, s)), !t)
    t = "";
  else if (t.startsWith("blob:") || t.startsWith("data:"))
    return t;
  return s.setAttribute("href", t), s.href;
}
function Wi(e, t, s, n) {
  return n && (s === "src" || s === "href" && !(t === "use" && n[0] === "#") || s === "xlink:href" && n[0] !== "#" || s === "background" && ["table", "td", "th"].includes(t) ? Ae(e, n) : s === "srcset" ? Oo(e, n) : s === "style" ? it(n, Br(e)) : t === "object" && s === "data" ? Ae(e, n) : n);
}
function qi(e, t, s) {
  return ["video", "audio"].includes(e) && Se(t) === "autoplay";
}
function Mo(e, t, s) {
  try {
    if (typeof t == "string") {
      if (e.classList.contains(t))
        return !0;
    } else
      for (let n = e.classList.length; n--; ) {
        const r = e.classList[n];
        if (t.test(r))
          return !0;
      }
    if (s)
      return e.matches(s);
  } catch {
  }
  return !1;
}
function ot(e, t, s) {
  if (!e) return !1;
  if (e.nodeType !== e.ELEMENT_NODE)
    return s ? ot(Q.parentNode(e), t, s) : !1;
  for (let n = e.classList.length; n--; ) {
    const r = e.classList[n];
    if (t.test(r))
      return !0;
  }
  return s ? ot(Q.parentNode(e), t, s) : !1;
}
function ji(e, t, s, n) {
  let r;
  if (Di(e)) {
    if (r = e, !Q.childNodes(r).length)
      return !1;
  } else {
    if (Q.parentElement(e) === null)
      return !1;
    r = Q.parentElement(e);
  }
  try {
    if (typeof t == "string") {
      if (n) {
        if (r.closest(`.${t}`)) return !0;
      } else if (r.classList.contains(t)) return !0;
    } else if (ot(r, t, n)) return !0;
    if (s) {
      if (n) {
        if (r.closest(s)) return !0;
      } else if (r.matches(s)) return !0;
    }
  } catch {
  }
  return !1;
}
function Io(e, t, s) {
  const n = e.contentWindow;
  if (!n)
    return;
  let r = !1, u;
  try {
    u = n.document.readyState;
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
  const f = "about:blank";
  if (n.location.href !== f || e.src === f || e.src === "")
    return setTimeout(t, 0), e.addEventListener("load", t);
  e.addEventListener("load", t);
}
function Ao(e, t, s) {
  let n = !1, r;
  try {
    r = e.sheet;
  } catch {
    return;
  }
  if (r) return;
  const u = setTimeout(() => {
    n || (t(), n = !0);
  }, s);
  e.addEventListener("load", () => {
    clearTimeout(u), n = !0, t();
  });
}
function No(e, t) {
  const {
    doc: s,
    mirror: n,
    blockClass: r,
    blockSelector: u,
    needsMask: f,
    inlineStylesheet: m,
    maskInputOptions: l = {},
    maskTextFn: d,
    maskInputFn: i,
    dataURLOptions: h = {},
    inlineImages: a,
    recordCanvas: o,
    keepIframeSrcFn: p,
    newlyAddedElement: c = !1,
    cssCaptured: g = !1
  } = t, v = ko(s, n);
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
      return Lo(e, {
        doc: s,
        blockClass: r,
        blockSelector: u,
        inlineStylesheet: m,
        maskInputOptions: l,
        maskInputFn: i,
        dataURLOptions: h,
        inlineImages: a,
        recordCanvas: o,
        keepIframeSrcFn: p,
        newlyAddedElement: c,
        rootId: v
      });
    case e.TEXT_NODE:
      return Po(e, {
        doc: s,
        needsMask: f,
        maskTextFn: d,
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
function ko(e, t) {
  if (!t.hasNode(e)) return;
  const s = t.getId(e);
  return s === 1 ? void 0 : s;
}
function Po(e, t) {
  const { needsMask: s, maskTextFn: n, rootId: r, cssCaptured: u } = t, f = Q.parentNode(e), m = f && f.tagName;
  let l = "";
  const d = m === "STYLE" ? !0 : void 0, i = m === "SCRIPT" ? !0 : void 0;
  return i ? l = "SCRIPT_PLACEHOLDER" : u || (l = Q.textContent(e), d && l && (l = it(l, Br(t.doc)))), !d && !i && l && s && (l = n ? n(l, Q.parentElement(e)) : l.replace(/[\S]/g, "*")), {
    type: K.Text,
    textContent: l || "",
    rootId: r
  };
}
function Lo(e, t) {
  const {
    doc: s,
    blockClass: n,
    blockSelector: r,
    inlineStylesheet: u,
    maskInputOptions: f = {},
    maskInputFn: m,
    dataURLOptions: l = {},
    inlineImages: d,
    recordCanvas: i,
    keepIframeSrcFn: h,
    newlyAddedElement: a = !1,
    rootId: o
  } = t, p = Mo(e, n, r), c = Co(e);
  let g = {};
  const v = e.attributes.length;
  for (let S = 0; S < v; S++) {
    const x = e.attributes[S];
    qi(c, x.name, x.value) || (g[x.name] = Wi(
      s,
      c,
      Se(x.name),
      x.value
    ));
  }
  if (c === "link" && u) {
    const S = Array.from(s.styleSheets).find((b) => b.href === e.href);
    let x = null;
    S && (x = Pr(S)), x && (delete g.rel, delete g.href, g._cssText = x);
  }
  if (c === "style" && e.sheet) {
    let S = Pr(
      e.sheet
    );
    S && (e.childNodes.length > 1 && (S = bo(S, e)), g._cssText = S);
  }
  if (["input", "textarea", "select"].includes(c)) {
    const S = e.value, x = e.checked;
    g.type !== "radio" && g.type !== "checkbox" && g.type !== "submit" && g.type !== "button" && S ? g.value = rt({
      element: e,
      type: st(e),
      tagName: c,
      value: S,
      maskInputOptions: f,
      maskInputFn: m
    }) : x && (g.checked = x);
  }
  if (c === "option" && (e.selected && !f.select ? g.selected = !0 : delete g.selected), c === "dialog" && e.open && (g.rr_open_mode = e.matches("dialog:modal") ? "modal" : "non-modal"), c === "canvas" && i) {
    if (e.__context === "2d")
      uo(e) || (g.rr_dataURL = e.toDataURL(
        l.type,
        l.quality
      ));
    else if (!("__context" in e)) {
      const S = e.toDataURL(
        l.type,
        l.quality
      ), x = s.createElement("canvas");
      x.width = e.width, x.height = e.height;
      const b = x.toDataURL(
        l.type,
        l.quality
      );
      S !== b && (g.rr_dataURL = S);
    }
  }
  if (c === "img" && d) {
    Ee || (Ee = s.createElement("canvas"), ls = Ee.getContext("2d"));
    const S = e, x = S.currentSrc || S.getAttribute("src") || "<unknown-src>", b = S.crossOrigin, y = () => {
      S.removeEventListener("load", y);
      try {
        Ee.width = S.naturalWidth, Ee.height = S.naturalHeight, ls.drawImage(S, 0, 0), g.rr_dataURL = Ee.toDataURL(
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
      S.crossOrigin === "anonymous" && (b ? g.crossOrigin = b : S.removeAttribute("crossorigin"));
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
  c === "iframe" && !h(g.src) && (e.contentDocument || (g.rr_src = g.src), delete g.src);
  let w;
  try {
    customElements.get(c) && (w = !0);
  } catch {
  }
  return {
    type: K.Element,
    tagName: c,
    attributes: g,
    childNodes: [],
    isSVG: Eo(e) || void 0,
    needBlock: p,
    rootId: o,
    isCustom: w
  };
}
function W(e) {
  return e == null ? "" : e.toLowerCase();
}
function Hi(e) {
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
function _o(e, t) {
  if (t.comment && e.type === K.Comment)
    return !0;
  if (e.type === K.Element) {
    if (t.script && // script tag
    (e.tagName === "script" || // (module)preload link
    e.tagName === "link" && (e.attributes.rel === "preload" && e.attributes.as === "script" || e.attributes.rel === "modulepreload") || // prefetch link
    e.tagName === "link" && e.attributes.rel === "prefetch" && typeof e.attributes.href == "string" && Fi(e.attributes.href) === "js"))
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
    mirror: n,
    blockClass: r,
    blockSelector: u,
    maskTextClass: f,
    maskTextSelector: m,
    skipChild: l = !1,
    inlineStylesheet: d = !0,
    maskInputOptions: i = {},
    maskTextFn: h,
    maskInputFn: a,
    slimDOMOptions: o,
    dataURLOptions: p = {},
    inlineImages: c = !1,
    recordCanvas: g = !1,
    onSerialize: v,
    onIframeLoad: w,
    iframeLoadTimeout: S = 5e3,
    onStylesheetLoad: x,
    stylesheetLoadTimeout: b = 5e3,
    keepIframeSrcFn: y = () => !1,
    newlyAddedElement: C = !1,
    cssCaptured: O = !1
  } = t;
  let { needsMask: I } = t, { preserveWhiteSpace: E = !0 } = t;
  I || (I = ji(
    e,
    f,
    m,
    I === void 0
  ));
  const k = No(e, {
    doc: s,
    mirror: n,
    blockClass: r,
    blockSelector: u,
    needsMask: I,
    inlineStylesheet: d,
    maskInputOptions: i,
    maskTextFn: h,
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
  n.hasNode(e) ? N = n.getId(e) : _o(k, o) || !E && k.type === K.Text && !k.textContent.replace(/^\s+|\s+$/gm, "").length ? N = nt : N = zi();
  const R = Object.assign(k, { id: N });
  if (n.add(e, R), N === nt)
    return null;
  v && v(e);
  let ue = !l;
  if (R.type === K.Element) {
    ue = ue && !R.needBlock, delete R.needBlock;
    const $ = Q.shadowRoot(e);
    $ && Te($) && (R.isShadowHost = !0);
  }
  if ((R.type === K.Document || R.type === K.Element) && ue) {
    o.headWhitespace && R.type === K.Element && R.tagName === "head" && (E = !1);
    const $ = {
      doc: s,
      mirror: n,
      blockClass: r,
      blockSelector: u,
      needsMask: I,
      maskTextClass: f,
      maskTextSelector: m,
      skipChild: l,
      inlineStylesheet: d,
      maskInputOptions: i,
      maskTextFn: h,
      maskInputFn: a,
      slimDOMOptions: o,
      dataURLOptions: p,
      inlineImages: c,
      recordCanvas: g,
      preserveWhiteSpace: E,
      onSerialize: v,
      onIframeLoad: w,
      iframeLoadTimeout: S,
      onStylesheetLoad: x,
      stylesheetLoadTimeout: b,
      keepIframeSrcFn: y,
      cssCaptured: !1
    };
    if (!(R.type === K.Element && R.tagName === "textarea" && R.attributes.value !== void 0)) {
      R.type === K.Element && R.attributes._cssText !== void 0 && typeof R.attributes._cssText == "string" && ($.cssCaptured = !0);
      for (const G of Array.from(Q.childNodes(e))) {
        const X = Ne(G, $);
        X && R.childNodes.push(X);
      }
    }
    let U = null;
    if (Di(e) && (U = Q.shadowRoot(e)))
      for (const G of Array.from(Q.childNodes(U))) {
        const X = Ne(G, $);
        X && (Te(U) && (X.isShadow = !0), R.childNodes.push(X));
      }
  }
  const se = Q.parentNode(e);
  return se && _e(se) && Te(se) && (R.isShadow = !0), R.type === K.Element && R.tagName === "iframe" && Io(
    e,
    () => {
      const $ = e.contentDocument;
      if ($ && w) {
        const U = Ne($, {
          doc: $,
          mirror: n,
          blockClass: r,
          blockSelector: u,
          needsMask: I,
          maskTextClass: f,
          maskTextSelector: m,
          skipChild: !1,
          inlineStylesheet: d,
          maskInputOptions: i,
          maskTextFn: h,
          maskInputFn: a,
          slimDOMOptions: o,
          dataURLOptions: p,
          inlineImages: c,
          recordCanvas: g,
          preserveWhiteSpace: E,
          onSerialize: v,
          onIframeLoad: w,
          iframeLoadTimeout: S,
          onStylesheetLoad: x,
          stylesheetLoadTimeout: b,
          keepIframeSrcFn: y
        });
        U && w(
          e,
          U
        );
      }
    },
    S
  ), R.type === K.Element && R.tagName === "link" && typeof R.attributes.rel == "string" && (R.attributes.rel === "stylesheet" || R.attributes.rel === "preload" && typeof R.attributes.href == "string" && Fi(R.attributes.href) === "css") && Ao(
    e,
    () => {
      if (x) {
        const $ = Ne(e, {
          doc: s,
          mirror: n,
          blockClass: r,
          blockSelector: u,
          needsMask: I,
          maskTextClass: f,
          maskTextSelector: m,
          skipChild: !1,
          inlineStylesheet: d,
          maskInputOptions: i,
          maskTextFn: h,
          maskInputFn: a,
          slimDOMOptions: o,
          dataURLOptions: p,
          inlineImages: c,
          recordCanvas: g,
          preserveWhiteSpace: E,
          onSerialize: v,
          onIframeLoad: w,
          iframeLoadTimeout: S,
          onStylesheetLoad: x,
          stylesheetLoadTimeout: b,
          keepIframeSrcFn: y
        });
        $ && x(
          e,
          $
        );
      }
    },
    b
  ), R;
}
function To(e, t) {
  const {
    mirror: s = new $i(),
    blockClass: n = "rr-block",
    blockSelector: r = null,
    maskTextClass: u = "rr-mask",
    maskTextSelector: f = null,
    inlineStylesheet: m = !0,
    inlineImages: l = !1,
    recordCanvas: d = !1,
    maskAllInputs: i = !1,
    maskTextFn: h,
    maskInputFn: a,
    slimDOM: o = !1,
    dataURLOptions: p,
    preserveWhiteSpace: c,
    onSerialize: g,
    onIframeLoad: v,
    iframeLoadTimeout: w,
    onStylesheetLoad: S,
    stylesheetLoadTimeout: x,
    keepIframeSrcFn: b = () => !1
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
  } : i, C = Hi(o);
  return Ne(e, {
    doc: e,
    mirror: s,
    blockClass: n,
    blockSelector: r,
    maskTextClass: u,
    maskTextSelector: f,
    skipChild: !1,
    inlineStylesheet: m,
    maskInputOptions: y,
    maskTextFn: h,
    maskInputFn: a,
    slimDOMOptions: C,
    dataURLOptions: p,
    inlineImages: l,
    recordCanvas: d,
    preserveWhiteSpace: c,
    onSerialize: g,
    onIframeLoad: v,
    iframeLoadTimeout: w,
    onStylesheetLoad: S,
    stylesheetLoadTimeout: x,
    keepIframeSrcFn: b,
    newlyAddedElement: !1
  });
}
function Do(e) {
  return e && e.__esModule && Object.prototype.hasOwnProperty.call(e, "default") ? e.default : e;
}
function Uo(e) {
  if (e.__esModule) return e;
  var t = e.default;
  if (typeof t == "function") {
    var s = function n() {
      return this instanceof n ? Reflect.construct(t, arguments, this.constructor) : t.apply(this, arguments);
    };
    s.prototype = t.prototype;
  } else s = {};
  return Object.defineProperty(s, "__esModule", { value: !0 }), Object.keys(e).forEach(function(n) {
    var r = Object.getOwnPropertyDescriptor(e, n);
    Object.defineProperty(s, n, r.get ? r : {
      enumerable: !0,
      get: function() {
        return e[n];
      }
    });
  }), s;
}
var Ve = { exports: {} }, cs;
function $o() {
  if (cs) return Ve.exports;
  cs = 1;
  var e = String, t = function() {
    return { isColorSupported: !1, reset: e, bold: e, dim: e, italic: e, underline: e, inverse: e, hidden: e, strikethrough: e, black: e, red: e, green: e, yellow: e, blue: e, magenta: e, cyan: e, white: e, gray: e, bgBlack: e, bgRed: e, bgGreen: e, bgYellow: e, bgBlue: e, bgMagenta: e, bgCyan: e, bgWhite: e };
  };
  return Ve.exports = t(), Ve.exports.createColors = t, Ve.exports;
}
const Fo = {}, Bo = /* @__PURE__ */ Object.freeze(/* @__PURE__ */ Object.defineProperty({
  __proto__: null,
  default: Fo
}, Symbol.toStringTag, { value: "Module" })), he = /* @__PURE__ */ Uo(Bo);
var Ot, fs;
function zr() {
  if (fs) return Ot;
  fs = 1;
  let e = /* @__PURE__ */ $o(), t = he;
  class s extends Error {
    constructor(r, u, f, m, l, d) {
      super(r), this.name = "CssSyntaxError", this.reason = r, l && (this.file = l), m && (this.source = m), d && (this.plugin = d), typeof u < "u" && typeof f < "u" && (typeof u == "number" ? (this.line = u, this.column = f) : (this.line = u.line, this.column = u.column, this.endLine = f.line, this.endColumn = f.column)), this.setMessage(), Error.captureStackTrace && Error.captureStackTrace(this, s);
    }
    setMessage() {
      this.message = this.plugin ? this.plugin + ": " : "", this.message += this.file ? this.file : "<css input>", typeof this.line < "u" && (this.message += ":" + this.line + ":" + this.column), this.message += ": " + this.reason;
    }
    showSourceCode(r) {
      if (!this.source) return "";
      let u = this.source;
      r == null && (r = e.isColorSupported), t && r && (u = t(u));
      let f = u.split(/\r?\n/), m = Math.max(this.line - 3, 0), l = Math.min(this.line + 2, f.length), d = String(l).length, i, h;
      if (r) {
        let { bold: a, gray: o, red: p } = e.createColors(!0);
        i = (c) => a(p(c)), h = (c) => o(c);
      } else
        i = h = (a) => a;
      return f.slice(m, l).map((a, o) => {
        let p = m + 1 + o, c = " " + (" " + p).slice(-d) + " | ";
        if (p === this.line) {
          let g = h(c.replace(/\d/g, " ")) + a.slice(0, this.column - 1).replace(/[^\t]/g, " ");
          return i(">") + h(c) + a + `
 ` + g + i("^");
        }
        return " " + h(c) + a;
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
  return Ot = s, s.default = s, Ot;
}
var Ge = {}, hs;
function Wr() {
  return hs || (hs = 1, Ge.isClean = Symbol("isClean"), Ge.my = Symbol("my")), Ge;
}
var Et, ps;
function Vi() {
  if (ps) return Et;
  ps = 1;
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
  class s {
    constructor(r) {
      this.builder = r;
    }
    atrule(r, u) {
      let f = "@" + r.name, m = r.params ? this.rawValue(r, "params") : "";
      if (typeof r.raws.afterName < "u" ? f += r.raws.afterName : m && (f += " "), r.nodes)
        this.block(r, f + m);
      else {
        let l = (r.raws.between || "") + (u ? ";" : "");
        this.builder(f + m + l, r);
      }
    }
    beforeAfter(r, u) {
      let f;
      r.type === "decl" ? f = this.raw(r, null, "beforeDecl") : r.type === "comment" ? f = this.raw(r, null, "beforeComment") : u === "before" ? f = this.raw(r, null, "beforeRule") : f = this.raw(r, null, "beforeClose");
      let m = r.parent, l = 0;
      for (; m && m.type !== "root"; )
        l += 1, m = m.parent;
      if (f.includes(`
`)) {
        let d = this.raw(r, null, "indent");
        if (d.length)
          for (let i = 0; i < l; i++) f += d;
      }
      return f;
    }
    block(r, u) {
      let f = this.raw(r, "between", "beforeOpen");
      this.builder(u + f + "{", r, "start");
      let m;
      r.nodes && r.nodes.length ? (this.body(r), m = this.raw(r, "after")) : m = this.raw(r, "after", "emptyBody"), m && this.builder(m), this.builder("}", r, "end");
    }
    body(r) {
      let u = r.nodes.length - 1;
      for (; u > 0 && r.nodes[u].type === "comment"; )
        u -= 1;
      let f = this.raw(r, "semicolon");
      for (let m = 0; m < r.nodes.length; m++) {
        let l = r.nodes[m], d = this.raw(l, "before");
        d && this.builder(d), this.stringify(l, u !== m || f);
      }
    }
    comment(r) {
      let u = this.raw(r, "left", "commentLeft"), f = this.raw(r, "right", "commentRight");
      this.builder("/*" + u + r.text + f + "*/", r);
    }
    decl(r, u) {
      let f = this.raw(r, "between", "colon"), m = r.prop + f + this.rawValue(r, "value");
      r.important && (m += r.raws.important || " !important"), u && (m += ";"), this.builder(m, r);
    }
    document(r) {
      this.body(r);
    }
    raw(r, u, f) {
      let m;
      if (f || (f = u), u && (m = r.raws[u], typeof m < "u"))
        return m;
      let l = r.parent;
      if (f === "before" && (!l || l.type === "root" && l.first === r || l && l.type === "document"))
        return "";
      if (!l) return e[f];
      let d = r.root();
      if (d.rawCache || (d.rawCache = {}), typeof d.rawCache[f] < "u")
        return d.rawCache[f];
      if (f === "before" || f === "after")
        return this.beforeAfter(r, f);
      {
        let i = "raw" + t(f);
        this[i] ? m = this[i](d, r) : d.walk((h) => {
          if (m = h.raws[u], typeof m < "u") return !1;
        });
      }
      return typeof m > "u" && (m = e[f]), d.rawCache[f] = m, m;
    }
    rawBeforeClose(r) {
      let u;
      return r.walk((f) => {
        if (f.nodes && f.nodes.length > 0 && typeof f.raws.after < "u")
          return u = f.raws.after, u.includes(`
`) && (u = u.replace(/[^\n]+$/, "")), !1;
      }), u && (u = u.replace(/\S/g, "")), u;
    }
    rawBeforeComment(r, u) {
      let f;
      return r.walkComments((m) => {
        if (typeof m.raws.before < "u")
          return f = m.raws.before, f.includes(`
`) && (f = f.replace(/[^\n]+$/, "")), !1;
      }), typeof f > "u" ? f = this.raw(u, null, "beforeDecl") : f && (f = f.replace(/\S/g, "")), f;
    }
    rawBeforeDecl(r, u) {
      let f;
      return r.walkDecls((m) => {
        if (typeof m.raws.before < "u")
          return f = m.raws.before, f.includes(`
`) && (f = f.replace(/[^\n]+$/, "")), !1;
      }), typeof f > "u" ? f = this.raw(u, null, "beforeRule") : f && (f = f.replace(/\S/g, "")), f;
    }
    rawBeforeOpen(r) {
      let u;
      return r.walk((f) => {
        if (f.type !== "decl" && (u = f.raws.between, typeof u < "u"))
          return !1;
      }), u;
    }
    rawBeforeRule(r) {
      let u;
      return r.walk((f) => {
        if (f.nodes && (f.parent !== r || r.first !== f) && typeof f.raws.before < "u")
          return u = f.raws.before, u.includes(`
`) && (u = u.replace(/[^\n]+$/, "")), !1;
      }), u && (u = u.replace(/\S/g, "")), u;
    }
    rawColon(r) {
      let u;
      return r.walkDecls((f) => {
        if (typeof f.raws.between < "u")
          return u = f.raws.between.replace(/[^\s:]/g, ""), !1;
      }), u;
    }
    rawEmptyBody(r) {
      let u;
      return r.walk((f) => {
        if (f.nodes && f.nodes.length === 0 && (u = f.raws.after, typeof u < "u"))
          return !1;
      }), u;
    }
    rawIndent(r) {
      if (r.raws.indent) return r.raws.indent;
      let u;
      return r.walk((f) => {
        let m = f.parent;
        if (m && m !== r && m.parent && m.parent === r && typeof f.raws.before < "u") {
          let l = f.raws.before.split(`
`);
          return u = l[l.length - 1], u = u.replace(/\S/g, ""), !1;
        }
      }), u;
    }
    rawSemicolon(r) {
      let u;
      return r.walk((f) => {
        if (f.nodes && f.nodes.length && f.last.type === "decl" && (u = f.raws.semicolon, typeof u < "u"))
          return !1;
      }), u;
    }
    rawValue(r, u) {
      let f = r[u], m = r.raws[u];
      return m && m.value === f ? m.raw : f;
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
  return Et = s, s.default = s, Et;
}
var Mt, ds;
function ut() {
  if (ds) return Mt;
  ds = 1;
  let e = Vi();
  function t(s, n) {
    new e(n).stringify(s);
  }
  return Mt = t, t.default = t, Mt;
}
var It, ms;
function ct() {
  if (ms) return It;
  ms = 1;
  let { isClean: e, my: t } = Wr(), s = zr(), n = Vi(), r = ut();
  function u(m, l) {
    let d = new m.constructor();
    for (let i in m) {
      if (!Object.prototype.hasOwnProperty.call(m, i) || i === "proxyCache") continue;
      let h = m[i], a = typeof h;
      i === "parent" && a === "object" ? l && (d[i] = l) : i === "source" ? d[i] = h : Array.isArray(h) ? d[i] = h.map((o) => u(o, d)) : (a === "object" && h !== null && (h = u(h)), d[i] = h);
    }
    return d;
  }
  class f {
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
        let { end: i, start: h } = this.rangeBy(d);
        return this.source.input.error(
          l,
          { column: h.column, line: h.line },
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
        let h = d.indexOf(l.word);
        h !== -1 && (i = this.positionInside(h, d));
      }
      return i;
    }
    positionInside(l, d) {
      let i = d || this.toString(), h = this.source.start.column, a = this.source.start.line;
      for (let o = 0; o < l; o++)
        i[o] === `
` ? (h = 1, a += 1) : h += 1;
      return { column: h, line: a };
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
        let h = this.toString(), a = h.indexOf(l.word);
        a !== -1 && (d = this.positionInside(a, h), i = this.positionInside(a + l.word.length, h));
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
      return new n().raw(this, l, d);
    }
    remove() {
      return this.parent && this.parent.removeChild(this), this.parent = void 0, this;
    }
    replaceWith(...l) {
      if (this.parent) {
        let d = this, i = !1;
        for (let h of l)
          h === this ? i = !0 : i ? (this.parent.insertAfter(d, h), d = h) : this.parent.insertBefore(d, h);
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
      let i = {}, h = d == null;
      d = d || /* @__PURE__ */ new Map();
      let a = 0;
      for (let o in this) {
        if (!Object.prototype.hasOwnProperty.call(this, o) || o === "parent" || o === "proxyCache") continue;
        let p = this[o];
        if (Array.isArray(p))
          i[o] = p.map((c) => typeof c == "object" && c.toJSON ? c.toJSON(null, d) : c);
        else if (typeof p == "object" && p.toJSON)
          i[o] = p.toJSON(null, d);
        else if (o === "source") {
          let c = d.get(p.input);
          c == null && (c = a, d.set(p.input, a), a++), i[o] = {
            end: p.end,
            inputId: c,
            start: p.start
          };
        } else
          i[o] = p;
      }
      return h && (i.inputs = [...d.keys()].map((o) => o.toJSON())), i;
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
      let h = { node: this };
      for (let a in i) h[a] = i[a];
      return l.warn(d, h);
    }
    get proxyOf() {
      return this;
    }
  }
  return It = f, f.default = f, It;
}
var At, gs;
function ft() {
  if (gs) return At;
  gs = 1;
  let e = ct();
  class t extends e {
    constructor(n) {
      n && typeof n.value < "u" && typeof n.value != "string" && (n = { ...n, value: String(n.value) }), super(n), this.type = "decl";
    }
    get variable() {
      return this.prop.startsWith("--") || this.prop[0] === "$";
    }
  }
  return At = t, t.default = t, At;
}
var Nt, ys;
function zo() {
  if (ys) return Nt;
  ys = 1;
  let e = "useandom-26T198340PX75pxJACKVERYMINDBUSHWOLF_GQZbfghjklqvwyzrict";
  return Nt = { nanoid: (n = 21) => {
    let r = "", u = n;
    for (; u--; )
      r += e[Math.random() * 64 | 0];
    return r;
  }, customAlphabet: (n, r = 21) => (u = r) => {
    let f = "", m = u;
    for (; m--; )
      f += n[Math.random() * n.length | 0];
    return f;
  } }, Nt;
}
var kt, ws;
function Gi() {
  if (ws) return kt;
  ws = 1;
  let { SourceMapConsumer: e, SourceMapGenerator: t } = he, { existsSync: s, readFileSync: n } = he, { dirname: r, join: u } = he;
  function f(l) {
    return Buffer ? Buffer.from(l, "base64").toString() : window.atob(l);
  }
  class m {
    constructor(d, i) {
      if (i.map === !1) return;
      this.loadAnnotation(d), this.inline = this.startWith(this.annotation, "data:");
      let h = i.map ? i.map.prev : void 0, a = this.loadMap(i.from, h);
      !this.mapFile && i.from && (this.mapFile = i.from), this.mapFile && (this.root = r(this.mapFile)), a && (this.text = a);
    }
    consumer() {
      return this.consumerCache || (this.consumerCache = new e(this.text)), this.consumerCache;
    }
    decodeInline(d) {
      let i = /^data:application\/json;charset=utf-?8;base64,/, h = /^data:application\/json;base64,/, a = /^data:application\/json;charset=utf-?8,/, o = /^data:application\/json,/;
      if (a.test(d) || o.test(d))
        return decodeURIComponent(d.substr(RegExp.lastMatch.length));
      if (i.test(d) || h.test(d))
        return f(d.substr(RegExp.lastMatch.length));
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
      let h = d.lastIndexOf(i.pop()), a = d.indexOf("*/", h);
      h > -1 && a > -1 && (this.annotation = this.getAnnotationURL(d.substring(h, a)));
    }
    loadFile(d) {
      if (this.root = r(d), s(d))
        return this.mapFile = d, n(d, "utf-8").toString().trim();
    }
    loadMap(d, i) {
      if (i === !1) return !1;
      if (i) {
        if (typeof i == "string")
          return i;
        if (typeof i == "function") {
          let h = i(d);
          if (h) {
            let a = this.loadFile(h);
            if (!a)
              throw new Error(
                "Unable to load previous source map: " + h.toString()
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
          let h = this.annotation;
          return d && (h = u(r(d), h)), this.loadFile(h);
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
  return kt = m, m.default = m, kt;
}
var Pt, bs;
function ht() {
  if (bs) return Pt;
  bs = 1;
  let { SourceMapConsumer: e, SourceMapGenerator: t } = he, { fileURLToPath: s, pathToFileURL: n } = he, { isAbsolute: r, resolve: u } = he, { nanoid: f } = /* @__PURE__ */ zo(), m = he, l = zr(), d = Gi(), i = Symbol("fromOffsetCache"), h = !!(e && t), a = !!(u && r);
  class o {
    constructor(c, g = {}) {
      if (c === null || typeof c > "u" || typeof c == "object" && !c.toString)
        throw new Error(`PostCSS received ${c} instead of CSS string`);
      if (this.css = c.toString(), this.css[0] === "\uFEFF" || this.css[0] === "￾" ? (this.hasBOM = !0, this.css = this.css.slice(1)) : this.hasBOM = !1, g.from && (!a || /^\w+:\/\//.test(g.from) || r(g.from) ? this.file = g.from : this.file = u(g.from)), a && h) {
        let v = new d(this.css, g);
        if (v.text) {
          this.map = v;
          let w = v.consumer().file;
          !this.file && w && (this.file = this.mapResolve(w));
        }
      }
      this.file || (this.id = "<input css " + f(6) + ">"), this.map && (this.map.file = this.from);
    }
    error(c, g, v, w = {}) {
      let S, x, b;
      if (g && typeof g == "object") {
        let C = g, O = v;
        if (typeof C.offset == "number") {
          let I = this.fromOffset(C.offset);
          g = I.line, v = I.col;
        } else
          g = C.line, v = C.column;
        if (typeof O.offset == "number") {
          let I = this.fromOffset(O.offset);
          x = I.line, b = I.col;
        } else
          x = O.line, b = O.column;
      } else if (!v) {
        let C = this.fromOffset(g);
        g = C.line, v = C.col;
      }
      let y = this.origin(g, v, x, b);
      return y ? S = new l(
        c,
        y.endLine === void 0 ? y.line : { column: y.column, line: y.line },
        y.endLine === void 0 ? y.column : { column: y.endColumn, line: y.endLine },
        y.source,
        y.file,
        w.plugin
      ) : S = new l(
        c,
        x === void 0 ? g : { column: v, line: g },
        x === void 0 ? v : { column: b, line: x },
        this.css,
        this.file,
        w.plugin
      ), S.input = { column: v, endColumn: b, endLine: x, line: g, source: this.css }, this.file && (n && (S.input.url = n(this.file).toString()), S.input.file = this.file), S;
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
        for (let b = 0, y = S.length; b < y; b++)
          v[b] = x, x += S[b].length + 1;
        this[i] = v;
      }
      g = v[v.length - 1];
      let w = 0;
      if (c >= g)
        w = v.length - 1;
      else {
        let S = v.length - 2, x;
        for (; w < S; )
          if (x = w + (S - w >> 1), c < v[x])
            S = x - 1;
          else if (c >= v[x + 1])
            w = x + 1;
          else {
            w = x;
            break;
          }
      }
      return {
        col: c - v[w] + 1,
        line: w + 1
      };
    }
    mapResolve(c) {
      return /^\w+:\/\//.test(c) ? c : u(this.map.consumer().sourceRoot || this.map.root || ".", c);
    }
    origin(c, g, v, w) {
      if (!this.map) return !1;
      let S = this.map.consumer(), x = S.originalPositionFor({ column: g, line: c });
      if (!x.source) return !1;
      let b;
      typeof v == "number" && (b = S.originalPositionFor({ column: w, line: v }));
      let y;
      r(x.source) ? y = n(x.source) : y = new URL(
        x.source,
        this.map.consumer().sourceRoot || n(this.map.mapFile)
      );
      let C = {
        column: x.column,
        endColumn: b && b.column,
        endLine: b && b.line,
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
  return Pt = o, o.default = o, m && m.registerInput && m.registerInput(o), Pt;
}
var Lt, Ss;
function Ji() {
  if (Ss) return Lt;
  Ss = 1;
  let { SourceMapConsumer: e, SourceMapGenerator: t } = he, { dirname: s, relative: n, resolve: r, sep: u } = he, { pathToFileURL: f } = he, m = ht(), l = !!(e && t), d = !!(s && r && n && u);
  class i {
    constructor(a, o, p, c) {
      this.stringify = a, this.mapOpts = p.map || {}, this.root = o, this.opts = p, this.css = c, this.originalCSS = c, this.usesFileUrls = !this.mapOpts.from && this.mapOpts.absolute, this.memoizedFileURLs = /* @__PURE__ */ new Map(), this.memoizedPaths = /* @__PURE__ */ new Map(), this.memoizedURLs = /* @__PURE__ */ new Map();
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
        let o = this.toUrl(this.path(a.file)), p = a.root || s(a.file), c;
        this.mapOpts.sourcesContent === !1 ? (c = new e(a.text), c.sourcesContent && (c.sourcesContent = null)) : c = a.consumer(), this.map.applySourceMap(c, o, this.toUrl(this.path(p)));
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
      if (this.clearAnnotation(), d && l && this.isMap())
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
      let a = 1, o = 1, p = "<no source>", c = {
        generated: { column: 0, line: 0 },
        original: { column: 0, line: 0 },
        source: ""
      }, g, v;
      this.stringify(this.root, (w, S, x) => {
        if (this.css += w, S && x !== "end" && (c.generated.line = a, c.generated.column = o - 1, S.source && S.source.start ? (c.source = this.sourcePath(S), c.original.line = S.source.start.line, c.original.column = S.source.start.column - 1, this.map.addMapping(c)) : (c.source = p, c.original.line = 1, c.original.column = 0, this.map.addMapping(c))), g = w.match(/\n/g), g ? (a += g.length, v = w.lastIndexOf(`
`), o = w.length - v) : o += w.length, S && x !== "start") {
          let b = S.parent || { raws: {} };
          (!(S.type === "decl" || S.type === "atrule" && !S.nodes) || S !== b.last || b.raws.semicolon) && (S.source && S.source.end ? (c.source = this.sourcePath(S), c.original.line = S.source.end.line, c.original.column = S.source.end.column - 1, c.generated.line = a, c.generated.column = o - 2, this.map.addMapping(c)) : (c.source = p, c.original.line = 1, c.original.column = 0, c.generated.line = a, c.generated.column = o - 1, this.map.addMapping(c)));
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
      let p = this.opts.to ? s(this.opts.to) : ".";
      typeof this.mapOpts.annotation == "string" && (p = s(r(p, this.mapOpts.annotation)));
      let c = n(p, a);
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
            let p = o.source.input.from;
            if (p && !a[p]) {
              a[p] = !0;
              let c = this.usesFileUrls ? this.toFileUrl(p) : this.toUrl(this.path(p));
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
        let p = f(a).toString();
        return this.memoizedFileURLs.set(a, p), p;
      } else
        throw new Error(
          "`map.absolute` option is not available in this PostCSS build"
        );
    }
    toUrl(a) {
      let o = this.memoizedURLs.get(a);
      if (o) return o;
      u === "\\" && (a = a.replace(/\\/g, "/"));
      let p = encodeURI(a).replace(/[#?]/g, encodeURIComponent);
      return this.memoizedURLs.set(a, p), p;
    }
  }
  return Lt = i, Lt;
}
var _t, vs;
function pt() {
  if (vs) return _t;
  vs = 1;
  let e = ct();
  class t extends e {
    constructor(n) {
      super(n), this.type = "comment";
    }
  }
  return _t = t, t.default = t, _t;
}
var Tt, Cs;
function xe() {
  if (Cs) return Tt;
  Cs = 1;
  let { isClean: e, my: t } = Wr(), s = ft(), n = pt(), r = ct(), u, f, m, l;
  function d(a) {
    return a.map((o) => (o.nodes && (o.nodes = d(o.nodes)), delete o.source, o));
  }
  function i(a) {
    if (a[e] = !1, a.proxyOf.nodes)
      for (let o of a.proxyOf.nodes)
        i(o);
  }
  class h extends r {
    append(...o) {
      for (let p of o) {
        let c = this.normalize(p, this.last);
        for (let g of c) this.proxyOf.nodes.push(g);
      }
      return this.markDirty(), this;
    }
    cleanRaws(o) {
      if (super.cleanRaws(o), this.nodes)
        for (let p of this.nodes) p.cleanRaws(o);
    }
    each(o) {
      if (!this.proxyOf.nodes) return;
      let p = this.getIterator(), c, g;
      for (; this.indexes[p] < this.proxyOf.nodes.length && (c = this.indexes[p], g = o(this.proxyOf.nodes[c], c), g !== !1); )
        this.indexes[p] += 1;
      return delete this.indexes[p], g;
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
        get(o, p) {
          return p === "proxyOf" ? o : o[p] ? p === "each" || typeof p == "string" && p.startsWith("walk") ? (...c) => o[p](
            ...c.map((g) => typeof g == "function" ? (v, w) => g(v.toProxy(), w) : g)
          ) : p === "every" || p === "some" ? (c) => o[p](
            (g, ...v) => c(g.toProxy(), ...v)
          ) : p === "root" ? () => o.root().toProxy() : p === "nodes" ? o.nodes.map((c) => c.toProxy()) : p === "first" || p === "last" ? o[p].toProxy() : o[p] : o[p];
        },
        set(o, p, c) {
          return o[p] === c || (o[p] = c, (p === "name" || p === "params" || p === "selector") && o.markDirty()), !0;
        }
      };
    }
    index(o) {
      return typeof o == "number" ? o : (o.proxyOf && (o = o.proxyOf), this.proxyOf.nodes.indexOf(o));
    }
    insertAfter(o, p) {
      let c = this.index(o), g = this.normalize(p, this.proxyOf.nodes[c]).reverse();
      c = this.index(o);
      for (let w of g) this.proxyOf.nodes.splice(c + 1, 0, w);
      let v;
      for (let w in this.indexes)
        v = this.indexes[w], c < v && (this.indexes[w] = v + g.length);
      return this.markDirty(), this;
    }
    insertBefore(o, p) {
      let c = this.index(o), g = c === 0 ? "prepend" : !1, v = this.normalize(p, this.proxyOf.nodes[c], g).reverse();
      c = this.index(o);
      for (let S of v) this.proxyOf.nodes.splice(c, 0, S);
      let w;
      for (let S in this.indexes)
        w = this.indexes[S], c <= w && (this.indexes[S] = w + v.length);
      return this.markDirty(), this;
    }
    normalize(o, p) {
      if (typeof o == "string")
        o = d(u(o).nodes);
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
        o = [new m(o)];
      else if (o.text)
        o = [new n(o)];
      else
        throw new Error("Unknown node type in node creation");
      return o.map((g) => (g[t] || h.rebuild(g), g = g.proxyOf, g.parent && g.parent.removeChild(g), g[e] && i(g), typeof g.raws.before > "u" && p && typeof p.raws.before < "u" && (g.raws.before = p.raws.before.replace(/\S/g, "")), g.parent = this.proxyOf, g));
    }
    prepend(...o) {
      o = o.reverse();
      for (let p of o) {
        let c = this.normalize(p, this.first, "prepend").reverse();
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
      let p;
      for (let c in this.indexes)
        p = this.indexes[c], p >= o && (this.indexes[c] = p - 1);
      return this.markDirty(), this;
    }
    replaceValues(o, p, c) {
      return c || (c = p, p = {}), this.walkDecls((g) => {
        p.props && !p.props.includes(g.prop) || p.fast && !g.value.includes(p.fast) || (g.value = g.value.replace(o, c));
      }), this.markDirty(), this;
    }
    some(o) {
      return this.nodes.some(o);
    }
    walk(o) {
      return this.each((p, c) => {
        let g;
        try {
          g = o(p, c);
        } catch (v) {
          throw p.addToError(v);
        }
        return g !== !1 && p.walk && (g = p.walk(o)), g;
      });
    }
    walkAtRules(o, p) {
      return p ? o instanceof RegExp ? this.walk((c, g) => {
        if (c.type === "atrule" && o.test(c.name))
          return p(c, g);
      }) : this.walk((c, g) => {
        if (c.type === "atrule" && c.name === o)
          return p(c, g);
      }) : (p = o, this.walk((c, g) => {
        if (c.type === "atrule")
          return p(c, g);
      }));
    }
    walkComments(o) {
      return this.walk((p, c) => {
        if (p.type === "comment")
          return o(p, c);
      });
    }
    walkDecls(o, p) {
      return p ? o instanceof RegExp ? this.walk((c, g) => {
        if (c.type === "decl" && o.test(c.prop))
          return p(c, g);
      }) : this.walk((c, g) => {
        if (c.type === "decl" && c.prop === o)
          return p(c, g);
      }) : (p = o, this.walk((c, g) => {
        if (c.type === "decl")
          return p(c, g);
      }));
    }
    walkRules(o, p) {
      return p ? o instanceof RegExp ? this.walk((c, g) => {
        if (c.type === "rule" && o.test(c.selector))
          return p(c, g);
      }) : this.walk((c, g) => {
        if (c.type === "rule" && c.selector === o)
          return p(c, g);
      }) : (p = o, this.walk((c, g) => {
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
  return h.registerParse = (a) => {
    u = a;
  }, h.registerRule = (a) => {
    f = a;
  }, h.registerAtRule = (a) => {
    m = a;
  }, h.registerRoot = (a) => {
    l = a;
  }, Tt = h, h.default = h, h.rebuild = (a) => {
    a.type === "atrule" ? Object.setPrototypeOf(a, m.prototype) : a.type === "rule" ? Object.setPrototypeOf(a, f.prototype) : a.type === "decl" ? Object.setPrototypeOf(a, s.prototype) : a.type === "comment" ? Object.setPrototypeOf(a, n.prototype) : a.type === "root" && Object.setPrototypeOf(a, l.prototype), a[t] = !0, a.nodes && a.nodes.forEach((o) => {
      h.rebuild(o);
    });
  }, Tt;
}
var Dt, xs;
function qr() {
  if (xs) return Dt;
  xs = 1;
  let e = xe(), t, s;
  class n extends e {
    constructor(u) {
      super({ type: "document", ...u }), this.nodes || (this.nodes = []);
    }
    toResult(u = {}) {
      return new t(new s(), this, u).stringify();
    }
  }
  return n.registerLazyResult = (r) => {
    t = r;
  }, n.registerProcessor = (r) => {
    s = r;
  }, Dt = n, n.default = n, Dt;
}
var Ut, Rs;
function Yi() {
  if (Rs) return Ut;
  Rs = 1;
  let e = {};
  return Ut = function(s) {
    e[s] || (e[s] = !0, typeof console < "u" && console.warn && console.warn(s));
  }, Ut;
}
var $t, Os;
function Ki() {
  if (Os) return $t;
  Os = 1;
  class e {
    constructor(s, n = {}) {
      if (this.type = "warning", this.text = s, n.node && n.node.source) {
        let r = n.node.rangeBy(n);
        this.line = r.start.line, this.column = r.start.column, this.endLine = r.end.line, this.endColumn = r.end.column;
      }
      for (let r in n) this[r] = n[r];
    }
    toString() {
      return this.node ? this.node.error(this.text, {
        index: this.index,
        plugin: this.plugin,
        word: this.word
      }).message : this.plugin ? this.plugin + ": " + this.text : this.text;
    }
  }
  return $t = e, e.default = e, $t;
}
var Ft, Es;
function jr() {
  if (Es) return Ft;
  Es = 1;
  let e = Ki();
  class t {
    constructor(n, r, u) {
      this.processor = n, this.messages = [], this.root = r, this.opts = u, this.css = void 0, this.map = void 0;
    }
    toString() {
      return this.css;
    }
    warn(n, r = {}) {
      r.plugin || this.lastPlugin && this.lastPlugin.postcssPlugin && (r.plugin = this.lastPlugin.postcssPlugin);
      let u = new e(n, r);
      return this.messages.push(u), u;
    }
    warnings() {
      return this.messages.filter((n) => n.type === "warning");
    }
    get content() {
      return this.css;
    }
  }
  return Ft = t, t.default = t, Ft;
}
var Bt, Ms;
function Wo() {
  if (Ms) return Bt;
  Ms = 1;
  const e = 39, t = 34, s = 92, n = 47, r = 10, u = 32, f = 12, m = 9, l = 13, d = 91, i = 93, h = 40, a = 41, o = 123, p = 125, c = 59, g = 42, v = 58, w = 64, S = /[\t\n\f\r "#'()/;[\\\]{}]/g, x = /[\t\n\f\r !"#'():;@[\\\]{}]|\/(?=\*)/g, b = /.[\r\n"'(/\\]/, y = /[\da-f]/i;
  return Bt = function(O, I = {}) {
    let E = O.css.valueOf(), k = I.ignoreErrors, N, R, ue, se, $, U, G, X, J, F, ye = E.length, M = 0, de = [], ae = [];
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
        case f: {
          R = M;
          do
            R += 1, N = E.charCodeAt(R);
          while (N === u || N === r || N === m || N === l || N === f);
          F = ["space", E.slice(M, R)], M = R - 1;
          break;
        }
        case d:
        case i:
        case o:
        case p:
        case v:
        case c:
        case a: {
          let B = String.fromCharCode(N);
          F = [B, B, M];
          break;
        }
        case h: {
          if (X = de.length ? de.pop()[1] : "", J = E.charCodeAt(M + 1), X === "url" && J !== e && J !== t && J !== u && J !== r && J !== m && J !== f && J !== l) {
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
            R = E.indexOf(")", M + 1), se = E.slice(M, R + 1), R === -1 || b.test(se) ? F = ["(", "(", M] : (F = ["brackets", se, M, R], M = R);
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
        case w: {
          S.lastIndex = M + 1, S.test(E), S.lastIndex === 0 ? R = E.length - 1 : R = S.lastIndex - 2, F = ["at-word", E.slice(M, R + 1), M, R], M = R;
          break;
        }
        case s: {
          for (R = M, $ = !0; E.charCodeAt(R + 1) === s; )
            R += 1, $ = !$;
          if (N = E.charCodeAt(R + 1), $ && N !== n && N !== u && N !== r && N !== m && N !== l && N !== f && (R += 1, y.test(E.charAt(R)))) {
            for (; y.test(E.charAt(R + 1)); )
              R += 1;
            E.charCodeAt(R + 1) === u && (R += 1);
          }
          F = ["word", E.slice(M, R + 1), M, R], M = R;
          break;
        }
        default: {
          N === n && E.charCodeAt(M + 1) === g ? (R = E.indexOf("*/", M + 2) + 1, R === 0 && (k || Y ? R = E.length : Z("comment")), F = ["comment", E.slice(M, R + 1), M, R], M = R) : (x.lastIndex = M + 1, x.test(E), x.lastIndex === 0 ? R = E.length - 1 : R = x.lastIndex - 2, F = ["word", E.slice(M, R + 1), M, R], de.push(F), M = R);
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
  }, Bt;
}
var zt, Is;
function Hr() {
  if (Is) return zt;
  Is = 1;
  let e = xe();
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
  return zt = t, t.default = t, e.registerAtRule(t), zt;
}
var Wt, As;
function ze() {
  if (As) return Wt;
  As = 1;
  let e = xe(), t, s;
  class n extends e {
    constructor(u) {
      super(u), this.type = "root", this.nodes || (this.nodes = []);
    }
    normalize(u, f, m) {
      let l = super.normalize(u);
      if (f) {
        if (m === "prepend")
          this.nodes.length > 1 ? f.raws.before = this.nodes[1].raws.before : delete f.raws.before;
        else if (this.first !== f)
          for (let d of l)
            d.raws.before = f.raws.before;
      }
      return l;
    }
    removeChild(u, f) {
      let m = this.index(u);
      return !f && m === 0 && this.nodes.length > 1 && (this.nodes[1].raws.before = this.nodes[m].raws.before), super.removeChild(u);
    }
    toResult(u = {}) {
      return new t(new s(), this, u).stringify();
    }
  }
  return n.registerLazyResult = (r) => {
    t = r;
  }, n.registerProcessor = (r) => {
    s = r;
  }, Wt = n, n.default = n, e.registerRoot(n), Wt;
}
var qt, Ns;
function Xi() {
  if (Ns) return qt;
  Ns = 1;
  let e = {
    comma(t) {
      return e.split(t, [","], !0);
    },
    space(t) {
      let s = [" ", `
`, "	"];
      return e.split(t, s);
    },
    split(t, s, n) {
      let r = [], u = "", f = !1, m = 0, l = !1, d = "", i = !1;
      for (let h of t)
        i ? i = !1 : h === "\\" ? i = !0 : l ? h === d && (l = !1) : h === '"' || h === "'" ? (l = !0, d = h) : h === "(" ? m += 1 : h === ")" ? m > 0 && (m -= 1) : m === 0 && s.includes(h) && (f = !0), f ? (u !== "" && r.push(u.trim()), u = "", f = !1) : u += h;
      return (n || u !== "") && r.push(u.trim()), r;
    }
  };
  return qt = e, e.default = e, qt;
}
var jt, ks;
function Vr() {
  if (ks) return jt;
  ks = 1;
  let e = xe(), t = Xi();
  class s extends e {
    constructor(r) {
      super(r), this.type = "rule", this.nodes || (this.nodes = []);
    }
    get selectors() {
      return t.comma(this.selector);
    }
    set selectors(r) {
      let u = this.selector ? this.selector.match(/,\s*/) : null, f = u ? u[0] : "," + this.raw("between", "beforeOpen");
      this.selector = r.join(f);
    }
  }
  return jt = s, s.default = s, e.registerRule(s), jt;
}
var Ht, Ps;
function qo() {
  if (Ps) return Ht;
  Ps = 1;
  let e = ft(), t = Wo(), s = pt(), n = Hr(), r = ze(), u = Vr();
  const f = {
    empty: !0,
    space: !0
  };
  function m(d) {
    for (let i = d.length - 1; i >= 0; i--) {
      let h = d[i], a = h[3] || h[2];
      if (a) return a;
    }
  }
  class l {
    constructor(i) {
      this.input = i, this.root = new r(), this.current = this.root, this.spaces = "", this.semicolon = !1, this.createTokenizer(), this.root.source = { input: i, start: { column: 1, line: 1, offset: 0 } };
    }
    atrule(i) {
      let h = new n();
      h.name = i[1].slice(1), h.name === "" && this.unnamedAtrule(h, i), this.init(h, i[2]);
      let a, o, p, c = !1, g = !1, v = [], w = [];
      for (; !this.tokenizer.endOfFile(); ) {
        if (i = this.tokenizer.nextToken(), a = i[0], a === "(" || a === "[" ? w.push(a === "(" ? ")" : "]") : a === "{" && w.length > 0 ? w.push("}") : a === w[w.length - 1] && w.pop(), w.length === 0)
          if (a === ";") {
            h.source.end = this.getPosition(i[2]), h.source.end.offset++, this.semicolon = !0;
            break;
          } else if (a === "{") {
            g = !0;
            break;
          } else if (a === "}") {
            if (v.length > 0) {
              for (p = v.length - 1, o = v[p]; o && o[0] === "space"; )
                o = v[--p];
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
      let a = 0, o;
      for (let p = h - 1; p >= 0 && (o = i[p], !(o[0] !== "space" && (a += 1, a === 2))); p--)
        ;
      throw this.input.error(
        "Missed semicolon",
        o[0] === "word" ? o[3] + 1 : o[2]
      );
    }
    colon(i) {
      let h = 0, a, o, p;
      for (let [c, g] of i.entries()) {
        if (a = g, o = a[0], o === "(" && (h += 1), o === ")" && (h -= 1), h === 0 && o === ":")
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
      let h = new s();
      this.init(h, i[2]), h.source.end = this.getPosition(i[3] || i[2]), h.source.end.offset++;
      let a = i[1].slice(2, -2);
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
    decl(i, h) {
      let a = new e();
      this.init(a, i[0][2]);
      let o = i[i.length - 1];
      for (o[0] === ";" && (this.semicolon = !0, i.pop()), a.source.end = this.getPosition(
        o[3] || o[2] || m(i)
      ), a.source.end.offset++; i[0][0] !== "word"; )
        i.length === 1 && this.unknownWord(i), a.raws.before += i.shift()[1];
      for (a.source.start = this.getPosition(i[0][2]), a.prop = ""; i.length; ) {
        let w = i[0][0];
        if (w === ":" || w === "space" || w === "comment")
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
      for (let w = i.length - 1; w >= 0; w--) {
        if (p = i[w], p[1].toLowerCase() === "!important") {
          a.important = !0;
          let S = this.stringFrom(i, w);
          S = this.spacesFromEnd(i) + S, S !== " !important" && (a.raws.important = S);
          break;
        } else if (p[1].toLowerCase() === "important") {
          let S = i.slice(0), x = "";
          for (let b = w; b > 0; b--) {
            let y = S[b][0];
            if (x.trim().indexOf("!") === 0 && y !== "space")
              break;
            x = S.pop()[1] + x;
          }
          x.trim().indexOf("!") === 0 && (a.important = !0, a.raws.important = x, i = S);
        }
        if (p[0] !== "space" && p[0] !== "comment")
          break;
      }
      i.some((w) => w[0] !== "space" && w[0] !== "comment") && (a.raws.between += c.map((w) => w[1]).join(""), c = []), this.raw(a, "value", c.concat(i), h), a.value.includes(":") && !h && this.checkMissedSemicolon(i);
    }
    doubleColon(i) {
      throw this.input.error(
        "Double colon",
        { offset: i[2] },
        { offset: i[2] + i[1].length }
      );
    }
    emptyRule(i) {
      let h = new u();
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
      let h = !1, a = null, o = !1, p = null, c = [], g = i[1].startsWith("--"), v = [], w = i;
      for (; w; ) {
        if (a = w[0], v.push(w), a === "(" || a === "[")
          p || (p = w), c.push(a === "(" ? ")" : "]");
        else if (g && o && a === "{")
          p || (p = w), c.push("}");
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
        else a === c[c.length - 1] && (c.pop(), c.length === 0 && (p = null));
        w = this.tokenizer.nextToken();
      }
      if (this.tokenizer.endOfFile() && (h = !0), c.length > 0 && this.unclosedBracket(p), h && o) {
        if (!g)
          for (; v.length && (w = v[v.length - 1][0], !(w !== "space" && w !== "comment")); )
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
    raw(i, h, a, o) {
      let p, c, g = a.length, v = "", w = !0, S, x;
      for (let b = 0; b < g; b += 1)
        p = a[b], c = p[0], c === "space" && b === g - 1 && !o ? w = !1 : c === "comment" ? (x = a[b - 1] ? a[b - 1][0] : "empty", S = a[b + 1] ? a[b + 1][0] : "empty", !f[x] && !f[S] ? v.slice(-1) === "," ? w = !1 : v += p[1] : w = !1) : v += p[1];
      if (!w) {
        let b = a.reduce((y, C) => y + C[1], "");
        i.raws[h] = { raw: b, value: v };
      }
      i[h] = v;
    }
    rule(i) {
      i.pop();
      let h = new u();
      this.init(h, i[0][2]), h.raws.between = this.spacesAndCommentsFromEnd(i), this.raw(h, "selector", i), this.current = h;
    }
    spacesAndCommentsFromEnd(i) {
      let h, a = "";
      for (; i.length && (h = i[i.length - 1][0], !(h !== "space" && h !== "comment")); )
        a = i.pop()[1] + a;
      return a;
    }
    // Errors
    spacesAndCommentsFromStart(i) {
      let h, a = "";
      for (; i.length && (h = i[0][0], !(h !== "space" && h !== "comment")); )
        a += i.shift()[1];
      return a;
    }
    spacesFromEnd(i) {
      let h, a = "";
      for (; i.length && (h = i[i.length - 1][0], h === "space"); )
        a = i.pop()[1] + a;
      return a;
    }
    stringFrom(i, h) {
      let a = "";
      for (let o = h; o < i.length; o++)
        a += i[o][1];
      return i.splice(h, i.length - h), a;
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
  return Ht = l, Ht;
}
var Vt, Ls;
function Gr() {
  if (Ls) return Vt;
  Ls = 1;
  let e = xe(), t = qo(), s = ht();
  function n(r, u) {
    let f = new s(r, u), m = new t(f);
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
  return Vt = n, n.default = n, e.registerParse(n), Vt;
}
var Gt, _s;
function Qi() {
  if (_s) return Gt;
  _s = 1;
  let { isClean: e, my: t } = Wr(), s = Ji(), n = ut(), r = xe(), u = qr(), f = Yi(), m = jr(), l = Gr(), d = ze();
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
  }, a = {
    Once: !0,
    postcssPlugin: !0,
    prepare: !0
  }, o = 0;
  function p(x) {
    return typeof x == "object" && typeof x.then == "function";
  }
  function c(x) {
    let b = !1, y = i[x.type];
    return x.type === "decl" ? b = x.prop.toLowerCase() : x.type === "atrule" && (b = x.name.toLowerCase()), b && x.append ? [
      y,
      y + "-" + b,
      o,
      y + "Exit",
      y + "Exit-" + b
    ] : b ? [y, y + "-" + b, y + "Exit", y + "Exit-" + b] : x.append ? [y, o, y + "Exit"] : [y, y + "Exit"];
  }
  function g(x) {
    let b;
    return x.type === "document" ? b = ["Document", o, "DocumentExit"] : x.type === "root" ? b = ["Root", o, "RootExit"] : b = c(x), {
      eventIndex: 0,
      events: b,
      iterator: 0,
      node: x,
      visitorIndex: 0,
      visitors: []
    };
  }
  function v(x) {
    return x[e] = !1, x.nodes && x.nodes.forEach((b) => v(b)), x;
  }
  let w = {};
  class S {
    constructor(b, y, C) {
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
      this.result = new m(b, O, C), this.helpers = { ...w, postcss: w, result: this.result }, this.plugins = this.processor.plugins.map((I) => typeof I == "object" && I.prepare ? { ...I, ...I.prepare(this.result) } : I);
    }
    async() {
      return this.error ? Promise.reject(this.error) : this.processed ? Promise.resolve(this.result) : (this.processing || (this.processing = this.runAsync()), this.processing);
    }
    catch(b) {
      return this.async().catch(b);
    }
    finally(b) {
      return this.async().then(b, b);
    }
    getAsyncError() {
      throw new Error("Use process(css).then(cb) to work with async plugins");
    }
    handleError(b, y) {
      let C = this.result.lastPlugin;
      try {
        if (y && y.addToError(b), this.error = b, b.name === "CssSyntaxError" && !b.plugin)
          b.plugin = C.postcssPlugin, b.setMessage();
        else if (C.postcssVersion && process.env.NODE_ENV !== "production") {
          let O = C.postcssPlugin, I = C.postcssVersion, E = this.result.processor.version, k = I.split("."), N = E.split(".");
          (k[0] !== N[0] || parseInt(k[1]) > parseInt(N[1])) && console.error(
            "Unknown error from PostCSS plugin. Your current PostCSS version is " + E + ", but " + O + " uses " + I + ". Perhaps this is the source of the error below."
          );
        }
      } catch (O) {
        console && console.error && console.error(O);
      }
      return b;
    }
    prepareVisitors() {
      this.listeners = {};
      let b = (y, C, O) => {
        this.listeners[C] || (this.listeners[C] = []), this.listeners[C].push([y, O]);
      };
      for (let y of this.plugins)
        if (typeof y == "object")
          for (let C in y) {
            if (!h[C] && /^[A-Z]/.test(C))
              throw new Error(
                `Unknown event ${C} in ${y.postcssPlugin}. Try to update PostCSS (${this.processor.version} now).`
              );
            if (!a[C])
              if (typeof y[C] == "object")
                for (let O in y[C])
                  O === "*" ? b(y, C, y[C][O]) : b(
                    y,
                    C + "-" + O.toLowerCase(),
                    y[C][O]
                  );
              else typeof y[C] == "function" && b(y, C, y[C]);
          }
      this.hasListener = Object.keys(this.listeners).length > 0;
    }
    async runAsync() {
      this.plugin = 0;
      for (let b = 0; b < this.plugins.length; b++) {
        let y = this.plugins[b], C = this.runOnRoot(y);
        if (p(C))
          try {
            await C;
          } catch (O) {
            throw this.handleError(O);
          }
      }
      if (this.prepareVisitors(), this.hasListener) {
        let b = this.result.root;
        for (; !b[e]; ) {
          b[e] = !0;
          let y = [g(b)];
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
              if (b.type === "document") {
                let O = b.nodes.map(
                  (I) => C(I, this.helpers)
                );
                await Promise.all(O);
              } else
                await C(b, this.helpers);
            } catch (O) {
              throw this.handleError(O);
            }
          }
      }
      return this.processed = !0, this.stringify();
    }
    runOnRoot(b) {
      this.result.lastPlugin = b;
      try {
        if (typeof b == "object" && b.Once) {
          if (this.result.root.type === "document") {
            let y = this.result.root.nodes.map(
              (C) => b.Once(C, this.helpers)
            );
            return p(y[0]) ? Promise.all(y) : y;
          }
          return b.Once(this.result.root, this.helpers);
        } else if (typeof b == "function")
          return b(this.result.root, this.result);
      } catch (y) {
        throw this.handleError(y);
      }
    }
    stringify() {
      if (this.error) throw this.error;
      if (this.stringified) return this.result;
      this.stringified = !0, this.sync();
      let b = this.result.opts, y = n;
      b.syntax && (y = b.syntax.stringify), b.stringifier && (y = b.stringifier), y.stringify && (y = y.stringify);
      let O = new s(y, this.result.root, this.result.opts).generate();
      return this.result.css = O[0], this.result.map = O[1], this.result;
    }
    sync() {
      if (this.error) throw this.error;
      if (this.processed) return this.result;
      if (this.processed = !0, this.processing)
        throw this.getAsyncError();
      for (let b of this.plugins) {
        let y = this.runOnRoot(b);
        if (p(y))
          throw this.getAsyncError();
      }
      if (this.prepareVisitors(), this.hasListener) {
        let b = this.result.root;
        for (; !b[e]; )
          b[e] = !0, this.walkSync(b);
        if (this.listeners.OnceExit)
          if (b.type === "document")
            for (let y of b.nodes)
              this.visitSync(this.listeners.OnceExit, y);
          else
            this.visitSync(this.listeners.OnceExit, b);
      }
      return this.result;
    }
    then(b, y) {
      return process.env.NODE_ENV !== "production" && ("from" in this.opts || f(
        "Without `from` option PostCSS could generate wrong source map and will not find Browserslist config. Set it to CSS file path or to `undefined` to prevent this warning."
      )), this.async().then(b, y);
    }
    toString() {
      return this.css;
    }
    visitSync(b, y) {
      for (let [C, O] of b) {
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
    visitTick(b) {
      let y = b[b.length - 1], { node: C, visitors: O } = y;
      if (C.type !== "root" && C.type !== "document" && !C.parent) {
        b.pop();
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
            k[e] = !0, b.push(g(k));
            return;
          }
        y.iterator = 0, delete C.indexes[E];
      }
      let I = y.events;
      for (; y.eventIndex < I.length; ) {
        let E = I[y.eventIndex];
        if (y.eventIndex += 1, E === o) {
          C.nodes && C.nodes.length && (C[e] = !0, y.iterator = C.getIterator());
          return;
        } else if (this.listeners[E]) {
          y.visitors = this.listeners[E];
          return;
        }
      }
      b.pop();
    }
    walkSync(b) {
      b[e] = !0;
      let y = c(b);
      for (let C of y)
        if (C === o)
          b.nodes && b.each((O) => {
            O[e] || this.walkSync(O);
          });
        else {
          let O = this.listeners[C];
          if (O && this.visitSync(O, b.toProxy()))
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
    w = x;
  }, Gt = S, S.default = S, d.registerLazyResult(S), u.registerLazyResult(S), Gt;
}
var Jt, Ts;
function jo() {
  if (Ts) return Jt;
  Ts = 1;
  let e = Ji(), t = ut(), s = Yi(), n = Gr();
  const r = jr();
  class u {
    constructor(m, l, d) {
      l = l.toString(), this.stringified = !1, this._processor = m, this._css = l, this._opts = d, this._map = void 0;
      let i, h = t;
      this.result = new r(this._processor, i, this._opts), this.result.css = l;
      let a = this;
      Object.defineProperty(this.result, "root", {
        get() {
          return a.root;
        }
      });
      let o = new e(h, i, this._opts, l);
      if (o.isMap()) {
        let [p, c] = o.generate();
        p && (this.result.css = p), c && (this.result.map = c);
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
      let m, l = n;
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
  return Jt = u, u.default = u, Jt;
}
var Yt, Ds;
function Ho() {
  if (Ds) return Yt;
  Ds = 1;
  let e = jo(), t = Qi(), s = qr(), n = ze();
  class r {
    constructor(f = []) {
      this.version = "8.4.38", this.plugins = this.normalize(f);
    }
    normalize(f) {
      let m = [];
      for (let l of f)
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
    process(f, m = {}) {
      return !this.plugins.length && !m.parser && !m.stringifier && !m.syntax ? new e(this, f, m) : new t(this, f, m);
    }
    use(f) {
      return this.plugins = this.plugins.concat(this.normalize([f])), this;
    }
  }
  return Yt = r, r.default = r, n.registerProcessor(r), s.registerProcessor(r), Yt;
}
var Kt, Us;
function Vo() {
  if (Us) return Kt;
  Us = 1;
  let e = ft(), t = Gi(), s = pt(), n = Hr(), r = ht(), u = ze(), f = Vr();
  function m(l, d) {
    if (Array.isArray(l)) return l.map((a) => m(a));
    let { inputs: i, ...h } = l;
    if (i) {
      d = [];
      for (let a of i) {
        let o = { ...a, __proto__: r.prototype };
        o.map && (o.map = {
          ...o.map,
          __proto__: t.prototype
        }), d.push(o);
      }
    }
    if (h.nodes && (h.nodes = l.nodes.map((a) => m(a, d))), h.source) {
      let { inputId: a, ...o } = h.source;
      h.source = o, a != null && (h.source.input = d[a]);
    }
    if (h.type === "root")
      return new u(h);
    if (h.type === "decl")
      return new e(h);
    if (h.type === "rule")
      return new f(h);
    if (h.type === "comment")
      return new s(h);
    if (h.type === "atrule")
      return new n(h);
    throw new Error("Unknown node type: " + l.type);
  }
  return Kt = m, m.default = m, Kt;
}
var Xt, $s;
function Go() {
  if ($s) return Xt;
  $s = 1;
  let e = zr(), t = ft(), s = Qi(), n = xe(), r = Ho(), u = ut(), f = Vo(), m = qr(), l = Ki(), d = pt(), i = Hr(), h = jr(), a = ht(), o = Gr(), p = Xi(), c = Vr(), g = ze(), v = ct();
  function w(...S) {
    return S.length === 1 && Array.isArray(S[0]) && (S = S[0]), new r(S);
  }
  return w.plugin = function(x, b) {
    let y = !1;
    function C(...I) {
      console && console.warn && !y && (y = !0, console.warn(
        x + `: postcss.plugin was deprecated. Migration guide:
https://evilmartians.com/chronicles/postcss-8-plugin-migration`
      ), process.env.LANG && process.env.LANG.startsWith("cn") && console.warn(
        x + `: 里面 postcss.plugin 被弃用. 迁移指南:
https://www.w3ctech.com/topic/2226`
      ));
      let E = b(...I);
      return E.postcssPlugin = x, E.postcssVersion = new r().version, E;
    }
    let O;
    return Object.defineProperty(C, "postcss", {
      get() {
        return O || (O = C()), O;
      }
    }), C.process = function(I, E, k) {
      return w([C(k)]).process(I, E);
    }, C;
  }, w.stringify = u, w.parse = o, w.fromJSON = f, w.list = p, w.comment = (S) => new d(S), w.atRule = (S) => new i(S), w.decl = (S) => new t(S), w.rule = (S) => new c(S), w.root = (S) => new g(S), w.document = (S) => new m(S), w.CssSyntaxError = e, w.Declaration = t, w.Container = n, w.Processor = r, w.Document = m, w.Comment = d, w.Warning = l, w.AtRule = i, w.Result = h, w.Input = a, w.Rule = c, w.Root = g, w.Node = v, s.registerPostcss(w), Xt = w, w.default = w, Xt;
}
var Jo = Go();
const q = /* @__PURE__ */ Do(Jo);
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
var Yo = Object.defineProperty, Ko = (e, t, s) => t in e ? Yo(e, t, { enumerable: !0, configurable: !0, writable: !0, value: s }) : e[t] = s, le = (e, t, s) => Ko(e, typeof t != "symbol" ? t + "" : t, s);
Date.now().toString();
function Xo(e) {
  return e && e.__esModule && Object.prototype.hasOwnProperty.call(e, "default") ? e.default : e;
}
function Qo(e) {
  if (e.__esModule) return e;
  var t = e.default;
  if (typeof t == "function") {
    var s = function n() {
      return this instanceof n ? Reflect.construct(t, arguments, this.constructor) : t.apply(this, arguments);
    };
    s.prototype = t.prototype;
  } else s = {};
  return Object.defineProperty(s, "__esModule", { value: !0 }), Object.keys(e).forEach(function(n) {
    var r = Object.getOwnPropertyDescriptor(e, n);
    Object.defineProperty(s, n, r.get ? r : {
      enumerable: !0,
      get: function() {
        return e[n];
      }
    });
  }), s;
}
var Je = { exports: {} }, Fs;
function Zo() {
  if (Fs) return Je.exports;
  Fs = 1;
  var e = String, t = function() {
    return { isColorSupported: !1, reset: e, bold: e, dim: e, italic: e, underline: e, inverse: e, hidden: e, strikethrough: e, black: e, red: e, green: e, yellow: e, blue: e, magenta: e, cyan: e, white: e, gray: e, bgBlack: e, bgRed: e, bgGreen: e, bgYellow: e, bgBlue: e, bgMagenta: e, bgCyan: e, bgWhite: e };
  };
  return Je.exports = t(), Je.exports.createColors = t, Je.exports;
}
const ea = {}, ta = /* @__PURE__ */ Object.freeze(/* @__PURE__ */ Object.defineProperty({
  __proto__: null,
  default: ea
}, Symbol.toStringTag, { value: "Module" })), pe = /* @__PURE__ */ Qo(ta);
var Qt, Bs;
function Jr() {
  if (Bs) return Qt;
  Bs = 1;
  let e = /* @__PURE__ */ Zo(), t = pe;
  class s extends Error {
    constructor(r, u, f, m, l, d) {
      super(r), this.name = "CssSyntaxError", this.reason = r, l && (this.file = l), m && (this.source = m), d && (this.plugin = d), typeof u < "u" && typeof f < "u" && (typeof u == "number" ? (this.line = u, this.column = f) : (this.line = u.line, this.column = u.column, this.endLine = f.line, this.endColumn = f.column)), this.setMessage(), Error.captureStackTrace && Error.captureStackTrace(this, s);
    }
    setMessage() {
      this.message = this.plugin ? this.plugin + ": " : "", this.message += this.file ? this.file : "<css input>", typeof this.line < "u" && (this.message += ":" + this.line + ":" + this.column), this.message += ": " + this.reason;
    }
    showSourceCode(r) {
      if (!this.source) return "";
      let u = this.source;
      r == null && (r = e.isColorSupported), t && r && (u = t(u));
      let f = u.split(/\r?\n/), m = Math.max(this.line - 3, 0), l = Math.min(this.line + 2, f.length), d = String(l).length, i, h;
      if (r) {
        let { bold: a, gray: o, red: p } = e.createColors(!0);
        i = (c) => a(p(c)), h = (c) => o(c);
      } else
        i = h = (a) => a;
      return f.slice(m, l).map((a, o) => {
        let p = m + 1 + o, c = " " + (" " + p).slice(-d) + " | ";
        if (p === this.line) {
          let g = h(c.replace(/\d/g, " ")) + a.slice(0, this.column - 1).replace(/[^\t]/g, " ");
          return i(">") + h(c) + a + `
 ` + g + i("^");
        }
        return " " + h(c) + a;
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
  return Qt = s, s.default = s, Qt;
}
var Ye = {}, zs;
function Yr() {
  return zs || (zs = 1, Ye.isClean = Symbol("isClean"), Ye.my = Symbol("my")), Ye;
}
var Zt, Ws;
function Zi() {
  if (Ws) return Zt;
  Ws = 1;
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
  class s {
    constructor(r) {
      this.builder = r;
    }
    atrule(r, u) {
      let f = "@" + r.name, m = r.params ? this.rawValue(r, "params") : "";
      if (typeof r.raws.afterName < "u" ? f += r.raws.afterName : m && (f += " "), r.nodes)
        this.block(r, f + m);
      else {
        let l = (r.raws.between || "") + (u ? ";" : "");
        this.builder(f + m + l, r);
      }
    }
    beforeAfter(r, u) {
      let f;
      r.type === "decl" ? f = this.raw(r, null, "beforeDecl") : r.type === "comment" ? f = this.raw(r, null, "beforeComment") : u === "before" ? f = this.raw(r, null, "beforeRule") : f = this.raw(r, null, "beforeClose");
      let m = r.parent, l = 0;
      for (; m && m.type !== "root"; )
        l += 1, m = m.parent;
      if (f.includes(`
`)) {
        let d = this.raw(r, null, "indent");
        if (d.length)
          for (let i = 0; i < l; i++) f += d;
      }
      return f;
    }
    block(r, u) {
      let f = this.raw(r, "between", "beforeOpen");
      this.builder(u + f + "{", r, "start");
      let m;
      r.nodes && r.nodes.length ? (this.body(r), m = this.raw(r, "after")) : m = this.raw(r, "after", "emptyBody"), m && this.builder(m), this.builder("}", r, "end");
    }
    body(r) {
      let u = r.nodes.length - 1;
      for (; u > 0 && r.nodes[u].type === "comment"; )
        u -= 1;
      let f = this.raw(r, "semicolon");
      for (let m = 0; m < r.nodes.length; m++) {
        let l = r.nodes[m], d = this.raw(l, "before");
        d && this.builder(d), this.stringify(l, u !== m || f);
      }
    }
    comment(r) {
      let u = this.raw(r, "left", "commentLeft"), f = this.raw(r, "right", "commentRight");
      this.builder("/*" + u + r.text + f + "*/", r);
    }
    decl(r, u) {
      let f = this.raw(r, "between", "colon"), m = r.prop + f + this.rawValue(r, "value");
      r.important && (m += r.raws.important || " !important"), u && (m += ";"), this.builder(m, r);
    }
    document(r) {
      this.body(r);
    }
    raw(r, u, f) {
      let m;
      if (f || (f = u), u && (m = r.raws[u], typeof m < "u"))
        return m;
      let l = r.parent;
      if (f === "before" && (!l || l.type === "root" && l.first === r || l && l.type === "document"))
        return "";
      if (!l) return e[f];
      let d = r.root();
      if (d.rawCache || (d.rawCache = {}), typeof d.rawCache[f] < "u")
        return d.rawCache[f];
      if (f === "before" || f === "after")
        return this.beforeAfter(r, f);
      {
        let i = "raw" + t(f);
        this[i] ? m = this[i](d, r) : d.walk((h) => {
          if (m = h.raws[u], typeof m < "u") return !1;
        });
      }
      return typeof m > "u" && (m = e[f]), d.rawCache[f] = m, m;
    }
    rawBeforeClose(r) {
      let u;
      return r.walk((f) => {
        if (f.nodes && f.nodes.length > 0 && typeof f.raws.after < "u")
          return u = f.raws.after, u.includes(`
`) && (u = u.replace(/[^\n]+$/, "")), !1;
      }), u && (u = u.replace(/\S/g, "")), u;
    }
    rawBeforeComment(r, u) {
      let f;
      return r.walkComments((m) => {
        if (typeof m.raws.before < "u")
          return f = m.raws.before, f.includes(`
`) && (f = f.replace(/[^\n]+$/, "")), !1;
      }), typeof f > "u" ? f = this.raw(u, null, "beforeDecl") : f && (f = f.replace(/\S/g, "")), f;
    }
    rawBeforeDecl(r, u) {
      let f;
      return r.walkDecls((m) => {
        if (typeof m.raws.before < "u")
          return f = m.raws.before, f.includes(`
`) && (f = f.replace(/[^\n]+$/, "")), !1;
      }), typeof f > "u" ? f = this.raw(u, null, "beforeRule") : f && (f = f.replace(/\S/g, "")), f;
    }
    rawBeforeOpen(r) {
      let u;
      return r.walk((f) => {
        if (f.type !== "decl" && (u = f.raws.between, typeof u < "u"))
          return !1;
      }), u;
    }
    rawBeforeRule(r) {
      let u;
      return r.walk((f) => {
        if (f.nodes && (f.parent !== r || r.first !== f) && typeof f.raws.before < "u")
          return u = f.raws.before, u.includes(`
`) && (u = u.replace(/[^\n]+$/, "")), !1;
      }), u && (u = u.replace(/\S/g, "")), u;
    }
    rawColon(r) {
      let u;
      return r.walkDecls((f) => {
        if (typeof f.raws.between < "u")
          return u = f.raws.between.replace(/[^\s:]/g, ""), !1;
      }), u;
    }
    rawEmptyBody(r) {
      let u;
      return r.walk((f) => {
        if (f.nodes && f.nodes.length === 0 && (u = f.raws.after, typeof u < "u"))
          return !1;
      }), u;
    }
    rawIndent(r) {
      if (r.raws.indent) return r.raws.indent;
      let u;
      return r.walk((f) => {
        let m = f.parent;
        if (m && m !== r && m.parent && m.parent === r && typeof f.raws.before < "u") {
          let l = f.raws.before.split(`
`);
          return u = l[l.length - 1], u = u.replace(/\S/g, ""), !1;
        }
      }), u;
    }
    rawSemicolon(r) {
      let u;
      return r.walk((f) => {
        if (f.nodes && f.nodes.length && f.last.type === "decl" && (u = f.raws.semicolon, typeof u < "u"))
          return !1;
      }), u;
    }
    rawValue(r, u) {
      let f = r[u], m = r.raws[u];
      return m && m.value === f ? m.raw : f;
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
  return Zt = s, s.default = s, Zt;
}
var er, qs;
function dt() {
  if (qs) return er;
  qs = 1;
  let e = Zi();
  function t(s, n) {
    new e(n).stringify(s);
  }
  return er = t, t.default = t, er;
}
var tr, js;
function mt() {
  if (js) return tr;
  js = 1;
  let { isClean: e, my: t } = Yr(), s = Jr(), n = Zi(), r = dt();
  function u(m, l) {
    let d = new m.constructor();
    for (let i in m) {
      if (!Object.prototype.hasOwnProperty.call(m, i) || i === "proxyCache") continue;
      let h = m[i], a = typeof h;
      i === "parent" && a === "object" ? l && (d[i] = l) : i === "source" ? d[i] = h : Array.isArray(h) ? d[i] = h.map((o) => u(o, d)) : (a === "object" && h !== null && (h = u(h)), d[i] = h);
    }
    return d;
  }
  class f {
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
        let { end: i, start: h } = this.rangeBy(d);
        return this.source.input.error(
          l,
          { column: h.column, line: h.line },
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
        let h = d.indexOf(l.word);
        h !== -1 && (i = this.positionInside(h, d));
      }
      return i;
    }
    positionInside(l, d) {
      let i = d || this.toString(), h = this.source.start.column, a = this.source.start.line;
      for (let o = 0; o < l; o++)
        i[o] === `
` ? (h = 1, a += 1) : h += 1;
      return { column: h, line: a };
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
        let h = this.toString(), a = h.indexOf(l.word);
        a !== -1 && (d = this.positionInside(a, h), i = this.positionInside(a + l.word.length, h));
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
      return new n().raw(this, l, d);
    }
    remove() {
      return this.parent && this.parent.removeChild(this), this.parent = void 0, this;
    }
    replaceWith(...l) {
      if (this.parent) {
        let d = this, i = !1;
        for (let h of l)
          h === this ? i = !0 : i ? (this.parent.insertAfter(d, h), d = h) : this.parent.insertBefore(d, h);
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
      let i = {}, h = d == null;
      d = d || /* @__PURE__ */ new Map();
      let a = 0;
      for (let o in this) {
        if (!Object.prototype.hasOwnProperty.call(this, o) || o === "parent" || o === "proxyCache") continue;
        let p = this[o];
        if (Array.isArray(p))
          i[o] = p.map((c) => typeof c == "object" && c.toJSON ? c.toJSON(null, d) : c);
        else if (typeof p == "object" && p.toJSON)
          i[o] = p.toJSON(null, d);
        else if (o === "source") {
          let c = d.get(p.input);
          c == null && (c = a, d.set(p.input, a), a++), i[o] = {
            end: p.end,
            inputId: c,
            start: p.start
          };
        } else
          i[o] = p;
      }
      return h && (i.inputs = [...d.keys()].map((o) => o.toJSON())), i;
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
      let h = { node: this };
      for (let a in i) h[a] = i[a];
      return l.warn(d, h);
    }
    get proxyOf() {
      return this;
    }
  }
  return tr = f, f.default = f, tr;
}
var rr, Hs;
function gt() {
  if (Hs) return rr;
  Hs = 1;
  let e = mt();
  class t extends e {
    constructor(n) {
      n && typeof n.value < "u" && typeof n.value != "string" && (n = { ...n, value: String(n.value) }), super(n), this.type = "decl";
    }
    get variable() {
      return this.prop.startsWith("--") || this.prop[0] === "$";
    }
  }
  return rr = t, t.default = t, rr;
}
var sr, Vs;
function ra() {
  if (Vs) return sr;
  Vs = 1;
  let e = "useandom-26T198340PX75pxJACKVERYMINDBUSHWOLF_GQZbfghjklqvwyzrict";
  return sr = { nanoid: (n = 21) => {
    let r = "", u = n;
    for (; u--; )
      r += e[Math.random() * 64 | 0];
    return r;
  }, customAlphabet: (n, r = 21) => (u = r) => {
    let f = "", m = u;
    for (; m--; )
      f += n[Math.random() * n.length | 0];
    return f;
  } }, sr;
}
var ir, Gs;
function en() {
  if (Gs) return ir;
  Gs = 1;
  let { SourceMapConsumer: e, SourceMapGenerator: t } = pe, { existsSync: s, readFileSync: n } = pe, { dirname: r, join: u } = pe;
  function f(l) {
    return Buffer ? Buffer.from(l, "base64").toString() : window.atob(l);
  }
  class m {
    constructor(d, i) {
      if (i.map === !1) return;
      this.loadAnnotation(d), this.inline = this.startWith(this.annotation, "data:");
      let h = i.map ? i.map.prev : void 0, a = this.loadMap(i.from, h);
      !this.mapFile && i.from && (this.mapFile = i.from), this.mapFile && (this.root = r(this.mapFile)), a && (this.text = a);
    }
    consumer() {
      return this.consumerCache || (this.consumerCache = new e(this.text)), this.consumerCache;
    }
    decodeInline(d) {
      let i = /^data:application\/json;charset=utf-?8;base64,/, h = /^data:application\/json;base64,/, a = /^data:application\/json;charset=utf-?8,/, o = /^data:application\/json,/;
      if (a.test(d) || o.test(d))
        return decodeURIComponent(d.substr(RegExp.lastMatch.length));
      if (i.test(d) || h.test(d))
        return f(d.substr(RegExp.lastMatch.length));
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
      let h = d.lastIndexOf(i.pop()), a = d.indexOf("*/", h);
      h > -1 && a > -1 && (this.annotation = this.getAnnotationURL(d.substring(h, a)));
    }
    loadFile(d) {
      if (this.root = r(d), s(d))
        return this.mapFile = d, n(d, "utf-8").toString().trim();
    }
    loadMap(d, i) {
      if (i === !1) return !1;
      if (i) {
        if (typeof i == "string")
          return i;
        if (typeof i == "function") {
          let h = i(d);
          if (h) {
            let a = this.loadFile(h);
            if (!a)
              throw new Error(
                "Unable to load previous source map: " + h.toString()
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
          let h = this.annotation;
          return d && (h = u(r(d), h)), this.loadFile(h);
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
  return ir = m, m.default = m, ir;
}
var nr, Js;
function yt() {
  if (Js) return nr;
  Js = 1;
  let { SourceMapConsumer: e, SourceMapGenerator: t } = pe, { fileURLToPath: s, pathToFileURL: n } = pe, { isAbsolute: r, resolve: u } = pe, { nanoid: f } = /* @__PURE__ */ ra(), m = pe, l = Jr(), d = en(), i = Symbol("fromOffsetCache"), h = !!(e && t), a = !!(u && r);
  class o {
    constructor(c, g = {}) {
      if (c === null || typeof c > "u" || typeof c == "object" && !c.toString)
        throw new Error(`PostCSS received ${c} instead of CSS string`);
      if (this.css = c.toString(), this.css[0] === "\uFEFF" || this.css[0] === "￾" ? (this.hasBOM = !0, this.css = this.css.slice(1)) : this.hasBOM = !1, g.from && (!a || /^\w+:\/\//.test(g.from) || r(g.from) ? this.file = g.from : this.file = u(g.from)), a && h) {
        let v = new d(this.css, g);
        if (v.text) {
          this.map = v;
          let w = v.consumer().file;
          !this.file && w && (this.file = this.mapResolve(w));
        }
      }
      this.file || (this.id = "<input css " + f(6) + ">"), this.map && (this.map.file = this.from);
    }
    error(c, g, v, w = {}) {
      let S, x, b;
      if (g && typeof g == "object") {
        let C = g, O = v;
        if (typeof C.offset == "number") {
          let I = this.fromOffset(C.offset);
          g = I.line, v = I.col;
        } else
          g = C.line, v = C.column;
        if (typeof O.offset == "number") {
          let I = this.fromOffset(O.offset);
          x = I.line, b = I.col;
        } else
          x = O.line, b = O.column;
      } else if (!v) {
        let C = this.fromOffset(g);
        g = C.line, v = C.col;
      }
      let y = this.origin(g, v, x, b);
      return y ? S = new l(
        c,
        y.endLine === void 0 ? y.line : { column: y.column, line: y.line },
        y.endLine === void 0 ? y.column : { column: y.endColumn, line: y.endLine },
        y.source,
        y.file,
        w.plugin
      ) : S = new l(
        c,
        x === void 0 ? g : { column: v, line: g },
        x === void 0 ? v : { column: b, line: x },
        this.css,
        this.file,
        w.plugin
      ), S.input = { column: v, endColumn: b, endLine: x, line: g, source: this.css }, this.file && (n && (S.input.url = n(this.file).toString()), S.input.file = this.file), S;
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
        for (let b = 0, y = S.length; b < y; b++)
          v[b] = x, x += S[b].length + 1;
        this[i] = v;
      }
      g = v[v.length - 1];
      let w = 0;
      if (c >= g)
        w = v.length - 1;
      else {
        let S = v.length - 2, x;
        for (; w < S; )
          if (x = w + (S - w >> 1), c < v[x])
            S = x - 1;
          else if (c >= v[x + 1])
            w = x + 1;
          else {
            w = x;
            break;
          }
      }
      return {
        col: c - v[w] + 1,
        line: w + 1
      };
    }
    mapResolve(c) {
      return /^\w+:\/\//.test(c) ? c : u(this.map.consumer().sourceRoot || this.map.root || ".", c);
    }
    origin(c, g, v, w) {
      if (!this.map) return !1;
      let S = this.map.consumer(), x = S.originalPositionFor({ column: g, line: c });
      if (!x.source) return !1;
      let b;
      typeof v == "number" && (b = S.originalPositionFor({ column: w, line: v }));
      let y;
      r(x.source) ? y = n(x.source) : y = new URL(
        x.source,
        this.map.consumer().sourceRoot || n(this.map.mapFile)
      );
      let C = {
        column: x.column,
        endColumn: b && b.column,
        endLine: b && b.line,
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
  return nr = o, o.default = o, m && m.registerInput && m.registerInput(o), nr;
}
var or, Ys;
function tn() {
  if (Ys) return or;
  Ys = 1;
  let { SourceMapConsumer: e, SourceMapGenerator: t } = pe, { dirname: s, relative: n, resolve: r, sep: u } = pe, { pathToFileURL: f } = pe, m = yt(), l = !!(e && t), d = !!(s && r && n && u);
  class i {
    constructor(a, o, p, c) {
      this.stringify = a, this.mapOpts = p.map || {}, this.root = o, this.opts = p, this.css = c, this.originalCSS = c, this.usesFileUrls = !this.mapOpts.from && this.mapOpts.absolute, this.memoizedFileURLs = /* @__PURE__ */ new Map(), this.memoizedPaths = /* @__PURE__ */ new Map(), this.memoizedURLs = /* @__PURE__ */ new Map();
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
        let o = this.toUrl(this.path(a.file)), p = a.root || s(a.file), c;
        this.mapOpts.sourcesContent === !1 ? (c = new e(a.text), c.sourcesContent && (c.sourcesContent = null)) : c = a.consumer(), this.map.applySourceMap(c, o, this.toUrl(this.path(p)));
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
      if (this.clearAnnotation(), d && l && this.isMap())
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
      let a = 1, o = 1, p = "<no source>", c = {
        generated: { column: 0, line: 0 },
        original: { column: 0, line: 0 },
        source: ""
      }, g, v;
      this.stringify(this.root, (w, S, x) => {
        if (this.css += w, S && x !== "end" && (c.generated.line = a, c.generated.column = o - 1, S.source && S.source.start ? (c.source = this.sourcePath(S), c.original.line = S.source.start.line, c.original.column = S.source.start.column - 1, this.map.addMapping(c)) : (c.source = p, c.original.line = 1, c.original.column = 0, this.map.addMapping(c))), g = w.match(/\n/g), g ? (a += g.length, v = w.lastIndexOf(`
`), o = w.length - v) : o += w.length, S && x !== "start") {
          let b = S.parent || { raws: {} };
          (!(S.type === "decl" || S.type === "atrule" && !S.nodes) || S !== b.last || b.raws.semicolon) && (S.source && S.source.end ? (c.source = this.sourcePath(S), c.original.line = S.source.end.line, c.original.column = S.source.end.column - 1, c.generated.line = a, c.generated.column = o - 2, this.map.addMapping(c)) : (c.source = p, c.original.line = 1, c.original.column = 0, c.generated.line = a, c.generated.column = o - 1, this.map.addMapping(c)));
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
      let p = this.opts.to ? s(this.opts.to) : ".";
      typeof this.mapOpts.annotation == "string" && (p = s(r(p, this.mapOpts.annotation)));
      let c = n(p, a);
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
            let p = o.source.input.from;
            if (p && !a[p]) {
              a[p] = !0;
              let c = this.usesFileUrls ? this.toFileUrl(p) : this.toUrl(this.path(p));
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
        let p = f(a).toString();
        return this.memoizedFileURLs.set(a, p), p;
      } else
        throw new Error(
          "`map.absolute` option is not available in this PostCSS build"
        );
    }
    toUrl(a) {
      let o = this.memoizedURLs.get(a);
      if (o) return o;
      u === "\\" && (a = a.replace(/\\/g, "/"));
      let p = encodeURI(a).replace(/[#?]/g, encodeURIComponent);
      return this.memoizedURLs.set(a, p), p;
    }
  }
  return or = i, or;
}
var ar, Ks;
function wt() {
  if (Ks) return ar;
  Ks = 1;
  let e = mt();
  class t extends e {
    constructor(n) {
      super(n), this.type = "comment";
    }
  }
  return ar = t, t.default = t, ar;
}
var lr, Xs;
function Re() {
  if (Xs) return lr;
  Xs = 1;
  let { isClean: e, my: t } = Yr(), s = gt(), n = wt(), r = mt(), u, f, m, l;
  function d(a) {
    return a.map((o) => (o.nodes && (o.nodes = d(o.nodes)), delete o.source, o));
  }
  function i(a) {
    if (a[e] = !1, a.proxyOf.nodes)
      for (let o of a.proxyOf.nodes)
        i(o);
  }
  class h extends r {
    append(...o) {
      for (let p of o) {
        let c = this.normalize(p, this.last);
        for (let g of c) this.proxyOf.nodes.push(g);
      }
      return this.markDirty(), this;
    }
    cleanRaws(o) {
      if (super.cleanRaws(o), this.nodes)
        for (let p of this.nodes) p.cleanRaws(o);
    }
    each(o) {
      if (!this.proxyOf.nodes) return;
      let p = this.getIterator(), c, g;
      for (; this.indexes[p] < this.proxyOf.nodes.length && (c = this.indexes[p], g = o(this.proxyOf.nodes[c], c), g !== !1); )
        this.indexes[p] += 1;
      return delete this.indexes[p], g;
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
        get(o, p) {
          return p === "proxyOf" ? o : o[p] ? p === "each" || typeof p == "string" && p.startsWith("walk") ? (...c) => o[p](
            ...c.map((g) => typeof g == "function" ? (v, w) => g(v.toProxy(), w) : g)
          ) : p === "every" || p === "some" ? (c) => o[p](
            (g, ...v) => c(g.toProxy(), ...v)
          ) : p === "root" ? () => o.root().toProxy() : p === "nodes" ? o.nodes.map((c) => c.toProxy()) : p === "first" || p === "last" ? o[p].toProxy() : o[p] : o[p];
        },
        set(o, p, c) {
          return o[p] === c || (o[p] = c, (p === "name" || p === "params" || p === "selector") && o.markDirty()), !0;
        }
      };
    }
    index(o) {
      return typeof o == "number" ? o : (o.proxyOf && (o = o.proxyOf), this.proxyOf.nodes.indexOf(o));
    }
    insertAfter(o, p) {
      let c = this.index(o), g = this.normalize(p, this.proxyOf.nodes[c]).reverse();
      c = this.index(o);
      for (let w of g) this.proxyOf.nodes.splice(c + 1, 0, w);
      let v;
      for (let w in this.indexes)
        v = this.indexes[w], c < v && (this.indexes[w] = v + g.length);
      return this.markDirty(), this;
    }
    insertBefore(o, p) {
      let c = this.index(o), g = c === 0 ? "prepend" : !1, v = this.normalize(p, this.proxyOf.nodes[c], g).reverse();
      c = this.index(o);
      for (let S of v) this.proxyOf.nodes.splice(c, 0, S);
      let w;
      for (let S in this.indexes)
        w = this.indexes[S], c <= w && (this.indexes[S] = w + v.length);
      return this.markDirty(), this;
    }
    normalize(o, p) {
      if (typeof o == "string")
        o = d(u(o).nodes);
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
        o = [new m(o)];
      else if (o.text)
        o = [new n(o)];
      else
        throw new Error("Unknown node type in node creation");
      return o.map((g) => (g[t] || h.rebuild(g), g = g.proxyOf, g.parent && g.parent.removeChild(g), g[e] && i(g), typeof g.raws.before > "u" && p && typeof p.raws.before < "u" && (g.raws.before = p.raws.before.replace(/\S/g, "")), g.parent = this.proxyOf, g));
    }
    prepend(...o) {
      o = o.reverse();
      for (let p of o) {
        let c = this.normalize(p, this.first, "prepend").reverse();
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
      let p;
      for (let c in this.indexes)
        p = this.indexes[c], p >= o && (this.indexes[c] = p - 1);
      return this.markDirty(), this;
    }
    replaceValues(o, p, c) {
      return c || (c = p, p = {}), this.walkDecls((g) => {
        p.props && !p.props.includes(g.prop) || p.fast && !g.value.includes(p.fast) || (g.value = g.value.replace(o, c));
      }), this.markDirty(), this;
    }
    some(o) {
      return this.nodes.some(o);
    }
    walk(o) {
      return this.each((p, c) => {
        let g;
        try {
          g = o(p, c);
        } catch (v) {
          throw p.addToError(v);
        }
        return g !== !1 && p.walk && (g = p.walk(o)), g;
      });
    }
    walkAtRules(o, p) {
      return p ? o instanceof RegExp ? this.walk((c, g) => {
        if (c.type === "atrule" && o.test(c.name))
          return p(c, g);
      }) : this.walk((c, g) => {
        if (c.type === "atrule" && c.name === o)
          return p(c, g);
      }) : (p = o, this.walk((c, g) => {
        if (c.type === "atrule")
          return p(c, g);
      }));
    }
    walkComments(o) {
      return this.walk((p, c) => {
        if (p.type === "comment")
          return o(p, c);
      });
    }
    walkDecls(o, p) {
      return p ? o instanceof RegExp ? this.walk((c, g) => {
        if (c.type === "decl" && o.test(c.prop))
          return p(c, g);
      }) : this.walk((c, g) => {
        if (c.type === "decl" && c.prop === o)
          return p(c, g);
      }) : (p = o, this.walk((c, g) => {
        if (c.type === "decl")
          return p(c, g);
      }));
    }
    walkRules(o, p) {
      return p ? o instanceof RegExp ? this.walk((c, g) => {
        if (c.type === "rule" && o.test(c.selector))
          return p(c, g);
      }) : this.walk((c, g) => {
        if (c.type === "rule" && c.selector === o)
          return p(c, g);
      }) : (p = o, this.walk((c, g) => {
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
  return h.registerParse = (a) => {
    u = a;
  }, h.registerRule = (a) => {
    f = a;
  }, h.registerAtRule = (a) => {
    m = a;
  }, h.registerRoot = (a) => {
    l = a;
  }, lr = h, h.default = h, h.rebuild = (a) => {
    a.type === "atrule" ? Object.setPrototypeOf(a, m.prototype) : a.type === "rule" ? Object.setPrototypeOf(a, f.prototype) : a.type === "decl" ? Object.setPrototypeOf(a, s.prototype) : a.type === "comment" ? Object.setPrototypeOf(a, n.prototype) : a.type === "root" && Object.setPrototypeOf(a, l.prototype), a[t] = !0, a.nodes && a.nodes.forEach((o) => {
      h.rebuild(o);
    });
  }, lr;
}
var ur, Qs;
function Kr() {
  if (Qs) return ur;
  Qs = 1;
  let e = Re(), t, s;
  class n extends e {
    constructor(u) {
      super({ type: "document", ...u }), this.nodes || (this.nodes = []);
    }
    toResult(u = {}) {
      return new t(new s(), this, u).stringify();
    }
  }
  return n.registerLazyResult = (r) => {
    t = r;
  }, n.registerProcessor = (r) => {
    s = r;
  }, ur = n, n.default = n, ur;
}
var cr, Zs;
function rn() {
  if (Zs) return cr;
  Zs = 1;
  let e = {};
  return cr = function(s) {
    e[s] || (e[s] = !0, typeof console < "u" && console.warn && console.warn(s));
  }, cr;
}
var fr, ei;
function sn() {
  if (ei) return fr;
  ei = 1;
  class e {
    constructor(s, n = {}) {
      if (this.type = "warning", this.text = s, n.node && n.node.source) {
        let r = n.node.rangeBy(n);
        this.line = r.start.line, this.column = r.start.column, this.endLine = r.end.line, this.endColumn = r.end.column;
      }
      for (let r in n) this[r] = n[r];
    }
    toString() {
      return this.node ? this.node.error(this.text, {
        index: this.index,
        plugin: this.plugin,
        word: this.word
      }).message : this.plugin ? this.plugin + ": " + this.text : this.text;
    }
  }
  return fr = e, e.default = e, fr;
}
var hr, ti;
function Xr() {
  if (ti) return hr;
  ti = 1;
  let e = sn();
  class t {
    constructor(n, r, u) {
      this.processor = n, this.messages = [], this.root = r, this.opts = u, this.css = void 0, this.map = void 0;
    }
    toString() {
      return this.css;
    }
    warn(n, r = {}) {
      r.plugin || this.lastPlugin && this.lastPlugin.postcssPlugin && (r.plugin = this.lastPlugin.postcssPlugin);
      let u = new e(n, r);
      return this.messages.push(u), u;
    }
    warnings() {
      return this.messages.filter((n) => n.type === "warning");
    }
    get content() {
      return this.css;
    }
  }
  return hr = t, t.default = t, hr;
}
var pr, ri;
function sa() {
  if (ri) return pr;
  ri = 1;
  const e = 39, t = 34, s = 92, n = 47, r = 10, u = 32, f = 12, m = 9, l = 13, d = 91, i = 93, h = 40, a = 41, o = 123, p = 125, c = 59, g = 42, v = 58, w = 64, S = /[\t\n\f\r "#'()/;[\\\]{}]/g, x = /[\t\n\f\r !"#'():;@[\\\]{}]|\/(?=\*)/g, b = /.[\r\n"'(/\\]/, y = /[\da-f]/i;
  return pr = function(O, I = {}) {
    let E = O.css.valueOf(), k = I.ignoreErrors, N, R, ue, se, $, U, G, X, J, F, ye = E.length, M = 0, de = [], ae = [];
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
        case f: {
          R = M;
          do
            R += 1, N = E.charCodeAt(R);
          while (N === u || N === r || N === m || N === l || N === f);
          F = ["space", E.slice(M, R)], M = R - 1;
          break;
        }
        case d:
        case i:
        case o:
        case p:
        case v:
        case c:
        case a: {
          let B = String.fromCharCode(N);
          F = [B, B, M];
          break;
        }
        case h: {
          if (X = de.length ? de.pop()[1] : "", J = E.charCodeAt(M + 1), X === "url" && J !== e && J !== t && J !== u && J !== r && J !== m && J !== f && J !== l) {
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
            R = E.indexOf(")", M + 1), se = E.slice(M, R + 1), R === -1 || b.test(se) ? F = ["(", "(", M] : (F = ["brackets", se, M, R], M = R);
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
        case w: {
          S.lastIndex = M + 1, S.test(E), S.lastIndex === 0 ? R = E.length - 1 : R = S.lastIndex - 2, F = ["at-word", E.slice(M, R + 1), M, R], M = R;
          break;
        }
        case s: {
          for (R = M, $ = !0; E.charCodeAt(R + 1) === s; )
            R += 1, $ = !$;
          if (N = E.charCodeAt(R + 1), $ && N !== n && N !== u && N !== r && N !== m && N !== l && N !== f && (R += 1, y.test(E.charAt(R)))) {
            for (; y.test(E.charAt(R + 1)); )
              R += 1;
            E.charCodeAt(R + 1) === u && (R += 1);
          }
          F = ["word", E.slice(M, R + 1), M, R], M = R;
          break;
        }
        default: {
          N === n && E.charCodeAt(M + 1) === g ? (R = E.indexOf("*/", M + 2) + 1, R === 0 && (k || Y ? R = E.length : Z("comment")), F = ["comment", E.slice(M, R + 1), M, R], M = R) : (x.lastIndex = M + 1, x.test(E), x.lastIndex === 0 ? R = E.length - 1 : R = x.lastIndex - 2, F = ["word", E.slice(M, R + 1), M, R], de.push(F), M = R);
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
  }, pr;
}
var dr, si;
function Qr() {
  if (si) return dr;
  si = 1;
  let e = Re();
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
  return dr = t, t.default = t, e.registerAtRule(t), dr;
}
var mr, ii;
function We() {
  if (ii) return mr;
  ii = 1;
  let e = Re(), t, s;
  class n extends e {
    constructor(u) {
      super(u), this.type = "root", this.nodes || (this.nodes = []);
    }
    normalize(u, f, m) {
      let l = super.normalize(u);
      if (f) {
        if (m === "prepend")
          this.nodes.length > 1 ? f.raws.before = this.nodes[1].raws.before : delete f.raws.before;
        else if (this.first !== f)
          for (let d of l)
            d.raws.before = f.raws.before;
      }
      return l;
    }
    removeChild(u, f) {
      let m = this.index(u);
      return !f && m === 0 && this.nodes.length > 1 && (this.nodes[1].raws.before = this.nodes[m].raws.before), super.removeChild(u);
    }
    toResult(u = {}) {
      return new t(new s(), this, u).stringify();
    }
  }
  return n.registerLazyResult = (r) => {
    t = r;
  }, n.registerProcessor = (r) => {
    s = r;
  }, mr = n, n.default = n, e.registerRoot(n), mr;
}
var gr, ni;
function nn() {
  if (ni) return gr;
  ni = 1;
  let e = {
    comma(t) {
      return e.split(t, [","], !0);
    },
    space(t) {
      let s = [" ", `
`, "	"];
      return e.split(t, s);
    },
    split(t, s, n) {
      let r = [], u = "", f = !1, m = 0, l = !1, d = "", i = !1;
      for (let h of t)
        i ? i = !1 : h === "\\" ? i = !0 : l ? h === d && (l = !1) : h === '"' || h === "'" ? (l = !0, d = h) : h === "(" ? m += 1 : h === ")" ? m > 0 && (m -= 1) : m === 0 && s.includes(h) && (f = !0), f ? (u !== "" && r.push(u.trim()), u = "", f = !1) : u += h;
      return (n || u !== "") && r.push(u.trim()), r;
    }
  };
  return gr = e, e.default = e, gr;
}
var yr, oi;
function Zr() {
  if (oi) return yr;
  oi = 1;
  let e = Re(), t = nn();
  class s extends e {
    constructor(r) {
      super(r), this.type = "rule", this.nodes || (this.nodes = []);
    }
    get selectors() {
      return t.comma(this.selector);
    }
    set selectors(r) {
      let u = this.selector ? this.selector.match(/,\s*/) : null, f = u ? u[0] : "," + this.raw("between", "beforeOpen");
      this.selector = r.join(f);
    }
  }
  return yr = s, s.default = s, e.registerRule(s), yr;
}
var wr, ai;
function ia() {
  if (ai) return wr;
  ai = 1;
  let e = gt(), t = sa(), s = wt(), n = Qr(), r = We(), u = Zr();
  const f = {
    empty: !0,
    space: !0
  };
  function m(d) {
    for (let i = d.length - 1; i >= 0; i--) {
      let h = d[i], a = h[3] || h[2];
      if (a) return a;
    }
  }
  class l {
    constructor(i) {
      this.input = i, this.root = new r(), this.current = this.root, this.spaces = "", this.semicolon = !1, this.createTokenizer(), this.root.source = { input: i, start: { column: 1, line: 1, offset: 0 } };
    }
    atrule(i) {
      let h = new n();
      h.name = i[1].slice(1), h.name === "" && this.unnamedAtrule(h, i), this.init(h, i[2]);
      let a, o, p, c = !1, g = !1, v = [], w = [];
      for (; !this.tokenizer.endOfFile(); ) {
        if (i = this.tokenizer.nextToken(), a = i[0], a === "(" || a === "[" ? w.push(a === "(" ? ")" : "]") : a === "{" && w.length > 0 ? w.push("}") : a === w[w.length - 1] && w.pop(), w.length === 0)
          if (a === ";") {
            h.source.end = this.getPosition(i[2]), h.source.end.offset++, this.semicolon = !0;
            break;
          } else if (a === "{") {
            g = !0;
            break;
          } else if (a === "}") {
            if (v.length > 0) {
              for (p = v.length - 1, o = v[p]; o && o[0] === "space"; )
                o = v[--p];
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
      let a = 0, o;
      for (let p = h - 1; p >= 0 && (o = i[p], !(o[0] !== "space" && (a += 1, a === 2))); p--)
        ;
      throw this.input.error(
        "Missed semicolon",
        o[0] === "word" ? o[3] + 1 : o[2]
      );
    }
    colon(i) {
      let h = 0, a, o, p;
      for (let [c, g] of i.entries()) {
        if (a = g, o = a[0], o === "(" && (h += 1), o === ")" && (h -= 1), h === 0 && o === ":")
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
      let h = new s();
      this.init(h, i[2]), h.source.end = this.getPosition(i[3] || i[2]), h.source.end.offset++;
      let a = i[1].slice(2, -2);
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
    decl(i, h) {
      let a = new e();
      this.init(a, i[0][2]);
      let o = i[i.length - 1];
      for (o[0] === ";" && (this.semicolon = !0, i.pop()), a.source.end = this.getPosition(
        o[3] || o[2] || m(i)
      ), a.source.end.offset++; i[0][0] !== "word"; )
        i.length === 1 && this.unknownWord(i), a.raws.before += i.shift()[1];
      for (a.source.start = this.getPosition(i[0][2]), a.prop = ""; i.length; ) {
        let w = i[0][0];
        if (w === ":" || w === "space" || w === "comment")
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
      for (let w = i.length - 1; w >= 0; w--) {
        if (p = i[w], p[1].toLowerCase() === "!important") {
          a.important = !0;
          let S = this.stringFrom(i, w);
          S = this.spacesFromEnd(i) + S, S !== " !important" && (a.raws.important = S);
          break;
        } else if (p[1].toLowerCase() === "important") {
          let S = i.slice(0), x = "";
          for (let b = w; b > 0; b--) {
            let y = S[b][0];
            if (x.trim().indexOf("!") === 0 && y !== "space")
              break;
            x = S.pop()[1] + x;
          }
          x.trim().indexOf("!") === 0 && (a.important = !0, a.raws.important = x, i = S);
        }
        if (p[0] !== "space" && p[0] !== "comment")
          break;
      }
      i.some((w) => w[0] !== "space" && w[0] !== "comment") && (a.raws.between += c.map((w) => w[1]).join(""), c = []), this.raw(a, "value", c.concat(i), h), a.value.includes(":") && !h && this.checkMissedSemicolon(i);
    }
    doubleColon(i) {
      throw this.input.error(
        "Double colon",
        { offset: i[2] },
        { offset: i[2] + i[1].length }
      );
    }
    emptyRule(i) {
      let h = new u();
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
      let h = !1, a = null, o = !1, p = null, c = [], g = i[1].startsWith("--"), v = [], w = i;
      for (; w; ) {
        if (a = w[0], v.push(w), a === "(" || a === "[")
          p || (p = w), c.push(a === "(" ? ")" : "]");
        else if (g && o && a === "{")
          p || (p = w), c.push("}");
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
        else a === c[c.length - 1] && (c.pop(), c.length === 0 && (p = null));
        w = this.tokenizer.nextToken();
      }
      if (this.tokenizer.endOfFile() && (h = !0), c.length > 0 && this.unclosedBracket(p), h && o) {
        if (!g)
          for (; v.length && (w = v[v.length - 1][0], !(w !== "space" && w !== "comment")); )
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
    raw(i, h, a, o) {
      let p, c, g = a.length, v = "", w = !0, S, x;
      for (let b = 0; b < g; b += 1)
        p = a[b], c = p[0], c === "space" && b === g - 1 && !o ? w = !1 : c === "comment" ? (x = a[b - 1] ? a[b - 1][0] : "empty", S = a[b + 1] ? a[b + 1][0] : "empty", !f[x] && !f[S] ? v.slice(-1) === "," ? w = !1 : v += p[1] : w = !1) : v += p[1];
      if (!w) {
        let b = a.reduce((y, C) => y + C[1], "");
        i.raws[h] = { raw: b, value: v };
      }
      i[h] = v;
    }
    rule(i) {
      i.pop();
      let h = new u();
      this.init(h, i[0][2]), h.raws.between = this.spacesAndCommentsFromEnd(i), this.raw(h, "selector", i), this.current = h;
    }
    spacesAndCommentsFromEnd(i) {
      let h, a = "";
      for (; i.length && (h = i[i.length - 1][0], !(h !== "space" && h !== "comment")); )
        a = i.pop()[1] + a;
      return a;
    }
    // Errors
    spacesAndCommentsFromStart(i) {
      let h, a = "";
      for (; i.length && (h = i[0][0], !(h !== "space" && h !== "comment")); )
        a += i.shift()[1];
      return a;
    }
    spacesFromEnd(i) {
      let h, a = "";
      for (; i.length && (h = i[i.length - 1][0], h === "space"); )
        a = i.pop()[1] + a;
      return a;
    }
    stringFrom(i, h) {
      let a = "";
      for (let o = h; o < i.length; o++)
        a += i[o][1];
      return i.splice(h, i.length - h), a;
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
  return wr = l, wr;
}
var br, li;
function es() {
  if (li) return br;
  li = 1;
  let e = Re(), t = ia(), s = yt();
  function n(r, u) {
    let f = new s(r, u), m = new t(f);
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
  return br = n, n.default = n, e.registerParse(n), br;
}
var Sr, ui;
function on() {
  if (ui) return Sr;
  ui = 1;
  let { isClean: e, my: t } = Yr(), s = tn(), n = dt(), r = Re(), u = Kr(), f = rn(), m = Xr(), l = es(), d = We();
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
  }, a = {
    Once: !0,
    postcssPlugin: !0,
    prepare: !0
  }, o = 0;
  function p(x) {
    return typeof x == "object" && typeof x.then == "function";
  }
  function c(x) {
    let b = !1, y = i[x.type];
    return x.type === "decl" ? b = x.prop.toLowerCase() : x.type === "atrule" && (b = x.name.toLowerCase()), b && x.append ? [
      y,
      y + "-" + b,
      o,
      y + "Exit",
      y + "Exit-" + b
    ] : b ? [y, y + "-" + b, y + "Exit", y + "Exit-" + b] : x.append ? [y, o, y + "Exit"] : [y, y + "Exit"];
  }
  function g(x) {
    let b;
    return x.type === "document" ? b = ["Document", o, "DocumentExit"] : x.type === "root" ? b = ["Root", o, "RootExit"] : b = c(x), {
      eventIndex: 0,
      events: b,
      iterator: 0,
      node: x,
      visitorIndex: 0,
      visitors: []
    };
  }
  function v(x) {
    return x[e] = !1, x.nodes && x.nodes.forEach((b) => v(b)), x;
  }
  let w = {};
  class S {
    constructor(b, y, C) {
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
      this.result = new m(b, O, C), this.helpers = { ...w, postcss: w, result: this.result }, this.plugins = this.processor.plugins.map((I) => typeof I == "object" && I.prepare ? { ...I, ...I.prepare(this.result) } : I);
    }
    async() {
      return this.error ? Promise.reject(this.error) : this.processed ? Promise.resolve(this.result) : (this.processing || (this.processing = this.runAsync()), this.processing);
    }
    catch(b) {
      return this.async().catch(b);
    }
    finally(b) {
      return this.async().then(b, b);
    }
    getAsyncError() {
      throw new Error("Use process(css).then(cb) to work with async plugins");
    }
    handleError(b, y) {
      let C = this.result.lastPlugin;
      try {
        if (y && y.addToError(b), this.error = b, b.name === "CssSyntaxError" && !b.plugin)
          b.plugin = C.postcssPlugin, b.setMessage();
        else if (C.postcssVersion && process.env.NODE_ENV !== "production") {
          let O = C.postcssPlugin, I = C.postcssVersion, E = this.result.processor.version, k = I.split("."), N = E.split(".");
          (k[0] !== N[0] || parseInt(k[1]) > parseInt(N[1])) && console.error(
            "Unknown error from PostCSS plugin. Your current PostCSS version is " + E + ", but " + O + " uses " + I + ". Perhaps this is the source of the error below."
          );
        }
      } catch (O) {
        console && console.error && console.error(O);
      }
      return b;
    }
    prepareVisitors() {
      this.listeners = {};
      let b = (y, C, O) => {
        this.listeners[C] || (this.listeners[C] = []), this.listeners[C].push([y, O]);
      };
      for (let y of this.plugins)
        if (typeof y == "object")
          for (let C in y) {
            if (!h[C] && /^[A-Z]/.test(C))
              throw new Error(
                `Unknown event ${C} in ${y.postcssPlugin}. Try to update PostCSS (${this.processor.version} now).`
              );
            if (!a[C])
              if (typeof y[C] == "object")
                for (let O in y[C])
                  O === "*" ? b(y, C, y[C][O]) : b(
                    y,
                    C + "-" + O.toLowerCase(),
                    y[C][O]
                  );
              else typeof y[C] == "function" && b(y, C, y[C]);
          }
      this.hasListener = Object.keys(this.listeners).length > 0;
    }
    async runAsync() {
      this.plugin = 0;
      for (let b = 0; b < this.plugins.length; b++) {
        let y = this.plugins[b], C = this.runOnRoot(y);
        if (p(C))
          try {
            await C;
          } catch (O) {
            throw this.handleError(O);
          }
      }
      if (this.prepareVisitors(), this.hasListener) {
        let b = this.result.root;
        for (; !b[e]; ) {
          b[e] = !0;
          let y = [g(b)];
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
              if (b.type === "document") {
                let O = b.nodes.map(
                  (I) => C(I, this.helpers)
                );
                await Promise.all(O);
              } else
                await C(b, this.helpers);
            } catch (O) {
              throw this.handleError(O);
            }
          }
      }
      return this.processed = !0, this.stringify();
    }
    runOnRoot(b) {
      this.result.lastPlugin = b;
      try {
        if (typeof b == "object" && b.Once) {
          if (this.result.root.type === "document") {
            let y = this.result.root.nodes.map(
              (C) => b.Once(C, this.helpers)
            );
            return p(y[0]) ? Promise.all(y) : y;
          }
          return b.Once(this.result.root, this.helpers);
        } else if (typeof b == "function")
          return b(this.result.root, this.result);
      } catch (y) {
        throw this.handleError(y);
      }
    }
    stringify() {
      if (this.error) throw this.error;
      if (this.stringified) return this.result;
      this.stringified = !0, this.sync();
      let b = this.result.opts, y = n;
      b.syntax && (y = b.syntax.stringify), b.stringifier && (y = b.stringifier), y.stringify && (y = y.stringify);
      let O = new s(y, this.result.root, this.result.opts).generate();
      return this.result.css = O[0], this.result.map = O[1], this.result;
    }
    sync() {
      if (this.error) throw this.error;
      if (this.processed) return this.result;
      if (this.processed = !0, this.processing)
        throw this.getAsyncError();
      for (let b of this.plugins) {
        let y = this.runOnRoot(b);
        if (p(y))
          throw this.getAsyncError();
      }
      if (this.prepareVisitors(), this.hasListener) {
        let b = this.result.root;
        for (; !b[e]; )
          b[e] = !0, this.walkSync(b);
        if (this.listeners.OnceExit)
          if (b.type === "document")
            for (let y of b.nodes)
              this.visitSync(this.listeners.OnceExit, y);
          else
            this.visitSync(this.listeners.OnceExit, b);
      }
      return this.result;
    }
    then(b, y) {
      return process.env.NODE_ENV !== "production" && ("from" in this.opts || f(
        "Without `from` option PostCSS could generate wrong source map and will not find Browserslist config. Set it to CSS file path or to `undefined` to prevent this warning."
      )), this.async().then(b, y);
    }
    toString() {
      return this.css;
    }
    visitSync(b, y) {
      for (let [C, O] of b) {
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
    visitTick(b) {
      let y = b[b.length - 1], { node: C, visitors: O } = y;
      if (C.type !== "root" && C.type !== "document" && !C.parent) {
        b.pop();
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
            k[e] = !0, b.push(g(k));
            return;
          }
        y.iterator = 0, delete C.indexes[E];
      }
      let I = y.events;
      for (; y.eventIndex < I.length; ) {
        let E = I[y.eventIndex];
        if (y.eventIndex += 1, E === o) {
          C.nodes && C.nodes.length && (C[e] = !0, y.iterator = C.getIterator());
          return;
        } else if (this.listeners[E]) {
          y.visitors = this.listeners[E];
          return;
        }
      }
      b.pop();
    }
    walkSync(b) {
      b[e] = !0;
      let y = c(b);
      for (let C of y)
        if (C === o)
          b.nodes && b.each((O) => {
            O[e] || this.walkSync(O);
          });
        else {
          let O = this.listeners[C];
          if (O && this.visitSync(O, b.toProxy()))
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
    w = x;
  }, Sr = S, S.default = S, d.registerLazyResult(S), u.registerLazyResult(S), Sr;
}
var vr, ci;
function na() {
  if (ci) return vr;
  ci = 1;
  let e = tn(), t = dt(), s = rn(), n = es();
  const r = Xr();
  class u {
    constructor(m, l, d) {
      l = l.toString(), this.stringified = !1, this._processor = m, this._css = l, this._opts = d, this._map = void 0;
      let i, h = t;
      this.result = new r(this._processor, i, this._opts), this.result.css = l;
      let a = this;
      Object.defineProperty(this.result, "root", {
        get() {
          return a.root;
        }
      });
      let o = new e(h, i, this._opts, l);
      if (o.isMap()) {
        let [p, c] = o.generate();
        p && (this.result.css = p), c && (this.result.map = c);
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
      let m, l = n;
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
  return vr = u, u.default = u, vr;
}
var Cr, fi;
function oa() {
  if (fi) return Cr;
  fi = 1;
  let e = na(), t = on(), s = Kr(), n = We();
  class r {
    constructor(f = []) {
      this.version = "8.4.38", this.plugins = this.normalize(f);
    }
    normalize(f) {
      let m = [];
      for (let l of f)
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
    process(f, m = {}) {
      return !this.plugins.length && !m.parser && !m.stringifier && !m.syntax ? new e(this, f, m) : new t(this, f, m);
    }
    use(f) {
      return this.plugins = this.plugins.concat(this.normalize([f])), this;
    }
  }
  return Cr = r, r.default = r, n.registerProcessor(r), s.registerProcessor(r), Cr;
}
var xr, hi;
function aa() {
  if (hi) return xr;
  hi = 1;
  let e = gt(), t = en(), s = wt(), n = Qr(), r = yt(), u = We(), f = Zr();
  function m(l, d) {
    if (Array.isArray(l)) return l.map((a) => m(a));
    let { inputs: i, ...h } = l;
    if (i) {
      d = [];
      for (let a of i) {
        let o = { ...a, __proto__: r.prototype };
        o.map && (o.map = {
          ...o.map,
          __proto__: t.prototype
        }), d.push(o);
      }
    }
    if (h.nodes && (h.nodes = l.nodes.map((a) => m(a, d))), h.source) {
      let { inputId: a, ...o } = h.source;
      h.source = o, a != null && (h.source.input = d[a]);
    }
    if (h.type === "root")
      return new u(h);
    if (h.type === "decl")
      return new e(h);
    if (h.type === "rule")
      return new f(h);
    if (h.type === "comment")
      return new s(h);
    if (h.type === "atrule")
      return new n(h);
    throw new Error("Unknown node type: " + l.type);
  }
  return xr = m, m.default = m, xr;
}
var Rr, pi;
function la() {
  if (pi) return Rr;
  pi = 1;
  let e = Jr(), t = gt(), s = on(), n = Re(), r = oa(), u = dt(), f = aa(), m = Kr(), l = sn(), d = wt(), i = Qr(), h = Xr(), a = yt(), o = es(), p = nn(), c = Zr(), g = We(), v = mt();
  function w(...S) {
    return S.length === 1 && Array.isArray(S[0]) && (S = S[0]), new r(S);
  }
  return w.plugin = function(x, b) {
    let y = !1;
    function C(...I) {
      console && console.warn && !y && (y = !0, console.warn(
        x + `: postcss.plugin was deprecated. Migration guide:
https://evilmartians.com/chronicles/postcss-8-plugin-migration`
      ), process.env.LANG && process.env.LANG.startsWith("cn") && console.warn(
        x + `: 里面 postcss.plugin 被弃用. 迁移指南:
https://www.w3ctech.com/topic/2226`
      ));
      let E = b(...I);
      return E.postcssPlugin = x, E.postcssVersion = new r().version, E;
    }
    let O;
    return Object.defineProperty(C, "postcss", {
      get() {
        return O || (O = C()), O;
      }
    }), C.process = function(I, E, k) {
      return w([C(k)]).process(I, E);
    }, C;
  }, w.stringify = u, w.parse = o, w.fromJSON = f, w.list = p, w.comment = (S) => new d(S), w.atRule = (S) => new i(S), w.decl = (S) => new t(S), w.rule = (S) => new c(S), w.root = (S) => new g(S), w.document = (S) => new m(S), w.CssSyntaxError = e, w.Declaration = t, w.Container = n, w.Processor = r, w.Document = m, w.Comment = d, w.Warning = l, w.AtRule = i, w.Result = h, w.Input = a, w.Rule = c, w.Root = g, w.Node = v, s.registerPostcss(w), Rr = w, w.default = w, Rr;
}
var ua = la();
const j = /* @__PURE__ */ Xo(ua);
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
class ts {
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
    if (t instanceof ts) {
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
const di = {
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
}, mi = {
  Node: ["contains", "getRootNode"],
  ShadowRoot: ["getSelection"],
  Element: [],
  MutationObserver: ["constructor"]
}, Ke = {}, an = {}, ca = () => !!globalThis.Zone;
function rs(e) {
  if (Ke[e])
    return Ke[e];
  const t = globalThis[e], s = t.prototype, n = e in di ? di[e] : void 0, r = !!(n && // @ts-expect-error 2345
  n.every(
    (m) => {
      var l, d;
      return !!((d = (l = Object.getOwnPropertyDescriptor(s, m)) == null ? void 0 : l.get) != null && d.toString().includes("[native code]"));
    }
  )), u = e in mi ? mi[e] : void 0, f = !!(u && u.every(
    // @ts-expect-error 2345
    (m) => {
      var l;
      return typeof s[m] == "function" && ((l = s[m]) == null ? void 0 : l.toString().includes("[native code]"));
    }
  ));
  if (r && f && !ca())
    return Ke[e] = t.prototype, t.prototype;
  try {
    const m = document.createElement("iframe");
    m.style.display = "none", document.body.appendChild(m);
    const l = m.contentWindow;
    if (!l) return t.prototype;
    const d = l[e].prototype;
    if (!d)
      return m.remove(), s;
    const i = navigator.userAgent;
    return i.includes("Safari") && !i.includes("Chrome") ? (m.classList.add("rr-block"), m.setAttribute("__rrwebUntaintedMutationObserver", ""), an[e] = () => m.remove()) : m.remove(), Ke[e] = d;
  } catch {
    return s;
  }
}
const Or = {};
function oe(e, t, s) {
  var n, r;
  const u = (n = Or[e]) == null ? void 0 : n[s];
  if (u) return u.call(t);
  const f = rs(e), m = (r = Object.getOwnPropertyDescriptor(
    f,
    s
  )) == null ? void 0 : r.get;
  return m ? ((Or[e] || (Or[e] = {}))[s] = m, m.call(t)) : t[s];
}
const Er = {};
function ln(e, t, s) {
  const n = `${e}.${String(s)}`;
  if (Er[n])
    return Er[n].bind(
      t
    );
  const u = rs(e)[s];
  return typeof u != "function" ? t[s] : (Er[n] = u, u.bind(t));
}
function fa(e) {
  return oe("Node", e, "ownerDocument");
}
function ha(e) {
  return oe("Node", e, "childNodes");
}
function pa(e) {
  return oe("Node", e, "parentNode");
}
function da(e) {
  return oe("Node", e, "parentElement");
}
function ma(e) {
  return oe("Node", e, "textContent");
}
function ga(e) {
  return oe("Node", e, "firstChild");
}
function ya(e) {
  return oe("Node", e, "lastChild");
}
function wa(e) {
  return oe("Node", e, "nextSibling");
}
function ba(e) {
  return oe("Node", e, "previousSibling");
}
function Sa(e, t) {
  return ln("Node", e, "contains")(t);
}
function va(e) {
  return ln("Node", e, "getRootNode")();
}
function Ca(e) {
  return !e || !("host" in e) ? null : oe("ShadowRoot", e, "host");
}
function xa(e) {
  return e.styleSheets;
}
function Ra(e) {
  return !e || !("shadowRoot" in e) ? null : oe("Element", e, "shadowRoot");
}
function Oa(e, t) {
  return oe("Element", e, "querySelector")(t);
}
function Ea(e, t) {
  return oe("Element", e, "querySelectorAll")(t);
}
function un() {
  return [
    rs("MutationObserver").constructor,
    an.MutationObserver ?? (() => {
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
    const n = e[t], r = s(n);
    return typeof r == "function" && (r.prototype = r.prototype || {}, Object.defineProperties(r, {
      __rrweb_original__: {
        enumerable: !1,
        value: n
      }
    })), e[t] = r, () => {
      e[t] = n;
    };
  } catch {
    return () => {
    };
  }
}
const L = {
  ownerDocument: fa,
  childNodes: ha,
  parentNode: pa,
  parentElement: da,
  textContent: ma,
  firstChild: ga,
  lastChild: ya,
  nextSibling: wa,
  previousSibling: ba,
  contains: Sa,
  getRootNode: va,
  host: Ca,
  styleSheets: xa,
  shadowRoot: Ra,
  querySelector: Oa,
  querySelectorAll: Ea,
  nowTimestamp: Ue,
  mutationObserverCtor: un,
  patch: Oe
};
function ee(e, t, s = document) {
  const n = { capture: !0, passive: !0 };
  return s.addEventListener(e, t, n), () => s.removeEventListener(e, t, n);
}
const Me = `Please stop import mirror directly. Instead of that,\r
now you can use replayer.getMirror() to access the mirror instance of a replayer,\r
or you can use record.mirror to access the mirror instance during recording.`;
let gi = {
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
typeof window < "u" && window.Proxy && window.Reflect && (gi = new Proxy(gi, {
  get(e, t, s) {
    return t === "map" && console.error(Me), Reflect.get(e, t, s);
  }
}));
function $e(e, t, s = {}) {
  let n = null, r = 0;
  return function(...u) {
    const f = Date.now();
    !r && s.leading === !1 && (r = f);
    const m = t - (f - r), l = this;
    m <= 0 || m > t ? (n && (clearTimeout(n), n = null), r = f, e.apply(l, u)) : !n && s.trailing !== !1 && (n = setTimeout(() => {
      r = s.leading === !1 ? 0 : Date.now(), n = null, e.apply(l, u);
    }, m));
  };
}
function bt(e, t, s, n, r = window) {
  const u = r.Object.getOwnPropertyDescriptor(e, t);
  return r.Object.defineProperty(
    e,
    t,
    n ? s : {
      set(f) {
        setTimeout(() => {
          s.set.call(this, f);
        }, 0), u && u.set && u.set.call(this, f);
      }
    }
  ), () => bt(e, t, u || {}, !0);
}
function cn(e) {
  var t, s, n, r;
  const u = e.document;
  return {
    left: u.scrollingElement ? u.scrollingElement.scrollLeft : e.pageXOffset !== void 0 ? e.pageXOffset : u.documentElement.scrollLeft || u?.body && ((t = L.parentElement(u.body)) == null ? void 0 : t.scrollLeft) || ((s = u?.body) == null ? void 0 : s.scrollLeft) || 0,
    top: u.scrollingElement ? u.scrollingElement.scrollTop : e.pageYOffset !== void 0 ? e.pageYOffset : u?.documentElement.scrollTop || u?.body && ((n = L.parentElement(u.body)) == null ? void 0 : n.scrollTop) || ((r = u?.body) == null ? void 0 : r.scrollTop) || 0
  };
}
function fn() {
  return window.innerHeight || document.documentElement && document.documentElement.clientHeight || document.body && document.body.clientHeight;
}
function hn() {
  return window.innerWidth || document.documentElement && document.documentElement.clientWidth || document.body && document.body.clientWidth;
}
function pn(e) {
  return e ? e.nodeType === e.ELEMENT_NODE ? e : L.parentElement(e) : null;
}
function te(e, t, s, n) {
  if (!e)
    return !1;
  const r = pn(e);
  if (!r)
    return !1;
  try {
    if (typeof t == "string") {
      if (r.classList.contains(t) || n && r.closest("." + t) !== null) return !0;
    } else if (ot(r, t, n)) return !0;
  } catch {
  }
  return !!(s && (r.matches(s) || n && r.closest(s) !== null));
}
function Ma(e, t) {
  return t.getId(e) !== -1;
}
function Mr(e, t, s) {
  return e.tagName === "TITLE" && s.headTitleMutations ? !0 : t.getId(e) === nt;
}
function dn(e, t) {
  if (_e(e))
    return !1;
  const s = t.getId(e);
  if (!t.has(s))
    return !0;
  const n = L.parentNode(e);
  return n && n.nodeType === e.DOCUMENT_NODE ? !1 : n ? dn(n, t) : !0;
}
function Lr(e) {
  return !!e.changedTouches;
}
function Ia(e = window) {
  "NodeList" in e && !e.NodeList.prototype.forEach && (e.NodeList.prototype.forEach = Array.prototype.forEach), "DOMTokenList" in e && !e.DOMTokenList.prototype.forEach && (e.DOMTokenList.prototype.forEach = Array.prototype.forEach);
}
function mn(e, t) {
  return !!(e.nodeName === "IFRAME" && t.getMeta(e));
}
function gn(e, t) {
  return !!(e.nodeName === "LINK" && e.nodeType === e.ELEMENT_NODE && e.getAttribute && e.getAttribute("rel") === "stylesheet" && t.getMeta(e));
}
function _r(e) {
  return e ? e instanceof ts && "shadowRoot" in e ? !!e.shadowRoot : !!L.shadowRoot(e) : !1;
}
class Aa {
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
    let n;
    return s === void 0 ? n = this.id++ : n = s, this.styleIDMap.set(t, n), this.idStyleMap.set(n, t), n;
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
function yn(e) {
  var t;
  let s = null;
  return "getRootNode" in e && ((t = L.getRootNode(e)) == null ? void 0 : t.nodeType) === Node.DOCUMENT_FRAGMENT_NODE && L.host(L.getRootNode(e)) && (s = L.host(L.getRootNode(e))), s;
}
function Na(e) {
  let t = e, s;
  for (; s = yn(t); )
    t = s;
  return t;
}
function ka(e) {
  const t = L.ownerDocument(e);
  if (!t) return !1;
  const s = Na(e);
  return L.contains(t, s);
}
function wn(e) {
  const t = L.ownerDocument(e);
  return t ? L.contains(t, e) || ka(e) : !1;
}
var D = /* @__PURE__ */ ((e) => (e[e.DomContentLoaded = 0] = "DomContentLoaded", e[e.Load = 1] = "Load", e[e.FullSnapshot = 2] = "FullSnapshot", e[e.IncrementalSnapshot = 3] = "IncrementalSnapshot", e[e.Meta = 4] = "Meta", e[e.Custom = 5] = "Custom", e[e.Plugin = 6] = "Plugin", e[e.Asset = 7] = "Asset", e))(D || {}), _ = /* @__PURE__ */ ((e) => (e[e.Mutation = 0] = "Mutation", e[e.MouseMove = 1] = "MouseMove", e[e.MouseInteraction = 2] = "MouseInteraction", e[e.Scroll = 3] = "Scroll", e[e.ViewportResize = 4] = "ViewportResize", e[e.Input = 5] = "Input", e[e.TouchMove = 6] = "TouchMove", e[e.MediaInteraction = 7] = "MediaInteraction", e[e.StyleSheetRule = 8] = "StyleSheetRule", e[e.CanvasMutation = 9] = "CanvasMutation", e[e.Font = 10] = "Font", e[e.Log = 11] = "Log", e[e.Drag = 12] = "Drag", e[e.StyleDeclaration = 13] = "StyleDeclaration", e[e.Selection = 14] = "Selection", e[e.AdoptedStyleSheet = 15] = "AdoptedStyleSheet", e[e.CustomElement = 16] = "CustomElement", e))(_ || {}), re = /* @__PURE__ */ ((e) => (e[e.MouseUp = 0] = "MouseUp", e[e.MouseDown = 1] = "MouseDown", e[e.Click = 2] = "Click", e[e.ContextMenu = 3] = "ContextMenu", e[e.DblClick = 4] = "DblClick", e[e.Focus = 5] = "Focus", e[e.Blur = 6] = "Blur", e[e.TouchStart = 7] = "TouchStart", e[e.TouchMove_Departed = 8] = "TouchMove_Departed", e[e.TouchEnd = 9] = "TouchEnd", e[e.TouchCancel = 10] = "TouchCancel", e))(re || {}), ge = /* @__PURE__ */ ((e) => (e[e.Mouse = 0] = "Mouse", e[e.Pen = 1] = "Pen", e[e.Touch = 2] = "Touch", e))(ge || {}), Pe = /* @__PURE__ */ ((e) => (e[e["2D"] = 0] = "2D", e[e.WebGL = 1] = "WebGL", e[e.WebGL2 = 2] = "WebGL2", e))(Pe || {}), Ie = /* @__PURE__ */ ((e) => (e[e.Play = 0] = "Play", e[e.Pause = 1] = "Pause", e[e.Seeked = 2] = "Seeked", e[e.VolumeChange = 3] = "VolumeChange", e[e.RateChange = 4] = "RateChange", e))(Ie || {}), bn = /* @__PURE__ */ ((e) => (e[e.Document = 0] = "Document", e[e.DocumentType = 1] = "DocumentType", e[e.Element = 2] = "Element", e[e.Text = 3] = "Text", e[e.CDATA = 4] = "CDATA", e[e.Comment = 5] = "Comment", e))(bn || {});
const yi = (e, t) => `${e}@${t}`;
class Pa {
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
        const o = L.parentNode(a);
        this.removesSubTreeCache.has(o) && !this.movedSet.has(o) || this.addedSet.add(a);
      }
      let n = null, r = null, u = -1, f = null, m = !1;
      const l = /* @__PURE__ */ new Set(), d = this.addedSet.values();
      let i = d.next();
      for (; this.addedSet.size; ) {
        if (n !== null && this.addedSet.has(L.previousSibling(n)))
          f = n, n = L.previousSibling(n);
        else {
          for (this.addedSet.has(i.value) || (i = d.next()), n = i.value; ; ) {
            if (r = L.parentNode(n), this.addedSet.has(r)) {
              n = r;
              continue;
            }
            break;
          }
          if (l.has(r))
            r = null;
          else if (r) {
            if (wn(r) ? (m = wi(this.droppedSet, r) || this.removesSubTreeCache.has(r), m && wi(this.movedSet, n) && (m = !1)) : m = !0, this.addedSet.has(L.lastChild(r)))
              n = L.lastChild(r), f = null;
            else
              for (; ; ) {
                if (f = L.nextSibling(n), this.addedSet.has(f)) {
                  n = f;
                  continue;
                }
                break;
              }
            if (u = _e(r) ? this.mirror.getId(yn(n)) : this.mirror.getId(r), u === -1 && r.nodeType === Node.DOCUMENT_FRAGMENT_NODE) {
              const c = L.host(r);
              u = this.mirror.getId(c);
            }
          }
        }
        if (this.addedSet.delete(n), !r || u === -1) {
          l.add(n);
          continue;
        } else if (m) {
          this.droppedSet.add(n);
          continue;
        }
        let a = !1;
        if (n.nodeType === Node.TEXT_NODE) {
          const c = r.tagName;
          if (c === "TEXTAREA")
            continue;
          c === "STYLE" && s.has(u) && (a = !0);
        }
        let o = f ? this.mirror.getId(f) : null;
        for (; o === nt; )
          f = f && L.nextSibling(f), o = f && this.mirror.getId(f);
        if (o === -1) {
          console.warn(
            "Couldn't record new node. Couldn't find mirror id for nextSibling:",
            f
          ), n = null;
          continue;
        }
        const p = Ne(n, {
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
            mn(c, this.mirror) && this.iframeManager.addIframe(c), gn(c, this.mirror) && this.stylesheetManager.trackLinkElement(
              c
            ), _r(n) && this.shadowDomManager.addShadowRoot(
              L.shadowRoot(n),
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
          nextId: o,
          node: p
        }), s.add(p.id));
      }
      const h = {
        texts: this.texts.map((a) => {
          const o = a.node, p = L.parentNode(o);
          return p && p.tagName === "TEXTAREA" && this.genTextAreaValueMutation(p), {
            id: this.mirror.getId(o),
            value: a.value
          };
        }).filter((a) => !s.has(a.id)).filter((a) => this.mirror.has(a.id)),
        attributes: this.attributes.map((a) => {
          const { attributes: o } = a;
          if (typeof o.style == "string") {
            const p = JSON.stringify(a.styleDiff), c = JSON.stringify(a._unchangedStyles);
            p.length < o.style.length && (p + c).split("var(").length === o.style.split("var(").length && (o.style = a.styleDiff);
          }
          return {
            id: this.mirror.getId(a.node),
            attributes: o
          };
        }).filter((a) => !s.has(a.id)).filter((a) => this.mirror.has(a.id)),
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
      const n = Array.from(
        L.childNodes(t),
        (r) => L.textContent(r) || ""
      ).join("");
      s.attributes.value = rt({
        element: t,
        maskInputOptions: this.maskInputOptions,
        tagName: t.tagName,
        type: st(t),
        value: n,
        maskInputFn: this.maskInputFn
      });
    }), A(this, "processMutation", (t) => {
      if (!Mr(t.target, this.mirror, this.slimDOMOptions))
        switch (t.type) {
          case "characterData": {
            const s = L.textContent(t.target);
            !te(t.target, this.blockClass, this.blockSelector, !1) && s !== t.oldValue && this.texts.push({
              value: ji(
                t.target,
                this.maskTextClass,
                this.maskTextSelector,
                !0
                // checkAncestors
              ) && s ? this.maskTextFn ? this.maskTextFn(s, pn(t.target)) : s.replace(/[\S]/g, "*") : s,
              node: t.target
            });
            break;
          }
          case "attributes": {
            const s = t.target, n = Se(s.tagName);
            let r = t.attributeName, u = t.target.getAttribute(r);
            if (r === "value") {
              const m = st(s);
              u = rt({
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
            let f = this.attributeMap.get(t.target);
            if (n === "iframe" && r === "src" && !this.keepIframeSrcFn(u))
              if (!s.contentDocument)
                r = "rr_src";
              else
                return;
            if (f || (f = {
              node: t.target,
              attributes: {},
              styleDiff: {},
              _unchangedStyles: {}
            }, this.attributes.push(f), this.attributeMap.set(t.target, f)), r === "type" && n === "input" && (t.oldValue || "").toLowerCase() === "password" && s.setAttribute("data-rr-is-password", "true"), !qi(n, r))
              if (f.attributes[r] = Wi(
                this.doc,
                n,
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
                  d !== m.style.getPropertyValue(l) || i !== m.style.getPropertyPriority(l) ? i === "" ? f.styleDiff[l] = d : f.styleDiff[l] = [d, i] : f._unchangedStyles[l] = [d, i];
                }
                for (const l of Array.from(m.style))
                  s.style.getPropertyValue(l) === "" && (f.styleDiff[l] = !1);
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
              const n = this.mirror.getId(s), r = _e(t.target) ? this.mirror.getId(L.host(t.target)) : this.mirror.getId(t.target);
              te(t.target, this.blockClass, this.blockSelector, !1) || Mr(s, this.mirror, this.slimDOMOptions) || !Ma(s, this.mirror) || (this.addedSet.has(s) ? (Tr(this.addedSet, s), this.droppedSet.add(s)) : this.addedSet.has(t.target) && n === -1 || dn(t.target, this.mirror) || (this.movedSet.has(s) && this.movedMap[yi(n, r)] ? Tr(this.movedSet, s) : (this.removes.push({
                parentId: r,
                id: n,
                isShadow: _e(t.target) && Te(t.target) ? !0 : void 0
              }), La(s, this.removesSubTreeCache))), this.mapRemoves.push(s));
            });
            break;
          }
        }
    }), A(this, "genAdds", (t, s) => {
      if (!this.processedNodeManager.inOtherBuffer(t, this) && !(this.addedSet.has(t) || this.movedSet.has(t))) {
        if (this.mirror.hasNode(t)) {
          if (Mr(t, this.mirror, this.slimDOMOptions))
            return;
          this.movedSet.add(t);
          let n = null;
          s && this.mirror.hasNode(s) && (n = this.mirror.getId(s)), n && n !== -1 && (this.movedMap[yi(this.mirror.getId(t), n)] = !0);
        } else
          this.addedSet.add(t), this.droppedSet.delete(t);
        te(t, this.blockClass, this.blockSelector, !1) || (L.childNodes(t).forEach((n) => this.genAdds(n)), _r(t) && L.childNodes(L.shadowRoot(t)).forEach((n) => {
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
function Tr(e, t) {
  e.delete(t), L.childNodes(t).forEach((s) => Tr(e, s));
}
function La(e, t) {
  const s = [e];
  for (; s.length; ) {
    const n = s.pop();
    t.has(n) || (t.add(n), L.childNodes(n).forEach((r) => s.push(r)));
  }
}
function wi(e, t) {
  return e.size === 0 ? !1 : Sn(e, t);
}
function Sn(e, t) {
  if (e.has(t))
    return !0;
  const s = L.parentNode(t);
  return s ? Sn(e, s) : !1;
}
let De;
function _a(e) {
  De = e;
}
function Ta() {
  De = void 0;
}
const T = (e) => De ? (...s) => {
  try {
    return e(...s);
  } catch (n) {
    if (De && De(n) === !0)
      return;
    throw n;
  }
} : e, Ce = [];
function qe(e) {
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
function vn(e, t) {
  const s = new Pa();
  Ce.push(s), s.init(e);
  const [n, r] = un(), u = new n(
    T(s.processMutations.bind(s))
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
function Da({
  mousemoveCb: e,
  sampling: t,
  doc: s,
  mirror: n
}) {
  if (t.mousemove === !1)
    return () => {
    };
  const r = typeof t.mousemove == "number" ? t.mousemove : 50, u = typeof t.mousemoveCallback == "number" ? t.mousemoveCallback : 500;
  let f = [], m;
  const l = $e(
    T(
      (h) => {
        const a = Date.now() - m;
        e(
          f.map((o) => (o.timeOffset -= a, o)),
          h
        ), f = [], m = null;
      }
    ),
    u
  ), d = T(
    $e(
      T((h) => {
        const a = qe(h), { clientX: o, clientY: p } = Lr(h) ? h.changedTouches[0] : h;
        m || (m = Ue()), f.push({
          x: o,
          y: p,
          id: n.getId(a),
          timeOffset: Ue() - m
        }), l(
          typeof DragEvent < "u" && h instanceof DragEvent ? _.Drag : h instanceof MouseEvent ? _.MouseMove : _.TouchMove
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
  return T(() => {
    i.forEach((h) => h());
  });
}
function Ua({
  mouseInteractionCb: e,
  doc: t,
  mirror: s,
  blockClass: n,
  blockSelector: r,
  sampling: u
}) {
  if (u.mouseInteraction === !1)
    return () => {
    };
  const f = u.mouseInteraction === !0 || u.mouseInteraction === void 0 ? {} : u.mouseInteraction, m = [];
  let l = null;
  const d = (i) => (h) => {
    const a = qe(h);
    if (te(a, n, r, !0))
      return;
    let o = null, p = i;
    if ("pointerType" in h) {
      switch (h.pointerType) {
        case "mouse":
          o = ge.Mouse;
          break;
        case "touch":
          o = ge.Touch;
          break;
        case "pen":
          o = ge.Pen;
          break;
      }
      o === ge.Touch ? re[i] === re.MouseDown ? p = "TouchStart" : re[i] === re.MouseUp && (p = "TouchEnd") : ge.Pen;
    } else Lr(h) && (o = ge.Touch);
    o !== null ? (l = o, (p.startsWith("Touch") && o === ge.Touch || p.startsWith("Mouse") && o === ge.Mouse) && (o = null)) : re[i] === re.Click && (o = l, l = null);
    const c = Lr(h) ? h.changedTouches[0] : h;
    if (!c)
      return;
    const g = s.getId(a), { clientX: v, clientY: w } = c;
    T(e)({
      type: re[p],
      id: g,
      x: v,
      y: w,
      ...o !== null && { pointerType: o }
    });
  };
  return Object.keys(re).filter(
    (i) => Number.isNaN(Number(i)) && !i.endsWith("_Departed") && f[i] !== !1
  ).forEach((i) => {
    let h = Se(i);
    const a = d(i);
    if (window.PointerEvent)
      switch (re[i]) {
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
  }), T(() => {
    m.forEach((i) => i());
  });
}
function Cn({
  scrollCb: e,
  doc: t,
  mirror: s,
  blockClass: n,
  blockSelector: r,
  sampling: u
}) {
  const f = T(
    $e(
      T((m) => {
        const l = qe(m);
        if (!l || te(l, n, r, !0))
          return;
        const d = s.getId(l);
        if (l === t && t.defaultView) {
          const i = cn(t.defaultView);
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
  return ee("scroll", f, t);
}
function $a({ viewportResizeCb: e }, { win: t }) {
  let s = -1, n = -1;
  const r = T(
    $e(
      T(() => {
        const u = fn(), f = hn();
        (s !== u || n !== f) && (e({
          width: Number(f),
          height: Number(u)
        }), s = u, n = f);
      }),
      200
    )
  );
  return ee("resize", r, t);
}
const Fa = ["INPUT", "TEXTAREA", "SELECT"], bi = /* @__PURE__ */ new WeakMap();
function Ba({
  inputCb: e,
  doc: t,
  mirror: s,
  blockClass: n,
  blockSelector: r,
  ignoreClass: u,
  ignoreSelector: f,
  maskInputOptions: m,
  maskInputFn: l,
  sampling: d,
  userTriggeredOnInput: i
}) {
  function h(w) {
    let S = qe(w);
    const x = w.isTrusted, b = S && S.tagName;
    if (S && b === "OPTION" && (S = L.parentElement(S)), !S || !b || Fa.indexOf(b) < 0 || te(S, n, r, !0) || S.classList.contains(u) || f && S.matches(f))
      return;
    let y = S.value, C = !1;
    const O = st(S) || "";
    O === "radio" || O === "checkbox" ? C = S.checked : (m[b.toLowerCase()] || m[O]) && (y = rt({
      element: S,
      maskInputOptions: m,
      tagName: b,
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
  function a(w, S) {
    const x = bi.get(w);
    if (!x || x.text !== S.text || x.isChecked !== S.isChecked) {
      bi.set(w, S);
      const b = s.getId(w);
      T(e)({
        ...S,
        id: b
      });
    }
  }
  const p = (d.input === "last" ? ["change"] : ["input", "change"]).map(
    (w) => ee(w, T(h), t)
  ), c = t.defaultView;
  if (!c)
    return () => {
      p.forEach((w) => w());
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
      (w) => bt(
        w[0],
        w[1],
        {
          set() {
            T(h)({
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
  ), T(() => {
    p.forEach((w) => w());
  });
}
function at(e) {
  const t = [];
  function s(n, r) {
    if (Xe("CSSGroupingRule") && n.parentRule instanceof CSSGroupingRule || Xe("CSSMediaRule") && n.parentRule instanceof CSSMediaRule || Xe("CSSSupportsRule") && n.parentRule instanceof CSSSupportsRule || Xe("CSSConditionRule") && n.parentRule instanceof CSSConditionRule) {
      const f = Array.from(
        n.parentRule.cssRules
      ).indexOf(n);
      return r.unshift(f), s(n.parentRule, r);
    } else if (n.parentStyleSheet) {
      const f = Array.from(n.parentStyleSheet.cssRules).indexOf(n);
      r.unshift(f);
    }
    return r;
  }
  return s(e, t);
}
function be(e, t, s) {
  let n, r;
  return e ? (e.ownerNode ? n = t.getId(e.ownerNode) : r = s.getId(e), {
    styleId: r,
    id: n
  }) : {};
}
function za({ styleSheetRuleCb: e, mirror: t, stylesheetManager: s }, { win: n }) {
  if (!n.CSSStyleSheet || !n.CSSStyleSheet.prototype)
    return () => {
    };
  const r = n.CSSStyleSheet.prototype.insertRule;
  n.CSSStyleSheet.prototype.insertRule = new Proxy(r, {
    apply: T(
      (i, h, a) => {
        const [o, p] = a, { id: c, styleId: g } = be(
          h,
          t,
          s.styleMirror
        );
        return (c && c !== -1 || g && g !== -1) && e({
          id: c,
          styleId: g,
          adds: [{ rule: o, index: p }]
        }), i.apply(h, a);
      }
    )
  }), n.CSSStyleSheet.prototype.addRule = function(i, h, a = this.cssRules.length) {
    const o = `${i} { ${h} }`;
    return n.CSSStyleSheet.prototype.insertRule.apply(this, [o, a]);
  };
  const u = n.CSSStyleSheet.prototype.deleteRule;
  n.CSSStyleSheet.prototype.deleteRule = new Proxy(u, {
    apply: T(
      (i, h, a) => {
        const [o] = a, { id: p, styleId: c } = be(
          h,
          t,
          s.styleMirror
        );
        return (p && p !== -1 || c && c !== -1) && e({
          id: p,
          styleId: c,
          removes: [{ index: o }]
        }), i.apply(h, a);
      }
    )
  }), n.CSSStyleSheet.prototype.removeRule = function(i) {
    return n.CSSStyleSheet.prototype.deleteRule.apply(this, [i]);
  };
  let f;
  n.CSSStyleSheet.prototype.replace && (f = n.CSSStyleSheet.prototype.replace, n.CSSStyleSheet.prototype.replace = new Proxy(f, {
    apply: T(
      (i, h, a) => {
        const [o] = a, { id: p, styleId: c } = be(
          h,
          t,
          s.styleMirror
        );
        return (p && p !== -1 || c && c !== -1) && e({
          id: p,
          styleId: c,
          replace: o
        }), i.apply(h, a);
      }
    )
  }));
  let m;
  n.CSSStyleSheet.prototype.replaceSync && (m = n.CSSStyleSheet.prototype.replaceSync, n.CSSStyleSheet.prototype.replaceSync = new Proxy(m, {
    apply: T(
      (i, h, a) => {
        const [o] = a, { id: p, styleId: c } = be(
          h,
          t,
          s.styleMirror
        );
        return (p && p !== -1 || c && c !== -1) && e({
          id: p,
          styleId: c,
          replaceSync: o
        }), i.apply(h, a);
      }
    )
  }));
  const l = {};
  Qe("CSSGroupingRule") ? l.CSSGroupingRule = n.CSSGroupingRule : (Qe("CSSMediaRule") && (l.CSSMediaRule = n.CSSMediaRule), Qe("CSSConditionRule") && (l.CSSConditionRule = n.CSSConditionRule), Qe("CSSSupportsRule") && (l.CSSSupportsRule = n.CSSSupportsRule));
  const d = {};
  return Object.entries(l).forEach(([i, h]) => {
    d[i] = {
      // eslint-disable-next-line @typescript-eslint/unbound-method
      insertRule: h.prototype.insertRule,
      // eslint-disable-next-line @typescript-eslint/unbound-method
      deleteRule: h.prototype.deleteRule
    }, h.prototype.insertRule = new Proxy(
      d[i].insertRule,
      {
        apply: T(
          (a, o, p) => {
            const [c, g] = p, { id: v, styleId: w } = be(
              o.parentStyleSheet,
              t,
              s.styleMirror
            );
            return (v && v !== -1 || w && w !== -1) && e({
              id: v,
              styleId: w,
              adds: [
                {
                  rule: c,
                  index: [
                    ...at(o),
                    g || 0
                    // defaults to 0
                  ]
                }
              ]
            }), a.apply(o, p);
          }
        )
      }
    ), h.prototype.deleteRule = new Proxy(
      d[i].deleteRule,
      {
        apply: T(
          (a, o, p) => {
            const [c] = p, { id: g, styleId: v } = be(
              o.parentStyleSheet,
              t,
              s.styleMirror
            );
            return (g && g !== -1 || v && v !== -1) && e({
              id: g,
              styleId: v,
              removes: [
                { index: [...at(o), c] }
              ]
            }), a.apply(o, p);
          }
        )
      }
    );
  }), T(() => {
    n.CSSStyleSheet.prototype.insertRule = r, n.CSSStyleSheet.prototype.deleteRule = u, f && (n.CSSStyleSheet.prototype.replace = f), m && (n.CSSStyleSheet.prototype.replaceSync = m), Object.entries(l).forEach(([i, h]) => {
      h.prototype.insertRule = d[i].insertRule, h.prototype.deleteRule = d[i].deleteRule;
    });
  });
}
function xn({
  mirror: e,
  stylesheetManager: t
}, s) {
  var n, r, u;
  let f = null;
  s.nodeName === "#document" ? f = e.getId(s) : f = e.getId(L.host(s));
  const m = s.nodeName === "#document" ? (n = s.defaultView) == null ? void 0 : n.Document : (u = (r = s.ownerDocument) == null ? void 0 : r.defaultView) == null ? void 0 : u.ShadowRoot, l = m?.prototype ? Object.getOwnPropertyDescriptor(
    m?.prototype,
    "adoptedStyleSheets"
  ) : void 0;
  return f === null || f === -1 || !m || !l ? () => {
  } : (Object.defineProperty(s, "adoptedStyleSheets", {
    configurable: l.configurable,
    enumerable: l.enumerable,
    get() {
      var d;
      return (d = l.get) == null ? void 0 : d.call(this);
    },
    set(d) {
      var i;
      const h = (i = l.set) == null ? void 0 : i.call(this, d);
      if (f !== null && f !== -1)
        try {
          t.adoptStyleSheets(d, f);
        } catch {
        }
      return h;
    }
  }), T(() => {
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
function Wa({
  styleDeclarationCb: e,
  mirror: t,
  ignoreCSSAttributes: s,
  stylesheetManager: n
}, { win: r }) {
  const u = r.CSSStyleDeclaration.prototype.setProperty;
  r.CSSStyleDeclaration.prototype.setProperty = new Proxy(u, {
    apply: T(
      (m, l, d) => {
        var i;
        const [h, a, o] = d;
        if (s.has(h))
          return u.apply(l, [h, a, o]);
        const { id: p, styleId: c } = be(
          (i = l.parentRule) == null ? void 0 : i.parentStyleSheet,
          t,
          n.styleMirror
        );
        return (p && p !== -1 || c && c !== -1) && e({
          id: p,
          styleId: c,
          set: {
            property: h,
            value: a,
            priority: o
          },
          // eslint-disable-next-line @typescript-eslint/no-non-null-assertion
          index: at(l.parentRule)
        }), m.apply(l, d);
      }
    )
  });
  const f = r.CSSStyleDeclaration.prototype.removeProperty;
  return r.CSSStyleDeclaration.prototype.removeProperty = new Proxy(f, {
    apply: T(
      (m, l, d) => {
        var i;
        const [h] = d;
        if (s.has(h))
          return f.apply(l, [h]);
        const { id: a, styleId: o } = be(
          (i = l.parentRule) == null ? void 0 : i.parentStyleSheet,
          t,
          n.styleMirror
        );
        return (a && a !== -1 || o && o !== -1) && e({
          id: a,
          styleId: o,
          remove: {
            property: h
          },
          // eslint-disable-next-line @typescript-eslint/no-non-null-assertion
          index: at(l.parentRule)
        }), m.apply(l, d);
      }
    )
  }), T(() => {
    r.CSSStyleDeclaration.prototype.setProperty = u, r.CSSStyleDeclaration.prototype.removeProperty = f;
  });
}
function qa({
  mediaInteractionCb: e,
  blockClass: t,
  blockSelector: s,
  mirror: n,
  sampling: r,
  doc: u
}) {
  const f = T(
    (l) => $e(
      T((d) => {
        const i = qe(d);
        if (!i || te(i, t, s, !0))
          return;
        const { currentTime: h, volume: a, muted: o, playbackRate: p, loop: c } = i;
        e({
          type: l,
          id: n.getId(i),
          currentTime: h,
          volume: a,
          muted: o,
          playbackRate: p,
          loop: c
        });
      }),
      r.media || 500
    )
  ), m = [
    ee("play", f(Ie.Play), u),
    ee("pause", f(Ie.Pause), u),
    ee("seeked", f(Ie.Seeked), u),
    ee("volumechange", f(Ie.VolumeChange), u),
    ee("ratechange", f(Ie.RateChange), u)
  ];
  return T(() => {
    m.forEach((l) => l());
  });
}
function ja({ fontCb: e, doc: t }) {
  const s = t.defaultView;
  if (!s)
    return () => {
    };
  const n = [], r = /* @__PURE__ */ new WeakMap(), u = s.FontFace;
  s.FontFace = function(l, d, i) {
    const h = new u(l, d, i);
    return r.set(h, {
      family: l,
      buffer: typeof d != "string",
      descriptors: i,
      fontSource: typeof d == "string" ? d : JSON.stringify(Array.from(new Uint8Array(d)))
    }), h;
  };
  const f = Oe(
    t.fonts,
    "add",
    function(m) {
      return function(l) {
        return setTimeout(
          T(() => {
            const d = r.get(l);
            d && (e(d), r.delete(l));
          }),
          0
        ), m.apply(this, [l]);
      };
    }
  );
  return n.push(() => {
    s.FontFace = u;
  }), n.push(f), T(() => {
    n.forEach((m) => m());
  });
}
function Ha(e) {
  const { doc: t, mirror: s, blockClass: n, blockSelector: r, selectionCb: u } = e;
  let f = !0;
  const m = T(() => {
    const l = t.getSelection();
    if (!l || f && l?.isCollapsed) return;
    f = l.isCollapsed || !1;
    const d = [], i = l.rangeCount || 0;
    for (let h = 0; h < i; h++) {
      const a = l.getRangeAt(h), { startContainer: o, startOffset: p, endContainer: c, endOffset: g } = a;
      te(o, n, r, !0) || te(c, n, r, !0) || d.push({
        start: s.getId(o),
        startOffset: p,
        end: s.getId(c),
        endOffset: g
      });
    }
    u({ ranges: d });
  });
  return m(), ee("selectionchange", m);
}
function Va({
  doc: e,
  customElementCb: t
}) {
  const s = e.defaultView;
  return !s || !s.customElements ? () => {
  } : Oe(
    s.customElements,
    "define",
    function(r) {
      return function(u, f, m) {
        try {
          t({
            define: {
              name: u
            }
          });
        } catch {
          console.warn(`Custom element callback failed for ${u}`);
        }
        return r.apply(this, [u, f, m]);
      };
    }
  );
}
function Ga(e, t) {
  const {
    mutationCb: s,
    mousemoveCb: n,
    mouseInteractionCb: r,
    scrollCb: u,
    viewportResizeCb: f,
    inputCb: m,
    mediaInteractionCb: l,
    styleSheetRuleCb: d,
    styleDeclarationCb: i,
    canvasMutationCb: h,
    fontCb: a,
    selectionCb: o,
    customElementCb: p
  } = e;
  e.mutationCb = (...c) => {
    t.mutation && t.mutation(...c), s(...c);
  }, e.mousemoveCb = (...c) => {
    t.mousemove && t.mousemove(...c), n(...c);
  }, e.mouseInteractionCb = (...c) => {
    t.mouseInteraction && t.mouseInteraction(...c), r(...c);
  }, e.scrollCb = (...c) => {
    t.scroll && t.scroll(...c), u(...c);
  }, e.viewportResizeCb = (...c) => {
    t.viewportResize && t.viewportResize(...c), f(...c);
  }, e.inputCb = (...c) => {
    t.input && t.input(...c), m(...c);
  }, e.mediaInteractionCb = (...c) => {
    t.mediaInteaction && t.mediaInteaction(...c), l(...c);
  }, e.styleSheetRuleCb = (...c) => {
    t.styleSheetRule && t.styleSheetRule(...c), d(...c);
  }, e.styleDeclarationCb = (...c) => {
    t.styleDeclaration && t.styleDeclaration(...c), i(...c);
  }, e.canvasMutationCb = (...c) => {
    t.canvasMutation && t.canvasMutation(...c), h(...c);
  }, e.fontCb = (...c) => {
    t.font && t.font(...c), a(...c);
  }, e.selectionCb = (...c) => {
    t.selection && t.selection(...c), o(...c);
  }, e.customElementCb = (...c) => {
    t.customElement && t.customElement(...c), p(...c);
  };
}
function Ja(e, t = {}) {
  const s = e.doc.defaultView;
  if (!s)
    return () => {
    };
  Ga(e, t);
  let n, r = () => {
  };
  e.recordDOM && ([n, r] = vn(e, e.doc));
  const u = Da(e), f = Ua(e), m = Cn(e), l = $a(e, {
    win: s
  }), d = Ba(e), i = qa(e);
  let h = () => {
  }, a = () => {
  }, o = () => {
  }, p = () => {
  };
  e.recordDOM && (h = za(e, { win: s }), a = xn(e, e.doc), o = Wa(e, {
    win: s
  }), e.collectFonts && (p = ja(e)));
  const c = Ha(e), g = Va(e), v = [];
  for (const w of e.plugins)
    v.push(
      w.observer(w.callback, s, w.options)
    );
  return T(() => {
    Ce.forEach((w) => w.reset()), n?.disconnect(), r(), u(), f(), m(), l(), d(), i(), h(), a(), o(), p(), c(), g(), v.forEach((w) => w());
  });
}
function Xe(e) {
  return typeof window[e] < "u";
}
function Qe(e) {
  return !!(typeof window[e] < "u" && // Note: Generally, this check _shouldn't_ be necessary
  // However, in some scenarios (e.g. jsdom) this can sometimes fail, so we check for it here
  window[e].prototype && "insertRule" in window[e].prototype && "deleteRule" in window[e].prototype);
}
class Si {
  constructor(t) {
    A(this, "iframeIdToRemoteIdMap", /* @__PURE__ */ new WeakMap()), A(this, "iframeRemoteIdToIdMap", /* @__PURE__ */ new WeakMap()), this.generateIdFn = t;
  }
  getId(t, s, n, r) {
    const u = n || this.getIdToRemoteIdMap(t), f = r || this.getRemoteIdToIdMap(t);
    let m = u.get(s);
    return m || (m = this.generateIdFn(), u.set(s, m), f.set(m, s)), m;
  }
  getIds(t, s) {
    const n = this.getIdToRemoteIdMap(t), r = this.getRemoteIdToIdMap(t);
    return s.map(
      (u) => this.getId(t, u, n, r)
    );
  }
  getRemoteId(t, s, n) {
    const r = n || this.getRemoteIdToIdMap(t);
    if (typeof s != "number") return s;
    const u = r.get(s);
    return u || -1;
  }
  getRemoteIds(t, s) {
    const n = this.getRemoteIdToIdMap(t);
    return s.map((r) => this.getRemoteId(t, r, n));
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
class Ya {
  constructor(t) {
    A(this, "iframes", /* @__PURE__ */ new WeakMap()), A(this, "crossOriginIframeMap", /* @__PURE__ */ new WeakMap()), A(this, "crossOriginIframeMirror", new Si(zi)), A(this, "crossOriginIframeStyleMirror"), A(this, "crossOriginIframeRootIdMap", /* @__PURE__ */ new WeakMap()), A(this, "mirror"), A(this, "mutationCb"), A(this, "wrappedEmit"), A(this, "loadListener"), A(this, "stylesheetManager"), A(this, "recordCrossOriginIframes"), this.mutationCb = t.mutationCb, this.wrappedEmit = t.wrappedEmit, this.stylesheetManager = t.stylesheetManager, this.recordCrossOriginIframes = t.recordCrossOriginIframes, this.crossOriginIframeStyleMirror = new Si(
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
    var n, r;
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
    }), this.recordCrossOriginIframes && ((n = t.contentWindow) == null || n.addEventListener(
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
    var n;
    switch (s.type) {
      case D.FullSnapshot: {
        this.crossOriginIframeMirror.reset(t), this.crossOriginIframeStyleMirror.reset(t), this.replaceIdOnNode(s.data.node, t);
        const r = s.data.node.id;
        return this.crossOriginIframeRootIdMap.set(t, r), this.patchRootIdOnNode(s.data.node, r), {
          timestamp: s.timestamp,
          type: D.IncrementalSnapshot,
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
            return this.replaceIds(s.data, t, ["id"]), this.replaceStyleIds(s.data, t, ["styleIds"]), (n = s.data.styles) == null || n.forEach((r) => {
              this.replaceStyleIds(r, t, ["styleId"]);
            }), s;
        }
    }
    return !1;
  }
  replace(t, s, n, r) {
    for (const u of r)
      !Array.isArray(s[u]) && typeof s[u] != "number" || (Array.isArray(s[u]) ? s[u] = t.getIds(
        n,
        s[u]
      ) : s[u] = t.getId(n, s[u]));
    return s;
  }
  replaceIds(t, s, n) {
    return this.replace(this.crossOriginIframeMirror, t, s, n);
  }
  replaceStyleIds(t, s, n) {
    return this.replace(this.crossOriginIframeStyleMirror, t, s, n);
  }
  replaceIdOnNode(t, s) {
    this.replaceIds(t, s, ["id", "rootId"]), "childNodes" in t && t.childNodes.forEach((n) => {
      this.replaceIdOnNode(n, s);
    });
  }
  patchRootIdOnNode(t, s) {
    t.type !== bn.Document && !t.rootId && (t.rootId = s), "childNodes" in t && t.childNodes.forEach((n) => {
      this.patchRootIdOnNode(n, s);
    });
  }
}
class Ka {
  constructor(t) {
    A(this, "shadowDoms", /* @__PURE__ */ new WeakSet()), A(this, "mutationCb"), A(this, "scrollCb"), A(this, "bypassOptions"), A(this, "mirror"), A(this, "restoreHandlers", []), this.mutationCb = t.mutationCb, this.scrollCb = t.scrollCb, this.bypassOptions = t.bypassOptions, this.mirror = t.mirror, this.init();
  }
  init() {
    this.reset(), this.patchAttachShadow(Element, document);
  }
  addShadowRoot(t, s) {
    if (!Te(t) || this.shadowDoms.has(t)) return;
    this.shadowDoms.add(t);
    const [n] = vn(
      {
        ...this.bypassOptions,
        doc: s,
        mutationCb: this.mutationCb,
        mirror: this.mirror,
        shadowDomManager: this
      },
      t
    );
    this.restoreHandlers.push(() => n.disconnect()), this.restoreHandlers.push(
      Cn({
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
        xn(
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
    const n = this;
    this.restoreHandlers.push(
      Oe(
        t.prototype,
        "attachShadow",
        function(r) {
          return function(u) {
            const f = r.call(this, u), m = L.shadowRoot(this);
            return m && wn(this) && n.addShadowRoot(m, s), f;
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
var ke = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789+/", Xa = typeof Uint8Array > "u" ? [] : new Uint8Array(256);
for (var Ze = 0; Ze < ke.length; Ze++)
  Xa[ke.charCodeAt(Ze)] = Ze;
var Qa = function(e) {
  var t = new Uint8Array(e), s, n = t.length, r = "";
  for (s = 0; s < n; s += 3)
    r += ke[t[s] >> 2], r += ke[(t[s] & 3) << 4 | t[s + 1] >> 4], r += ke[(t[s + 1] & 15) << 2 | t[s + 2] >> 6], r += ke[t[s + 2] & 63];
  return n % 3 === 2 ? r = r.substring(0, r.length - 1) + "=" : n % 3 === 1 && (r = r.substring(0, r.length - 2) + "=="), r;
};
const vi = /* @__PURE__ */ new Map();
function Za(e, t) {
  let s = vi.get(e);
  return s || (s = /* @__PURE__ */ new Map(), vi.set(e, s)), s.has(t) || s.set(t, []), s.get(t);
}
const Rn = (e, t, s) => {
  if (!e || !(En(e, t) || typeof e == "object"))
    return;
  const n = e.constructor.name, r = Za(s, n);
  let u = r.indexOf(e);
  return u === -1 && (u = r.length, r.push(e)), u;
};
function et(e, t, s) {
  if (e instanceof Array)
    return e.map((n) => et(n, t, s));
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
    const n = e.constructor.name, r = Qa(e);
    return {
      rr_type: n,
      base64: r
    };
  } else {
    if (e instanceof DataView)
      return {
        rr_type: e.constructor.name,
        args: [
          et(e.buffer, t, s),
          e.byteOffset,
          e.byteLength
        ]
      };
    if (e instanceof HTMLImageElement) {
      const n = e.constructor.name, { src: r } = e;
      return {
        rr_type: n,
        src: r
      };
    } else if (e instanceof HTMLCanvasElement) {
      const n = "HTMLImageElement", r = e.toDataURL();
      return {
        rr_type: n,
        src: r
      };
    } else {
      if (e instanceof ImageData)
        return {
          rr_type: e.constructor.name,
          args: [et(e.data, t, s), e.width, e.height]
        };
      if (En(e, t) || typeof e == "object") {
        const n = e.constructor.name, r = Rn(e, t, s);
        return {
          rr_type: n,
          index: r
        };
      }
    }
  }
  return e;
}
const On = (e, t, s) => e.map((n) => et(n, t, s)), En = (e, t) => !![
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
function el(e, t, s, n) {
  const r = [], u = Object.getOwnPropertyNames(
    t.CanvasRenderingContext2D.prototype
  );
  for (const f of u)
    try {
      if (typeof t.CanvasRenderingContext2D.prototype[f] != "function")
        continue;
      const m = Oe(
        t.CanvasRenderingContext2D.prototype,
        f,
        function(l) {
          return function(...d) {
            return te(this.canvas, s, n, !0) || setTimeout(() => {
              const i = On(d, t, this);
              e(this.canvas, {
                type: Pe["2D"],
                property: f,
                args: i
              });
            }, 0), l.apply(this, d);
          };
        }
      );
      r.push(m);
    } catch {
      const m = bt(
        t.CanvasRenderingContext2D.prototype,
        f,
        {
          set(l) {
            e(this.canvas, {
              type: Pe["2D"],
              property: f,
              args: [l],
              setter: !0
            });
          }
        }
      );
      r.push(m);
    }
  return () => {
    r.forEach((f) => f());
  };
}
function tl(e) {
  return e === "experimental-webgl" ? "webgl" : e;
}
function Ci(e, t, s, n) {
  const r = [];
  try {
    const u = Oe(
      e.HTMLCanvasElement.prototype,
      "getContext",
      function(f) {
        return function(m, ...l) {
          if (!te(this, t, s, !0)) {
            const d = tl(m);
            if ("__context" in this || (this.__context = d), n && ["webgl", "webgl2"].includes(d))
              if (l[0] && typeof l[0] == "object") {
                const i = l[0];
                i.preserveDrawingBuffer || (i.preserveDrawingBuffer = !0);
              } else
                l.splice(0, 1, {
                  preserveDrawingBuffer: !0
                });
          }
          return f.apply(this, [m, ...l]);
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
function xi(e, t, s, n, r, u) {
  const f = [], m = Object.getOwnPropertyNames(e);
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
            return function(...h) {
              const a = i.apply(this, h);
              if (Rn(a, u, this), "tagName" in this.canvas && !te(this.canvas, n, r, !0)) {
                const o = On(h, u, this), p = {
                  type: t,
                  property: l,
                  args: o
                };
                s(this.canvas, p);
              }
              return a;
            };
          }
        );
        f.push(d);
      } catch {
        const d = bt(e, l, {
          set(i) {
            s(this.canvas, {
              type: t,
              property: l,
              args: [i],
              setter: !0
            });
          }
        });
        f.push(d);
      }
  return f;
}
function rl(e, t, s, n) {
  const r = [];
  return typeof t.WebGLRenderingContext < "u" && r.push(
    ...xi(
      t.WebGLRenderingContext.prototype,
      Pe.WebGL,
      e,
      s,
      n,
      t
    )
  ), typeof t.WebGL2RenderingContext < "u" && r.push(
    ...xi(
      t.WebGL2RenderingContext.prototype,
      Pe.WebGL2,
      e,
      s,
      n,
      t
    )
  ), () => {
    r.forEach((u) => u());
  };
}
const Mn = `(function() {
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
`, Ri = typeof self < "u" && self.Blob && new Blob([Mn], { type: "text/javascript;charset=utf-8" });
function sl(e) {
  let t;
  try {
    if (t = Ri && (self.URL || self.webkitURL).createObjectURL(Ri), !t) throw "";
    const s = new Worker(t, {
      name: e?.name
    });
    return s.addEventListener("error", () => {
      (self.URL || self.webkitURL).revokeObjectURL(t);
    }), s;
  } catch {
    return new Worker(
      "data:text/javascript;charset=utf-8," + encodeURIComponent(Mn),
      {
        name: e?.name
      }
    );
  } finally {
    t && (self.URL || self.webkitURL).revokeObjectURL(t);
  }
}
class il {
  constructor(t) {
    A(this, "pendingCanvasMutations", /* @__PURE__ */ new Map()), A(this, "rafStamps", { latestId: 0, invokeId: null }), A(this, "mirror"), A(this, "mutationCb"), A(this, "resetObservers"), A(this, "frozen", !1), A(this, "locked", !1), A(this, "processMutation", (l, d) => {
      (this.rafStamps.invokeId && this.rafStamps.latestId !== this.rafStamps.invokeId || !this.rafStamps.invokeId) && (this.rafStamps.invokeId = this.rafStamps.latestId), this.pendingCanvasMutations.has(l) || this.pendingCanvasMutations.set(l, []), this.pendingCanvasMutations.get(l).push(d);
    });
    const {
      sampling: s = "all",
      win: n,
      blockClass: r,
      blockSelector: u,
      recordCanvas: f,
      dataURLOptions: m
    } = t;
    this.mutationCb = t.mutationCb, this.mirror = t.mirror, f && s === "all" && this.initCanvasMutationObserver(n, r, u), f && typeof s == "number" && this.initCanvasFPSObserver(s, n, r, u, {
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
  initCanvasFPSObserver(t, s, n, r, u) {
    const f = Ci(
      s,
      n,
      r,
      !0
    ), m = /* @__PURE__ */ new Map(), l = new sl();
    l.onmessage = (p) => {
      const { id: c } = p.data;
      if (m.set(c, !1), !("base64" in p.data)) return;
      const { base64: g, type: v, width: w, height: S } = p.data;
      this.mutationCb({
        id: c,
        type: Pe["2D"],
        commands: [
          {
            property: "clearRect",
            // wipe canvas
            args: [0, 0, w, S]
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
    let i = 0, h;
    const a = () => {
      const p = [];
      return s.document.querySelectorAll("canvas").forEach((c) => {
        te(c, n, r, !0) || p.push(c);
      }), p;
    }, o = (p) => {
      if (i && p - i < d) {
        h = requestAnimationFrame(o);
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
        const w = await createImageBitmap(c);
        l.postMessage(
          {
            id: v,
            bitmap: w,
            width: c.width,
            height: c.height,
            dataURLOptions: u.dataURLOptions
          },
          [w]
        );
      }), h = requestAnimationFrame(o);
    };
    h = requestAnimationFrame(o), this.resetObservers = () => {
      f(), cancelAnimationFrame(h);
    };
  }
  initCanvasMutationObserver(t, s, n) {
    this.startRAFTimestamping(), this.startPendingCanvasMutationFlusher();
    const r = Ci(
      t,
      s,
      n,
      !1
    ), u = el(
      this.processMutation.bind(this),
      t,
      s,
      n
    ), f = rl(
      this.processMutation.bind(this),
      t,
      s,
      n
    );
    this.resetObservers = () => {
      r(), u(), f();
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
        const n = this.mirror.getId(s);
        this.flushPendingCanvasMutationFor(s, n);
      }
    ), requestAnimationFrame(() => this.flushPendingCanvasMutations());
  }
  flushPendingCanvasMutationFor(t, s) {
    if (this.frozen || this.locked)
      return;
    const n = this.pendingCanvasMutations.get(t);
    if (!n || s === -1) return;
    const r = n.map((f) => {
      const { type: m, ...l } = f;
      return l;
    }), { type: u } = n[0];
    this.mutationCb({ id: s, type: u, commands: r }), this.pendingCanvasMutations.delete(t);
  }
}
class nl {
  constructor(t) {
    A(this, "trackedLinkElements", /* @__PURE__ */ new WeakSet()), A(this, "mutationCb"), A(this, "adoptedStyleSheetCb"), A(this, "styleMirror", new Aa()), this.mutationCb = t.mutationCb, this.adoptedStyleSheetCb = t.adoptedStyleSheetCb;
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
    const n = {
      id: s,
      styleIds: []
    }, r = [];
    for (const u of t) {
      let f;
      this.styleMirror.has(u) ? f = this.styleMirror.getId(u) : (f = this.styleMirror.add(u), r.push({
        styleId: f,
        rules: Array.from(u.rules || CSSRule, (m, l) => ({
          rule: Ui(m, u.href),
          index: l
        }))
      })), n.styleIds.push(f);
    }
    r.length > 0 && (n.styles = r), this.adoptedStyleSheetCb(n);
  }
  reset() {
    this.styleMirror.reset(), this.trackedLinkElements = /* @__PURE__ */ new WeakSet();
  }
  // TODO: take snapshot on stylesheet reload by applying event listener
  trackStylesheetInLinkElement(t) {
  }
}
class ol {
  constructor() {
    A(this, "nodeMap", /* @__PURE__ */ new WeakMap()), A(this, "active", !1);
  }
  inOtherBuffer(t, s) {
    const n = this.nodeMap.get(t);
    return n && Array.from(n).some((r) => r !== s);
  }
  add(t, s) {
    this.active || (this.active = !0, requestAnimationFrame(() => {
      this.nodeMap = /* @__PURE__ */ new WeakMap(), this.active = !1;
    })), this.nodeMap.set(t, (this.nodeMap.get(t) || /* @__PURE__ */ new Set()).add(s));
  }
  destroy() {
  }
}
let V, tt, Ir, lt = !1;
try {
  if (Array.from([1], (e) => e * 2)[0] !== 2) {
    const e = document.createElement("iframe");
    document.body.appendChild(e), Array.from = ((ss = e.contentWindow) == null ? void 0 : ss.Array.from) || Array.from, document.body.removeChild(e);
  }
} catch (e) {
  console.debug("Unable to override Array.from", e);
}
const fe = lo();
function me(e = {}) {
  const {
    emit: t,
    checkoutEveryNms: s,
    checkoutEveryNth: n,
    blockClass: r = "rr-block",
    blockSelector: u = null,
    ignoreClass: f = "rr-ignore",
    ignoreSelector: m = null,
    maskTextClass: l = "rr-mask",
    maskTextSelector: d = null,
    inlineStylesheet: i = !0,
    maskAllInputs: h,
    maskInputOptions: a,
    slimDOMOptions: o,
    maskInputFn: p,
    maskTextFn: c,
    hooks: g,
    packFn: v,
    sampling: w = {},
    dataURLOptions: S = {},
    mousemoveWait: x,
    recordDOM: b = !0,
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
  _a(se);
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
  x !== void 0 && w.mousemove === void 0 && (w.mousemove = x), fe.reset();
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
  } : a !== void 0 ? a : { password: !0 }, X = Hi(o);
  Ia();
  let J, F = 0;
  const ye = (P) => {
    for (const Y of N || [])
      Y.eventProcessor && (P = Y.eventProcessor(P));
    return v && // Disable packing events which will be emitted to parent frames.
    !U && (P = v(P)), P;
  };
  V = (P, Y) => {
    var B;
    const H = P;
    if (H.timestamp = Ue(), (B = Ce[0]) != null && B.isFrozen() && H.type !== D.FullSnapshot && !(H.type === D.IncrementalSnapshot && H.data.source === _.Mutation) && Ce.forEach((ie) => ie.unfreeze()), $)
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
    if (H.type === D.FullSnapshot)
      J = H, F = 0;
    else if (H.type === D.IncrementalSnapshot) {
      if (H.data.source === _.Mutation && H.data.isAttachIframe)
        return;
      F++;
      const ie = n && F >= n, z = s && H.timestamp - J.timestamp > s;
      (ie || z) && tt(!0);
    }
  };
  const M = (P) => {
    V({
      type: D.IncrementalSnapshot,
      data: {
        source: _.Mutation,
        ...P
      }
    });
  }, de = (P) => V({
    type: D.IncrementalSnapshot,
    data: {
      source: _.Scroll,
      ...P
    }
  }), ae = (P) => V({
    type: D.IncrementalSnapshot,
    data: {
      source: _.CanvasMutation,
      ...P
    }
  }), Le = (P) => V({
    type: D.IncrementalSnapshot,
    data: {
      source: _.AdoptedStyleSheet,
      ...P
    }
  }), Z = new nl({
    mutationCb: M,
    adoptedStyleSheetCb: Le
  }), ce = new Ya({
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
  const ve = new ol();
  Ir = new il({
    recordCanvas: y,
    mutationCb: ae,
    win: window,
    blockClass: r,
    blockSelector: u,
    mirror: fe,
    sampling: w.canvas,
    dataURLOptions: S
  });
  const we = new Ka({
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
      sampling: w,
      slimDOMOptions: X,
      iframeManager: ce,
      stylesheetManager: Z,
      canvasManager: Ir,
      keepIframeSrcFn: R,
      processedNodeManager: ve
    },
    mirror: fe
  });
  tt = (P = !1) => {
    if (!b)
      return;
    V(
      {
        type: D.Meta,
        data: {
          href: window.location.href,
          width: hn(),
          height: fn()
        }
      },
      P
    ), Z.reset(), we.init(), Ce.forEach((B) => B.lock());
    const Y = To(document, {
      mirror: fe,
      blockClass: r,
      blockSelector: u,
      maskTextClass: l,
      maskTextSelector: d,
      inlineStylesheet: i,
      maskAllInputs: G,
      maskTextFn: c,
      maskInputFn: p,
      slimDOM: X,
      dataURLOptions: S,
      recordCanvas: y,
      inlineImages: k,
      onSerialize: (B) => {
        mn(B, fe) && ce.addIframe(B), gn(B, fe) && Z.trackLinkElement(B), _r(B) && we.addShadowRoot(L.shadowRoot(B), document);
      },
      onIframeLoad: (B, H) => {
        ce.attachIframe(B, H), we.observeAttachShadow(B);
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
          initialOffset: cn(window)
        }
      },
      P
    ), Ce.forEach((B) => B.unlock()), document.adoptedStyleSheets && document.adoptedStyleSheets.length > 0 && Z.adoptStyleSheets(
      document.adoptedStyleSheets,
      fe.getId(document)
    );
  };
  try {
    const P = [], Y = (H) => {
      var ie;
      return T(Ja)(
        {
          mutationCb: M,
          mousemoveCb: (z, Ct) => V({
            type: D.IncrementalSnapshot,
            data: {
              source: Ct,
              positions: z
            }
          }),
          mouseInteractionCb: (z) => V({
            type: D.IncrementalSnapshot,
            data: {
              source: _.MouseInteraction,
              ...z
            }
          }),
          scrollCb: de,
          viewportResizeCb: (z) => V({
            type: D.IncrementalSnapshot,
            data: {
              source: _.ViewportResize,
              ...z
            }
          }),
          inputCb: (z) => V({
            type: D.IncrementalSnapshot,
            data: {
              source: _.Input,
              ...z
            }
          }),
          mediaInteractionCb: (z) => V({
            type: D.IncrementalSnapshot,
            data: {
              source: _.MediaInteraction,
              ...z
            }
          }),
          styleSheetRuleCb: (z) => V({
            type: D.IncrementalSnapshot,
            data: {
              source: _.StyleSheetRule,
              ...z
            }
          }),
          styleDeclarationCb: (z) => V({
            type: D.IncrementalSnapshot,
            data: {
              source: _.StyleDeclaration,
              ...z
            }
          }),
          canvasMutationCb: ae,
          fontCb: (z) => V({
            type: D.IncrementalSnapshot,
            data: {
              source: _.Font,
              ...z
            }
          }),
          selectionCb: (z) => {
            V({
              type: D.IncrementalSnapshot,
              data: {
                source: _.Selection,
                ...z
              }
            });
          },
          customElementCb: (z) => {
            V({
              type: D.IncrementalSnapshot,
              data: {
                source: _.CustomElement,
                ...z
              }
            });
          },
          blockClass: r,
          ignoreClass: f,
          ignoreSelector: m,
          maskTextClass: l,
          maskTextSelector: d,
          maskInputOptions: G,
          inlineStylesheet: i,
          sampling: w,
          recordDOM: b,
          recordCanvas: y,
          inlineImages: k,
          userTriggeredOnInput: I,
          collectFonts: E,
          doc: H,
          maskInputFn: p,
          maskTextFn: c,
          keepIframeSrcFn: R,
          blockSelector: u,
          slimDOMOptions: X,
          dataURLOptions: S,
          mirror: fe,
          iframeManager: ce,
          stylesheetManager: Z,
          shadowDomManager: we,
          processedNodeManager: ve,
          canvasManager: Ir,
          ignoreCSSAttributes: ue,
          plugins: ((ie = N?.filter((z) => z.observer)) == null ? void 0 : ie.map((z) => ({
            observer: z.observer,
            options: z.options,
            callback: (Ct) => V({
              type: D.Plugin,
              data: {
                plugin: z.name,
                payload: Ct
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
    const B = () => {
      tt(), P.push(Y(document)), lt = !0;
    };
    return ["interactive", "complete"].includes(document.readyState) ? B() : (P.push(
      ee("DOMContentLoaded", () => {
        V({
          type: D.DomContentLoaded,
          data: {}
        }), O === "DOMContentLoaded" && B();
      })
    ), P.push(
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
      P.forEach((H) => {
        try {
          H();
        } catch (ie) {
          String(ie).toLowerCase().includes("cross-origin") || console.warn(ie);
        }
      }), ve.destroy(), lt = !1, Ta();
    };
  } catch (P) {
    console.warn(P);
  }
}
me.addCustomEvent = (e, t) => {
  if (!lt)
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
  Ce.forEach((e) => e.freeze());
};
me.takeFullSnapshot = (e) => {
  if (!lt)
    throw new Error("please take full snapshot after start recording");
  tt(e);
};
me.mirror = fe;
var Oi;
(function(e) {
  e[e.NotStarted = 0] = "NotStarted", e[e.Running = 1] = "Running", e[e.Stopped = 2] = "Stopped";
})(Oi || (Oi = {}));
const { addCustomEvent: gu } = me, { freezePage: yu } = me, { takeFullSnapshot: wu } = me, al = "off";
function ll(e) {
  const t = {
    "tamp.masking.level": e.maskingLevel,
    "tamp.identity.mode": al
  }, s = e.environment?.trim(), n = e.version?.trim();
  s && (t["deployment.environment"] = s), n && (t["service.version"] = n);
  const r = Math.round(e.viewportWidth ?? 0), u = Math.round(e.viewportHeight ?? 0);
  return r > 0 && u > 0 && (t["browser.viewport"] = `${r}x${u}`), t;
}
const ul = "tamp.console", cl = "tamp.network";
function St(e, t) {
  try {
    const s = new URL(e, t);
    return s.origin === t ? s.pathname : `${s.origin}${s.pathname}`;
  } catch {
    return "(invalid url)";
  }
}
const fl = ["/ingest/replay", "/ingest/client"];
function hl(e, t, s = []) {
  try {
    const n = new URL(e, t);
    return n.origin === t && fl.some((r) => n.pathname.startsWith(r)) ? !1 : !s.some((r) => {
      try {
        const u = new URL(r, t);
        return n.origin === u.origin && n.pathname.startsWith(u.pathname);
      } catch {
        return !1;
      }
    });
  } catch {
    return !0;
  }
}
function pl(e, t) {
  try {
    const s = new URL(e, t);
    return s.origin === t && s.pathname.startsWith("/api/");
  } catch {
    return !1;
  }
}
function Ei(e) {
  return Array.from(e, (t) => t.toString(16).padStart(2, "0")).join("");
}
function dl(e = (t) => crypto.getRandomValues(new Uint8Array(t))) {
  let t = Ei(e(16)), s = Ei(e(8));
  return /^0+$/.test(t) && (t = "0".repeat(31) + "1"), /^0+$/.test(s) && (s = "0".repeat(15) + "1"), { header: `00-${t}-${s}-01`, traceId: t };
}
const ml = /^[\da-f]{2}-([\da-f]{32})-[\da-f]{16}-[\da-f]{2}$/i;
function gl(e, t, s) {
  const n = e.fetch, r = s.now ?? (() => performance.now()), u = s.mint ?? (() => dl()), f = async (m, l) => {
    const d = m instanceof Request ? m : new URL(String(m), s.base ?? s.origin), i = new Request(d, l);
    if (!hl(i.url, s.origin, s.unrecorded)) return n(i);
    let h = i.headers.get("traceparent")?.match(ml)?.[1]?.toLowerCase();
    if (!h && pl(i.url, s.origin)) {
      const p = u();
      i.headers.set("traceparent", p.header), h = p.traceId;
    }
    const a = { method: i.method.toUpperCase(), url: St(i.url, s.origin), traceId: h }, o = r();
    try {
      const p = await n(i);
      return Mi(t, { ...a, status: p.status, durationMs: Math.max(0, r() - o) }), p;
    } catch (p) {
      throw Mi(t, { ...a, status: 0, durationMs: Math.max(0, r() - o) }), p;
    }
  };
  return e.fetch = f, () => {
    e.fetch === f && (e.fetch = n);
  };
}
function Mi(e, t) {
  try {
    e(t);
  } catch {
  }
}
const yl = ["log", "info", "warn", "error", "debug"], wl = 200, bl = 500, Sl = String.raw`[\w.-]*?(?:password|passwd|secret|token|api[_-]?key|authorization|sess(?:ion)?[_-]?id|sid)`, Ii = /^(?:Basic|Bearer|Digest|Negotiate|NTLM)\s+/i, vl = new RegExp(
  String.raw`(?<![\w.-])(["']?)(${Sl})\1(\s*[:=]\s*)(?:"((?:[^"\\]|\\.)*)"|'([^']*)'|((?:Basic|Bearer|Digest|Negotiate|NTLM)\s+)?([^\s,;"'&}\]]+))`,
  "gi"
);
function Cl(e, t, s, n, r, u, f) {
  const m = `${t}${s}${t}${n}`;
  return r !== void 0 ? `${m}"${r.match(Ii)?.[0] ?? ""}[masked]"` : u !== void 0 ? `${m}'${u.match(Ii)?.[0] ?? ""}[masked]'` : `${m}${f ?? ""}[masked]`;
}
const xl = [
  [/\b(https?:\/\/[^\s?#"']+)\?[^\s#"']*/gi, "$1?[query]"],
  [/\bBearer\s+[^\s"']+/gi, "Bearer [token]"],
  [/\beyJ[\w-]+\.[\w-]+\.[\w-]+/g, "[token]"],
  [/[\w.+-]+@[\w-]+(?:\.[\w-]+)+/g, "[email]"],
  [/\b(?:\d[ -]?){12,18}\d\b/g, "[number]"],
  [/[A-Za-z0-9+/_=-]{32,}/g, "[token]"]
];
function Fe(e) {
  let t = e.replace(vl, Cl);
  for (const [s, n] of xl) t = t.replace(s, n);
  return t;
}
function Ai(e, t) {
  return e.length > t ? e.slice(0, t - 1) + "…" : e;
}
function Rl(e) {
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
function Ol(e) {
  return Ai(e.map((t) => Ai(Fe(Rl(t)), wl)).join(" "), bl);
}
function El(e, t) {
  const s = /* @__PURE__ */ new Map();
  let n = !1;
  for (const r of yl) {
    const u = e[r];
    typeof u == "function" && (s.set(r, u), e[r] = (...f) => {
      if (!n) {
        n = !0;
        try {
          t(r, Ol(f));
        } catch {
        } finally {
          n = !1;
        }
      }
      u.apply(e, f);
    });
  }
  return () => {
    for (const [r, u] of s) e[r] = u;
  };
}
const Dr = ["inputs", "default", "strict"], In = "default", Ml = "tamp-mask", Il = "tamp-ignore", Al = /^(?:tamp|rr)-mask$/, Nl = /^(?:tamp|rr)-block$/, kl = `.${Ml}, .rr-mask`, Pl = "img, picture, video, audio, canvas, svg, iframe, object, embed";
function An(e) {
  if (typeof e != "string") return null;
  const t = e.trim().toLowerCase();
  return Dr.includes(t) ? t : null;
}
function Ll(e, t) {
  return Dr.indexOf(e) >= Dr.indexOf(t) ? e : t;
}
function vt(e) {
  return e.replace(/\S/g, "*");
}
function _l(e) {
  try {
    return !!e?.closest?.(kl);
  } catch {
    return !1;
  }
}
const Tl = (e, t) => _l(t) ? vt(e) : Fe(e);
function Dl(e) {
  const t = {
    maskAllInputs: !0,
    maskTextClass: Al,
    blockClass: Nl,
    ignoreClass: Il,
    ignoreSelector: ".rr-ignore",
    recordCanvas: !1,
    inlineImages: !1,
    collectFonts: !1
  };
  switch (e) {
    case "strict":
      return { ...t, maskTextSelector: "*", maskTextFn: (s) => vt(s), blockSelector: Pl };
    case "default":
      return { ...t, maskTextSelector: "*", maskTextFn: Tl };
    case "inputs":
      return t;
  }
}
const Nn = /* @__PURE__ */ new Set([
  "title",
  "alt",
  "placeholder",
  "label",
  "aria-label",
  "aria-description",
  "aria-placeholder",
  "aria-roledescription",
  "aria-valuetext"
]), Ul = /* @__PURE__ */ new Set([...Nn, "value"]), $l = 2, Fl = 3, Bl = 0, zl = 2;
function kn(e, t, s) {
  let n = null;
  for (const [r, u] of Object.entries(e))
    typeof u == "string" && t.has(r.toLowerCase()) && (n ?? (n = { ...e }), n[r] = s(u));
  return n ?? e;
}
function Ur(e, t, s) {
  if (!e || typeof e != "object") return e;
  const n = e.type === zl && e.attributes ? kn(e.attributes, t, s) : e.attributes, r = Array.isArray(e.childNodes) ? e.childNodes.map((u) => Ur(u, t, s)) : e.childNodes;
  return n === e.attributes && r === e.childNodes ? e : { ...e, attributes: n, childNodes: r };
}
function Wl(e, t) {
  if (t === "inputs") return e;
  const s = t === "strict" ? Ul : Nn, n = t === "strict" ? vt : Fe, r = e;
  if (!r || typeof r != "object" || !r.data) return e;
  if (r.type === $l && r.data.node)
    return { ...r, data: { ...r.data, node: Ur(r.data.node, s, n) } };
  if (r.type === Fl && r.data.source === Bl) {
    const u = { ...r.data };
    return Array.isArray(u.adds) && (u.adds = u.adds.map((f) => ({ ...f, node: Ur(f.node, s, n) }))), Array.isArray(u.attributes) && (u.attributes = u.attributes.map(
      (f) => f.attributes ? { ...f, attributes: kn(f.attributes, s, n) } : f
    )), { ...r, data: u };
  }
  return e;
}
function ql(e, t) {
  return t === "strict" ? vt(e) : e;
}
async function jl(e, t, s, n = (...r) => fetch(...r)) {
  if (e === "strict") return "strict";
  try {
    const r = await n(t, { headers: { "X-Tamp-Project-Key": s } });
    if (!r.ok) return "strict";
    const u = await r.json(), f = An(u?.minimumMaskingLevel);
    return f ? Ll(e, f) : "strict";
  } catch {
    return "strict";
  }
}
const Hl = "/ingest/replay", Vl = 5e3, Gl = 4;
function Jl(e) {
  const t = e;
  return t?.type === Gl && typeof t.data?.href == "string" ? { ...t, data: { ...t.data, href: St(t.data.href, location.origin) } } : e;
}
function Yl(e, t = {}, s = {}) {
  const n = s.sessionId ?? crypto.randomUUID(), r = s.ingestUrl ?? Hl, u = s.policyUrl ?? `${r}/policy`;
  let f = [], m = {}, l = !1, d = null;
  async function i(p = !1) {
    if (f.length === 0) return;
    const c = f;
    f = [];
    const g = JSON.stringify({
      sessionId: n,
      startUrl: St(location.href, location.origin),
      userAgent: navigator.userAgent,
      attributes: m,
      events: c
    });
    try {
      (await fetch(r, {
        method: "POST",
        headers: { "Content-Type": "application/json", "X-Tamp-Project-Key": e },
        body: g,
        keepalive: p
      }))?.status === 403 && h();
    } catch {
      f = c.concat(f);
    }
  }
  function h() {
    d?.(), d = null, f = [];
  }
  function a(p) {
    m = ll({
      ...t,
      maskingLevel: p,
      viewportWidth: window.innerWidth,
      viewportHeight: window.innerHeight
    });
    const c = me({
      emit(S) {
        f.push(Wl(Jl(S), p));
      },
      ...Dl(p)
    }), g = [
      gl(globalThis, (S) => me.addCustomEvent(cl, S), {
        origin: location.origin,
        base: location.href,
        unrecorded: [r, ...s.unrecorded ?? []]
      }),
      El(
        console,
        (S, x) => me.addCustomEvent(ul, { level: S, message: ql(x, p) })
      )
    ], v = window.setInterval(() => void i(), Vl), w = () => void i(!0);
    window.addEventListener("beforeunload", w), d = () => {
      window.clearInterval(v), window.removeEventListener("beforeunload", w);
      for (const S of g) S();
      c?.();
    };
  }
  const o = jl(s.maskingLevel ?? In, u, e).then((p) => l ? null : (a(p), p));
  return {
    sessionId: n,
    ready: o,
    stop() {
      l = !0, d?.(), d = null, i(!0);
    }
  };
}
const Kl = 5e3, Ar = 25, Nr = 100, Xl = 1e3, Ql = 8e3, Zl = 2048;
function Ni(e, t) {
  return e.length > t ? e.slice(0, t - 1) + "…" : e;
}
function $r(e) {
  if (e instanceof Error) return e.message || e.name;
  if (typeof e == "string") return e;
  if (e === void 0) return "undefined";
  try {
    return JSON.stringify(e) ?? String(e);
  } catch {
    return String(e);
  }
}
function eu(e, t, s) {
  const n = {
    kind: e.kind?.trim() || "script",
    level: e.level === "warn" ? "warn" : "error",
    message: Ni(Fe(e.message || "Unknown error"), Xl),
    atUnixMs: s
  };
  e.stack && (n.stack = Ni(Fe(e.stack), Ql)), e.url && (n.url = St(e.url, t));
  const r = typeof e.type == "string" ? e.type.trim() : "";
  return r && r.length <= Zl && (n.exceptionType = r), n;
}
function tu(e, t) {
  const s = e.target;
  if (s && s !== t) {
    const r = typeof s.src == "string" && s.src ? s.src : typeof s.href == "string" && s.href ? s.href : null;
    if (r)
      return { kind: "script", message: `Failed to load ${typeof s.tagName == "string" ? s.tagName.toLowerCase() : "resource"}`, url: r };
  }
  if (e.error === void 0 && !e.message) return null;
  const n = e.error;
  return {
    kind: "script",
    message: n instanceof Error ? $r(n) : e.message || $r(n),
    stack: n instanceof Error ? n.stack ?? null : null,
    url: e.filename || null
  };
}
function ru(e) {
  return { kind: "unhandled", message: $r(e), stack: e instanceof Error ? e.stack ?? null : null };
}
function su(e) {
  const t = e.now ?? (() => Date.now()), s = e.send ?? ((c, g) => globalThis.fetch(c, g));
  let n = [], r = !1;
  const u = {};
  e.serviceName && (u.serviceName = e.serviceName), e.serviceVersion && (u.serviceVersion = e.serviceVersion), e.environment && (u.deploymentEnvironment = e.environment);
  function f(c) {
    if (!r) {
      try {
        n.push(eu(c, e.origin, t()));
      } catch {
        return;
      }
      n.length > Nr && (n = n.slice(-Nr)), n.length >= Ar && m();
    }
  }
  async function m(c = !1) {
    if (n.length === 0) return;
    const g = n.slice(0, Ar);
    n = n.slice(Ar);
    try {
      await s(e.ingestUrl, {
        method: "POST",
        headers: { "Content-Type": "application/json", "X-Tamp-Project-Key": e.projectKey },
        body: JSON.stringify({ sessionId: e.sessionId(), userAgent: e.userAgent, ...u, events: g }),
        keepalive: c
      });
    } catch {
      n = g.concat(n).slice(0, Nr);
    }
  }
  const l = (c) => {
    const g = tu(c, e.target);
    g && f(g);
  }, d = (c) => f(ru(c.reason)), i = () => void m(!0), h = () => {
    e.doc?.visibilityState === "hidden" && m(!0);
  };
  e.target.addEventListener("error", l, !0), e.target.addEventListener("unhandledrejection", d), e.target.addEventListener("pagehide", i), e.doc?.addEventListener("visibilitychange", h);
  const a = e.setInterval ?? ((c, g) => globalThis.setInterval(c, g)), o = e.clearInterval ?? ((c) => globalThis.clearInterval(c)), p = a(() => void m(), Kl);
  return {
    report: f,
    flush: m,
    pending: () => n.length,
    stop() {
      r || (r = !0, o(p), e.target.removeEventListener("error", l, !0), e.target.removeEventListener("unhandledrejection", d), e.target.removeEventListener("pagehide", i), e.doc?.removeEventListener("visibilitychange", h), m(!0));
    }
  };
}
const iu = "tamp_session_id", ki = "tamp.observer.session", nu = /^[A-Za-z0-9._-]{8,128}$/;
function ou(e) {
  return typeof e == "string" && nu.test(e);
}
function au(e, t = () => crypto.randomUUID()) {
  try {
    const n = e?.getItem(ki);
    if (ou(n)) return n;
  } catch {
  }
  const s = t();
  try {
    e?.setItem(ki, s);
  } catch {
  }
  return s;
}
function lu(e, t) {
  return `${iu}=${encodeURIComponent(e)}; Path=/; SameSite=Lax${t ? "; Secure" : ""}`;
}
function Pi(e, t, s) {
  try {
    e.cookie = lu(t, s);
  } catch {
  }
}
const kr = Symbol.for("tamp.observer.browser");
function Be() {
  const e = globalThis;
  return e[kr] ?? (e[kr] = { sessionId: null, recording: null, errors: null, unlisten: null });
}
function uu(e) {
  if (!e || typeof e != "object") return null;
  const t = e, s = typeof t.projectKey == "string" ? t.projectKey.trim() : "";
  if (!s || typeof t.endpoint != "string") return null;
  const n = (r) => typeof r == "string" && r.trim() ? r.trim() : null;
  return {
    projectKey: s,
    endpoint: t.endpoint.trim().replace(/\/+$/, ""),
    serviceName: n(t.serviceName),
    environment: n(t.environment),
    version: n(t.version),
    replay: t.replay !== !1,
    errors: t.errors !== !1,
    // Absent means the default; a value that is present but unknown fails closed rather than open.
    maskingLevel: t.maskingLevel === void 0 || t.maskingLevel === null ? In : An(t.maskingLevel) ?? "strict"
  };
}
function cu() {
  try {
    return globalThis.sessionStorage ?? null;
  } catch {
    return null;
  }
}
function Pn(e) {
  const t = Be();
  if (t.sessionId) return t.sessionId;
  const s = uu(e);
  if (!s) return null;
  const n = au(cu()), r = location.protocol === "https:";
  Pi(document, n, r);
  const u = () => {
    document.visibilityState !== "hidden" && Pi(document, n, r);
  };
  document.addEventListener("visibilitychange", u), window.addEventListener("focus", u);
  const f = `${s.endpoint}/ingest/replay`, m = `${s.endpoint}/ingest/client`;
  return t.sessionId = n, t.unlisten = () => {
    document.removeEventListener("visibilitychange", u), window.removeEventListener("focus", u);
  }, s.errors && (t.errors = su({
    target: window,
    doc: document,
    ingestUrl: m,
    projectKey: s.projectKey,
    sessionId: () => Be().sessionId,
    origin: location.origin,
    userAgent: navigator.userAgent,
    serviceName: s.serviceName,
    serviceVersion: s.version,
    environment: s.environment
  })), s.replay && (t.recording = Yl(
    s.projectKey,
    { environment: s.environment, version: s.version },
    { sessionId: n, ingestUrl: f, unrecorded: [m], maskingLevel: s.maskingLevel }
  )), n;
}
function fu() {
  const e = Be();
  e.recording?.stop(), e.errors?.stop(), e.unlisten?.(), e.recording = null, e.errors = null, e.unlisten = null, e.sessionId = null;
}
function hu() {
  return Be().sessionId;
}
function pu(e) {
  !e || typeof e.message != "string" || Be().errors?.report(e);
}
const du = "tamp-observer-config";
function mu(e) {
  const s = e.getElementById(du)?.textContent?.trim();
  if (!s) return null;
  try {
    return JSON.parse(s);
  } catch {
    return null;
  }
}
function Ln(e = document) {
  try {
    return Pn(mu(e));
  } catch {
    return null;
  }
}
function bu() {
  Ln();
}
function Su() {
  Ln();
}
globalThis.TampObserver = { start: Pn, stop: fu, sessionId: hu, reportError: pu };
export {
  du as CONFIG_ELEMENT_ID,
  Ln as autoStart,
  Su as beforeStart,
  bu as beforeWebStart,
  mu as readConfig,
  pu as reportError,
  hu as sessionId,
  Pn as start,
  fu as stop
};
