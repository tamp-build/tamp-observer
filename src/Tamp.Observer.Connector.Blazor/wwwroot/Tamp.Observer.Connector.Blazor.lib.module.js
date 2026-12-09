var uo = Object.defineProperty, co = (e, t, r) => t in e ? uo(e, t, { enumerable: !0, configurable: !0, writable: !0, value: r }) : e[t] = r, A = (e, t, r) => co(e, typeof t != "symbol" ? t + "" : t, r), ms, fo = Object.defineProperty, ho = (e, t, r) => t in e ? fo(e, t, { enumerable: !0, configurable: !0, writable: !0, value: r }) : e[t] = r, gs = (e, t, r) => ho(e, typeof t != "symbol" ? t + "" : t, r), X = /* @__PURE__ */ ((e) => (e[e.Document = 0] = "Document", e[e.DocumentType = 1] = "DocumentType", e[e.Element = 2] = "Element", e[e.Text = 3] = "Text", e[e.CDATA = 4] = "CDATA", e[e.Comment = 5] = "Comment", e))(X || {});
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
}, Xe = {}, nn = {}, po = () => !!globalThis.Zone;
function Vr(e) {
  if (Xe[e])
    return Xe[e];
  const t = globalThis[e], r = t.prototype, i = e in ys ? ys[e] : void 0, s = !!(i && // @ts-expect-error 2345
  i.every(
    (d) => {
      var u, p;
      return !!((p = (u = Object.getOwnPropertyDescriptor(r, d)) == null ? void 0 : u.get) != null && p.toString().includes("[native code]"));
    }
  )), a = e in ws ? ws[e] : void 0, f = !!(a && a.every(
    // @ts-expect-error 2345
    (d) => {
      var u;
      return typeof r[d] == "function" && ((u = r[d]) == null ? void 0 : u.toString().includes("[native code]"));
    }
  ));
  if (s && f && !po())
    return Xe[e] = t.prototype, t.prototype;
  try {
    const d = document.createElement("iframe");
    d.style.display = "none", document.body.appendChild(d);
    const u = d.contentWindow;
    if (!u) return t.prototype;
    const p = u[e].prototype;
    if (!p)
      return d.remove(), r;
    const n = navigator.userAgent;
    return n.includes("Safari") && !n.includes("Chrome") ? (d.classList.add("rr-block"), d.setAttribute("__rrwebUntaintedMutationObserver", ""), nn[e] = () => d.remove()) : d.remove(), Xe[e] = p;
  } catch {
    return r;
  }
}
const It = {};
function oe(e, t, r) {
  var i, s;
  const a = (i = It[e]) == null ? void 0 : i[r];
  if (a) return a.call(t);
  const f = Vr(e), d = (s = Object.getOwnPropertyDescriptor(
    f,
    r
  )) == null ? void 0 : s.get;
  return d ? ((It[e] || (It[e] = {}))[r] = d, d.call(t)) : t[r];
}
const At = {};
function on(e, t, r) {
  const i = `${e}.${String(r)}`;
  if (At[i])
    return At[i].bind(
      t
    );
  const a = Vr(e)[r];
  return typeof a != "function" ? t[r] : (At[i] = a, a.bind(t));
}
function mo(e) {
  return oe("Node", e, "ownerDocument");
}
function go(e) {
  return oe("Node", e, "childNodes");
}
function yo(e) {
  return oe("Node", e, "parentNode");
}
function wo(e) {
  return oe("Node", e, "parentElement");
}
function bo(e) {
  return oe("Node", e, "textContent");
}
function So(e) {
  return oe("Node", e, "firstChild");
}
function vo(e) {
  return oe("Node", e, "lastChild");
}
function Co(e) {
  return oe("Node", e, "nextSibling");
}
function xo(e) {
  return oe("Node", e, "previousSibling");
}
function Ro(e, t) {
  return on("Node", e, "contains")(t);
}
function Oo(e) {
  return on("Node", e, "getRootNode")();
}
function Eo(e) {
  return !e || !("host" in e) ? null : oe("ShadowRoot", e, "host");
}
function Mo(e) {
  return e.styleSheets;
}
function Io(e) {
  return !e || !("shadowRoot" in e) ? null : oe("Element", e, "shadowRoot");
}
function Ao(e, t) {
  return oe("Element", e, "querySelector")(t);
}
function No(e, t) {
  return oe("Element", e, "querySelectorAll")(t);
}
function ko() {
  return [
    Vr("MutationObserver").constructor,
    nn.MutationObserver ?? (() => {
    })
  ];
}
let an = Date.now;
/* @__PURE__ */ /[1-9][0-9]{12}/.test(Date.now().toString()) || (an = () => (/* @__PURE__ */ new Date()).getTime());
function Lo(e, t, r) {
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
const Z = {
  ownerDocument: mo,
  childNodes: go,
  parentNode: yo,
  parentElement: wo,
  textContent: bo,
  firstChild: So,
  lastChild: vo,
  nextSibling: Co,
  previousSibling: xo,
  contains: Ro,
  getRootNode: Oo,
  host: Eo,
  styleSheets: Mo,
  shadowRoot: Io,
  querySelector: Ao,
  querySelectorAll: No,
  nowTimestamp: an,
  mutationObserverCtor: ko,
  patch: Lo
};
function ln(e) {
  return e.nodeType === e.ELEMENT_NODE;
}
function Be(e) {
  const t = (
    // anchor and textarea elements also have a `host` property
    // but only shadow roots have a `mode` property
    e && "host" in e && "mode" in e && Z.host(e) || null
  );
  return !!(t && "shadowRoot" in t && Z.shadowRoot(t) === e);
}
function ze(e) {
  return Object.prototype.toString.call(e) === "[object ShadowRoot]";
}
function Po(e) {
  return e.includes(" background-clip: text;") && !e.includes(" -webkit-background-clip: text;") && (e = e.replace(
    /\sbackground-clip:\s*text;/g,
    " -webkit-background-clip: text; background-clip: text;"
  )), e;
}
function To(e) {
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
      (s) => un(s, r)
    ).join("");
    return Po(i);
  } catch {
    return null;
  }
}
function un(e, t) {
  if (Do(e)) {
    let r;
    try {
      r = // for same-origin stylesheets,
      // we can access the imported stylesheet rules directly
      $r(e.styleSheet) || // work around browser issues with the raw string `@import url(...)` statement
      To(e);
    } catch {
      r = e.cssText;
    }
    return e.styleSheet.href ? ft(r, e.styleSheet.href) : r;
  } else {
    let r = e.cssText;
    return Uo(e) && e.selectorText.includes(":") && (r = _o(r)), t ? ft(r, t) : r;
  }
}
function _o(e) {
  const t = /(\[(?:[\w-]+)[^\\])(:(?:[\w-]+)\])/gm;
  return e.replace(t, "$1\\$2");
}
function Do(e) {
  return "styleSheet" in e;
}
function Uo(e) {
  return "selectorText" in e;
}
class cn {
  constructor() {
    gs(this, "idNodeMap", /* @__PURE__ */ new Map()), gs(this, "nodeMetaMap", /* @__PURE__ */ new WeakMap());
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
function $o() {
  return new cn();
}
function ut({
  element: e,
  maskInputOptions: t,
  tagName: r,
  type: i,
  value: s,
  maskInputFn: a
}) {
  let f = s || "";
  const d = i && Ce(i);
  return (t[r.toLowerCase()] || d && t[d]) && (a ? f = a(f, e) : f = "*".repeat(f.length)), f;
}
function Ce(e) {
  return e.toLowerCase();
}
const bs = "__rrweb_original__";
function Fo(e) {
  const t = e.getContext("2d");
  if (!t) return !0;
  const r = 50;
  for (let i = 0; i < e.width; i += r)
    for (let s = 0; s < e.height; s += r) {
      const a = t.getImageData, f = bs in a ? a[bs] : a;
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
function ct(e) {
  const t = e.type;
  return e.hasAttribute("data-rr-is-password") ? "password" : t ? (
    // eslint-disable-next-line @typescript-eslint/no-unnecessary-type-assertion
    Ce(t)
  ) : null;
}
function fn(e, t) {
  let r;
  try {
    r = new URL(e, t ?? window.location.href);
  } catch {
    return null;
  }
  const i = /\.([0-9a-z]+)(?:$)/i, s = r.pathname.match(i);
  return s?.[1] ?? null;
}
function Bo(e) {
  let t = "";
  return e.indexOf("//") > -1 ? t = e.split("/").slice(0, 3).join("/") : t = e.split("/")[0], t = t.split("?")[0], t;
}
const zo = /url\((?:(')([^']*)'|(")(.*?)"|([^)]*))\)/gm, Wo = /^(?:[a-z+]+:)?\/\//i, jo = /^www\..*/i, qo = /^(data:)([^,]*),(.*)/i;
function ft(e, t) {
  return (e || "").replace(
    zo,
    (r, i, s, a, f, d) => {
      const u = s || f || d, p = i || a || "";
      if (!u)
        return r;
      if (Wo.test(u) || jo.test(u))
        return `url(${p}${u}${p})`;
      if (qo.test(u))
        return `url(${p}${u}${p})`;
      if (u[0] === "/")
        return `url(${p}${Bo(t) + u}${p})`;
      const n = u.split("#")[0], h = u.substring(n.length), l = t.split("#")[0].split("/"), o = n.split("/");
      l.pop();
      for (const m of o)
        m !== "." && (m === ".." ? l.pop() : l.push(m));
      return `url(${p}${l.join("/")}${h}${p})`;
    }
  );
}
const hn = "(?:/\\*[^*]*\\*/)|[\\s;]", Ho = new RegExp(`${hn}|\\b(0)px?`, "g"), Go = new RegExp(hn, "g");
function Qe(e, t = !1) {
  return t ? e.replace(Go, "") : e.replace(Ho, "$1");
}
function Vo(e, t, r = !1) {
  const i = Array.from(t.childNodes), s = [];
  let a = 0;
  if (i.length > 1 && e && typeof e == "string") {
    let f = Qe(e, r);
    const d = f.length / e.length;
    for (let u = 1; u < i.length; u++)
      if (i[u].textContent && typeof i[u].textContent == "string") {
        const p = Qe(
          i[u].textContent,
          r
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
              return s.push(e), s;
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
                return s.push(e), s;
              const g = Qe(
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
function Jo(e, t) {
  return Vo(e, t).join("/* rr_split */");
}
let Yo = 1;
const Ko = new RegExp("[^a-z0-9-_:]"), ht = -2;
function dn() {
  return Yo++;
}
function Xo(e) {
  if (e instanceof HTMLFormElement)
    return "form";
  const t = Ce(e.tagName);
  return Ko.test(t) ? "div" : t;
}
let Ae, Ss;
const Qo = /^[^ \t\n\r\u000c]+/, Zo = /^[, \t\n\r\u000c]+/;
function ea(e, t) {
  if (t.trim() === "")
    return t;
  let r = 0;
  function i(a) {
    let f;
    const d = a.exec(t.substring(r));
    return d ? (f = d[0], r += f.length, f) : "";
  }
  const s = [];
  for (; i(Zo), !(r >= t.length); ) {
    let a = i(Qo);
    if (a.slice(-1) === ",")
      a = Te(e, a.substring(0, a.length - 1)), s.push(a);
    else {
      let f = "";
      a = Te(e, a);
      let d = !1;
      for (; ; ) {
        const u = t.charAt(r);
        if (u === "") {
          s.push((a + f).trim());
          break;
        } else if (d)
          u === ")" && (d = !1);
        else if (u === ",") {
          r += 1, s.push((a + f).trim());
          break;
        } else u === "(" && (d = !0);
        f += u, r += 1;
      }
    }
  }
  return s.join(", ");
}
const vs = /* @__PURE__ */ new WeakMap();
function Te(e, t) {
  return !t || t.trim() === "" ? t : Jr(e, t);
}
function ta(e) {
  return !!(e.tagName === "svg" || e.ownerSVGElement);
}
function Jr(e, t) {
  let r = vs.get(e);
  if (r || (r = e.createElement("a"), vs.set(e, r)), !t)
    t = "";
  else if (t.startsWith("blob:") || t.startsWith("data:"))
    return t;
  return r.setAttribute("href", t), r.href;
}
function pn(e, t, r, i) {
  return i && (r === "src" || r === "href" && !(t === "use" && i[0] === "#") || r === "xlink:href" && i[0] !== "#" || r === "background" && ["table", "td", "th"].includes(t) ? Te(e, i) : r === "srcset" ? ea(e, i) : r === "style" ? ft(i, Jr(e)) : t === "object" && r === "data" ? Te(e, i) : i);
}
function mn(e, t, r) {
  return ["video", "audio"].includes(e) && Ce(t) === "autoplay";
}
function ra(e, t, r) {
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
function dt(e, t, r) {
  if (!e) return !1;
  if (e.nodeType !== e.ELEMENT_NODE)
    return r ? dt(Z.parentNode(e), t, r) : !1;
  for (let i = e.classList.length; i--; ) {
    const s = e.classList[i];
    if (t.test(s))
      return !0;
  }
  return r ? dt(Z.parentNode(e), t, r) : !1;
}
function gn(e, t, r, i) {
  let s;
  if (ln(e)) {
    if (s = e, !Z.childNodes(s).length)
      return !1;
  } else {
    if (Z.parentElement(e) === null)
      return !1;
    s = Z.parentElement(e);
  }
  try {
    if (typeof t == "string") {
      if (i) {
        if (s.closest(`.${t}`)) return !0;
      } else if (s.classList.contains(t)) return !0;
    } else if (dt(s, t, i)) return !0;
    if (r) {
      if (i) {
        if (s.closest(r)) return !0;
      } else if (s.matches(r)) return !0;
    }
  } catch {
  }
  return !1;
}
function sa(e, t, r) {
  const i = e.contentWindow;
  if (!i)
    return;
  let s = !1, a;
  try {
    a = i.document.readyState;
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
  if (i.location.href !== f || e.src === f || e.src === "")
    return setTimeout(t, 0), e.addEventListener("load", t);
  e.addEventListener("load", t);
}
function ia(e, t, r) {
  let i = !1, s;
  try {
    s = e.sheet;
  } catch {
    return;
  }
  if (s) return;
  const a = setTimeout(() => {
    i || (t(), i = !0);
  }, r);
  e.addEventListener("load", () => {
    clearTimeout(a), i = !0, t();
  });
}
function na(e, t) {
  const {
    doc: r,
    mirror: i,
    blockClass: s,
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
  } = t, v = oa(r, i);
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
      return la(e, {
        doc: r,
        blockClass: s,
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
      return aa(e, {
        doc: r,
        needsMask: f,
        maskTextFn: p,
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
        textContent: Z.textContent(e) || "",
        rootId: v
      };
    default:
      return !1;
  }
}
function oa(e, t) {
  if (!t.hasNode(e)) return;
  const r = t.getId(e);
  return r === 1 ? void 0 : r;
}
function aa(e, t) {
  const { needsMask: r, maskTextFn: i, rootId: s, cssCaptured: a } = t, f = Z.parentNode(e), d = f && f.tagName;
  let u = "";
  const p = d === "STYLE" ? !0 : void 0, n = d === "SCRIPT" ? !0 : void 0;
  return n ? u = "SCRIPT_PLACEHOLDER" : a || (u = Z.textContent(e), p && u && (u = ft(u, Jr(t.doc)))), !p && !n && u && r && (u = i ? i(u, Z.parentElement(e)) : u.replace(/[\S]/g, "*")), {
    type: X.Text,
    textContent: u || "",
    rootId: s
  };
}
function la(e, t) {
  const {
    doc: r,
    blockClass: i,
    blockSelector: s,
    inlineStylesheet: a,
    maskInputOptions: f = {},
    maskInputFn: d,
    dataURLOptions: u = {},
    inlineImages: p,
    recordCanvas: n,
    keepIframeSrcFn: h,
    newlyAddedElement: l = !1,
    rootId: o
  } = t, m = ra(e, i, s), c = Xo(e);
  let g = {};
  const v = e.attributes.length;
  for (let S = 0; S < v; S++) {
    const x = e.attributes[S];
    mn(c, x.name, x.value) || (g[x.name] = pn(
      r,
      c,
      Ce(x.name),
      x.value
    ));
  }
  if (c === "link" && a) {
    const S = Array.from(r.styleSheets).find((w) => w.href === e.href);
    let x = null;
    S && (x = $r(S)), x && (delete g.rel, delete g.href, g._cssText = x);
  }
  if (c === "style" && e.sheet) {
    let S = $r(
      e.sheet
    );
    S && (e.childNodes.length > 1 && (S = Jo(S, e)), g._cssText = S);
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
      Fo(e) || (g.rr_dataURL = e.toDataURL(
        u.type,
        u.quality
      ));
    else if (!("__context" in e)) {
      const S = e.toDataURL(
        u.type,
        u.quality
      ), x = r.createElement("canvas");
      x.width = e.width, x.height = e.height;
      const w = x.toDataURL(
        u.type,
        u.quality
      );
      S !== w && (g.rr_dataURL = S);
    }
  }
  if (c === "img" && p) {
    Ae || (Ae = r.createElement("canvas"), Ss = Ae.getContext("2d"));
    const S = e, x = S.currentSrc || S.getAttribute("src") || "<unknown-src>", w = S.crossOrigin, y = () => {
      S.removeEventListener("load", y);
      try {
        Ae.width = S.naturalWidth, Ae.height = S.naturalHeight, Ss.drawImage(S, 0, 0), g.rr_dataURL = Ae.toDataURL(
          u.type,
          u.quality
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
    type: X.Element,
    tagName: c,
    attributes: g,
    childNodes: [],
    isSVG: ta(e) || void 0,
    needBlock: m,
    rootId: o,
    isCustom: b
  };
}
function W(e) {
  return e == null ? "" : e.toLowerCase();
}
function yn(e) {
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
function ua(e, t) {
  if (t.comment && e.type === X.Comment)
    return !0;
  if (e.type === X.Element) {
    if (t.script && // script tag
    (e.tagName === "script" || // (module)preload link
    e.tagName === "link" && (e.attributes.rel === "preload" && e.attributes.as === "script" || e.attributes.rel === "modulepreload") || // prefetch link
    e.tagName === "link" && e.attributes.rel === "prefetch" && typeof e.attributes.href == "string" && fn(e.attributes.href) === "js"))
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
    doc: r,
    mirror: i,
    blockClass: s,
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
    stylesheetLoadTimeout: w = 5e3,
    keepIframeSrcFn: y = () => !1,
    newlyAddedElement: C = !1,
    cssCaptured: O = !1
  } = t;
  let { needsMask: M } = t, { preserveWhiteSpace: E = !0 } = t;
  M || (M = gn(
    e,
    f,
    d,
    M === void 0
  ));
  const k = na(e, {
    doc: r,
    mirror: i,
    blockClass: s,
    blockSelector: a,
    needsMask: M,
    inlineStylesheet: p,
    maskInputOptions: n,
    maskTextFn: h,
    maskInputFn: l,
    dataURLOptions: m,
    inlineImages: c,
    recordCanvas: g,
    keepIframeSrcFn: y,
    newlyAddedElement: C,
    cssCaptured: O
  });
  if (!k)
    return console.warn(e, "not serialized"), null;
  let N;
  i.hasNode(e) ? N = i.getId(e) : ua(k, o) || !E && k.type === X.Text && !k.textContent.replace(/^\s+|\s+$/gm, "").length ? N = ht : N = dn();
  const R = Object.assign(k, { id: N });
  if (i.add(e, R), N === ht)
    return null;
  v && v(e);
  let Y = !u;
  if (R.type === X.Element) {
    Y = Y && !R.needBlock, delete R.needBlock;
    const $ = Z.shadowRoot(e);
    $ && ze($) && (R.isShadowHost = !0);
  }
  if ((R.type === X.Document || R.type === X.Element) && Y) {
    o.headWhitespace && R.type === X.Element && R.tagName === "head" && (E = !1);
    const $ = {
      doc: r,
      mirror: i,
      blockClass: s,
      blockSelector: a,
      needsMask: M,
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
      stylesheetLoadTimeout: w,
      keepIframeSrcFn: y,
      cssCaptured: !1
    };
    if (!(R.type === X.Element && R.tagName === "textarea" && R.attributes.value !== void 0)) {
      R.type === X.Element && R.attributes._cssText !== void 0 && typeof R.attributes._cssText == "string" && ($.cssCaptured = !0);
      for (const V of Array.from(Z.childNodes(e))) {
        const Q = _e(V, $);
        Q && R.childNodes.push(Q);
      }
    }
    let U = null;
    if (ln(e) && (U = Z.shadowRoot(e)))
      for (const V of Array.from(Z.childNodes(U))) {
        const Q = _e(V, $);
        Q && (ze(U) && (Q.isShadow = !0), R.childNodes.push(Q));
      }
  }
  const ee = Z.parentNode(e);
  return ee && Be(ee) && ze(ee) && (R.isShadow = !0), R.type === X.Element && R.tagName === "iframe" && sa(
    e,
    () => {
      const $ = e.contentDocument;
      if ($ && b) {
        const U = _e($, {
          doc: $,
          mirror: i,
          blockClass: s,
          blockSelector: a,
          needsMask: M,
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
  ), R.type === X.Element && R.tagName === "link" && typeof R.attributes.rel == "string" && (R.attributes.rel === "stylesheet" || R.attributes.rel === "preload" && typeof R.attributes.href == "string" && fn(R.attributes.href) === "css") && ia(
    e,
    () => {
      if (x) {
        const $ = _e(e, {
          doc: r,
          mirror: i,
          blockClass: s,
          blockSelector: a,
          needsMask: M,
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
function ca(e, t) {
  const {
    mirror: r = new cn(),
    blockClass: i = "rr-block",
    blockSelector: s = null,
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
    keepIframeSrcFn: w = () => !1
  } = t, y = n === !0 ? {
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
  } : n, C = yn(o);
  return _e(e, {
    doc: e,
    mirror: r,
    blockClass: i,
    blockSelector: s,
    maskTextClass: a,
    maskTextSelector: f,
    skipChild: !1,
    inlineStylesheet: d,
    maskInputOptions: y,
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
    keepIframeSrcFn: w,
    newlyAddedElement: !1
  });
}
function fa(e) {
  return e && e.__esModule && Object.prototype.hasOwnProperty.call(e, "default") ? e.default : e;
}
function ha(e) {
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
var Ze = { exports: {} }, Cs;
function da() {
  if (Cs) return Ze.exports;
  Cs = 1;
  var e = String, t = function() {
    return { isColorSupported: !1, reset: e, bold: e, dim: e, italic: e, underline: e, inverse: e, hidden: e, strikethrough: e, black: e, red: e, green: e, yellow: e, blue: e, magenta: e, cyan: e, white: e, gray: e, bgBlack: e, bgRed: e, bgGreen: e, bgYellow: e, bgBlue: e, bgMagenta: e, bgCyan: e, bgWhite: e };
  };
  return Ze.exports = t(), Ze.exports.createColors = t, Ze.exports;
}
const pa = {}, ma = /* @__PURE__ */ Object.freeze(/* @__PURE__ */ Object.defineProperty({
  __proto__: null,
  default: pa
}, Symbol.toStringTag, { value: "Module" })), he = /* @__PURE__ */ ha(ma);
var Nt, xs;
function Yr() {
  if (xs) return Nt;
  xs = 1;
  let e = /* @__PURE__ */ da(), t = he;
  class r extends Error {
    constructor(s, a, f, d, u, p) {
      super(s), this.name = "CssSyntaxError", this.reason = s, u && (this.file = u), d && (this.source = d), p && (this.plugin = p), typeof a < "u" && typeof f < "u" && (typeof a == "number" ? (this.line = a, this.column = f) : (this.line = a.line, this.column = a.column, this.endLine = f.line, this.endColumn = f.column)), this.setMessage(), Error.captureStackTrace && Error.captureStackTrace(this, r);
    }
    setMessage() {
      this.message = this.plugin ? this.plugin + ": " : "", this.message += this.file ? this.file : "<css input>", typeof this.line < "u" && (this.message += ":" + this.line + ":" + this.column), this.message += ": " + this.reason;
    }
    showSourceCode(s) {
      if (!this.source) return "";
      let a = this.source;
      s == null && (s = e.isColorSupported), t && s && (a = t(a));
      let f = a.split(/\r?\n/), d = Math.max(this.line - 3, 0), u = Math.min(this.line + 2, f.length), p = String(u).length, n, h;
      if (s) {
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
      let s = this.showSourceCode();
      return s && (s = `

` + s + `
`), this.name + ": " + this.message + s;
    }
  }
  return Nt = r, r.default = r, Nt;
}
var et = {}, Rs;
function Kr() {
  return Rs || (Rs = 1, et.isClean = Symbol("isClean"), et.my = Symbol("my")), et;
}
var kt, Os;
function wn() {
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
  class r {
    constructor(s) {
      this.builder = s;
    }
    atrule(s, a) {
      let f = "@" + s.name, d = s.params ? this.rawValue(s, "params") : "";
      if (typeof s.raws.afterName < "u" ? f += s.raws.afterName : d && (f += " "), s.nodes)
        this.block(s, f + d);
      else {
        let u = (s.raws.between || "") + (a ? ";" : "");
        this.builder(f + d + u, s);
      }
    }
    beforeAfter(s, a) {
      let f;
      s.type === "decl" ? f = this.raw(s, null, "beforeDecl") : s.type === "comment" ? f = this.raw(s, null, "beforeComment") : a === "before" ? f = this.raw(s, null, "beforeRule") : f = this.raw(s, null, "beforeClose");
      let d = s.parent, u = 0;
      for (; d && d.type !== "root"; )
        u += 1, d = d.parent;
      if (f.includes(`
`)) {
        let p = this.raw(s, null, "indent");
        if (p.length)
          for (let n = 0; n < u; n++) f += p;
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
        let u = s.nodes[d], p = this.raw(u, "before");
        p && this.builder(p), this.stringify(u, a !== d || f);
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
        this[n] ? d = this[n](p, s) : p.walk((h) => {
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
          let u = f.raws.before.split(`
`);
          return a = u[u.length - 1], a = a.replace(/\S/g, ""), !1;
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
  return kt = r, r.default = r, kt;
}
var Lt, Es;
function gt() {
  if (Es) return Lt;
  Es = 1;
  let e = wn();
  function t(r, i) {
    new e(i).stringify(r);
  }
  return Lt = t, t.default = t, Lt;
}
var Pt, Ms;
function yt() {
  if (Ms) return Pt;
  Ms = 1;
  let { isClean: e, my: t } = Kr(), r = Yr(), i = wn(), s = gt();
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
    toString(u = s) {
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
function ga() {
  if (As) return _t;
  As = 1;
  let e = "useandom-26T198340PX75pxJACKVERYMINDBUSHWOLF_GQZbfghjklqvwyzrict";
  return _t = { nanoid: (i = 21) => {
    let s = "", a = i;
    for (; a--; )
      s += e[Math.random() * 64 | 0];
    return s;
  }, customAlphabet: (i, s = 21) => (a = s) => {
    let f = "", d = a;
    for (; d--; )
      f += i[Math.random() * i.length | 0];
    return f;
  } }, _t;
}
var Dt, Ns;
function bn() {
  if (Ns) return Dt;
  Ns = 1;
  let { SourceMapConsumer: e, SourceMapGenerator: t } = he, { existsSync: r, readFileSync: i } = he, { dirname: s, join: a } = he;
  function f(u) {
    return Buffer ? Buffer.from(u, "base64").toString() : window.atob(u);
  }
  class d {
    constructor(p, n) {
      if (n.map === !1) return;
      this.loadAnnotation(p), this.inline = this.startWith(this.annotation, "data:");
      let h = n.map ? n.map.prev : void 0, l = this.loadMap(n.from, h);
      !this.mapFile && n.from && (this.mapFile = n.from), this.mapFile && (this.root = s(this.mapFile)), l && (this.text = l);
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
          return p && (h = a(s(p), h)), this.loadFile(h);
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
  let { SourceMapConsumer: e, SourceMapGenerator: t } = he, { fileURLToPath: r, pathToFileURL: i } = he, { isAbsolute: s, resolve: a } = he, { nanoid: f } = /* @__PURE__ */ ga(), d = he, u = Yr(), p = bn(), n = Symbol("fromOffsetCache"), h = !!(e && t), l = !!(a && s);
  class o {
    constructor(c, g = {}) {
      if (c === null || typeof c > "u" || typeof c == "object" && !c.toString)
        throw new Error(`PostCSS received ${c} instead of CSS string`);
      if (this.css = c.toString(), this.css[0] === "\uFEFF" || this.css[0] === "￾" ? (this.hasBOM = !0, this.css = this.css.slice(1)) : this.hasBOM = !1, g.from && (!l || /^\w+:\/\//.test(g.from) || s(g.from) ? this.file = g.from : this.file = a(g.from)), l && h) {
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
      let S, x, w;
      if (g && typeof g == "object") {
        let C = g, O = v;
        if (typeof C.offset == "number") {
          let M = this.fromOffset(C.offset);
          g = M.line, v = M.col;
        } else
          g = C.line, v = C.column;
        if (typeof O.offset == "number") {
          let M = this.fromOffset(O.offset);
          x = M.line, w = M.col;
        } else
          x = O.line, w = O.column;
      } else if (!v) {
        let C = this.fromOffset(g);
        g = C.line, v = C.col;
      }
      let y = this.origin(g, v, x, w);
      return y ? S = new u(
        c,
        y.endLine === void 0 ? y.line : { column: y.column, line: y.line },
        y.endLine === void 0 ? y.column : { column: y.endColumn, line: y.endLine },
        y.source,
        y.file,
        b.plugin
      ) : S = new u(
        c,
        x === void 0 ? g : { column: v, line: g },
        x === void 0 ? v : { column: w, line: x },
        this.css,
        this.file,
        b.plugin
      ), S.input = { column: v, endColumn: w, endLine: x, line: g, source: this.css }, this.file && (i && (S.input.url = i(this.file).toString()), S.input.file = this.file), S;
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
        for (let w = 0, y = S.length; w < y; w++)
          v[w] = x, x += S[w].length + 1;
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
      let w;
      typeof v == "number" && (w = S.originalPositionFor({ column: b, line: v }));
      let y;
      s(x.source) ? y = i(x.source) : y = new URL(
        x.source,
        this.map.consumer().sourceRoot || i(this.map.mapFile)
      );
      let C = {
        column: x.column,
        endColumn: w && w.column,
        endLine: w && w.line,
        line: x.line,
        url: y.toString()
      };
      if (y.protocol === "file:")
        if (r)
          C.file = r(y);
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
function Sn() {
  if (Ls) return $t;
  Ls = 1;
  let { SourceMapConsumer: e, SourceMapGenerator: t } = he, { dirname: r, relative: i, resolve: s, sep: a } = he, { pathToFileURL: f } = he, d = bt(), u = !!(e && t), p = !!(r && s && i && a);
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
        let o = this.toUrl(this.path(l.file)), m = l.root || r(l.file), c;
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
          let w = S.parent || { raws: {} };
          (!(S.type === "decl" || S.type === "atrule" && !S.nodes) || S !== w.last || w.raws.semicolon) && (S.source && S.source.end ? (c.source = this.sourcePath(S), c.original.line = S.source.end.line, c.original.column = S.source.end.column - 1, c.generated.line = l, c.generated.column = o - 2, this.map.addMapping(c)) : (c.source = m, c.original.line = 1, c.original.column = 0, c.generated.line = l, c.generated.column = o - 1, this.map.addMapping(c)));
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
      let m = this.opts.to ? r(this.opts.to) : ".";
      typeof this.mapOpts.annotation == "string" && (m = r(s(m, this.mapOpts.annotation)));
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
  let { isClean: e, my: t } = Kr(), r = wt(), i = St(), s = yt(), a, f, d, u;
  function p(l) {
    return l.map((o) => (o.nodes && (o.nodes = p(o.nodes)), delete o.source, o));
  }
  function n(l) {
    if (l[e] = !1, l.proxyOf.nodes)
      for (let o of l.proxyOf.nodes)
        n(o);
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
    l.type === "atrule" ? Object.setPrototypeOf(l, d.prototype) : l.type === "rule" ? Object.setPrototypeOf(l, f.prototype) : l.type === "decl" ? Object.setPrototypeOf(l, r.prototype) : l.type === "comment" ? Object.setPrototypeOf(l, i.prototype) : l.type === "root" && Object.setPrototypeOf(l, u.prototype), l[t] = !0, l.nodes && l.nodes.forEach((o) => {
      h.rebuild(o);
    });
  }, Bt;
}
var zt, _s;
function Xr() {
  if (_s) return zt;
  _s = 1;
  let e = Oe(), t, r;
  class i extends e {
    constructor(a) {
      super({ type: "document", ...a }), this.nodes || (this.nodes = []);
    }
    toResult(a = {}) {
      return new t(new r(), this, a).stringify();
    }
  }
  return i.registerLazyResult = (s) => {
    t = s;
  }, i.registerProcessor = (s) => {
    r = s;
  }, zt = i, i.default = i, zt;
}
var Wt, Ds;
function vn() {
  if (Ds) return Wt;
  Ds = 1;
  let e = {};
  return Wt = function(r) {
    e[r] || (e[r] = !0, typeof console < "u" && console.warn && console.warn(r));
  }, Wt;
}
var jt, Us;
function Cn() {
  if (Us) return jt;
  Us = 1;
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
var qt, $s;
function Qr() {
  if ($s) return qt;
  $s = 1;
  let e = Cn();
  class t {
    constructor(i, s, a) {
      this.processor = i, this.messages = [], this.root = s, this.opts = a, this.css = void 0, this.map = void 0;
    }
    toString() {
      return this.css;
    }
    warn(i, s = {}) {
      s.plugin || this.lastPlugin && this.lastPlugin.postcssPlugin && (s.plugin = this.lastPlugin.postcssPlugin);
      let a = new e(i, s);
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
function ya() {
  if (Fs) return Ht;
  Fs = 1;
  const e = 39, t = 34, r = 92, i = 47, s = 10, a = 32, f = 12, d = 9, u = 13, p = 91, n = 93, h = 40, l = 41, o = 123, m = 125, c = 59, g = 42, v = 58, b = 64, S = /[\t\n\f\r "#'()/;[\\\]{}]/g, x = /[\t\n\f\r !"#'():;@[\\\]{}]|\/(?=\*)/g, w = /.[\r\n"'(/\\]/, y = /[\da-f]/i;
  return Ht = function(O, M = {}) {
    let E = O.css.valueOf(), k = M.ignoreErrors, N, R, Y, ee, $, U, V, Q, J, F, we = E.length, I = 0, pe = [], le = [];
    function Fe() {
      return I;
    }
    function te(L) {
      throw O.error("Unclosed " + L, I);
    }
    function ce() {
      return le.length === 0 && I >= we;
    }
    function xe(L) {
      if (le.length) return le.pop();
      if (I >= we) return;
      let K = L ? L.ignoreUnclosed : !1;
      switch (N = E.charCodeAt(I), N) {
        case s:
        case a:
        case d:
        case u:
        case f: {
          R = I;
          do
            R += 1, N = E.charCodeAt(R);
          while (N === a || N === s || N === d || N === u || N === f);
          F = ["space", E.slice(I, R)], I = R - 1;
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
          F = [B, B, I];
          break;
        }
        case h: {
          if (Q = pe.length ? pe.pop()[1] : "", J = E.charCodeAt(I + 1), Q === "url" && J !== e && J !== t && J !== a && J !== s && J !== d && J !== f && J !== u) {
            R = I;
            do {
              if (U = !1, R = E.indexOf(")", R + 1), R === -1)
                if (k || K) {
                  R = I;
                  break;
                } else
                  te("bracket");
              for (V = R; E.charCodeAt(V - 1) === r; )
                V -= 1, U = !U;
            } while (U);
            F = ["brackets", E.slice(I, R + 1), I, R], I = R;
          } else
            R = E.indexOf(")", I + 1), ee = E.slice(I, R + 1), R === -1 || w.test(ee) ? F = ["(", "(", I] : (F = ["brackets", ee, I, R], I = R);
          break;
        }
        case e:
        case t: {
          Y = N === e ? "'" : '"', R = I;
          do {
            if (U = !1, R = E.indexOf(Y, R + 1), R === -1)
              if (k || K) {
                R = I + 1;
                break;
              } else
                te("string");
            for (V = R; E.charCodeAt(V - 1) === r; )
              V -= 1, U = !U;
          } while (U);
          F = ["string", E.slice(I, R + 1), I, R], I = R;
          break;
        }
        case b: {
          S.lastIndex = I + 1, S.test(E), S.lastIndex === 0 ? R = E.length - 1 : R = S.lastIndex - 2, F = ["at-word", E.slice(I, R + 1), I, R], I = R;
          break;
        }
        case r: {
          for (R = I, $ = !0; E.charCodeAt(R + 1) === r; )
            R += 1, $ = !$;
          if (N = E.charCodeAt(R + 1), $ && N !== i && N !== a && N !== s && N !== d && N !== u && N !== f && (R += 1, y.test(E.charAt(R)))) {
            for (; y.test(E.charAt(R + 1)); )
              R += 1;
            E.charCodeAt(R + 1) === a && (R += 1);
          }
          F = ["word", E.slice(I, R + 1), I, R], I = R;
          break;
        }
        default: {
          N === i && E.charCodeAt(I + 1) === g ? (R = E.indexOf("*/", I + 2) + 1, R === 0 && (k || K ? R = E.length : te("comment")), F = ["comment", E.slice(I, R + 1), I, R], I = R) : (x.lastIndex = I + 1, x.test(E), x.lastIndex === 0 ? R = E.length - 1 : R = x.lastIndex - 2, F = ["word", E.slice(I, R + 1), I, R], pe.push(F), I = R);
          break;
        }
      }
      return I++, F;
    }
    function be(L) {
      le.push(L);
    }
    return {
      back: be,
      endOfFile: ce,
      nextToken: xe,
      position: Fe
    };
  }, Ht;
}
var Gt, Bs;
function Zr() {
  if (Bs) return Gt;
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
  return Gt = t, t.default = t, e.registerAtRule(t), Gt;
}
var Vt, zs;
function Ge() {
  if (zs) return Vt;
  zs = 1;
  let e = Oe(), t, r;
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
      return new t(new r(), this, a).stringify();
    }
  }
  return i.registerLazyResult = (s) => {
    t = s;
  }, i.registerProcessor = (s) => {
    r = s;
  }, Vt = i, i.default = i, e.registerRoot(i), Vt;
}
var Jt, Ws;
function xn() {
  if (Ws) return Jt;
  Ws = 1;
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
      let s = [], a = "", f = !1, d = 0, u = !1, p = "", n = !1;
      for (let h of t)
        n ? n = !1 : h === "\\" ? n = !0 : u ? h === p && (u = !1) : h === '"' || h === "'" ? (u = !0, p = h) : h === "(" ? d += 1 : h === ")" ? d > 0 && (d -= 1) : d === 0 && r.includes(h) && (f = !0), f ? (a !== "" && s.push(a.trim()), a = "", f = !1) : a += h;
      return (i || a !== "") && s.push(a.trim()), s;
    }
  };
  return Jt = e, e.default = e, Jt;
}
var Yt, js;
function es() {
  if (js) return Yt;
  js = 1;
  let e = Oe(), t = xn();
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
  return Yt = r, r.default = r, e.registerRule(r), Yt;
}
var Kt, qs;
function wa() {
  if (qs) return Kt;
  qs = 1;
  let e = wt(), t = ya(), r = St(), i = Zr(), s = Ge(), a = es();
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
      this.input = n, this.root = new s(), this.current = this.root, this.spaces = "", this.semicolon = !1, this.createTokenizer(), this.root.source = { input: n, start: { column: 1, line: 1, offset: 0 } };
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
      let h = new r();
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
          for (let w = b; w > 0; w--) {
            let y = S[w][0];
            if (x.trim().indexOf("!") === 0 && y !== "space")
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
      for (let w = 0; w < g; w += 1)
        m = l[w], c = m[0], c === "space" && w === g - 1 && !o ? b = !1 : c === "comment" ? (x = l[w - 1] ? l[w - 1][0] : "empty", S = l[w + 1] ? l[w + 1][0] : "empty", !f[x] && !f[S] ? v.slice(-1) === "," ? b = !1 : v += m[1] : b = !1) : v += m[1];
      if (!b) {
        let w = l.reduce((y, C) => y + C[1], "");
        n.raws[h] = { raw: w, value: v };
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
  let e = Oe(), t = wa(), r = bt();
  function i(s, a) {
    let f = new r(s, a), d = new t(f);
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
var Qt, Gs;
function Rn() {
  if (Gs) return Qt;
  Gs = 1;
  let { isClean: e, my: t } = Kr(), r = Sn(), i = gt(), s = Oe(), a = Xr(), f = vn(), d = Qr(), u = ts(), p = Ge();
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
    let w = !1, y = n[x.type];
    return x.type === "decl" ? w = x.prop.toLowerCase() : x.type === "atrule" && (w = x.name.toLowerCase()), w && x.append ? [
      y,
      y + "-" + w,
      o,
      y + "Exit",
      y + "Exit-" + w
    ] : w ? [y, y + "-" + w, y + "Exit", y + "Exit-" + w] : x.append ? [y, o, y + "Exit"] : [y, y + "Exit"];
  }
  function g(x) {
    let w;
    return x.type === "document" ? w = ["Document", o, "DocumentExit"] : x.type === "root" ? w = ["Root", o, "RootExit"] : w = c(x), {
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
      else if (y instanceof S || y instanceof d)
        O = v(y.root), y.map && (typeof C.map > "u" && (C.map = {}), C.map.inline || (C.map.inline = !1), C.map.prev = y.map);
      else {
        let M = u;
        C.syntax && (M = C.syntax.parse), C.parser && (M = C.parser), M.parse && (M = M.parse);
        try {
          O = M(y, C);
        } catch (E) {
          this.processed = !0, this.error = E;
        }
        O && !O[t] && s.rebuild(O);
      }
      this.result = new d(w, O, C), this.helpers = { ...b, postcss: b, result: this.result }, this.plugins = this.processor.plugins.map((M) => typeof M == "object" && M.prepare ? { ...M, ...M.prepare(this.result) } : M);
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
          let O = C.postcssPlugin, M = C.postcssVersion, E = this.result.processor.version, k = M.split("."), N = E.split(".");
          (k[0] !== N[0] || parseInt(k[1]) > parseInt(N[1])) && console.error(
            "Unknown error from PostCSS plugin. Your current PostCSS version is " + E + ", but " + O + " uses " + M + ". Perhaps this is the source of the error below."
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
            if (!h[C] && /^[A-Z]/.test(C))
              throw new Error(
                `Unknown event ${C} in ${y.postcssPlugin}. Try to update PostCSS (${this.processor.version} now).`
              );
            if (!l[C])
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
        if (m(C))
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
            if (m(C))
              try {
                await C;
              } catch (O) {
                let M = y[y.length - 1].node;
                throw this.handleError(O, M);
              }
          }
        }
        if (this.listeners.OnceExit)
          for (let [y, C] of this.listeners.OnceExit) {
            this.result.lastPlugin = y;
            try {
              if (w.type === "document") {
                let O = w.nodes.map(
                  (M) => C(M, this.helpers)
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
      let w = this.result.opts, y = i;
      w.syntax && (y = w.syntax.stringify), w.stringifier && (y = w.stringifier), y.stringify && (y = y.stringify);
      let O = new r(y, this.result.root, this.result.opts).generate();
      return this.result.css = O[0], this.result.map = O[1], this.result;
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
      for (let [C, O] of w) {
        this.result.lastPlugin = C;
        let M;
        try {
          M = O(y, this.helpers);
        } catch (E) {
          throw this.handleError(E, y.proxyOf);
        }
        if (y.type !== "root" && y.type !== "document" && !y.parent)
          return !0;
        if (m(M))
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
      let M = y.events;
      for (; y.eventIndex < M.length; ) {
        let E = M[y.eventIndex];
        if (y.eventIndex += 1, E === o) {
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
        if (C === o)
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
  }, Qt = S, S.default = S, p.registerLazyResult(S), a.registerLazyResult(S), Qt;
}
var Zt, Vs;
function ba() {
  if (Vs) return Zt;
  Vs = 1;
  let e = Sn(), t = gt(), r = vn(), i = ts();
  const s = Qr();
  class a {
    constructor(d, u, p) {
      u = u.toString(), this.stringified = !1, this._processor = d, this._css = u, this._opts = p, this._map = void 0;
      let n, h = t;
      this.result = new s(this._processor, n, this._opts), this.result.css = u;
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
      return process.env.NODE_ENV !== "production" && ("from" in this._opts || r(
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
function Sa() {
  if (Js) return er;
  Js = 1;
  let e = ba(), t = Rn(), r = Xr(), i = Ge();
  class s {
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
  return er = s, s.default = s, i.registerProcessor(s), r.registerProcessor(s), er;
}
var tr, Ys;
function va() {
  if (Ys) return tr;
  Ys = 1;
  let e = wt(), t = bn(), r = St(), i = Zr(), s = bt(), a = Ge(), f = es();
  function d(u, p) {
    if (Array.isArray(u)) return u.map((l) => d(l));
    let { inputs: n, ...h } = u;
    if (n) {
      p = [];
      for (let l of n) {
        let o = { ...l, __proto__: s.prototype };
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
      return new r(h);
    if (h.type === "atrule")
      return new i(h);
    throw new Error("Unknown node type: " + u.type);
  }
  return tr = d, d.default = d, tr;
}
var rr, Ks;
function Ca() {
  if (Ks) return rr;
  Ks = 1;
  let e = Yr(), t = wt(), r = Rn(), i = Oe(), s = Sa(), a = gt(), f = va(), d = Xr(), u = Cn(), p = St(), n = Zr(), h = Qr(), l = bt(), o = ts(), m = xn(), c = es(), g = Ge(), v = yt();
  function b(...S) {
    return S.length === 1 && Array.isArray(S[0]) && (S = S[0]), new s(S);
  }
  return b.plugin = function(x, w) {
    let y = !1;
    function C(...M) {
      console && console.warn && !y && (y = !0, console.warn(
        x + `: postcss.plugin was deprecated. Migration guide:
https://evilmartians.com/chronicles/postcss-8-plugin-migration`
      ), process.env.LANG && process.env.LANG.startsWith("cn") && console.warn(
        x + `: 里面 postcss.plugin 被弃用. 迁移指南:
https://www.w3ctech.com/topic/2226`
      ));
      let E = w(...M);
      return E.postcssPlugin = x, E.postcssVersion = new s().version, E;
    }
    let O;
    return Object.defineProperty(C, "postcss", {
      get() {
        return O || (O = C()), O;
      }
    }), C.process = function(M, E, k) {
      return b([C(k)]).process(M, E);
    }, C;
  }, b.stringify = a, b.parse = o, b.fromJSON = f, b.list = m, b.comment = (S) => new p(S), b.atRule = (S) => new n(S), b.decl = (S) => new t(S), b.rule = (S) => new c(S), b.root = (S) => new g(S), b.document = (S) => new d(S), b.CssSyntaxError = e, b.Declaration = t, b.Container = i, b.Processor = s, b.Document = d, b.Comment = p, b.Warning = u, b.AtRule = n, b.Result = h, b.Input = l, b.Rule = c, b.Root = g, b.Node = v, r.registerPostcss(b), rr = b, b.default = b, rr;
}
var xa = Ca();
const j = /* @__PURE__ */ fa(xa);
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
var Ra = Object.defineProperty, Oa = (e, t, r) => t in e ? Ra(e, t, { enumerable: !0, configurable: !0, writable: !0, value: r }) : e[t] = r, ue = (e, t, r) => Oa(e, typeof t != "symbol" ? t + "" : t, r);
Date.now().toString();
function Ea(e) {
  return e && e.__esModule && Object.prototype.hasOwnProperty.call(e, "default") ? e.default : e;
}
function Ma(e) {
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
var tt = { exports: {} }, Xs;
function Ia() {
  if (Xs) return tt.exports;
  Xs = 1;
  var e = String, t = function() {
    return { isColorSupported: !1, reset: e, bold: e, dim: e, italic: e, underline: e, inverse: e, hidden: e, strikethrough: e, black: e, red: e, green: e, yellow: e, blue: e, magenta: e, cyan: e, white: e, gray: e, bgBlack: e, bgRed: e, bgGreen: e, bgYellow: e, bgBlue: e, bgMagenta: e, bgCyan: e, bgWhite: e };
  };
  return tt.exports = t(), tt.exports.createColors = t, tt.exports;
}
const Aa = {}, Na = /* @__PURE__ */ Object.freeze(/* @__PURE__ */ Object.defineProperty({
  __proto__: null,
  default: Aa
}, Symbol.toStringTag, { value: "Module" })), de = /* @__PURE__ */ Ma(Na);
var sr, Qs;
function rs() {
  if (Qs) return sr;
  Qs = 1;
  let e = /* @__PURE__ */ Ia(), t = de;
  class r extends Error {
    constructor(s, a, f, d, u, p) {
      super(s), this.name = "CssSyntaxError", this.reason = s, u && (this.file = u), d && (this.source = d), p && (this.plugin = p), typeof a < "u" && typeof f < "u" && (typeof a == "number" ? (this.line = a, this.column = f) : (this.line = a.line, this.column = a.column, this.endLine = f.line, this.endColumn = f.column)), this.setMessage(), Error.captureStackTrace && Error.captureStackTrace(this, r);
    }
    setMessage() {
      this.message = this.plugin ? this.plugin + ": " : "", this.message += this.file ? this.file : "<css input>", typeof this.line < "u" && (this.message += ":" + this.line + ":" + this.column), this.message += ": " + this.reason;
    }
    showSourceCode(s) {
      if (!this.source) return "";
      let a = this.source;
      s == null && (s = e.isColorSupported), t && s && (a = t(a));
      let f = a.split(/\r?\n/), d = Math.max(this.line - 3, 0), u = Math.min(this.line + 2, f.length), p = String(u).length, n, h;
      if (s) {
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
      let s = this.showSourceCode();
      return s && (s = `

` + s + `
`), this.name + ": " + this.message + s;
    }
  }
  return sr = r, r.default = r, sr;
}
var rt = {}, Zs;
function ss() {
  return Zs || (Zs = 1, rt.isClean = Symbol("isClean"), rt.my = Symbol("my")), rt;
}
var ir, ei;
function On() {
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
  class r {
    constructor(s) {
      this.builder = s;
    }
    atrule(s, a) {
      let f = "@" + s.name, d = s.params ? this.rawValue(s, "params") : "";
      if (typeof s.raws.afterName < "u" ? f += s.raws.afterName : d && (f += " "), s.nodes)
        this.block(s, f + d);
      else {
        let u = (s.raws.between || "") + (a ? ";" : "");
        this.builder(f + d + u, s);
      }
    }
    beforeAfter(s, a) {
      let f;
      s.type === "decl" ? f = this.raw(s, null, "beforeDecl") : s.type === "comment" ? f = this.raw(s, null, "beforeComment") : a === "before" ? f = this.raw(s, null, "beforeRule") : f = this.raw(s, null, "beforeClose");
      let d = s.parent, u = 0;
      for (; d && d.type !== "root"; )
        u += 1, d = d.parent;
      if (f.includes(`
`)) {
        let p = this.raw(s, null, "indent");
        if (p.length)
          for (let n = 0; n < u; n++) f += p;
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
        let u = s.nodes[d], p = this.raw(u, "before");
        p && this.builder(p), this.stringify(u, a !== d || f);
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
        this[n] ? d = this[n](p, s) : p.walk((h) => {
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
          let u = f.raws.before.split(`
`);
          return a = u[u.length - 1], a = a.replace(/\S/g, ""), !1;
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
  return ir = r, r.default = r, ir;
}
var nr, ti;
function vt() {
  if (ti) return nr;
  ti = 1;
  let e = On();
  function t(r, i) {
    new e(i).stringify(r);
  }
  return nr = t, t.default = t, nr;
}
var or, ri;
function Ct() {
  if (ri) return or;
  ri = 1;
  let { isClean: e, my: t } = ss(), r = rs(), i = On(), s = vt();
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
    toString(u = s) {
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
function ka() {
  if (ii) return lr;
  ii = 1;
  let e = "useandom-26T198340PX75pxJACKVERYMINDBUSHWOLF_GQZbfghjklqvwyzrict";
  return lr = { nanoid: (i = 21) => {
    let s = "", a = i;
    for (; a--; )
      s += e[Math.random() * 64 | 0];
    return s;
  }, customAlphabet: (i, s = 21) => (a = s) => {
    let f = "", d = a;
    for (; d--; )
      f += i[Math.random() * i.length | 0];
    return f;
  } }, lr;
}
var ur, ni;
function En() {
  if (ni) return ur;
  ni = 1;
  let { SourceMapConsumer: e, SourceMapGenerator: t } = de, { existsSync: r, readFileSync: i } = de, { dirname: s, join: a } = de;
  function f(u) {
    return Buffer ? Buffer.from(u, "base64").toString() : window.atob(u);
  }
  class d {
    constructor(p, n) {
      if (n.map === !1) return;
      this.loadAnnotation(p), this.inline = this.startWith(this.annotation, "data:");
      let h = n.map ? n.map.prev : void 0, l = this.loadMap(n.from, h);
      !this.mapFile && n.from && (this.mapFile = n.from), this.mapFile && (this.root = s(this.mapFile)), l && (this.text = l);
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
          return p && (h = a(s(p), h)), this.loadFile(h);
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
  let { SourceMapConsumer: e, SourceMapGenerator: t } = de, { fileURLToPath: r, pathToFileURL: i } = de, { isAbsolute: s, resolve: a } = de, { nanoid: f } = /* @__PURE__ */ ka(), d = de, u = rs(), p = En(), n = Symbol("fromOffsetCache"), h = !!(e && t), l = !!(a && s);
  class o {
    constructor(c, g = {}) {
      if (c === null || typeof c > "u" || typeof c == "object" && !c.toString)
        throw new Error(`PostCSS received ${c} instead of CSS string`);
      if (this.css = c.toString(), this.css[0] === "\uFEFF" || this.css[0] === "￾" ? (this.hasBOM = !0, this.css = this.css.slice(1)) : this.hasBOM = !1, g.from && (!l || /^\w+:\/\//.test(g.from) || s(g.from) ? this.file = g.from : this.file = a(g.from)), l && h) {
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
      let S, x, w;
      if (g && typeof g == "object") {
        let C = g, O = v;
        if (typeof C.offset == "number") {
          let M = this.fromOffset(C.offset);
          g = M.line, v = M.col;
        } else
          g = C.line, v = C.column;
        if (typeof O.offset == "number") {
          let M = this.fromOffset(O.offset);
          x = M.line, w = M.col;
        } else
          x = O.line, w = O.column;
      } else if (!v) {
        let C = this.fromOffset(g);
        g = C.line, v = C.col;
      }
      let y = this.origin(g, v, x, w);
      return y ? S = new u(
        c,
        y.endLine === void 0 ? y.line : { column: y.column, line: y.line },
        y.endLine === void 0 ? y.column : { column: y.endColumn, line: y.endLine },
        y.source,
        y.file,
        b.plugin
      ) : S = new u(
        c,
        x === void 0 ? g : { column: v, line: g },
        x === void 0 ? v : { column: w, line: x },
        this.css,
        this.file,
        b.plugin
      ), S.input = { column: v, endColumn: w, endLine: x, line: g, source: this.css }, this.file && (i && (S.input.url = i(this.file).toString()), S.input.file = this.file), S;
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
        for (let w = 0, y = S.length; w < y; w++)
          v[w] = x, x += S[w].length + 1;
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
      let w;
      typeof v == "number" && (w = S.originalPositionFor({ column: b, line: v }));
      let y;
      s(x.source) ? y = i(x.source) : y = new URL(
        x.source,
        this.map.consumer().sourceRoot || i(this.map.mapFile)
      );
      let C = {
        column: x.column,
        endColumn: w && w.column,
        endLine: w && w.line,
        line: x.line,
        url: y.toString()
      };
      if (y.protocol === "file:")
        if (r)
          C.file = r(y);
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
function Mn() {
  if (ai) return fr;
  ai = 1;
  let { SourceMapConsumer: e, SourceMapGenerator: t } = de, { dirname: r, relative: i, resolve: s, sep: a } = de, { pathToFileURL: f } = de, d = Rt(), u = !!(e && t), p = !!(r && s && i && a);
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
        let o = this.toUrl(this.path(l.file)), m = l.root || r(l.file), c;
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
          let w = S.parent || { raws: {} };
          (!(S.type === "decl" || S.type === "atrule" && !S.nodes) || S !== w.last || w.raws.semicolon) && (S.source && S.source.end ? (c.source = this.sourcePath(S), c.original.line = S.source.end.line, c.original.column = S.source.end.column - 1, c.generated.line = l, c.generated.column = o - 2, this.map.addMapping(c)) : (c.source = m, c.original.line = 1, c.original.column = 0, c.generated.line = l, c.generated.column = o - 1, this.map.addMapping(c)));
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
      let m = this.opts.to ? r(this.opts.to) : ".";
      typeof this.mapOpts.annotation == "string" && (m = r(s(m, this.mapOpts.annotation)));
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
  let { isClean: e, my: t } = ss(), r = xt(), i = Ot(), s = Ct(), a, f, d, u;
  function p(l) {
    return l.map((o) => (o.nodes && (o.nodes = p(o.nodes)), delete o.source, o));
  }
  function n(l) {
    if (l[e] = !1, l.proxyOf.nodes)
      for (let o of l.proxyOf.nodes)
        n(o);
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
    l.type === "atrule" ? Object.setPrototypeOf(l, d.prototype) : l.type === "rule" ? Object.setPrototypeOf(l, f.prototype) : l.type === "decl" ? Object.setPrototypeOf(l, r.prototype) : l.type === "comment" ? Object.setPrototypeOf(l, i.prototype) : l.type === "root" && Object.setPrototypeOf(l, u.prototype), l[t] = !0, l.nodes && l.nodes.forEach((o) => {
      h.rebuild(o);
    });
  }, dr;
}
var pr, ci;
function is() {
  if (ci) return pr;
  ci = 1;
  let e = Ee(), t, r;
  class i extends e {
    constructor(a) {
      super({ type: "document", ...a }), this.nodes || (this.nodes = []);
    }
    toResult(a = {}) {
      return new t(new r(), this, a).stringify();
    }
  }
  return i.registerLazyResult = (s) => {
    t = s;
  }, i.registerProcessor = (s) => {
    r = s;
  }, pr = i, i.default = i, pr;
}
var mr, fi;
function In() {
  if (fi) return mr;
  fi = 1;
  let e = {};
  return mr = function(r) {
    e[r] || (e[r] = !0, typeof console < "u" && console.warn && console.warn(r));
  }, mr;
}
var gr, hi;
function An() {
  if (hi) return gr;
  hi = 1;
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
var yr, di;
function ns() {
  if (di) return yr;
  di = 1;
  let e = An();
  class t {
    constructor(i, s, a) {
      this.processor = i, this.messages = [], this.root = s, this.opts = a, this.css = void 0, this.map = void 0;
    }
    toString() {
      return this.css;
    }
    warn(i, s = {}) {
      s.plugin || this.lastPlugin && this.lastPlugin.postcssPlugin && (s.plugin = this.lastPlugin.postcssPlugin);
      let a = new e(i, s);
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
function La() {
  if (pi) return wr;
  pi = 1;
  const e = 39, t = 34, r = 92, i = 47, s = 10, a = 32, f = 12, d = 9, u = 13, p = 91, n = 93, h = 40, l = 41, o = 123, m = 125, c = 59, g = 42, v = 58, b = 64, S = /[\t\n\f\r "#'()/;[\\\]{}]/g, x = /[\t\n\f\r !"#'():;@[\\\]{}]|\/(?=\*)/g, w = /.[\r\n"'(/\\]/, y = /[\da-f]/i;
  return wr = function(O, M = {}) {
    let E = O.css.valueOf(), k = M.ignoreErrors, N, R, Y, ee, $, U, V, Q, J, F, we = E.length, I = 0, pe = [], le = [];
    function Fe() {
      return I;
    }
    function te(L) {
      throw O.error("Unclosed " + L, I);
    }
    function ce() {
      return le.length === 0 && I >= we;
    }
    function xe(L) {
      if (le.length) return le.pop();
      if (I >= we) return;
      let K = L ? L.ignoreUnclosed : !1;
      switch (N = E.charCodeAt(I), N) {
        case s:
        case a:
        case d:
        case u:
        case f: {
          R = I;
          do
            R += 1, N = E.charCodeAt(R);
          while (N === a || N === s || N === d || N === u || N === f);
          F = ["space", E.slice(I, R)], I = R - 1;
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
          F = [B, B, I];
          break;
        }
        case h: {
          if (Q = pe.length ? pe.pop()[1] : "", J = E.charCodeAt(I + 1), Q === "url" && J !== e && J !== t && J !== a && J !== s && J !== d && J !== f && J !== u) {
            R = I;
            do {
              if (U = !1, R = E.indexOf(")", R + 1), R === -1)
                if (k || K) {
                  R = I;
                  break;
                } else
                  te("bracket");
              for (V = R; E.charCodeAt(V - 1) === r; )
                V -= 1, U = !U;
            } while (U);
            F = ["brackets", E.slice(I, R + 1), I, R], I = R;
          } else
            R = E.indexOf(")", I + 1), ee = E.slice(I, R + 1), R === -1 || w.test(ee) ? F = ["(", "(", I] : (F = ["brackets", ee, I, R], I = R);
          break;
        }
        case e:
        case t: {
          Y = N === e ? "'" : '"', R = I;
          do {
            if (U = !1, R = E.indexOf(Y, R + 1), R === -1)
              if (k || K) {
                R = I + 1;
                break;
              } else
                te("string");
            for (V = R; E.charCodeAt(V - 1) === r; )
              V -= 1, U = !U;
          } while (U);
          F = ["string", E.slice(I, R + 1), I, R], I = R;
          break;
        }
        case b: {
          S.lastIndex = I + 1, S.test(E), S.lastIndex === 0 ? R = E.length - 1 : R = S.lastIndex - 2, F = ["at-word", E.slice(I, R + 1), I, R], I = R;
          break;
        }
        case r: {
          for (R = I, $ = !0; E.charCodeAt(R + 1) === r; )
            R += 1, $ = !$;
          if (N = E.charCodeAt(R + 1), $ && N !== i && N !== a && N !== s && N !== d && N !== u && N !== f && (R += 1, y.test(E.charAt(R)))) {
            for (; y.test(E.charAt(R + 1)); )
              R += 1;
            E.charCodeAt(R + 1) === a && (R += 1);
          }
          F = ["word", E.slice(I, R + 1), I, R], I = R;
          break;
        }
        default: {
          N === i && E.charCodeAt(I + 1) === g ? (R = E.indexOf("*/", I + 2) + 1, R === 0 && (k || K ? R = E.length : te("comment")), F = ["comment", E.slice(I, R + 1), I, R], I = R) : (x.lastIndex = I + 1, x.test(E), x.lastIndex === 0 ? R = E.length - 1 : R = x.lastIndex - 2, F = ["word", E.slice(I, R + 1), I, R], pe.push(F), I = R);
          break;
        }
      }
      return I++, F;
    }
    function be(L) {
      le.push(L);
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
function Ve() {
  if (gi) return Sr;
  gi = 1;
  let e = Ee(), t, r;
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
      return new t(new r(), this, a).stringify();
    }
  }
  return i.registerLazyResult = (s) => {
    t = s;
  }, i.registerProcessor = (s) => {
    r = s;
  }, Sr = i, i.default = i, e.registerRoot(i), Sr;
}
var vr, yi;
function Nn() {
  if (yi) return vr;
  yi = 1;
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
      let s = [], a = "", f = !1, d = 0, u = !1, p = "", n = !1;
      for (let h of t)
        n ? n = !1 : h === "\\" ? n = !0 : u ? h === p && (u = !1) : h === '"' || h === "'" ? (u = !0, p = h) : h === "(" ? d += 1 : h === ")" ? d > 0 && (d -= 1) : d === 0 && r.includes(h) && (f = !0), f ? (a !== "" && s.push(a.trim()), a = "", f = !1) : a += h;
      return (i || a !== "") && s.push(a.trim()), s;
    }
  };
  return vr = e, e.default = e, vr;
}
var Cr, wi;
function as() {
  if (wi) return Cr;
  wi = 1;
  let e = Ee(), t = Nn();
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
  return Cr = r, r.default = r, e.registerRule(r), Cr;
}
var xr, bi;
function Pa() {
  if (bi) return xr;
  bi = 1;
  let e = xt(), t = La(), r = Ot(), i = os(), s = Ve(), a = as();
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
      this.input = n, this.root = new s(), this.current = this.root, this.spaces = "", this.semicolon = !1, this.createTokenizer(), this.root.source = { input: n, start: { column: 1, line: 1, offset: 0 } };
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
      let h = new r();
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
          for (let w = b; w > 0; w--) {
            let y = S[w][0];
            if (x.trim().indexOf("!") === 0 && y !== "space")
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
      for (let w = 0; w < g; w += 1)
        m = l[w], c = m[0], c === "space" && w === g - 1 && !o ? b = !1 : c === "comment" ? (x = l[w - 1] ? l[w - 1][0] : "empty", S = l[w + 1] ? l[w + 1][0] : "empty", !f[x] && !f[S] ? v.slice(-1) === "," ? b = !1 : v += m[1] : b = !1) : v += m[1];
      if (!b) {
        let w = l.reduce((y, C) => y + C[1], "");
        n.raws[h] = { raw: w, value: v };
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
  let e = Ee(), t = Pa(), r = Rt();
  function i(s, a) {
    let f = new r(s, a), d = new t(f);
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
function kn() {
  if (vi) return Or;
  vi = 1;
  let { isClean: e, my: t } = ss(), r = Mn(), i = vt(), s = Ee(), a = is(), f = In(), d = ns(), u = ls(), p = Ve();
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
    let w = !1, y = n[x.type];
    return x.type === "decl" ? w = x.prop.toLowerCase() : x.type === "atrule" && (w = x.name.toLowerCase()), w && x.append ? [
      y,
      y + "-" + w,
      o,
      y + "Exit",
      y + "Exit-" + w
    ] : w ? [y, y + "-" + w, y + "Exit", y + "Exit-" + w] : x.append ? [y, o, y + "Exit"] : [y, y + "Exit"];
  }
  function g(x) {
    let w;
    return x.type === "document" ? w = ["Document", o, "DocumentExit"] : x.type === "root" ? w = ["Root", o, "RootExit"] : w = c(x), {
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
      else if (y instanceof S || y instanceof d)
        O = v(y.root), y.map && (typeof C.map > "u" && (C.map = {}), C.map.inline || (C.map.inline = !1), C.map.prev = y.map);
      else {
        let M = u;
        C.syntax && (M = C.syntax.parse), C.parser && (M = C.parser), M.parse && (M = M.parse);
        try {
          O = M(y, C);
        } catch (E) {
          this.processed = !0, this.error = E;
        }
        O && !O[t] && s.rebuild(O);
      }
      this.result = new d(w, O, C), this.helpers = { ...b, postcss: b, result: this.result }, this.plugins = this.processor.plugins.map((M) => typeof M == "object" && M.prepare ? { ...M, ...M.prepare(this.result) } : M);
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
          let O = C.postcssPlugin, M = C.postcssVersion, E = this.result.processor.version, k = M.split("."), N = E.split(".");
          (k[0] !== N[0] || parseInt(k[1]) > parseInt(N[1])) && console.error(
            "Unknown error from PostCSS plugin. Your current PostCSS version is " + E + ", but " + O + " uses " + M + ". Perhaps this is the source of the error below."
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
            if (!h[C] && /^[A-Z]/.test(C))
              throw new Error(
                `Unknown event ${C} in ${y.postcssPlugin}. Try to update PostCSS (${this.processor.version} now).`
              );
            if (!l[C])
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
        if (m(C))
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
            if (m(C))
              try {
                await C;
              } catch (O) {
                let M = y[y.length - 1].node;
                throw this.handleError(O, M);
              }
          }
        }
        if (this.listeners.OnceExit)
          for (let [y, C] of this.listeners.OnceExit) {
            this.result.lastPlugin = y;
            try {
              if (w.type === "document") {
                let O = w.nodes.map(
                  (M) => C(M, this.helpers)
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
      let w = this.result.opts, y = i;
      w.syntax && (y = w.syntax.stringify), w.stringifier && (y = w.stringifier), y.stringify && (y = y.stringify);
      let O = new r(y, this.result.root, this.result.opts).generate();
      return this.result.css = O[0], this.result.map = O[1], this.result;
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
      for (let [C, O] of w) {
        this.result.lastPlugin = C;
        let M;
        try {
          M = O(y, this.helpers);
        } catch (E) {
          throw this.handleError(E, y.proxyOf);
        }
        if (y.type !== "root" && y.type !== "document" && !y.parent)
          return !0;
        if (m(M))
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
      let M = y.events;
      for (; y.eventIndex < M.length; ) {
        let E = M[y.eventIndex];
        if (y.eventIndex += 1, E === o) {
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
        if (C === o)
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
  }, Or = S, S.default = S, p.registerLazyResult(S), a.registerLazyResult(S), Or;
}
var Er, Ci;
function Ta() {
  if (Ci) return Er;
  Ci = 1;
  let e = Mn(), t = vt(), r = In(), i = ls();
  const s = ns();
  class a {
    constructor(d, u, p) {
      u = u.toString(), this.stringified = !1, this._processor = d, this._css = u, this._opts = p, this._map = void 0;
      let n, h = t;
      this.result = new s(this._processor, n, this._opts), this.result.css = u;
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
      return process.env.NODE_ENV !== "production" && ("from" in this._opts || r(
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
function _a() {
  if (xi) return Mr;
  xi = 1;
  let e = Ta(), t = kn(), r = is(), i = Ve();
  class s {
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
  return Mr = s, s.default = s, i.registerProcessor(s), r.registerProcessor(s), Mr;
}
var Ir, Ri;
function Da() {
  if (Ri) return Ir;
  Ri = 1;
  let e = xt(), t = En(), r = Ot(), i = os(), s = Rt(), a = Ve(), f = as();
  function d(u, p) {
    if (Array.isArray(u)) return u.map((l) => d(l));
    let { inputs: n, ...h } = u;
    if (n) {
      p = [];
      for (let l of n) {
        let o = { ...l, __proto__: s.prototype };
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
      return new r(h);
    if (h.type === "atrule")
      return new i(h);
    throw new Error("Unknown node type: " + u.type);
  }
  return Ir = d, d.default = d, Ir;
}
var Ar, Oi;
function Ua() {
  if (Oi) return Ar;
  Oi = 1;
  let e = rs(), t = xt(), r = kn(), i = Ee(), s = _a(), a = vt(), f = Da(), d = is(), u = An(), p = Ot(), n = os(), h = ns(), l = Rt(), o = ls(), m = Nn(), c = as(), g = Ve(), v = Ct();
  function b(...S) {
    return S.length === 1 && Array.isArray(S[0]) && (S = S[0]), new s(S);
  }
  return b.plugin = function(x, w) {
    let y = !1;
    function C(...M) {
      console && console.warn && !y && (y = !0, console.warn(
        x + `: postcss.plugin was deprecated. Migration guide:
https://evilmartians.com/chronicles/postcss-8-plugin-migration`
      ), process.env.LANG && process.env.LANG.startsWith("cn") && console.warn(
        x + `: 里面 postcss.plugin 被弃用. 迁移指南:
https://www.w3ctech.com/topic/2226`
      ));
      let E = w(...M);
      return E.postcssPlugin = x, E.postcssVersion = new s().version, E;
    }
    let O;
    return Object.defineProperty(C, "postcss", {
      get() {
        return O || (O = C()), O;
      }
    }), C.process = function(M, E, k) {
      return b([C(k)]).process(M, E);
    }, C;
  }, b.stringify = a, b.parse = o, b.fromJSON = f, b.list = m, b.comment = (S) => new p(S), b.atRule = (S) => new n(S), b.decl = (S) => new t(S), b.rule = (S) => new c(S), b.root = (S) => new g(S), b.document = (S) => new d(S), b.CssSyntaxError = e, b.Declaration = t, b.Container = i, b.Processor = s, b.Document = d, b.Comment = p, b.Warning = u, b.AtRule = n, b.Result = h, b.Input = l, b.Rule = c, b.Root = g, b.Node = v, r.registerPostcss(b), Ar = b, b.default = b, Ar;
}
var $a = Ua();
const q = /* @__PURE__ */ Ea($a);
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
    ue(this, "parentElement", null), ue(this, "parentNode", null), ue(this, "ownerDocument"), ue(this, "firstChild", null), ue(this, "lastChild", null), ue(this, "previousSibling", null), ue(this, "nextSibling", null), ue(this, "ELEMENT_NODE", 1), ue(this, "TEXT_NODE", 3), ue(this, "nodeType"), ue(this, "nodeName"), ue(this, "RRNodeType");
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
}, st = {}, Ln = {}, Fa = () => !!globalThis.Zone;
function cs(e) {
  if (st[e])
    return st[e];
  const t = globalThis[e], r = t.prototype, i = e in Ei ? Ei[e] : void 0, s = !!(i && // @ts-expect-error 2345
  i.every(
    (d) => {
      var u, p;
      return !!((p = (u = Object.getOwnPropertyDescriptor(r, d)) == null ? void 0 : u.get) != null && p.toString().includes("[native code]"));
    }
  )), a = e in Mi ? Mi[e] : void 0, f = !!(a && a.every(
    // @ts-expect-error 2345
    (d) => {
      var u;
      return typeof r[d] == "function" && ((u = r[d]) == null ? void 0 : u.toString().includes("[native code]"));
    }
  ));
  if (s && f && !Fa())
    return st[e] = t.prototype, t.prototype;
  try {
    const d = document.createElement("iframe");
    d.style.display = "none", document.body.appendChild(d);
    const u = d.contentWindow;
    if (!u) return t.prototype;
    const p = u[e].prototype;
    if (!p)
      return d.remove(), r;
    const n = navigator.userAgent;
    return n.includes("Safari") && !n.includes("Chrome") ? (d.classList.add("rr-block"), d.setAttribute("__rrwebUntaintedMutationObserver", ""), Ln[e] = () => d.remove()) : d.remove(), st[e] = p;
  } catch {
    return r;
  }
}
const Nr = {};
function ae(e, t, r) {
  var i, s;
  const a = (i = Nr[e]) == null ? void 0 : i[r];
  if (a) return a.call(t);
  const f = cs(e), d = (s = Object.getOwnPropertyDescriptor(
    f,
    r
  )) == null ? void 0 : s.get;
  return d ? ((Nr[e] || (Nr[e] = {}))[r] = d, d.call(t)) : t[r];
}
const kr = {};
function Pn(e, t, r) {
  const i = `${e}.${String(r)}`;
  if (kr[i])
    return kr[i].bind(
      t
    );
  const a = cs(e)[r];
  return typeof a != "function" ? t[r] : (kr[i] = a, a.bind(t));
}
function Ba(e) {
  return ae("Node", e, "ownerDocument");
}
function za(e) {
  return ae("Node", e, "childNodes");
}
function Wa(e) {
  return ae("Node", e, "parentNode");
}
function ja(e) {
  return ae("Node", e, "parentElement");
}
function qa(e) {
  return ae("Node", e, "textContent");
}
function Ha(e) {
  return ae("Node", e, "firstChild");
}
function Ga(e) {
  return ae("Node", e, "lastChild");
}
function Va(e) {
  return ae("Node", e, "nextSibling");
}
function Ja(e) {
  return ae("Node", e, "previousSibling");
}
function Ya(e, t) {
  return Pn("Node", e, "contains")(t);
}
function Ka(e) {
  return Pn("Node", e, "getRootNode")();
}
function Xa(e) {
  return !e || !("host" in e) ? null : ae("ShadowRoot", e, "host");
}
function Qa(e) {
  return e.styleSheets;
}
function Za(e) {
  return !e || !("shadowRoot" in e) ? null : ae("Element", e, "shadowRoot");
}
function el(e, t) {
  return ae("Element", e, "querySelector")(t);
}
function tl(e, t) {
  return ae("Element", e, "querySelectorAll")(t);
}
function Tn() {
  return [
    cs("MutationObserver").constructor,
    Ln.MutationObserver ?? (() => {
    })
  ];
}
let qe = Date.now;
/* @__PURE__ */ /[1-9][0-9]{12}/.test(Date.now().toString()) || (qe = () => (/* @__PURE__ */ new Date()).getTime());
function Me(e, t, r) {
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
  ownerDocument: Ba,
  childNodes: za,
  parentNode: Wa,
  parentElement: ja,
  textContent: qa,
  firstChild: Ha,
  lastChild: Ga,
  nextSibling: Va,
  previousSibling: Ja,
  contains: Ya,
  getRootNode: Ka,
  host: Xa,
  styleSheets: Qa,
  shadowRoot: Za,
  querySelector: el,
  querySelectorAll: tl,
  nowTimestamp: qe,
  mutationObserverCtor: Tn,
  patch: Me
};
function re(e, t, r = document) {
  const i = { capture: !0, passive: !0 };
  return r.addEventListener(e, t, i), () => r.removeEventListener(e, t, i);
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
  get(e, t, r) {
    return t === "map" && console.error(ke), Reflect.get(e, t, r);
  }
}));
function He(e, t, r = {}) {
  let i = null, s = 0;
  return function(...a) {
    const f = Date.now();
    !s && r.leading === !1 && (s = f);
    const d = t - (f - s), u = this;
    d <= 0 || d > t ? (i && (clearTimeout(i), i = null), s = f, e.apply(u, a)) : !i && r.trailing !== !1 && (i = setTimeout(() => {
      s = r.leading === !1 ? 0 : Date.now(), i = null, e.apply(u, a);
    }, d));
  };
}
function Et(e, t, r, i, s = window) {
  const a = s.Object.getOwnPropertyDescriptor(e, t);
  return s.Object.defineProperty(
    e,
    t,
    i ? r : {
      set(f) {
        setTimeout(() => {
          r.set.call(this, f);
        }, 0), a && a.set && a.set.call(this, f);
      }
    }
  ), () => Et(e, t, a || {}, !0);
}
function _n(e) {
  var t, r, i, s;
  const a = e.document;
  return {
    left: a.scrollingElement ? a.scrollingElement.scrollLeft : e.pageXOffset !== void 0 ? e.pageXOffset : a.documentElement.scrollLeft || a?.body && ((t = P.parentElement(a.body)) == null ? void 0 : t.scrollLeft) || ((r = a?.body) == null ? void 0 : r.scrollLeft) || 0,
    top: a.scrollingElement ? a.scrollingElement.scrollTop : e.pageYOffset !== void 0 ? e.pageYOffset : a?.documentElement.scrollTop || a?.body && ((i = P.parentElement(a.body)) == null ? void 0 : i.scrollTop) || ((s = a?.body) == null ? void 0 : s.scrollTop) || 0
  };
}
function Dn() {
  return window.innerHeight || document.documentElement && document.documentElement.clientHeight || document.body && document.body.clientHeight;
}
function Un() {
  return window.innerWidth || document.documentElement && document.documentElement.clientWidth || document.body && document.body.clientWidth;
}
function $n(e) {
  return e ? e.nodeType === e.ELEMENT_NODE ? e : P.parentElement(e) : null;
}
function se(e, t, r, i) {
  if (!e)
    return !1;
  const s = $n(e);
  if (!s)
    return !1;
  try {
    if (typeof t == "string") {
      if (s.classList.contains(t) || i && s.closest("." + t) !== null) return !0;
    } else if (dt(s, t, i)) return !0;
  } catch {
  }
  return !!(r && (s.matches(r) || i && s.closest(r) !== null));
}
function rl(e, t) {
  return t.getId(e) !== -1;
}
function Lr(e, t, r) {
  return e.tagName === "TITLE" && r.headTitleMutations ? !0 : t.getId(e) === ht;
}
function Fn(e, t) {
  if (Be(e))
    return !1;
  const r = t.getId(e);
  if (!t.has(r))
    return !0;
  const i = P.parentNode(e);
  return i && i.nodeType === e.DOCUMENT_NODE ? !1 : i ? Fn(i, t) : !0;
}
function Fr(e) {
  return !!e.changedTouches;
}
function sl(e = window) {
  "NodeList" in e && !e.NodeList.prototype.forEach && (e.NodeList.prototype.forEach = Array.prototype.forEach), "DOMTokenList" in e && !e.DOMTokenList.prototype.forEach && (e.DOMTokenList.prototype.forEach = Array.prototype.forEach);
}
function Bn(e, t) {
  return !!(e.nodeName === "IFRAME" && t.getMeta(e));
}
function zn(e, t) {
  return !!(e.nodeName === "LINK" && e.nodeType === e.ELEMENT_NODE && e.getAttribute && e.getAttribute("rel") === "stylesheet" && t.getMeta(e));
}
function Br(e) {
  return e ? e instanceof us && "shadowRoot" in e ? !!e.shadowRoot : !!P.shadowRoot(e) : !1;
}
class il {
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
function Wn(e) {
  var t;
  let r = null;
  return "getRootNode" in e && ((t = P.getRootNode(e)) == null ? void 0 : t.nodeType) === Node.DOCUMENT_FRAGMENT_NODE && P.host(P.getRootNode(e)) && (r = P.host(P.getRootNode(e))), r;
}
function nl(e) {
  let t = e, r;
  for (; r = Wn(t); )
    t = r;
  return t;
}
function ol(e) {
  const t = P.ownerDocument(e);
  if (!t) return !1;
  const r = nl(e);
  return P.contains(t, r);
}
function jn(e) {
  const t = P.ownerDocument(e);
  return t ? P.contains(t, e) || ol(e) : !1;
}
var D = /* @__PURE__ */ ((e) => (e[e.DomContentLoaded = 0] = "DomContentLoaded", e[e.Load = 1] = "Load", e[e.FullSnapshot = 2] = "FullSnapshot", e[e.IncrementalSnapshot = 3] = "IncrementalSnapshot", e[e.Meta = 4] = "Meta", e[e.Custom = 5] = "Custom", e[e.Plugin = 6] = "Plugin", e[e.Asset = 7] = "Asset", e))(D || {}), T = /* @__PURE__ */ ((e) => (e[e.Mutation = 0] = "Mutation", e[e.MouseMove = 1] = "MouseMove", e[e.MouseInteraction = 2] = "MouseInteraction", e[e.Scroll = 3] = "Scroll", e[e.ViewportResize = 4] = "ViewportResize", e[e.Input = 5] = "Input", e[e.TouchMove = 6] = "TouchMove", e[e.MediaInteraction = 7] = "MediaInteraction", e[e.StyleSheetRule = 8] = "StyleSheetRule", e[e.CanvasMutation = 9] = "CanvasMutation", e[e.Font = 10] = "Font", e[e.Log = 11] = "Log", e[e.Drag = 12] = "Drag", e[e.StyleDeclaration = 13] = "StyleDeclaration", e[e.Selection = 14] = "Selection", e[e.AdoptedStyleSheet = 15] = "AdoptedStyleSheet", e[e.CustomElement = 16] = "CustomElement", e))(T || {}), ie = /* @__PURE__ */ ((e) => (e[e.MouseUp = 0] = "MouseUp", e[e.MouseDown = 1] = "MouseDown", e[e.Click = 2] = "Click", e[e.ContextMenu = 3] = "ContextMenu", e[e.DblClick = 4] = "DblClick", e[e.Focus = 5] = "Focus", e[e.Blur = 6] = "Blur", e[e.TouchStart = 7] = "TouchStart", e[e.TouchMove_Departed = 8] = "TouchMove_Departed", e[e.TouchEnd = 9] = "TouchEnd", e[e.TouchCancel = 10] = "TouchCancel", e))(ie || {}), ye = /* @__PURE__ */ ((e) => (e[e.Mouse = 0] = "Mouse", e[e.Pen = 1] = "Pen", e[e.Touch = 2] = "Touch", e))(ye || {}), Ue = /* @__PURE__ */ ((e) => (e[e["2D"] = 0] = "2D", e[e.WebGL = 1] = "WebGL", e[e.WebGL2 = 2] = "WebGL2", e))(Ue || {}), Le = /* @__PURE__ */ ((e) => (e[e.Play = 0] = "Play", e[e.Pause = 1] = "Pause", e[e.Seeked = 2] = "Seeked", e[e.VolumeChange = 3] = "VolumeChange", e[e.RateChange = 4] = "RateChange", e))(Le || {}), qn = /* @__PURE__ */ ((e) => (e[e.Document = 0] = "Document", e[e.DocumentType = 1] = "DocumentType", e[e.Element = 2] = "Element", e[e.Text = 3] = "Text", e[e.CDATA = 4] = "CDATA", e[e.Comment = 5] = "Comment", e))(qn || {});
const Ai = (e, t) => `${e}@${t}`;
class al {
  constructor() {
    A(this, "frozen", !1), A(this, "locked", !1), A(this, "texts", []), A(this, "attributes", []), A(this, "attributeMap", /* @__PURE__ */ new WeakMap()), A(this, "removes", []), A(this, "mapRemoves", []), A(this, "movedMap", {}), A(this, "addedSet", /* @__PURE__ */ new Set()), A(this, "movedSet", /* @__PURE__ */ new Set()), A(this, "droppedSet", /* @__PURE__ */ new Set()), A(this, "removesSubTreeCache", /* @__PURE__ */ new Set()), A(this, "mutationCb"), A(this, "blockClass"), A(this, "blockSelector"), A(this, "maskTextClass"), A(this, "maskTextSelector"), A(this, "inlineStylesheet"), A(this, "maskInputOptions"), A(this, "maskTextFn"), A(this, "maskInputFn"), A(this, "keepIframeSrcFn"), A(this, "recordCanvas"), A(this, "inlineImages"), A(this, "slimDOMOptions"), A(this, "dataURLOptions"), A(this, "doc"), A(this, "mirror"), A(this, "iframeManager"), A(this, "stylesheetManager"), A(this, "shadowDomManager"), A(this, "canvasManager"), A(this, "processedNodeManager"), A(this, "unattachedDoc"), A(this, "processMutations", (t) => {
      t.forEach(this.processMutation), this.emit();
    }), A(this, "emit", () => {
      if (this.frozen || this.locked)
        return;
      const t = [], r = /* @__PURE__ */ new Set();
      for (; this.mapRemoves.length; )
        this.mirror.removeNodeFromMap(this.mapRemoves.shift());
      for (const l of this.movedSet) {
        const o = P.parentNode(l);
        this.removesSubTreeCache.has(o) && !this.movedSet.has(o) || this.addedSet.add(l);
      }
      let i = null, s = null, a = -1, f = null, d = !1;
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
            if (jn(s) ? (d = Ni(this.droppedSet, s) || this.removesSubTreeCache.has(s), d && Ni(this.movedSet, i) && (d = !1)) : d = !0, this.addedSet.has(P.lastChild(s)))
              i = P.lastChild(s), f = null;
            else
              for (; ; ) {
                if (f = P.nextSibling(i), this.addedSet.has(f)) {
                  i = f;
                  continue;
                }
                break;
              }
            if (a = Be(s) ? this.mirror.getId(Wn(i)) : this.mirror.getId(s), a === -1 && s.nodeType === Node.DOCUMENT_FRAGMENT_NODE) {
              const c = P.host(s);
              a = this.mirror.getId(c);
            }
          }
        }
        if (this.addedSet.delete(i), !s || a === -1) {
          u.add(i);
          continue;
        } else if (d) {
          this.droppedSet.add(i);
          continue;
        }
        let l = !1;
        if (i.nodeType === Node.TEXT_NODE) {
          const c = s.tagName;
          if (c === "TEXTAREA")
            continue;
          c === "STYLE" && r.has(a) && (l = !0);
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
            Bn(c, this.mirror) && this.iframeManager.addIframe(c), zn(c, this.mirror) && this.stylesheetManager.trackLinkElement(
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
        }), r.add(m.id));
      }
      const h = {
        texts: this.texts.map((l) => {
          const o = l.node, m = P.parentNode(o);
          return m && m.tagName === "TEXTAREA" && this.genTextAreaValueMutation(m), {
            id: this.mirror.getId(o),
            value: l.value
          };
        }).filter((l) => !r.has(l.id)).filter((l) => this.mirror.has(l.id)),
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
        }).filter((l) => !r.has(l.id)).filter((l) => this.mirror.has(l.id)),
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
      r.attributes.value = ut({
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
            const r = P.textContent(t.target);
            !se(t.target, this.blockClass, this.blockSelector, !1) && r !== t.oldValue && this.texts.push({
              value: gn(
                t.target,
                this.maskTextClass,
                this.maskTextSelector,
                !0
                // checkAncestors
              ) && r ? this.maskTextFn ? this.maskTextFn(r, $n(t.target)) : r.replace(/[\S]/g, "*") : r,
              node: t.target
            });
            break;
          }
          case "attributes": {
            const r = t.target, i = Ce(r.tagName);
            let s = t.attributeName, a = t.target.getAttribute(s);
            if (s === "value") {
              const d = ct(r);
              a = ut({
                element: r,
                maskInputOptions: this.maskInputOptions,
                tagName: r.tagName,
                type: d,
                value: a,
                maskInputFn: this.maskInputFn
              });
            }
            if (se(t.target, this.blockClass, this.blockSelector, !1) || a === t.oldValue)
              return;
            let f = this.attributeMap.get(t.target);
            if (i === "iframe" && s === "src" && !this.keepIframeSrcFn(a))
              if (!r.contentDocument)
                s = "rr_src";
              else
                return;
            if (f || (f = {
              node: t.target,
              attributes: {},
              styleDiff: {},
              _unchangedStyles: {}
            }, this.attributes.push(f), this.attributeMap.set(t.target, f)), s === "type" && i === "input" && (t.oldValue || "").toLowerCase() === "password" && r.setAttribute("data-rr-is-password", "true"), !mn(i, s))
              if (f.attributes[s] = pn(
                this.doc,
                i,
                Ce(s),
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
                for (const u of Array.from(r.style)) {
                  const p = r.style.getPropertyValue(u), n = r.style.getPropertyPriority(u);
                  p !== d.style.getPropertyValue(u) || n !== d.style.getPropertyPriority(u) ? n === "" ? f.styleDiff[u] = p : f.styleDiff[u] = [p, n] : f._unchangedStyles[u] = [p, n];
                }
                for (const u of Array.from(d.style))
                  r.style.getPropertyValue(u) === "" && (f.styleDiff[u] = !1);
              } else s === "open" && r.tagName === "DIALOG" && (r.matches("dialog:modal") ? f.attributes.rr_open_mode = "modal" : f.attributes.rr_open_mode = "non-modal");
            break;
          }
          case "childList": {
            if (se(t.target, this.blockClass, this.blockSelector, !0))
              return;
            if (t.target.tagName === "TEXTAREA") {
              this.genTextAreaValueMutation(t.target);
              return;
            }
            t.addedNodes.forEach((r) => this.genAdds(r, t.target)), t.removedNodes.forEach((r) => {
              const i = this.mirror.getId(r), s = Be(t.target) ? this.mirror.getId(P.host(t.target)) : this.mirror.getId(t.target);
              se(t.target, this.blockClass, this.blockSelector, !1) || Lr(r, this.mirror, this.slimDOMOptions) || !rl(r, this.mirror) || (this.addedSet.has(r) ? (zr(this.addedSet, r), this.droppedSet.add(r)) : this.addedSet.has(t.target) && i === -1 || Fn(t.target, this.mirror) || (this.movedSet.has(r) && this.movedMap[Ai(i, s)] ? zr(this.movedSet, r) : (this.removes.push({
                parentId: s,
                id: i,
                isShadow: Be(t.target) && ze(t.target) ? !0 : void 0
              }), ll(r, this.removesSubTreeCache))), this.mapRemoves.push(r));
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
          r && this.mirror.hasNode(r) && (i = this.mirror.getId(r)), i && i !== -1 && (this.movedMap[Ai(this.mirror.getId(t), i)] = !0);
        } else
          this.addedSet.add(t), this.droppedSet.delete(t);
        se(t, this.blockClass, this.blockSelector, !1) || (P.childNodes(t).forEach((i) => this.genAdds(i)), Br(t) && P.childNodes(P.shadowRoot(t)).forEach((i) => {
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
function ll(e, t) {
  const r = [e];
  for (; r.length; ) {
    const i = r.pop();
    t.has(i) || (t.add(i), P.childNodes(i).forEach((s) => r.push(s)));
  }
}
function Ni(e, t) {
  return e.size === 0 ? !1 : Hn(e, t);
}
function Hn(e, t) {
  if (e.has(t))
    return !0;
  const r = P.parentNode(t);
  return r ? Hn(e, r) : !1;
}
let We;
function ul(e) {
  We = e;
}
function cl() {
  We = void 0;
}
const _ = (e) => We ? (...r) => {
  try {
    return e(...r);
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
function Gn(e, t) {
  const r = new al();
  Re.push(r), r.init(e);
  const [i, s] = Tn(), a = new i(
    _(r.processMutations.bind(r))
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
function fl({
  mousemoveCb: e,
  sampling: t,
  doc: r,
  mirror: i
}) {
  if (t.mousemove === !1)
    return () => {
    };
  const s = typeof t.mousemove == "number" ? t.mousemove : 50, a = typeof t.mousemoveCallback == "number" ? t.mousemoveCallback : 500;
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
      s,
      {
        trailing: !1
      }
    )
  ), n = [
    re("mousemove", p, r),
    re("touchmove", p, r),
    re("drag", p, r)
  ];
  return _(() => {
    n.forEach((h) => h());
  });
}
function hl({
  mouseInteractionCb: e,
  doc: t,
  mirror: r,
  blockClass: i,
  blockSelector: s,
  sampling: a
}) {
  if (a.mouseInteraction === !1)
    return () => {
    };
  const f = a.mouseInteraction === !0 || a.mouseInteraction === void 0 ? {} : a.mouseInteraction, d = [];
  let u = null;
  const p = (n) => (h) => {
    const l = Je(h);
    if (se(l, i, s, !0))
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
      o === ye.Touch ? ie[n] === ie.MouseDown ? m = "TouchStart" : ie[n] === ie.MouseUp && (m = "TouchEnd") : ye.Pen;
    } else Fr(h) && (o = ye.Touch);
    o !== null ? (u = o, (m.startsWith("Touch") && o === ye.Touch || m.startsWith("Mouse") && o === ye.Mouse) && (o = null)) : ie[n] === ie.Click && (o = u, u = null);
    const c = Fr(h) ? h.changedTouches[0] : h;
    if (!c)
      return;
    const g = r.getId(l), { clientX: v, clientY: b } = c;
    _(e)({
      type: ie[m],
      id: g,
      x: v,
      y: b,
      ...o !== null && { pointerType: o }
    });
  };
  return Object.keys(ie).filter(
    (n) => Number.isNaN(Number(n)) && !n.endsWith("_Departed") && f[n] !== !1
  ).forEach((n) => {
    let h = Ce(n);
    const l = p(n);
    if (window.PointerEvent)
      switch (ie[n]) {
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
    d.push(re(h, l, t));
  }), _(() => {
    d.forEach((n) => n());
  });
}
function Vn({
  scrollCb: e,
  doc: t,
  mirror: r,
  blockClass: i,
  blockSelector: s,
  sampling: a
}) {
  const f = _(
    He(
      _((d) => {
        const u = Je(d);
        if (!u || se(u, i, s, !0))
          return;
        const p = r.getId(u);
        if (u === t && t.defaultView) {
          const n = _n(t.defaultView);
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
  return re("scroll", f, t);
}
function dl({ viewportResizeCb: e }, { win: t }) {
  let r = -1, i = -1;
  const s = _(
    He(
      _(() => {
        const a = Dn(), f = Un();
        (r !== a || i !== f) && (e({
          width: Number(f),
          height: Number(a)
        }), r = a, i = f);
      }),
      200
    )
  );
  return re("resize", s, t);
}
const pl = ["INPUT", "TEXTAREA", "SELECT"], ki = /* @__PURE__ */ new WeakMap();
function ml({
  inputCb: e,
  doc: t,
  mirror: r,
  blockClass: i,
  blockSelector: s,
  ignoreClass: a,
  ignoreSelector: f,
  maskInputOptions: d,
  maskInputFn: u,
  sampling: p,
  userTriggeredOnInput: n
}) {
  function h(b) {
    let S = Je(b);
    const x = b.isTrusted, w = S && S.tagName;
    if (S && w === "OPTION" && (S = P.parentElement(S)), !S || !w || pl.indexOf(w) < 0 || se(S, i, s, !0) || S.classList.contains(a) || f && S.matches(f))
      return;
    let y = S.value, C = !1;
    const O = ct(S) || "";
    O === "radio" || O === "checkbox" ? C = S.checked : (d[w.toLowerCase()] || d[O]) && (y = ut({
      element: S,
      maskInputOptions: d,
      tagName: w,
      type: O,
      value: y,
      maskInputFn: u
    })), l(
      S,
      n ? { text: y, isChecked: C, userTriggered: x } : { text: y, isChecked: C }
    );
    const M = S.name;
    O === "radio" && M && C && t.querySelectorAll(`input[type="radio"][name="${M}"]`).forEach((E) => {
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
      const w = r.getId(b);
      _(e)({
        ...S,
        id: w
      });
    }
  }
  const m = (p.input === "last" ? ["change"] : ["input", "change"]).map(
    (b) => re(b, _(h), t)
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
  function r(i, s) {
    if (it("CSSGroupingRule") && i.parentRule instanceof CSSGroupingRule || it("CSSMediaRule") && i.parentRule instanceof CSSMediaRule || it("CSSSupportsRule") && i.parentRule instanceof CSSSupportsRule || it("CSSConditionRule") && i.parentRule instanceof CSSConditionRule) {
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
function gl({ styleSheetRuleCb: e, mirror: t, stylesheetManager: r }, { win: i }) {
  if (!i.CSSStyleSheet || !i.CSSStyleSheet.prototype)
    return () => {
    };
  const s = i.CSSStyleSheet.prototype.insertRule;
  i.CSSStyleSheet.prototype.insertRule = new Proxy(s, {
    apply: _(
      (n, h, l) => {
        const [o, m] = l, { id: c, styleId: g } = Se(
          h,
          t,
          r.styleMirror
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
          r.styleMirror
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
          r.styleMirror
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
          r.styleMirror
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
              r.styleMirror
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
    i.CSSStyleSheet.prototype.insertRule = s, i.CSSStyleSheet.prototype.deleteRule = a, f && (i.CSSStyleSheet.prototype.replace = f), d && (i.CSSStyleSheet.prototype.replaceSync = d), Object.entries(u).forEach(([n, h]) => {
      h.prototype.insertRule = p[n].insertRule, h.prototype.deleteRule = p[n].deleteRule;
    });
  });
}
function Jn({
  mirror: e,
  stylesheetManager: t
}, r) {
  var i, s, a;
  let f = null;
  r.nodeName === "#document" ? f = e.getId(r) : f = e.getId(P.host(r));
  const d = r.nodeName === "#document" ? (i = r.defaultView) == null ? void 0 : i.Document : (a = (s = r.ownerDocument) == null ? void 0 : s.defaultView) == null ? void 0 : a.ShadowRoot, u = d?.prototype ? Object.getOwnPropertyDescriptor(
    d?.prototype,
    "adoptedStyleSheets"
  ) : void 0;
  return f === null || f === -1 || !d || !u ? () => {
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
function yl({
  styleDeclarationCb: e,
  mirror: t,
  ignoreCSSAttributes: r,
  stylesheetManager: i
}, { win: s }) {
  const a = s.CSSStyleDeclaration.prototype.setProperty;
  s.CSSStyleDeclaration.prototype.setProperty = new Proxy(a, {
    apply: _(
      (d, u, p) => {
        var n;
        const [h, l, o] = p;
        if (r.has(h))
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
  const f = s.CSSStyleDeclaration.prototype.removeProperty;
  return s.CSSStyleDeclaration.prototype.removeProperty = new Proxy(f, {
    apply: _(
      (d, u, p) => {
        var n;
        const [h] = p;
        if (r.has(h))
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
    s.CSSStyleDeclaration.prototype.setProperty = a, s.CSSStyleDeclaration.prototype.removeProperty = f;
  });
}
function wl({
  mediaInteractionCb: e,
  blockClass: t,
  blockSelector: r,
  mirror: i,
  sampling: s,
  doc: a
}) {
  const f = _(
    (u) => He(
      _((p) => {
        const n = Je(p);
        if (!n || se(n, t, r, !0))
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
      s.media || 500
    )
  ), d = [
    re("play", f(Le.Play), a),
    re("pause", f(Le.Pause), a),
    re("seeked", f(Le.Seeked), a),
    re("volumechange", f(Le.VolumeChange), a),
    re("ratechange", f(Le.RateChange), a)
  ];
  return _(() => {
    d.forEach((u) => u());
  });
}
function bl({ fontCb: e, doc: t }) {
  const r = t.defaultView;
  if (!r)
    return () => {
    };
  const i = [], s = /* @__PURE__ */ new WeakMap(), a = r.FontFace;
  r.FontFace = function(u, p, n) {
    const h = new a(u, p, n);
    return s.set(h, {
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
            const p = s.get(u);
            p && (e(p), s.delete(u));
          }),
          0
        ), d.apply(this, [u]);
      };
    }
  );
  return i.push(() => {
    r.FontFace = a;
  }), i.push(f), _(() => {
    i.forEach((d) => d());
  });
}
function Sl(e) {
  const { doc: t, mirror: r, blockClass: i, blockSelector: s, selectionCb: a } = e;
  let f = !0;
  const d = _(() => {
    const u = t.getSelection();
    if (!u || f && u?.isCollapsed) return;
    f = u.isCollapsed || !1;
    const p = [], n = u.rangeCount || 0;
    for (let h = 0; h < n; h++) {
      const l = u.getRangeAt(h), { startContainer: o, startOffset: m, endContainer: c, endOffset: g } = l;
      se(o, i, s, !0) || se(c, i, s, !0) || p.push({
        start: r.getId(o),
        startOffset: m,
        end: r.getId(c),
        endOffset: g
      });
    }
    a({ ranges: p });
  });
  return d(), re("selectionchange", d);
}
function vl({
  doc: e,
  customElementCb: t
}) {
  const r = e.defaultView;
  return !r || !r.customElements ? () => {
  } : Me(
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
function Cl(e, t) {
  const {
    mutationCb: r,
    mousemoveCb: i,
    mouseInteractionCb: s,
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
    t.mutation && t.mutation(...c), r(...c);
  }, e.mousemoveCb = (...c) => {
    t.mousemove && t.mousemove(...c), i(...c);
  }, e.mouseInteractionCb = (...c) => {
    t.mouseInteraction && t.mouseInteraction(...c), s(...c);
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
function xl(e, t = {}) {
  const r = e.doc.defaultView;
  if (!r)
    return () => {
    };
  Cl(e, t);
  let i, s = () => {
  };
  e.recordDOM && ([i, s] = Gn(e, e.doc));
  const a = fl(e), f = hl(e), d = Vn(e), u = dl(e, {
    win: r
  }), p = ml(e), n = wl(e);
  let h = () => {
  }, l = () => {
  }, o = () => {
  }, m = () => {
  };
  e.recordDOM && (h = gl(e, { win: r }), l = Jn(e, e.doc), o = yl(e, {
    win: r
  }), e.collectFonts && (m = bl(e)));
  const c = Sl(e), g = vl(e), v = [];
  for (const b of e.plugins)
    v.push(
      b.observer(b.callback, r, b.options)
    );
  return _(() => {
    Re.forEach((b) => b.reset()), i?.disconnect(), s(), a(), f(), d(), u(), p(), n(), h(), l(), o(), m(), c(), g(), v.forEach((b) => b());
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
  getId(t, r, i, s) {
    const a = i || this.getIdToRemoteIdMap(t), f = s || this.getRemoteIdToIdMap(t);
    let d = a.get(r);
    return d || (d = this.generateIdFn(), a.set(r, d), f.set(d, r)), d;
  }
  getIds(t, r) {
    const i = this.getIdToRemoteIdMap(t), s = this.getRemoteIdToIdMap(t);
    return r.map(
      (a) => this.getId(t, a, i, s)
    );
  }
  getRemoteId(t, r, i) {
    const s = i || this.getRemoteIdToIdMap(t);
    if (typeof r != "number") return r;
    const a = s.get(r);
    return a || -1;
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
class Rl {
  constructor(t) {
    A(this, "iframes", /* @__PURE__ */ new WeakMap()), A(this, "crossOriginIframeMap", /* @__PURE__ */ new WeakMap()), A(this, "crossOriginIframeMirror", new Li(dn)), A(this, "crossOriginIframeStyleMirror"), A(this, "crossOriginIframeRootIdMap", /* @__PURE__ */ new WeakMap()), A(this, "mirror"), A(this, "mutationCb"), A(this, "wrappedEmit"), A(this, "loadListener"), A(this, "stylesheetManager"), A(this, "recordCrossOriginIframes"), this.mutationCb = t.mutationCb, this.wrappedEmit = t.wrappedEmit, this.stylesheetManager = t.stylesheetManager, this.recordCrossOriginIframes = t.recordCrossOriginIframes, this.crossOriginIframeStyleMirror = new Li(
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
              const a = this.crossOriginIframeRootIdMap.get(t);
              a && this.patchRootIdOnNode(s.node, a);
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
    for (const a of s)
      !Array.isArray(r[a]) && typeof r[a] != "number" || (Array.isArray(r[a]) ? r[a] = t.getIds(
        i,
        r[a]
      ) : r[a] = t.getId(i, r[a]));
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
    t.type !== qn.Document && !t.rootId && (t.rootId = r), "childNodes" in t && t.childNodes.forEach((i) => {
      this.patchRootIdOnNode(i, r);
    });
  }
}
class Ol {
  constructor(t) {
    A(this, "shadowDoms", /* @__PURE__ */ new WeakSet()), A(this, "mutationCb"), A(this, "scrollCb"), A(this, "bypassOptions"), A(this, "mirror"), A(this, "restoreHandlers", []), this.mutationCb = t.mutationCb, this.scrollCb = t.scrollCb, this.bypassOptions = t.bypassOptions, this.mirror = t.mirror, this.init();
  }
  init() {
    this.reset(), this.patchAttachShadow(Element, document);
  }
  addShadowRoot(t, r) {
    if (!ze(t) || this.shadowDoms.has(t)) return;
    this.shadowDoms.add(t);
    const [i] = Gn(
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
        Jn(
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
      Me(
        t.prototype,
        "attachShadow",
        function(s) {
          return function(a) {
            const f = s.call(this, a), d = P.shadowRoot(this);
            return d && jn(this) && i.addShadowRoot(d, r), f;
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
var De = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789+/", El = typeof Uint8Array > "u" ? [] : new Uint8Array(256);
for (var ot = 0; ot < De.length; ot++)
  El[De.charCodeAt(ot)] = ot;
var Ml = function(e) {
  var t = new Uint8Array(e), r, i = t.length, s = "";
  for (r = 0; r < i; r += 3)
    s += De[t[r] >> 2], s += De[(t[r] & 3) << 4 | t[r + 1] >> 4], s += De[(t[r + 1] & 15) << 2 | t[r + 2] >> 6], s += De[t[r + 2] & 63];
  return i % 3 === 2 ? s = s.substring(0, s.length - 1) + "=" : i % 3 === 1 && (s = s.substring(0, s.length - 2) + "=="), s;
};
const Pi = /* @__PURE__ */ new Map();
function Il(e, t) {
  let r = Pi.get(e);
  return r || (r = /* @__PURE__ */ new Map(), Pi.set(e, r)), r.has(t) || r.set(t, []), r.get(t);
}
const Yn = (e, t, r) => {
  if (!e || !(Xn(e, t) || typeof e == "object"))
    return;
  const i = e.constructor.name, s = Il(r, i);
  let a = s.indexOf(e);
  return a === -1 && (a = s.length, s.push(e)), a;
};
function at(e, t, r) {
  if (e instanceof Array)
    return e.map((i) => at(i, t, r));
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
    const i = e.constructor.name, s = Ml(e);
    return {
      rr_type: i,
      base64: s
    };
  } else {
    if (e instanceof DataView)
      return {
        rr_type: e.constructor.name,
        args: [
          at(e.buffer, t, r),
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
          args: [at(e.data, t, r), e.width, e.height]
        };
      if (Xn(e, t) || typeof e == "object") {
        const i = e.constructor.name, s = Yn(e, t, r);
        return {
          rr_type: i,
          index: s
        };
      }
    }
  }
  return e;
}
const Kn = (e, t, r) => e.map((i) => at(i, t, r)), Xn = (e, t) => !![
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
function Al(e, t, r, i) {
  const s = [], a = Object.getOwnPropertyNames(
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
            return se(this.canvas, r, i, !0) || setTimeout(() => {
              const n = Kn(p, t, this);
              e(this.canvas, {
                type: Ue["2D"],
                property: f,
                args: n
              });
            }, 0), u.apply(this, p);
          };
        }
      );
      s.push(d);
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
      s.push(d);
    }
  return () => {
    s.forEach((f) => f());
  };
}
function Nl(e) {
  return e === "experimental-webgl" ? "webgl" : e;
}
function Ti(e, t, r, i) {
  const s = [];
  try {
    const a = Me(
      e.HTMLCanvasElement.prototype,
      "getContext",
      function(f) {
        return function(d, ...u) {
          if (!se(this, t, r, !0)) {
            const p = Nl(d);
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
    s.push(a);
  } catch {
    console.error("failed to patch HTMLCanvasElement.prototype.getContext");
  }
  return () => {
    s.forEach((a) => a());
  };
}
function _i(e, t, r, i, s, a) {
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
              if (Yn(l, a, this), "tagName" in this.canvas && !se(this.canvas, i, s, !0)) {
                const o = Kn(h, a, this), m = {
                  type: t,
                  property: u,
                  args: o
                };
                r(this.canvas, m);
              }
              return l;
            };
          }
        );
        f.push(p);
      } catch {
        const p = Et(e, u, {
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
function kl(e, t, r, i) {
  const s = [];
  return typeof t.WebGLRenderingContext < "u" && s.push(
    ..._i(
      t.WebGLRenderingContext.prototype,
      Ue.WebGL,
      e,
      r,
      i,
      t
    )
  ), typeof t.WebGL2RenderingContext < "u" && s.push(
    ..._i(
      t.WebGL2RenderingContext.prototype,
      Ue.WebGL2,
      e,
      r,
      i,
      t
    )
  ), () => {
    s.forEach((a) => a());
  };
}
const Qn = `(function() {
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
`, Di = typeof self < "u" && self.Blob && new Blob([Qn], { type: "text/javascript;charset=utf-8" });
function Ll(e) {
  let t;
  try {
    if (t = Di && (self.URL || self.webkitURL).createObjectURL(Di), !t) throw "";
    const r = new Worker(t, {
      name: e?.name
    });
    return r.addEventListener("error", () => {
      (self.URL || self.webkitURL).revokeObjectURL(t);
    }), r;
  } catch {
    return new Worker(
      "data:text/javascript;charset=utf-8," + encodeURIComponent(Qn),
      {
        name: e?.name
      }
    );
  } finally {
    t && (self.URL || self.webkitURL).revokeObjectURL(t);
  }
}
class Pl {
  constructor(t) {
    A(this, "pendingCanvasMutations", /* @__PURE__ */ new Map()), A(this, "rafStamps", { latestId: 0, invokeId: null }), A(this, "mirror"), A(this, "mutationCb"), A(this, "resetObservers"), A(this, "frozen", !1), A(this, "locked", !1), A(this, "processMutation", (u, p) => {
      (this.rafStamps.invokeId && this.rafStamps.latestId !== this.rafStamps.invokeId || !this.rafStamps.invokeId) && (this.rafStamps.invokeId = this.rafStamps.latestId), this.pendingCanvasMutations.has(u) || this.pendingCanvasMutations.set(u, []), this.pendingCanvasMutations.get(u).push(p);
    });
    const {
      sampling: r = "all",
      win: i,
      blockClass: s,
      blockSelector: a,
      recordCanvas: f,
      dataURLOptions: d
    } = t;
    this.mutationCb = t.mutationCb, this.mirror = t.mirror, f && r === "all" && this.initCanvasMutationObserver(i, s, a), f && typeof r == "number" && this.initCanvasFPSObserver(r, i, s, a, {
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
  initCanvasFPSObserver(t, r, i, s, a) {
    const f = Ti(
      r,
      i,
      s,
      !0
    ), d = /* @__PURE__ */ new Map(), u = new Ll();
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
      return r.document.querySelectorAll("canvas").forEach((c) => {
        se(c, i, s, !0) || m.push(c);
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
  initCanvasMutationObserver(t, r, i) {
    this.startRAFTimestamping(), this.startPendingCanvasMutationFlusher();
    const s = Ti(
      t,
      r,
      i,
      !1
    ), a = Al(
      this.processMutation.bind(this),
      t,
      r,
      i
    ), f = kl(
      this.processMutation.bind(this),
      t,
      r,
      i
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
      const { type: d, ...u } = f;
      return u;
    }), { type: a } = i[0];
    this.mutationCb({ id: r, type: a, commands: s }), this.pendingCanvasMutations.delete(t);
  }
}
class Tl {
  constructor(t) {
    A(this, "trackedLinkElements", /* @__PURE__ */ new WeakSet()), A(this, "mutationCb"), A(this, "adoptedStyleSheetCb"), A(this, "styleMirror", new il()), this.mutationCb = t.mutationCb, this.adoptedStyleSheetCb = t.adoptedStyleSheetCb;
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
    for (const a of t) {
      let f;
      this.styleMirror.has(a) ? f = this.styleMirror.getId(a) : (f = this.styleMirror.add(a), s.push({
        styleId: f,
        rules: Array.from(a.rules || CSSRule, (d, u) => ({
          rule: un(d, a.href),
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
class _l {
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
let G, lt, Pr, mt = !1;
try {
  if (Array.from([1], (e) => e * 2)[0] !== 2) {
    const e = document.createElement("iframe");
    document.body.appendChild(e), Array.from = ((ms = e.contentWindow) == null ? void 0 : ms.Array.from) || Array.from, document.body.removeChild(e);
  }
} catch (e) {
  console.debug("Unable to override Array.from", e);
}
const fe = $o();
function me(e = {}) {
  const {
    emit: t,
    checkoutEveryNms: r,
    checkoutEveryNth: i,
    blockClass: s = "rr-block",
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
    recordDOM: w = !0,
    recordCanvas: y = !1,
    recordCrossOriginIframes: C = !1,
    recordAfter: O = e.recordAfter === "DOMContentLoaded" ? e.recordAfter : "load",
    userTriggeredOnInput: M = !1,
    collectFonts: E = !1,
    inlineImages: k = !1,
    plugins: N,
    keepIframeSrcFn: R = () => !1,
    ignoreCSSAttributes: Y = /* @__PURE__ */ new Set([]),
    errorHandler: ee
  } = e;
  ul(ee);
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
  const V = h === !0 ? {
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
  } : l !== void 0 ? l : { password: !0 }, Q = yn(o);
  sl();
  let J, F = 0;
  const we = (L) => {
    for (const K of N || [])
      K.eventProcessor && (L = K.eventProcessor(L));
    return v && // Disable packing events which will be emitted to parent frames.
    !U && (L = v(L)), L;
  };
  G = (L, K) => {
    var B;
    const H = L;
    if (H.timestamp = qe(), (B = Re[0]) != null && B.isFrozen() && H.type !== D.FullSnapshot && !(H.type === D.IncrementalSnapshot && H.data.source === T.Mutation) && Re.forEach((ne) => ne.unfreeze()), $)
      t?.(we(H), K);
    else if (U) {
      const ne = {
        type: "rrweb",
        event: we(H),
        origin: window.location.origin,
        isCheckout: K
      };
      window.parent.postMessage(ne, "*");
    }
    if (H.type === D.FullSnapshot)
      J = H, F = 0;
    else if (H.type === D.IncrementalSnapshot) {
      if (H.data.source === T.Mutation && H.data.isAttachIframe)
        return;
      F++;
      const ne = i && F >= i, z = r && H.timestamp - J.timestamp > r;
      (ne || z) && lt(!0);
    }
  };
  const I = (L) => {
    G({
      type: D.IncrementalSnapshot,
      data: {
        source: T.Mutation,
        ...L
      }
    });
  }, pe = (L) => G({
    type: D.IncrementalSnapshot,
    data: {
      source: T.Scroll,
      ...L
    }
  }), le = (L) => G({
    type: D.IncrementalSnapshot,
    data: {
      source: T.CanvasMutation,
      ...L
    }
  }), Fe = (L) => G({
    type: D.IncrementalSnapshot,
    data: {
      source: T.AdoptedStyleSheet,
      ...L
    }
  }), te = new Tl({
    mutationCb: I,
    adoptedStyleSheetCb: Fe
  }), ce = new Rl({
    mirror: fe,
    mutationCb: I,
    stylesheetManager: te,
    recordCrossOriginIframes: C,
    wrappedEmit: G
  });
  for (const L of N || [])
    L.getMirror && L.getMirror({
      nodeMirror: fe,
      crossOriginIframeMirror: ce.crossOriginIframeMirror,
      crossOriginIframeStyleMirror: ce.crossOriginIframeStyleMirror
    });
  const xe = new _l();
  Pr = new Pl({
    recordCanvas: y,
    mutationCb: le,
    win: window,
    blockClass: s,
    blockSelector: a,
    mirror: fe,
    sampling: b.canvas,
    dataURLOptions: S
  });
  const be = new Ol({
    mutationCb: I,
    scrollCb: pe,
    bypassOptions: {
      blockClass: s,
      blockSelector: a,
      maskTextClass: u,
      maskTextSelector: p,
      inlineStylesheet: n,
      maskInputOptions: V,
      dataURLOptions: S,
      maskTextFn: c,
      maskInputFn: m,
      recordCanvas: y,
      inlineImages: k,
      sampling: b,
      slimDOMOptions: Q,
      iframeManager: ce,
      stylesheetManager: te,
      canvasManager: Pr,
      keepIframeSrcFn: R,
      processedNodeManager: xe
    },
    mirror: fe
  });
  lt = (L = !1) => {
    if (!w)
      return;
    G(
      {
        type: D.Meta,
        data: {
          href: window.location.href,
          width: Un(),
          height: Dn()
        }
      },
      L
    ), te.reset(), be.init(), Re.forEach((B) => B.lock());
    const K = ca(document, {
      mirror: fe,
      blockClass: s,
      blockSelector: a,
      maskTextClass: u,
      maskTextSelector: p,
      inlineStylesheet: n,
      maskAllInputs: V,
      maskTextFn: c,
      maskInputFn: m,
      slimDOM: Q,
      dataURLOptions: S,
      recordCanvas: y,
      inlineImages: k,
      onSerialize: (B) => {
        Bn(B, fe) && ce.addIframe(B), zn(B, fe) && te.trackLinkElement(B), Br(B) && be.addShadowRoot(P.shadowRoot(B), document);
      },
      onIframeLoad: (B, H) => {
        ce.attachIframe(B, H), be.observeAttachShadow(B);
      },
      onStylesheetLoad: (B, H) => {
        te.attachLinkElement(B, H);
      },
      keepIframeSrcFn: R
    });
    if (!K)
      return console.warn("Failed to snapshot the document");
    G(
      {
        type: D.FullSnapshot,
        data: {
          node: K,
          initialOffset: _n(window)
        }
      },
      L
    ), Re.forEach((B) => B.unlock()), document.adoptedStyleSheets && document.adoptedStyleSheets.length > 0 && te.adoptStyleSheets(
      document.adoptedStyleSheets,
      fe.getId(document)
    );
  };
  try {
    const L = [], K = (H) => {
      var ne;
      return _(xl)(
        {
          mutationCb: I,
          mousemoveCb: (z, Mt) => G({
            type: D.IncrementalSnapshot,
            data: {
              source: Mt,
              positions: z
            }
          }),
          mouseInteractionCb: (z) => G({
            type: D.IncrementalSnapshot,
            data: {
              source: T.MouseInteraction,
              ...z
            }
          }),
          scrollCb: pe,
          viewportResizeCb: (z) => G({
            type: D.IncrementalSnapshot,
            data: {
              source: T.ViewportResize,
              ...z
            }
          }),
          inputCb: (z) => G({
            type: D.IncrementalSnapshot,
            data: {
              source: T.Input,
              ...z
            }
          }),
          mediaInteractionCb: (z) => G({
            type: D.IncrementalSnapshot,
            data: {
              source: T.MediaInteraction,
              ...z
            }
          }),
          styleSheetRuleCb: (z) => G({
            type: D.IncrementalSnapshot,
            data: {
              source: T.StyleSheetRule,
              ...z
            }
          }),
          styleDeclarationCb: (z) => G({
            type: D.IncrementalSnapshot,
            data: {
              source: T.StyleDeclaration,
              ...z
            }
          }),
          canvasMutationCb: le,
          fontCb: (z) => G({
            type: D.IncrementalSnapshot,
            data: {
              source: T.Font,
              ...z
            }
          }),
          selectionCb: (z) => {
            G({
              type: D.IncrementalSnapshot,
              data: {
                source: T.Selection,
                ...z
              }
            });
          },
          customElementCb: (z) => {
            G({
              type: D.IncrementalSnapshot,
              data: {
                source: T.CustomElement,
                ...z
              }
            });
          },
          blockClass: s,
          ignoreClass: f,
          ignoreSelector: d,
          maskTextClass: u,
          maskTextSelector: p,
          maskInputOptions: V,
          inlineStylesheet: n,
          sampling: b,
          recordDOM: w,
          recordCanvas: y,
          inlineImages: k,
          userTriggeredOnInput: M,
          collectFonts: E,
          doc: H,
          maskInputFn: m,
          maskTextFn: c,
          keepIframeSrcFn: R,
          blockSelector: a,
          slimDOMOptions: Q,
          dataURLOptions: S,
          mirror: fe,
          iframeManager: ce,
          stylesheetManager: te,
          shadowDomManager: be,
          processedNodeManager: xe,
          canvasManager: Pr,
          ignoreCSSAttributes: Y,
          plugins: ((ne = N?.filter((z) => z.observer)) == null ? void 0 : ne.map((z) => ({
            observer: z.observer,
            options: z.options,
            callback: (Mt) => G({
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
        L.push(K(H.contentDocument));
      } catch (ne) {
        console.warn(ne);
      }
    });
    const B = () => {
      lt(), L.push(K(document)), mt = !0;
    };
    return ["interactive", "complete"].includes(document.readyState) ? B() : (L.push(
      re("DOMContentLoaded", () => {
        G({
          type: D.DomContentLoaded,
          data: {}
        }), O === "DOMContentLoaded" && B();
      })
    ), L.push(
      re(
        "load",
        () => {
          G({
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
        } catch (ne) {
          String(ne).toLowerCase().includes("cross-origin") || console.warn(ne);
        }
      }), xe.destroy(), mt = !1, cl();
    };
  } catch (L) {
    console.warn(L);
  }
}
me.addCustomEvent = (e, t) => {
  if (!mt)
    throw new Error("please add custom event after start recording");
  G({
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
const { addCustomEvent: mc } = me, { freezePage: gc } = me, { takeFullSnapshot: yc } = me, Dl = "off";
function Ul(e) {
  const t = {
    "tamp.masking.level": e.maskingLevel,
    "tamp.identity.mode": Dl
  }, r = e.serviceName?.trim(), i = e.environment?.trim(), s = e.version?.trim();
  r && (t["service.name"] = r), i && (t["deployment.environment"] = i), s && (t["service.version"] = s);
  const a = Math.round(e.viewportWidth ?? 0), f = Math.round(e.viewportHeight ?? 0);
  return a > 0 && f > 0 && (t["browser.viewport"] = `${a}x${f}`), t;
}
const $l = "tamp.console", Fl = "tamp.network";
function Bl(e) {
  return e.replace(/[^/]/g, "*");
}
function Ye(e, t, r = !1) {
  try {
    const i = new URL(e, t);
    if (i.protocol !== "http:" && i.protocol !== "https:") return Wl(i);
    const s = r ? Bl(i.pathname) : i.pathname;
    return i.origin === t ? s : `${i.origin}${s}`;
  } catch {
    return "(invalid url)";
  }
}
const zl = /^([\w.+-]+\/[\w.+-]+)\s*[;,]/;
function Wl(e) {
  if (e.protocol === "data:") {
    const t = zl.exec(e.pathname)?.[1];
    return t ? `data:${t.toLowerCase()}` : "data:";
  }
  return e.origin === "null" ? e.protocol : e.protocol === "blob:" ? `blob:${e.origin}` : e.origin;
}
const jl = ["/ingest/replay", "/ingest/client"];
function ql(e, t, r = []) {
  try {
    const i = new URL(e, t);
    return i.origin === t && jl.some((s) => i.pathname.startsWith(s)) ? !1 : !r.some((s) => {
      try {
        const a = new URL(s, t);
        return i.origin === a.origin && i.pathname.startsWith(a.pathname);
      } catch {
        return !1;
      }
    });
  } catch {
    return !0;
  }
}
function Hl(e, t) {
  try {
    const r = new URL(e, t);
    return r.origin === t && r.pathname.startsWith("/api/");
  } catch {
    return !1;
  }
}
function $i(e) {
  return Array.from(e, (t) => t.toString(16).padStart(2, "0")).join("");
}
function Gl(e = (t) => crypto.getRandomValues(new Uint8Array(t))) {
  let t = $i(e(16)), r = $i(e(8));
  return /^0+$/.test(t) && (t = "0".repeat(31) + "1"), /^0+$/.test(r) && (r = "0".repeat(15) + "1"), { header: `00-${t}-${r}-01`, traceId: t };
}
const Vl = /^[\da-f]{2}-([\da-f]{32})-[\da-f]{16}-[\da-f]{2}$/i;
function Jl(e, t, r) {
  const i = e.fetch, s = r.now ?? (() => performance.now()), a = r.mint ?? (() => Gl()), f = async (d, u) => {
    const p = d instanceof Request ? d : new URL(String(d), r.base ?? r.origin), n = new Request(p, u);
    if (!ql(n.url, r.origin, r.unrecorded)) return i(n);
    let h = n.headers.get("traceparent")?.match(Vl)?.[1]?.toLowerCase();
    if (!h && Hl(n.url, r.origin)) {
      const m = a();
      n.headers.set("traceparent", m.header), h = m.traceId;
    }
    const l = { method: n.method.toUpperCase(), url: Ye(n.url, r.origin, r.maskPaths), traceId: h }, o = s();
    try {
      const m = await i(n);
      return Fi(t, { ...l, status: m.status, durationMs: Math.max(0, s() - o) }), m;
    } catch (m) {
      throw Fi(t, { ...l, status: 0, durationMs: Math.max(0, s() - o) }), m;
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
const Yl = ["log", "info", "warn", "error", "debug"], Kl = 200, Xl = 500, Ql = String.raw`[\w.-]*?(?:password|passwd|secret|token|api[_-]?key|authorization|sess(?:ion)?[_-]?id|sid)`, Bi = /^(?:Basic|Bearer|Digest|Negotiate|NTLM)\s+/i, Zl = new RegExp(
  String.raw`(?<![\w.-])(["']?)(${Ql})\1(\s*[:=]\s*)(?:"((?:[^"\\]|\\.)*)"|'([^']*)'|((?:Basic|Bearer|Digest|Negotiate|NTLM)\s+)?([^\s,;"'&}\]]+))`,
  "gi"
);
function eu(e, t, r, i, s, a, f) {
  const d = `${t}${r}${t}${i}`;
  return s !== void 0 ? `${d}"${s.match(Bi)?.[0] ?? ""}[masked]"` : a !== void 0 ? `${d}'${a.match(Bi)?.[0] ?? ""}[masked]'` : `${d}${f ?? ""}[masked]`;
}
const tu = [
  [/\b(https?:\/\/[^\s?#"']+)\?[^\s#"']*/gi, "$1?[query]"],
  [/\bBearer\s+[^\s"']+/gi, "Bearer [token]"],
  [/\beyJ[\w-]+\.[\w-]+\.[\w-]+/g, "[token]"],
  [/[\w.+-]+@[\w-]+(?:\.[\w-]+)+/g, "[email]"],
  [/\b(?:\d[ -]?){12,18}\d\b/g, "[number]"],
  [/[A-Za-z0-9+/_=-]{32,}/g, "[token]"]
];
function $e(e) {
  let t = e.replace(Zl, eu);
  for (const [r, i] of tu) t = t.replace(r, i);
  return t;
}
function zi(e, t) {
  return e.length > t ? e.slice(0, t - 1) + "…" : e;
}
function ru(e) {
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
function su(e) {
  return zi(e.map((t) => zi($e(ru(t)), Kl)).join(" "), Xl);
}
function iu(e, t) {
  const r = /* @__PURE__ */ new Map();
  let i = !1;
  for (const s of Yl) {
    const a = e[s];
    typeof a == "function" && (r.set(s, a), e[s] = (...f) => {
      if (!i) {
        i = !0;
        try {
          t(s, su(f));
        } catch {
        } finally {
          i = !1;
        }
      }
      a.apply(e, f);
    });
  }
  return () => {
    for (const [s, a] of r) e[s] = a;
  };
}
const Wi = 'url("data:,")', ji = '"data:,"', nu = /* @__PURE__ */ new Set(["url", "src"]), ou = /* @__PURE__ */ new Set(["image-set", "-webkit-image-set", "image"]), au = /* @__PURE__ */ new Set(["var", "attr"]);
function je(e) {
  return !e.includes("(") && !e.includes("@") ? e : Zn(e, !1);
}
function Zn(e, t) {
  const r = e.length;
  let i = "", s = 0, a = 0;
  const f = (d, u, p) => {
    i += e.slice(s, d) + p, s = u;
  };
  for (; a < r; ) {
    const d = e[a];
    if (d === '"' || d === "'") {
      const u = Wr(e, a);
      t && f(a, u, ji), a = u;
    } else if (d === "/" && e[a + 1] === "*") {
      const u = e.indexOf("*/", a + 2);
      a = u < 0 ? r : u + 2;
    } else if (d === "@") {
      const [u, p] = qi(e, a + 1);
      if (a = p, Hi(u).toLowerCase() === "import") {
        const n = uu(e, a);
        (e[n] === '"' || e[n] === "'") && (a = Wr(e, n), f(n, a, Wi));
      }
    } else if (hu(e, a)) {
      const u = a, [p, n] = qi(e, a);
      if (a = n, e[a] !== "(") continue;
      const h = Hi(p).toLowerCase(), l = nu.has(h) ? Wi : t && au.has(h) ? ji : null;
      if (l === null && !ou.has(h)) continue;
      const o = lu(e, a + 1), m = o < 0 ? r : o;
      if (l !== null)
        f(u, m, l);
      else {
        const c = e.slice(a + 1, o < 0 ? r : o - 1);
        f(a + 1, m, Zn(c, !0) + (o < 0 ? "" : ")"));
      }
      a = m;
    } else
      a++;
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
function lu(e, t) {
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
function uu(e, t) {
  let r = t;
  for (; ; ) {
    for (; r < e.length && cu(e.charCodeAt(r)); ) r++;
    if (e[r] !== "/" || e[r + 1] !== "*") return r;
    const i = e.indexOf("*/", r + 2);
    r = i < 0 ? e.length : i + 2;
  }
}
const cu = (e) => e === 32 || e === 9 || e === 10 || e === 12 || e === 13, eo = (e) => e >= 65 && e <= 90 || e >= 97 && e <= 122 || e === 95 || e >= 128, fu = (e) => eo(e) || e === 45 || e >= 48 && e <= 57, to = (e, t) => e[t] === "\\" && t + 1 < e.length && e[t + 1] !== `
`;
function hu(e, t) {
  const r = e.charCodeAt(t);
  return eo(r) || r === 45 || to(e, t);
}
function qi(e, t) {
  let r = t;
  for (; r < e.length; )
    if (fu(e.charCodeAt(r)))
      r++;
    else if (to(e, r)) {
      const i = /^[\da-fA-F]{1,6}\s?/.exec(e.slice(r + 1, r + 8));
      r += 1 + (i ? i[0].length : 1);
    } else
      break;
  return [e.slice(t, r), r];
}
function Hi(e) {
  return e.includes("\\") ? e.replace(/\\([\da-fA-F]{1,6})\s?|\\([\s\S])/g, (t, r, i) => {
    if (r === void 0) return i;
    const s = parseInt(r, 16);
    return s === 0 || s > 1114111 || s >= 55296 && s <= 57343 ? "�" : String.fromCodePoint(s);
  }) : e;
}
const jr = ["inputs", "default", "strict"], fs = "default", du = "tamp-mask", pu = "tamp-ignore", mu = /^(?:tamp|rr)-mask$/, gu = /^(?:tamp|rr)-block$/, yu = `.${du}, .rr-mask`, wu = "img, picture, video, audio, canvas, svg, iframe, object, embed";
function ro(e) {
  if (typeof e != "string") return null;
  const t = e.trim().toLowerCase();
  return jr.includes(t) ? t : null;
}
function bu(e, t) {
  return jr.indexOf(e) >= jr.indexOf(t) ? e : t;
}
function Ie(e) {
  return e.replace(/\S/g, "*");
}
function Su(e) {
  try {
    return !!e?.closest?.(yu);
  } catch {
    return !1;
  }
}
const vu = (e, t) => Su(t) ? Ie(e) : $e(e);
function Cu(e) {
  const t = {
    maskAllInputs: !0,
    maskTextClass: mu,
    blockClass: gu,
    ignoreClass: pu,
    ignoreSelector: ".rr-ignore",
    recordCanvas: !1,
    inlineImages: !1,
    collectFonts: !1
  };
  switch (e) {
    case "strict":
      return { ...t, maskTextSelector: "*", maskTextFn: (r) => Ie(r), blockSelector: wu };
    case "default":
      return { ...t, maskTextSelector: "*", maskTextFn: vu };
    case "inputs":
      return t;
  }
}
const xu = /* @__PURE__ */ new Set([
  "title",
  "alt",
  "placeholder",
  "label",
  "aria-label",
  "aria-description",
  "aria-placeholder",
  "aria-roledescription",
  "aria-valuetext"
]), hs = 2, ds = 3, ps = 0, Ru = 8, Ou = 10, Eu = 13, Mu = 15, so = 2, io = 3, Iu = 5;
function no(e, t, r) {
  let i = null;
  for (const [s, a] of Object.entries(e))
    typeof a == "string" && t.has(s.toLowerCase()) && (i ?? (i = { ...e }), i[s] = r(a));
  return i ?? e;
}
function qr(e, t, r) {
  if (!e || typeof e != "object") return e;
  const i = e.type === so && e.attributes ? no(e.attributes, t, r) : e.attributes, s = Array.isArray(e.childNodes) ? e.childNodes.map((a) => qr(a, t, r)) : e.childNodes;
  return i === e.attributes && s === e.childNodes ? e : { ...e, attributes: i, childNodes: s };
}
function Au(e) {
  const t = xu, r = $e;
  if (e.type === hs && e.data.node)
    return { ...e, data: { ...e.data, node: qr(e.data.node, t, r) } };
  if (e.type === ds && e.data.source === ps) {
    const i = { ...e.data };
    return Array.isArray(i.adds) && (i.adds = i.adds.map((s) => ({ ...s, node: qr(s.node, t, r) }))), Array.isArray(i.attributes) && (i.attributes = i.attributes.map(
      (s) => s.attributes ? { ...s, attributes: no(s.attributes, t, r) } : s
    )), { ...e, data: i };
  }
  return e;
}
const Ke = (e) => typeof e == "number" || typeof e == "boolean" ? e : void 0, Gi = (e) => typeof e == "string" ? e : Ke(e), ge = (e) => (t) => typeof t == "string" ? e.test(t) ? t : Ie(t) : Ke(t), Nu = (e) => typeof e == "string" ? "" : Ke(e), Vi = (e) => typeof e == "string" ? je(e) : !e || typeof e != "object" || Array.isArray(e) ? Ke(e) : Object.fromEntries(
  Object.entries(e).map(([t, r]) => [
    t,
    typeof r == "string" ? je(r) : Array.isArray(r) ? [je(String(r[0] ?? "")), r[1]] : r
  ])
), Ji = /^[+-]?(?:\d+(?:\.\d*)?|\.\d+)(?:px|%|\*)?$/i, Tr = /^[a-z][\w+./ -]{0,127}$/i, ku = /^(?:true|false|mixed|undefined|page|step|location|date|time|grammar|spelling)$/i, Lu = [
  // The page's selectors match on these, so its stylesheets lay the replay out as they laid out the page.
  ["class", Gi],
  ["id", Gi],
  // Inline style and recorded stylesheet text, URLs neutralized.
  ["style", Vi],
  ["_cssText", Vi],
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
  ...["hidden", "disabled", "checked", "selected", "open", "multiple", "readonly"].map((e) => [e, Nu]),
  // ARIA state from a closed vocabulary: menus and tabs are commonly shown and hidden by selectors on these.
  ...["expanded", "hidden", "selected", "checked", "pressed", "current", "disabled", "invalid", "busy", "modal", "readonly", "required"].map(
    (e) => [`aria-${e}`, ge(ku)]
  ),
  // rrweb's replay internals: a blocked element's placeholder size, scroll positions, a dialog's modality.
  ...["rr_width", "rr_height", "rr_scrollLeft", "rr_scrollTop"].map((e) => [e, ge(Ji)]),
  ["rr_open_mode", ge(/^(?:modal|non-modal)$/)]
], Yi = new Map(Lu.map(([e, t]) => [e.toLowerCase(), t])), Pu = /* @__PURE__ */ new Set([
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
function Tu(e) {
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
function oo(e, t = !1) {
  const r = {};
  for (const [i, s] of Object.entries(e)) {
    const a = i.toLowerCase();
    let f;
    s === null ? f = null : Yi.has(a) ? f = Yi.get(a)(s) : a === "href" ? f = t ? void 0 : Tu(s) : Pu.has(a) || a.startsWith("rr_") || a.startsWith("on") ? f = void 0 : f = typeof s == "string" ? Ie(s) : Ke(s), f !== void 0 && (r[i] = f);
  }
  return r;
}
function Hr(e, t) {
  if (!e || typeof e != "object") return e;
  const r = { ...e };
  if (e.type === so && e.attributes) {
    const i = String(e.tagName ?? "").toLowerCase() === "link";
    i && typeof e.id == "number" && t.links.add(e.id), r.attributes = oo(e.attributes, i);
  } else e.type === io && typeof e.textContent == "string" ? r.textContent = je(e.textContent) : e.type === Iu && typeof e.textContent == "string" && (r.textContent = Ie(e.textContent));
  return Array.isArray(e.childNodes) && (r.childNodes = e.childNodes.map((i) => Hr(i, t))), r;
}
const Pe = (e) => typeof e == "string" ? je(e) : e, Ki = (e) => e && typeof e == "object" ? { ...e, rule: Pe(e.rule) } : e;
function Ne(e, t, r) {
  Array.isArray(e[t]) && (e[t] = e[t].map(r));
}
function _u(e, t) {
  if (e.type === hs && e.data.node)
    return { ...e, data: { ...e.data, node: Hr(e.data.node, t) } };
  if (e.type !== ds) return e;
  const r = { ...e.data };
  switch (r.source) {
    case ps:
      Ne(r, "adds", (i) => ({ ...i, node: Hr(i.node, t) })), Ne(
        r,
        "attributes",
        (i) => i.attributes ? { ...i, attributes: oo(i.attributes, t.links.has(i.id)) } : i
      ), Ne(r, "texts", (i) => ({ ...i, value: Pe(i.value) }));
      break;
    case Ru:
      Ne(r, "adds", Ki), "replace" in r && (r.replace = Pe(r.replace)), "replaceSync" in r && (r.replaceSync = Pe(r.replaceSync));
      break;
    case Eu:
      if (r.set && typeof r.set == "object") {
        const i = r.set;
        r.set = { ...i, value: Pe(i.value) };
      }
      break;
    case Mu:
      Ne(r, "styles", (i) => {
        const s = { ...i };
        return Ne(s, "rules", Ki), s;
      });
      break;
    case Ou:
      "fontSource" in r && (r.fontSource = Pe(r.fontSource));
      break;
    default:
      return e;
  }
  return { ...e, data: r };
}
function Xi(e) {
  const t = e;
  return t && typeof t == "object" && t.data ? t : null;
}
function Qi(e, t) {
  const r = /* @__PURE__ */ new Set(), i = (s, a) => {
    if (!s || typeof s != "object") return s;
    if (s.type === io && typeof s.id == "number")
      return s.isShadow !== !0 ? (r.delete(s.id), s) : (r.add(s.id), a && typeof s.textContent == "string" && s.textContent ? { ...s, textContent: e(s.textContent) } : s);
    if (!Array.isArray(s.childNodes)) return s;
    const f = s.childNodes.map((d) => i(d, a));
    return f.some((d, u) => d !== s.childNodes[u]) ? { ...s, childNodes: f } : s;
  };
  return (s) => {
    if (s.type === hs && s.data.node) {
      const d = i(s.data.node, t);
      return d === s.data.node ? s : { ...s, data: { ...s.data, node: d } };
    }
    if (s.type !== ds || s.data.source !== ps) return s;
    if (Array.isArray(s.data.removes))
      for (const d of s.data.removes) typeof d?.id == "number" && r.delete(d.id);
    const a = Zi(s.data.adds, (d) => {
      const u = i(d?.node, !0);
      return u === d?.node ? d : { ...d, node: u };
    }), f = Zi(
      s.data.texts,
      (d) => typeof d?.id == "number" && r.has(d.id) && typeof d.value == "string" && d.value ? { ...d, value: e(d.value) } : d
    );
    return a === s.data.adds && f === s.data.texts ? s : { ...s, data: { ...s.data, adds: a, texts: f } };
  };
}
function Zi(e, t) {
  if (!Array.isArray(e)) return e;
  const r = e.map(t);
  return r.some((i, s) => i !== e[s]) ? r : e;
}
function Du(e) {
  if (e === "inputs") return (i) => i;
  if (e === "default") {
    const i = Qi($e, !1);
    return (s) => {
      const a = Xi(s);
      return a ? i(Au(a)) : s;
    };
  }
  const t = { links: /* @__PURE__ */ new Set() }, r = Qi(Ie, !0);
  return (i) => {
    const s = Xi(i);
    return s ? r(_u(s, t)) : i;
  };
}
function Uu(e, t) {
  return t === "strict" ? Ie(e) : e;
}
async function $u(e, t, r, i = (...s) => fetch(...s)) {
  if (e === "strict") return "strict";
  try {
    const s = await i(t, { headers: { "X-Tamp-Project-Key": r } });
    if (!s.ok) return "strict";
    const a = await s.json(), f = ro(a?.minimumMaskingLevel);
    return f ? bu(e, f) : "strict";
  } catch {
    return "strict";
  }
}
const Fu = "/ingest/replay", Bu = 5e3, zu = 24, Wu = 1e3, en = 6e4;
function ju(e) {
  const t = e?.status ?? 202;
  return t >= 200 && t < 300 ? { kind: "sent" } : t === 403 ? { kind: "refused" } : t === 408 || t === 429 || t >= 500 ? { kind: "retry", afterMs: qu(e) } : { kind: "dropped" };
}
function qu(e) {
  const t = e?.headers?.get("Retry-After")?.trim();
  if (!t) return 0;
  if (/^\d+$/.test(t)) return Number(t) * 1e3;
  const r = Date.parse(t);
  return Number.isNaN(r) ? 0 : Math.max(0, r - Date.now());
}
function Hu(e, t = 0) {
  const r = Math.min(en, Wu * 2 ** Math.min(e - 1, 30)), i = r / 2 + Math.random() * (r / 2);
  return Math.max(i, Math.min(t, en));
}
const Gu = 4;
function Vu(e, t) {
  const r = e;
  return r?.type === Gu && typeof r.data?.href == "string" ? { ...r, data: { ...r.data, href: Ye(r.data.href, location.origin, t) } } : e;
}
function Ju(e, t = {}, r = {}) {
  const i = r.sessionId ?? crypto.randomUUID(), s = r.ingestUrl ?? Fu, a = r.policyUrl ?? `${s}/policy`;
  let f = [], d = [], u = !1, p = 0, n = null, h = 0, l = {}, o = !1, m = !1, c = null;
  async function g(O, M) {
    const E = JSON.stringify({
      sessionId: i,
      startUrl: Ye(location.href, location.origin, o),
      userAgent: navigator.userAgent,
      attributes: l,
      events: O
    });
    return fetch(s, {
      method: "POST",
      headers: { "Content-Type": "application/json", "X-Tamp-Project-Key": e },
      body: E,
      keepalive: M
    });
  }
  function v() {
    for (f.length > 0 && (d.push(f), f = []); d.length > zu; )
      d.shift(), h += 1;
  }
  function b() {
    n !== null && window.clearTimeout(n), n = null;
  }
  async function S() {
    if (v(), !(u || n !== null)) {
      u = !0;
      try {
        for (; d.length > 0 && c !== null; ) {
          const O = d.shift();
          let M;
          try {
            M = ju(await g(O, !1));
          } catch {
            M = { kind: "retry", afterMs: 0 };
          }
          if (M.kind === "sent")
            p = 0;
          else if (M.kind === "dropped")
            h += 1;
          else if (M.kind === "refused") {
            w();
            return;
          } else {
            d.unshift(O), v(), p += 1, c !== null && (n = window.setTimeout(() => {
              n = null, S();
            }, Hu(p, M.afterMs)));
            return;
          }
        }
      } finally {
        u = !1;
      }
    }
  }
  function x() {
    v();
    const O = d.flat();
    d = [], O.length !== 0 && g(O, !0).catch(() => {
    });
  }
  function w() {
    c?.(), c = null, f = [], d = [];
  }
  function y(O) {
    l = Ul({
      ...t,
      maskingLevel: O,
      viewportWidth: window.innerWidth,
      viewportHeight: window.innerHeight
    }), o = O === "strict";
    const M = Du(O), E = me({
      emit(Y) {
        f.push(M(Vu(Y, o)));
      },
      ...Cu(O)
    }), k = [
      Jl(globalThis, (Y) => me.addCustomEvent(Fl, Y), {
        origin: location.origin,
        base: location.href,
        unrecorded: [s, ...r.unrecorded ?? []],
        maskPaths: o
      }),
      iu(
        console,
        (Y, ee) => me.addCustomEvent($l, { level: Y, message: Uu(ee, O) })
      )
    ], N = window.setInterval(() => void S(), Bu), R = () => x();
    window.addEventListener("beforeunload", R), c = () => {
      window.clearInterval(N), b(), window.removeEventListener("beforeunload", R);
      for (const Y of k) Y();
      E?.();
    };
  }
  const C = $u(r.maskingLevel ?? fs, a, e).then((O) => m ? null : (y(O), O));
  return {
    sessionId: i,
    ready: C,
    get droppedChunks() {
      return h;
    },
    stop() {
      m = !0, c?.(), c = null, x();
    }
  };
}
const Yu = 5e3, _r = 25, Dr = 100, Ku = 1e3, Xu = 8e3, Qu = 2048;
function tn(e, t) {
  return e.length > t ? e.slice(0, t - 1) + "…" : e;
}
function Gr(e) {
  if (e instanceof Error) return e.message || e.name;
  if (typeof e == "string") return e;
  if (e === void 0) return "undefined";
  try {
    return JSON.stringify(e) ?? String(e);
  } catch {
    return String(e);
  }
}
function Zu(e, t, r) {
  const i = {
    kind: e.kind?.trim() || "script",
    level: e.level === "warn" ? "warn" : "error",
    message: tn($e(e.message || "Unknown error"), Ku),
    atUnixMs: r
  };
  e.stack && (i.stack = tn($e(e.stack), Xu)), e.url && (i.url = Ye(e.url, t));
  const s = typeof e.type == "string" ? e.type.trim() : "";
  return s && s.length <= Qu && (i.exceptionType = s), i;
}
function ec(e, t) {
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
    message: i instanceof Error ? Gr(i) : e.message || Gr(i),
    stack: i instanceof Error ? i.stack ?? null : null,
    url: e.filename || null
  };
}
function tc(e) {
  return { kind: "unhandled", message: Gr(e), stack: e instanceof Error ? e.stack ?? null : null };
}
function rc(e) {
  const t = e.now ?? (() => Date.now()), r = e.send ?? ((c, g) => globalThis.fetch(c, g));
  let i = [], s = !1;
  const a = {};
  e.serviceName && (a.serviceName = e.serviceName), e.serviceVersion && (a.serviceVersion = e.serviceVersion), e.environment && (a.deploymentEnvironment = e.environment);
  function f(c) {
    if (!s) {
      try {
        const g = Zu(c, e.origin, t());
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
      await r(e.ingestUrl, {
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
    const g = ec(c, e.target);
    g && f(g);
  }, p = (c) => f(tc(c.reason)), n = () => void d(!0), h = () => {
    e.doc?.visibilityState === "hidden" && d(!0);
  };
  e.target.addEventListener("error", u, !0), e.target.addEventListener("unhandledrejection", p), e.target.addEventListener("pagehide", n), e.doc?.addEventListener("visibilitychange", h);
  const l = e.setInterval ?? ((c, g) => globalThis.setInterval(c, g)), o = e.clearInterval ?? ((c) => globalThis.clearInterval(c)), m = l(() => void d(), Yu);
  return {
    report: f,
    flush: d,
    pending: () => i.length,
    stop() {
      s || (s = !0, o(m), e.target.removeEventListener("error", u, !0), e.target.removeEventListener("unhandledrejection", p), e.target.removeEventListener("pagehide", n), e.doc?.removeEventListener("visibilitychange", h), d(!0));
    }
  };
}
const sc = "tamp_session_id", rn = "tamp.observer.session", ic = /^[A-Za-z0-9._-]{8,128}$/;
function nc(e) {
  return typeof e == "string" && ic.test(e);
}
function oc(e, t = () => crypto.randomUUID()) {
  try {
    const i = e?.getItem(rn);
    if (nc(i)) return i;
  } catch {
  }
  const r = t();
  try {
    e?.setItem(rn, r);
  } catch {
  }
  return r;
}
function ac(e, t) {
  return `${sc}=${encodeURIComponent(e)}; Path=/; SameSite=Lax${t ? "; Secure" : ""}`;
}
function sn(e, t, r) {
  try {
    e.cookie = ac(t, r);
  } catch {
  }
}
const Ur = Symbol.for("tamp.observer.browser");
function ve() {
  const e = globalThis;
  return e[Ur] ?? (e[Ur] = { sessionId: null, recording: null, maskingLevel: null, errors: null, unlisten: null });
}
function lc(e) {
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
    maskingLevel: t.maskingLevel === void 0 || t.maskingLevel === null ? fs : ro(t.maskingLevel) ?? "strict"
  };
}
function uc() {
  try {
    return globalThis.sessionStorage ?? null;
  } catch {
    return null;
  }
}
function ao(e) {
  const t = ve();
  if (t.sessionId) return t.sessionId;
  const r = lc(e);
  if (!r) return null;
  const i = oc(uc()), s = location.protocol === "https:";
  sn(document, i, s);
  const a = () => {
    document.visibilityState !== "hidden" && sn(document, i, s);
  };
  document.addEventListener("visibilitychange", a), window.addEventListener("focus", a);
  const f = `${r.endpoint}/ingest/replay`, d = `${r.endpoint}/ingest/client`;
  if (t.sessionId = i, t.maskingLevel = r.replay ? null : r.maskingLevel ?? fs, t.unlisten = () => {
    document.removeEventListener("visibilitychange", a), window.removeEventListener("focus", a);
  }, r.errors && (t.errors = rc({
    target: window,
    doc: document,
    ingestUrl: d,
    projectKey: r.projectKey,
    sessionId: () => ve().sessionId,
    origin: location.origin,
    userAgent: navigator.userAgent,
    serviceName: r.serviceName,
    serviceVersion: r.version,
    environment: r.environment,
    maskingLevel: () => ve().maskingLevel
  })), r.replay) {
    t.recording = Ju(
      r.projectKey,
      { serviceName: r.serviceName, environment: r.environment, version: r.version },
      { sessionId: i, ingestUrl: f, unrecorded: [d], maskingLevel: r.maskingLevel }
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
function cc() {
  const e = ve();
  e.recording?.stop(), e.errors?.stop(), e.unlisten?.(), e.recording = null, e.maskingLevel = null, e.errors = null, e.unlisten = null, e.sessionId = null;
}
function fc() {
  return ve().sessionId;
}
function hc(e) {
  !e || typeof e.message != "string" || ve().errors?.report(e);
}
const dc = "tamp-observer-config";
function pc(e) {
  const r = e.getElementById(dc)?.textContent?.trim();
  if (!r) return null;
  try {
    return JSON.parse(r);
  } catch {
    return null;
  }
}
function lo(e = document) {
  try {
    return ao(pc(e));
  } catch {
    return null;
  }
}
function wc() {
  lo();
}
function bc() {
  lo();
}
globalThis.TampObserver = { start: ao, stop: cc, sessionId: fc, reportError: hc };
export {
  dc as CONFIG_ELEMENT_ID,
  lo as autoStart,
  bc as beforeStart,
  wc as beforeWebStart,
  pc as readConfig,
  hc as reportError,
  fc as sessionId,
  ao as start,
  cc as stop
};
