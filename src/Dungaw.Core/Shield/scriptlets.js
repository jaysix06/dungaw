// Dungaw's scriptlets: small scripts the filter lists ask for by name, run in a
// page before any of its own. The names and arguments are uBlock Origin's, so
// the lists' rules work as written; this code is Dungaw's own (MIT), written
// from what each scriptlet is documented to do. Nothing here sends anything
// anywhere. Only replace-node-text runs code it is given (spliced into the
// page's own script), and ScriptletFilters lets it, and the other "trusted"
// ones, run only from uBlock's own lists and only on YouTube's sites.
//
// This file is one expression: a function taking the calls to make, each
// [name, ...arguments] (ShieldService builds them from ScriptletFilters.For).
(function (calls) {
  'use strict';
  if (!Array.isArray(calls) || calls.length === 0 || window.__dungawScriptlets) return;
  try { Object.defineProperty(window, '__dungawScriptlets', { value: true }); } catch (e) { return; }

  // What the scriptlets themselves rely on, taken before any of them (or the
  // page) can change it.
  const win = window, doc = document;
  const apply = Reflect.apply;
  const { defineProperty, getOwnPropertyDescriptor, getPrototypeOf } = Object;
  const fnText = Function.prototype.toString;
  const nativeListen = EventTarget.prototype.addEventListener;
  const nativeTimeout = win.setTimeout;
  const Observer = win.MutationObserver;
  const listen = (target, type, fn, options) => apply(nativeListen, target, [type, fn, options]);
  const later = (fn, ms) => apply(nativeTimeout, win, [fn, ms]);
  const own = (o, k) => Object.prototype.hasOwnProperty.call(o, k);
  // JSON as it was, for the scriptlets' own use once some of them wrap it.
  const parseJson = JSON.parse, stringifyJson = JSON.stringify;
  const fromJson = text => apply(parseJson, JSON, [text]);
  const toJson = value => apply(stringifyJson, JSON, [value]);
  const nativeFetch = win.fetch;
  const xhrProto = win.XMLHttpRequest ? win.XMLHttpRequest.prototype : null;
  const xhrResponse = xhrProto && getOwnPropertyDescriptor(xhrProto, 'response');
  const xhrResponseText = xhrProto && getOwnPropertyDescriptor(xhrProto, 'responseText');

  // Text for a script element on a page that only takes it through a Trusted
  // Types policy (YouTube's do): one policy of Dungaw's, made the first time.
  let scriptPolicy;
  const scriptText = text => {
    if (scriptPolicy === undefined) {
      scriptPolicy = null;
      try {
        if (win.trustedTypes && win.trustedTypes.createPolicy)
          scriptPolicy = win.trustedTypes.createPolicy('dungaw-scriptlets', { createScript: s => s });
      } catch (e) { }
    }
    return scriptPolicy ? scriptPolicy.createScript(text) : text;
  };

  // A script stopped by abort-* throws this; it is kept out of the console and
  // out of the page's own error handlers.
  const magic = 'dungaw-' + Math.random().toString(36).slice(2);
  const abort = () => { throw new ReferenceError(magic); };
  listen(win, 'error', e => {
    if (typeof e.message === 'string' && e.message.includes(magic)) {
      e.preventDefault();
      e.stopImmediatePropagation();
    }
  }, true);

  // ------------------------------------------------------------ helpers

  // A needle: /regex/flags, or text to find. Empty finds everything.
  const toPattern = s => {
    s = s === undefined ? '' : String(s);
    const m = /^\/(.+)\/([dimsuv]*)$/.exec(s);
    if (m) {
      try {
        const re = new RegExp(m[1], m[2]);
        return x => re.test(String(x));
      } catch (e) { return () => false; }
    }
    return x => String(x).includes(s);
  };

  // A needle that can start with "!", for "anything but".
  const toNegatable = s => {
    s = s === undefined ? '' : String(s);
    if (s.startsWith('!')) {
      const p = toPattern(s.slice(1));
      return x => !p(x);
    }
    return toPattern(s);
  };

  const sourceOf = fn => {
    try {
      if (typeof fn === 'function') return apply(fnText, fn, []);
      if (fn && typeof fn.handleEvent === 'function') return apply(fnText, fn.handleEvent, []);
      return String(fn);
    } catch (e) { return ''; }
  };

  // Puts a wrapper in front of owner[name]. A Proxy, so the page still sees a
  // native function when it looks.
  const wrap = (owner, name, handler) => {
    try {
      const original = owner[name];
      if (typeof original !== 'function') return;
      owner[name] = new Proxy(original, { apply: handler });
    } catch (e) { }
  };

  // Finds where owner gets prop from: its own descriptor, or a prototype's.
  const descriptorOf = (owner, prop) => {
    for (let o = owner; o; o = getPrototypeOf(o)) {
      const d = getOwnPropertyDescriptor(o, prop);
      if (d) return { d, own: o === owner };
    }
    return { d: undefined, own: false };
  };

  // Replaces owner[prop] with a getter and a setter that call onGet / onSet
  // first, and otherwise behave as the property did.
  const trapLeaf = (owner, prop, onGet, onSet) => {
    const { d, own: isOwn } = descriptorOf(owner, prop);
    if (d && isOwn && !d.configurable) return;
    const getter = d && d.get, setter = d && d.set;
    const accessor = !!(getter || setter);
    let value = d && !accessor ? d.value : undefined;
    try {
      defineProperty(owner, prop, {
        configurable: true,
        enumerable: d ? d.enumerable : true,
        get() {
          if (onGet) onGet();
          return getter ? apply(getter, this, []) : value;
        },
        set(v) {
          if (onSet) onSet(v);
          if (setter) apply(setter, this, [v]);
          else if (!accessor) value = v;
        },
      });
    } catch (e) { }
  };

  // Calls leaf(owner, prop) for the last link of a chain like "a.b.c" off
  // window: at once when a.b exists, or when the page creates it.
  const reach = (owner, chain, leaf) => {
    const dot = chain.indexOf('.');
    if (dot === -1) { leaf(owner, chain); return; }
    const prop = chain.slice(0, dot), rest = chain.slice(dot + 1);
    let value;
    try { value = owner[prop]; } catch (e) { return; }
    const isObject = v => v !== null && (typeof v === 'object' || typeof v === 'function');
    if (value !== undefined && value !== null) {
      if (isObject(value)) reach(value, rest, leaf);
      return;
    }
    const d = getOwnPropertyDescriptor(owner, prop);
    if (d && !d.configurable) return;
    // Something already watches this property (Dungaw's own YouTube trap on
    // ytInitialPlayerResponse): kept, and the rest of the chain reached through
    // it, rather than replaced, which would let what it takes out back in.
    if (d && (d.get || d.set)) {
      const getter = d.get, setter = d.set;
      try {
        defineProperty(owner, prop, {
          configurable: true,
          enumerable: d.enumerable,
          get() { return getter ? apply(getter, this, []) : undefined; },
          set(v) {
            if (setter) apply(setter, this, [v]);
            const now = getter ? apply(getter, this, []) : v;
            if (isObject(now)) reach(now, rest, leaf);
          },
        });
      } catch (e) { }
      return;
    }
    let current = value;
    try {
      defineProperty(owner, prop, {
        configurable: true,
        enumerable: true,
        get() { return current; },
        set(v) {
          current = v;
          if (isObject(v)) reach(v, rest, leaf);
        },
      });
    } catch (e) { }
  };

  // The stack of whoever touched a trapped property, without this file's own
  // frames, with the page's address as "inlineScript" and code without an
  // address as "injectedScript", as the lists write their needles.
  const callerStack = () => {
    const page = location.href.split('#')[0];
    // Past "Error", this function, the trap's check and its getter.
    const lines = String(new Error().stack || '').split('\n').slice(4);
    return lines.map(line => {
      const m = /(\S+?):(\d+):(\d+)\)?$/.exec(line.trim());
      if (!m) return line.includes('<anonymous>') ? 'injectedScript' : line.trim();
      const url = m[1].replace(/^\(/, '').replace(/^async /, '');
      return (url === page ? 'inlineScript' : url) + ':' + m[2] + ':' + m[3];
    }).join('\n');
  };

  // Runs fn when the document is ready (or loaded, for "complete"), and again
  // whenever the page changes it, for "stay".
  const whenReady = (fn, behavior, attributes) => {
    const words = String(behavior || '').split(/\s+/);
    const stay = words.includes('stay'), complete = words.includes('complete');
    let queued = false;
    const soon = () => {
      if (queued) return;
      queued = true;
      later(() => { queued = false; fn(); }, 0);
    };
    const start = () => {
      fn();
      if (stay && Observer) {
        const options = { childList: true, subtree: true };
        if (attributes) { options.attributes = true; options.attributeFilter = attributes; }
        new Observer(soon).observe(doc, options);
      } else if (!complete) {
        // Once more when everything has loaded: late scripts add things too.
        if (doc.readyState === 'complete') later(fn, 0); else listen(win, 'load', () => fn(), { once: true });
      }
    };
    if (words.includes('asap')) fn();
    if (complete) {
      if (doc.readyState === 'complete') start(); else listen(win, 'load', start, { once: true });
    } else if (doc.readyState !== 'loading') start();
    else listen(doc, 'DOMContentLoaded', start, { once: true });
  };

  // "url:/ads/ method:POST" or a bare "/ads/", which is the url.
  const requestTests = needle => {
    const names = ['url', 'method', 'headers', 'body', 'mode', 'credentials', 'cache', 'redirect',
      'referrer', 'referrerPolicy', 'integrity', 'keepalive', 'priority'];
    const tests = [];
    for (const token of String(needle).split(/\s+/)) {
      if (!token) continue;
      const colon = token.indexOf(':');
      const key = colon > 0 ? token.slice(0, colon) : '';
      if (names.includes(key)) {
        const value = token.slice(colon + 1);
        tests.push([key, value === '' || value === '*' ? () => true : toPattern(value)]);
      } else {
        tests.push(['url', token === '*' ? () => true : toPattern(token)]);
      }
    }
    return tests;
  };
  const passes = (tests, details) =>
    tests.every(([key, ok]) => details[key] !== undefined && ok(String(details[key])));

  // The body of an answer made up for a stopped request: empty, "{}", "[]",
  // or "length:min-max" letters, for pages that check how much came back.
  const bodyText = directive => {
    if (directive === 'emptyObj') return '{}';
    if (directive === 'emptyArr') return '[]';
    const m = /^length:(\d+)(?:-(\d+))?$/.exec(directive || '');
    if (!m) return '';
    const min = Math.min(+m[1], 500000), max = Math.min(Math.max(+(m[2] || m[1]), min), 500000);
    return 'x'.repeat(min + Math.floor(Math.random() * (max - min + 1)));
  };

  // The words after a scriptlet's own arguments, in pairs: "propsToMatch, /player/".
  const varargs = list => {
    const o = {};
    for (let i = 0; i + 1 < list.length; i += 2) o[list[i]] = list[i + 1];
    return o;
  };

  // What a fetch is asked for: its address and method, and what its init gives.
  const fetchDetails = args => {
    const details = {};
    const [input, init] = args;
    if (win.Request && input instanceof win.Request) {
      for (const k of ['url', 'method', 'mode', 'credentials', 'cache', 'redirect', 'referrer', 'referrerPolicy', 'integrity'])
        details[k] = input[k];
    } else {
      details.url = new URL(String(input), location.href).href;
      details.method = 'GET';
    }
    if (init && typeof init === 'object')
      for (const k of Object.keys(init)) {
        const v = init[k];
        details[k] = typeof v === 'string' ? v : (v === null || v === undefined ? '' : toJson(v));
      }
    return details;
  };

  // /regex/flags, or text to find (every time it's there); null if neither works.
  const replacer = (pattern, replacement) => {
    if (pattern === undefined || pattern === '') return null;
    const m = /^\/(.+)\/([dgimsuvy]*)$/s.exec(String(pattern));
    let re;
    try {
      re = m ? new RegExp(m[1], m[2]) : new RegExp(String(pattern).replace(/[.*+?^${}()|[\]\\]/g, '\\$&'), 'g');
    } catch (e) { return null; }
    const to = replacement === undefined ? '' : String(replacement);
    return text => String(text).replace(re, to);
  };

  // The answers to the fetches tests pick, as edit(text) makes them. An answer
  // edit leaves as it was is handed on as it came.
  const editFetchResponses = (tests, edit) => {
    if (typeof win.fetch !== 'function' || !win.Response) return;
    wrap(win, 'fetch', (target, self, args) => {
      const pending = apply(target, self, args);
      let details;
      try { details = fetchDetails(args); } catch (e) { return pending; }
      if (!passes(tests, details)) return pending;
      return pending.then(response => response.clone().text().then(text => {
        try {
          const edited = edit(text);
          if (typeof edited !== 'string' || edited === text) return response;
          const headers = new Headers(response.headers);
          headers.delete('content-length');
          const fresh = new Response(edited, { status: response.status, statusText: response.statusText, headers });
          for (const k of ['url', 'type', 'redirected'])
            try { defineProperty(fresh, k, { value: response[k] }); } catch (e) { }
          return fresh;
        } catch (e) { return response; }
      }, () => response));
    });
  };

  // The same for XMLHttpRequest: its response and responseText, once it's done.
  const editXhrResponses = (tests, edit) => {
    if (!xhrProto) return;
    const responseNow = getOwnPropertyDescriptor(xhrProto, 'response');
    const textNow = getOwnPropertyDescriptor(xhrProto, 'responseText');
    if (!responseNow || !textNow || !responseNow.get || !textNow.get) return;
    const watched = new WeakMap();
    wrap(xhrProto, 'open', (target, self, args) => {
      watched.delete(self);
      try {
        const details = { method: String(args[0] || 'GET').toUpperCase(), url: new URL(String(args[1]), location.href).href };
        if (passes(tests, details)) watched.set(self, {});
      } catch (e) { }
      return apply(target, self, args);
    });
    // The edited text, worked out once when the answer is complete; null when unchanged.
    const editedOf = self => {
      const w = watched.get(self);
      if (!w || self.readyState !== 4) return null;
      if (w.text === undefined) {
        w.text = null;
        try {
          const type = self.responseType;
          let text = null;
          if (type === '' || type === 'text') text = apply(textNow.get, self, []);
          else if (type === 'json') {
            const r = apply(responseNow.get, self, []);
            if (r !== null && r !== undefined) text = toJson(r);
          }
          if (typeof text === 'string') {
            const edited = edit(text);
            if (typeof edited === 'string' && edited !== text) w.text = edited;
          }
        } catch (e) { }
      }
      return w.text;
    };
    try {
      defineProperty(xhrProto, 'responseText', {
        configurable: true, enumerable: true,
        get() { const e = editedOf(this); return e !== null ? e : apply(textNow.get, this, []); },
      });
      defineProperty(xhrProto, 'response', {
        configurable: true, enumerable: true,
        get() {
          const e = editedOf(this);
          if (e === null) return apply(responseNow.get, this, []);
          if (this.responseType !== 'json') return e;
          const w = watched.get(this);
          if (!('parsed' in w)) { try { w.parsed = fromJson(e); } catch (x) { w.parsed = null; } }
          return w.parsed;
        },
      });
    } catch (e) { }
  };

  // Takes the paths in prune out of an object holding every path in needed;
  // how many it took out. "a.b", "[]" or "*" for every element, "[-]" for the
  // element that holds the rest of the path. Null without anything to prune.
  const pruner = (prune, needed) => {
    const toPaths = s => String(s || '').split(/\s+/).filter(Boolean).map(p => p.split('.'));
    const prunePaths = toPaths(prune), neededPaths = toPaths(needed);
    if (!prunePaths.length) return null;
    const wild = s => s === '[]' || s === '*';
    const pick = s => s === '[-]' || s === '{-}';
    const keys = o => Array.isArray(o) ? o.map((_, i) => i) : Object.keys(o);
    const has = (o, segs, i = 0) => {
      if (i === segs.length) return true;
      if (o === null || typeof o !== 'object') return false;
      const s = segs[i];
      if (wild(s) || pick(s)) return keys(o).some(k => has(o[k], segs, i + 1));
      return own(o, s) && has(o[s], segs, i + 1);
    };
    const remove = (o, segs, i = 0) => {
      if (o === null || typeof o !== 'object' || i >= segs.length) return 0;
      const s = segs[i], last = i === segs.length - 1;
      let n = 0;
      if (pick(s)) {
        const rest = segs.slice(i + 1);
        if (Array.isArray(o)) { for (let k = o.length - 1; k >= 0; k--) if (has(o[k], rest)) { o.splice(k, 1); n++; } }
        else for (const k of Object.keys(o)) if (has(o[k], rest)) { delete o[k]; n++; }
        return n;
      }
      for (const k of wild(s) ? keys(o) : (own(o, s) ? [s] : [])) {
        if (last) { delete o[k]; n++; } else n += remove(o[k], segs, i + 1);
      }
      return n;
    };
    return o => {
      try {
        if (o === null || typeof o !== 'object') return 0;
        if (neededPaths.length && !neededPaths.every(p => has(o, p))) return 0;
        let n = 0;
        for (const p of prunePaths) n += remove(o, p);
        return n;
      } catch (e) { return 0; }
    };
  };

  // A JSON answer's text with pruner's paths taken out, or as it came.
  const pruneText = (prune, needed) => {
    const p = pruner(prune, needed);
    if (!p) return null;
    return text => {
      let o;
      try { o = fromJson(text); } catch (e) { return text; }
      return p(o) ? toJson(o) : text;
    };
  };

  // uBlock's JSONPath, as its edit scriptlets take it:
  //   path:  [$] then steps: .key  ..key (anywhere below)  .* or [*]  [n]  ["key"]  [?test]
  //   test:  .a.b, alone (it's there) or with == != *= ^= $= < <= > >= and a JSON value,
  //          or =/regex/flags. On an array it picks the elements; on an object, the object.
  //   edit:  path=value, path+=value (merged in), path=repl({"regex":..,"replacement":..});
  //          a path alone takes out what it finds.
  // Null when the query can't be read.
  const jsonQuery = query => {
    const q = String(query || '').trim();
    if (!q) return null;
    let i = q[0] === '$' ? 1 : 0;
    const steps = [];
    const readKey = () => {
      const start = i;
      while (i < q.length && q[i] !== '.' && q[i] !== '[' && q[i] !== '=' && !(q[i] === '+' && q[i + 1] === '=')
        && !(q[i] === '!' && q[i + 1] === '=')) i++;
      return q.slice(start, i);
    };
    // The end of a bracket, past quoted text and brackets inside it.
    const closing = from => {
      let depth = 0, quote = '';
      for (let j = from; j < q.length; j++) {
        const c = q[j];
        if (quote) { if (c === '\\') j++; else if (c === quote) quote = ''; continue; }
        if (c === '"' || c === "'") quote = c;
        else if (c === '[') depth++;
        else if (c === ']' && --depth === 0) return j;
      }
      return -1;
    };
    const literal = raw => {
      raw = raw.trim();
      try { return fromJson(raw); } catch (e) { return raw.replace(/^(['"])(.*)\1$/s, '$2'); }
    };
    const readTest = text => {
      const m = /^((?:\.[^.=!*^$<>]+)+)\s*(?:(==|!=|\*=|\^=|\$=|<=|>=|<|>|=(?=\/))\s*(.*))?$/s.exec(text);
      if (!m) return null;
      const path = m[1].slice(1).split('.');
      const op = m[2], raw = m[3];
      let check;
      if (!op) check = v => v !== undefined;
      else if (op === '=') {
        const r = /^\/(.+)\/([dimsuvy]*)$/s.exec(raw.trim());
        if (!r) return null;
        let re;
        try { re = new RegExp(r[1], r[2]); } catch (e) { return null; }
        check = v => v !== undefined && re.test(String(v));
      } else {
        const want = literal(raw);
        const s = v => typeof v === 'string' ? v : toJson(v);
        check = {
          '==': v => v === want || (typeof want === 'object' && toJson(v) === toJson(want)),
          '!=': v => !(v === want || (typeof want === 'object' && toJson(v) === toJson(want))),
          '*=': v => v !== undefined && s(v).includes(String(want)),
          '^=': v => v !== undefined && s(v).startsWith(String(want)),
          '$=': v => v !== undefined && s(v).endsWith(String(want)),
          '<': v => v < want, '<=': v => v <= want, '>': v => v > want, '>=': v => v >= want,
        }[op];
      }
      return node => {
        let v = node;
        for (const k of path) {
          if (v === null || typeof v !== 'object' || !own(v, k)) { v = undefined; break; }
          v = v[k];
        }
        try { return check(v); } catch (e) { return false; }
      };
    };
    while (i < q.length) {
      if (q.startsWith('..', i)) {
        i += 2;
        const key = readKey();
        if (!key) return null;
        steps.push({ kind: 'below', key });
      } else if (q[i] === '.') {
        i++;
        if (q[i] === '*') { i++; steps.push({ kind: 'all' }); continue; }
        if (q[i] === '[') continue;
        const key = readKey();
        if (!key) return null;
        steps.push({ kind: 'key', key });
      } else if (q[i] === '[') {
        const end = closing(i);
        if (end < 0) return null;
        const inner = q.slice(i + 1, end).trim();
        i = end + 1;
        if (inner === '*') steps.push({ kind: 'all' });
        else if (/^-?\d+$/.test(inner)) steps.push({ kind: 'index', index: +inner });
        else if (inner.startsWith('?')) {
          const test = readTest(inner.slice(1).trim());
          if (!test) return null;
          steps.push({ kind: 'filter', test });
        } else steps.push({ kind: 'key', key: literal(inner) });
      } else break;
    }
    const rest = q.slice(i).trim();
    let op = 'remove', raw = '';
    if (rest.startsWith('+=')) { op = 'merge'; raw = rest.slice(2).trim(); }
    else if (rest.startsWith('=')) { op = 'set'; raw = rest.slice(1).trim(); }
    else if (rest) return null;
    // repl({"regex": ..., "replacement": ..., "flags": ...}), its strings read as
    // written: a regex's backslashes are the regex's.
    let repl = null, value;
    if (op !== 'remove') {
      const r = /^repl\((.*)\)$/s.exec(raw);
      if (r) {
        const parts = {};
        for (const m of r[1].matchAll(/"(regex|replacement|flags)"\s*:\s*"((?:[^"\\]|\\.)*)"/g)) parts[m[1]] = m[2].replace(/\\"/g, '"');
        if (parts.regex === undefined) return null;
        const lit = /^\/(.+)\/([dgimsuvy]*)$/s.exec(parts.regex);
        try { repl = lit ? new RegExp(lit[1], lit[2]) : new RegExp(parts.regex, parts.flags || ''); } catch (e) { return null; }
        repl.to = (parts.replacement || '').replace(/\\\\/g, '\\');
      } else {
        try { value = fromJson(raw); } catch (e) { return null; }
      }
    }

    // Every node the path reaches: { parent, key, value }.
    const find = root => {
      let nodes = [{ parent: null, key: null, value: root }];
      const isObj = v => v !== null && typeof v === 'object';
      const children = v => Array.isArray(v) ? v.map((x, k) => [k, x]) : Object.entries(v);
      for (const step of steps) {
        const next = [];
        for (const n of nodes) {
          const v = n.value;
          if (!isObj(v)) continue;
          switch (step.kind) {
            case 'key': if (own(v, step.key)) next.push({ parent: v, key: step.key, value: v[step.key] }); break;
            case 'index':
              if (Array.isArray(v)) {
                const k = step.index < 0 ? v.length + step.index : step.index;
                if (k >= 0 && k < v.length) next.push({ parent: v, key: k, value: v[k] });
              }
              break;
            case 'all': for (const [k, x] of children(v)) next.push({ parent: v, key: k, value: x }); break;
            case 'filter':
              if (Array.isArray(v)) { for (const [k, x] of children(v)) if (step.test(x)) next.push({ parent: v, key: k, value: x }); }
              else if (step.test(v)) next.push(n);
              break;
            case 'below': {
              const seen = new Set();
              const walk = o => {
                if (!isObj(o) || seen.has(o) || seen.size > 100000) return;
                seen.add(o);
                for (const [k, x] of children(o)) {
                  if (k === step.key) next.push({ parent: o, key: k, value: x });
                  walk(x);
                }
              };
              walk(v);
              break;
            }
          }
        }
        nodes = next;
        if (!nodes.length) break;
      }
      return nodes;
    };

    return {
      // Whether the query finds anything in root.
      matches: root => { try { return find(root).length > 0; } catch (e) { return false; } },
      // Makes the edit in root; how many places it changed.
      apply: root => {
        let found;
        try { found = find(root); } catch (e) { return 0; }
        let n = 0;
        if (op === 'remove') {
          // From each array, the last first, so the earlier positions hold.
          const fromArrays = found.filter(f => Array.isArray(f.parent)).sort((a, b) => b.key - a.key);
          for (const f of fromArrays) { f.parent.splice(f.key, 1); n++; }
          for (const f of found) if (f.parent && !Array.isArray(f.parent)) { delete f.parent[f.key]; n++; }
          return n;
        }
        for (const f of found) {
          if (repl) {
            if (f.parent && typeof f.value === 'string') { f.parent[f.key] = f.value.replace(repl, repl.to); n++; }
          } else if (op === 'set') {
            if (f.parent) { f.parent[f.key] = fromJson(raw); n++; }
          } else if (f.value !== null && typeof f.value === 'object' && !Array.isArray(f.value)
                     && value !== null && typeof value === 'object' && !Array.isArray(value)) {
            Object.assign(f.value, fromJson(raw)); n++;
          } else if (Array.isArray(f.value)) { f.value.push(...[].concat(fromJson(raw))); n++; }
          else if (f.parent && typeof f.value === 'string' && typeof value === 'string') { f.parent[f.key] = f.value + value; n++; }
        }
        return n;
      },
    };
  };

  // A JSON answer's text with a query's edit made, or as it came.
  const editJsonText = query => {
    const q = jsonQuery(query);
    if (!q) return null;
    return text => {
      let o;
      try { o = fromJson(text); } catch (e) { return text; }
      return q.apply(o) ? toJson(o) : text;
    };
  };

  // The fetches needle picks answered at once, without asking the server: with
  // bodyText's empty answers, or (anyBody, for trusted-prevent-fetch only) any text.
  const stopFetches = (needle, directive, anyBody) => {
    if (!needle || typeof win.fetch !== 'function') return;
    const tests = requestTests(needle);
    wrap(win, 'fetch', (target, self, args) => {
      let details;
      try { details = fetchDetails(args); } catch (e) { return apply(target, self, args); }
      if (!passes(tests, details)) return apply(target, self, args);
      const special = /^(emptyObj|emptyArr|length:.*)?$/.test(directive || '');
      const response = new Response(anyBody && !special ? String(directive) : bodyText(directive), { status: 200, statusText: 'OK' });
      try {
        defineProperty(response, 'url', { value: details.url });
        defineProperty(response, 'type', { value: 'basic' });
      } catch (e) { }
      return Promise.resolve(response);
    });
  };

  // The object a dotted name like "Node.prototype" leads to off window, and the last name.
  const ownerOf = chain => {
    const names = String(chain || '').split('.');
    const name = names.pop();
    let owner = win;
    for (const n of names) {
      try { owner = owner[n]; } catch (e) { return null; }
      if (owner === null || owner === undefined) return null;
    }
    return name ? { owner, name } : null;
  };

  // The values set-constant can give (strings are kept to the harmless).
  const constant = raw => {
    switch (raw) {
      case 'undefined': return { value: undefined };
      case 'false': case 'no': return { value: false };
      case 'true': case 'yes': return { value: true };
      case 'null': return { value: null };
      case '': case "''": case '""': case 'emptyStr': return { value: '' };
      case 'noopFunc': return { value: function () { } };
      case 'noopCallbackFunc': return { value: function () { return function () { }; } };
      case 'trueFunc': return { value: function () { return true; } };
      case 'falseFunc': return { value: function () { return false; } };
      case 'throwFunc': return { value: function () { throw new Error(magic); } };
      case 'emptyArr': case '[]': return { value: [] };
      case 'emptyObj': case '{}': return { value: {} };
      case 'NaN': return { value: NaN };
      case 'Infinity': return { value: Infinity };
      case '-Infinity': return { value: -Infinity };
    }
    if (/^-?\d{1,5}$/.test(raw) && Math.abs(Number(raw)) <= 0x7fff) return { value: Number(raw) };
    return null;
  };

  // The values set-*-storage-item and set-cookie can store.
  const harmless = /^(?:|undefined|null|true|false|yes|y|no|n|on|off|ok|accept|accepted|reject|rejected|allow|allowed|deny|denied|disallow|approve|approved|necessary|required|essential|nonessential|hide|hidden|show|dismiss|dismissed|checked|unchecked|enable|enabled|disable|disabled|-?\d{1,13})$/i;

  // ------------------------------------------------------------ the scriptlets

  const timerDefuser = name => (needle, delay) => {
    const hasNeedle = needle !== undefined && needle !== '';
    const hasDelay = delay !== undefined && delay !== '';
    if (!hasNeedle && !hasDelay) return;
    const needleOk = toNegatable(needle);
    let delayOk = () => true;
    if (hasDelay) {
      const negated = delay.startsWith('!');
      const ms = parseInt(negated ? delay.slice(1) : delay, 10);
      if (!isNaN(ms)) delayOk = x => ((x | 0) === ms) !== negated;
    }
    wrap(win, name, (target, self, args) => {
      if (needleOk(sourceOf(args[0])) && delayOk(args[1])) args[0] = function () { };
      return apply(target, self, args);
    });
  };

  const timerBooster = name => (needle, delay, boost) => {
    const needleOk = needle === undefined || needle === '' || needle === '*' ? () => true : toPattern(needle);
    const ms = delay === '*' ? null : (parseInt(delay, 10) || 1000);
    let factor = parseFloat(boost);
    if (!isFinite(factor)) factor = 0.05;
    factor = Math.min(50, Math.max(0.001, factor));
    wrap(win, name, (target, self, args) => {
      if (needleOk(sourceOf(args[0])) && (ms === null || (args[1] | 0) === ms)) args[1] = (args[1] | 0) * factor;
      return apply(target, self, args);
    });
  };

  const storageSetter = which => (key, value) => {
    if (!key) return;
    let store;
    try { store = win[which]; } catch (e) { return; }
    if (!store) return;
    try {
      if (value === '$remove$') {
        const ok = /^\/.+\/[a-z]*$/.test(key) ? toPattern(key) : k => k === key;
        for (let i = store.length - 1; i >= 0; i--) {
          const k = store.key(i);
          if (k !== null && ok(k)) store.removeItem(k);
        }
        return;
      }
      let v = value === undefined ? '' : String(value);
      if (v === 'emptyArr') v = '[]';
      else if (v === 'emptyObj') v = '{}';
      else if (!harmless.test(v)) return;
      if (store.getItem(key) !== v) store.setItem(key, v);
    } catch (e) { }
  };

  const lib = {
    'abort-on-property-read'(chain) {
      if (chain) reach(win, chain, (owner, prop) => trapLeaf(owner, prop, abort, null));
    },

    'abort-on-property-write'(chain) {
      if (chain) reach(win, chain, (owner, prop) => trapLeaf(owner, prop, null, abort));
    },

    'abort-current-script'(chain, needle, context) {
      if (!chain) return;
      const textOk = needle ? toPattern(needle) : null;
      const srcOk = context ? toPattern(context) : null;
      const check = () => {
        const s = doc.currentScript;
        if (!(s instanceof HTMLScriptElement)) return;
        if (srcOk && !srcOk(s.src)) return;
        if (textOk) {
          let text = s.textContent;
          if (text.trim() === '' && s.src.startsWith('data:')) {
            try { text = decodeURIComponent(s.src.slice(s.src.indexOf(',') + 1)); } catch (e) { }
          }
          if (!textOk(text)) return;
        }
        abort();
      };
      reach(win, chain, (owner, prop) => trapLeaf(owner, prop, check, check));
    },

    'abort-on-stack-trace'(chain, needle) {
      if (!chain) return;
      const ok = toNegatable(needle);
      const check = () => { if (ok(callerStack())) abort(); };
      reach(win, chain, (owner, prop) => trapLeaf(owner, prop, check, check));
    },

    'set-constant'(chain, raw, as) {
      if (!chain) return;
      const c = constant(raw === undefined ? 'undefined' : String(raw));
      if (!c) return;
      let value = c.value;
      if (as === 'asFunction') { const v = value; value = function () { return v; }; }
      else if (as === 'asCallback') { const v = value; value = function () { return function () { return v; }; }; }
      else if (as === 'asResolved') value = Promise.resolve(value);
      else if (as === 'asRejected') { value = Promise.reject(value); value.catch(() => { }); }
      reach(win, chain, (owner, prop) => {
        const d = getOwnPropertyDescriptor(owner, prop);
        if (d && !d.configurable) return;
        try {
          defineProperty(owner, prop, {
            configurable: true,
            enumerable: d ? d.enumerable : true,
            get() { return value; },
            set() { },
          });
        } catch (e) { }
      });
    },

    'addEventListener-defuser'(type, needle) {
      const typeOk = toNegatable(type), handlerOk = toNegatable(needle);
      wrap(EventTarget.prototype, 'addEventListener', (target, self, args) => {
        if (typeOk(String(args[0])) && handlerOk(sourceOf(args[1]))) return undefined;
        return apply(target, self, args);
      });
    },

    'no-setTimeout-if': timerDefuser('setTimeout'),
    'no-setInterval-if': timerDefuser('setInterval'),
    'nano-setTimeout-booster': timerBooster('setTimeout'),
    'nano-setInterval-booster': timerBooster('setInterval'),

    'remove-node-text'(nodeName, needle) {
      if (!nodeName || !Observer) return;
      const nameRe = /^\/.+\/[a-z]*$/.test(nodeName) ? toPattern(nodeName) : null;
      const wanted = nodeName.toLowerCase();
      const nameOk = n => nameRe ? nameRe(n) : n === wanted;
      const textOk = toPattern(needle);
      const empty = node => {
        if (!node || !nameOk(node.nodeName.toLowerCase())) return;
        const text = node.textContent;
        if (text === '' || !textOk(text)) return;
        try { node.textContent = node.nodeName === 'SCRIPT' ? scriptText('') : ''; } catch (e) { }
      };
      const check = node => {
        empty(node);
        // A script's text arrives as a text node after the script itself.
        if (node.nodeType === 3) empty(node.parentNode);
      };
      new Observer(records => {
        for (const r of records) for (const node of r.addedNodes) check(node);
      }).observe(doc, { childList: true, subtree: true });
      if (doc.documentElement) {
        const walker = doc.createTreeWalker(doc.documentElement, NodeFilter.SHOW_ELEMENT | NodeFilter.SHOW_TEXT);
        for (let n = walker.currentNode; n; n = walker.nextNode()) empty(n);
      }
    },

    'no-window-open-if'(needle, delay) {
      const ok = toNegatable(needle);
      wrap(win, 'open', (target, self, args) => {
        const url = args[0] === undefined ? '' : String(args[0]);
        if (!ok(url)) return apply(target, self, args);
        // Something shaped like the window that wasn't opened, so the page's
        // script carries on as though it had been.
        const fake = {
          closed: false,
          opener: win,
          location: { href: url },
          close() { this.closed = true; },
          focus() { }, blur() { }, postMessage() { },
          addEventListener() { }, removeEventListener() { },
        };
        const seconds = parseInt(delay, 10);
        if (seconds > 0) later(() => { fake.closed = true; }, seconds * 1000);
        return fake;
      });
    },

    'no-fetch-if'(needle, directive) { stopFetches(needle, directive, false); },

    'no-xhr-if'(needle, directive) {
      if (!needle || !win.XMLHttpRequest) return;
      const tests = requestTests(needle);
      const stopped = new WeakMap();
      const proto = XMLHttpRequest.prototype;
      wrap(proto, 'open', (target, self, args) => {
        const details = { method: String(args[0] || 'GET').toUpperCase(), url: String(args[1]) };
        try { details.url = new URL(details.url, location.href).href; } catch (e) { }
        if (passes(tests, details)) stopped.set(self, details); else stopped.delete(self);
        return apply(target, self, args);
      });
      wrap(proto, 'send', (target, self, args) => {
        const details = stopped.get(self);
        if (!details) return apply(target, self, args);
        // An empty answer, as if the server had sent it.
        const text = bodyText(directive);
        let response = text;
        switch (self.responseType) {
          case 'json': try { response = text ? JSON.parse(text) : null; } catch (e) { response = null; } break;
          case 'arraybuffer': response = new ArrayBuffer(0); break;
          case 'blob': response = new Blob([]); break;
          case 'document': response = null; break;
        }
        try {
          defineProperty(self, 'readyState', { value: 4 });
          defineProperty(self, 'status', { value: 200 });
          defineProperty(self, 'statusText', { value: 'OK' });
          defineProperty(self, 'responseURL', { value: details.url });
          defineProperty(self, 'response', { value: response });
          if (self.responseType === '' || self.responseType === 'text') defineProperty(self, 'responseText', { value: text });
        } catch (e) { }
        later(() => {
          self.dispatchEvent(new Event('readystatechange'));
          self.dispatchEvent(new ProgressEvent('load'));
          self.dispatchEvent(new ProgressEvent('loadend'));
        }, 1);
        return undefined;
      });
    },

    'noeval-if'(needle) {
      const ok = toNegatable(needle);
      wrap(win, 'eval', (target, self, args) => ok(String(args[0])) ? undefined : apply(target, self, args));
    },

    'noeval'() {
      wrap(win, 'eval', () => undefined);
    },

    'json-prune'(prune, needed) {
      const p = pruner(prune, needed);
      if (!p) return;
      const prune1 = o => { p(o); return o; };
      wrap(JSON, 'parse', (target, self, args) => prune1(apply(target, self, args)));
      if (win.Response) wrap(Response.prototype, 'json', (target, self, args) => apply(target, self, args).then(prune1));
    },

    // The same for answers to fetches and XMLHttpRequests, before the page
    // reads them (propsToMatch picks which, as no-fetch-if's needle does).
    'json-prune-fetch-response'(prune, needed, ...rest) {
      const edit = pruneText(prune, needed);
      if (edit) editFetchResponses(requestTests(varargs(rest).propsToMatch || ''), edit);
    },
    'json-prune-xhr-response'(prune, needed, ...rest) {
      const edit = pruneText(prune, needed);
      if (edit) editXhrResponses(requestTests(varargs(rest).propsToMatch || ''), edit);
    },
    'json-edit-fetch-response'(query, ...rest) {
      const edit = editJsonText(query);
      if (edit) editFetchResponses(requestTests(varargs(rest).propsToMatch || ''), edit);
    },
    'json-edit-xhr-response'(query, ...rest) {
      const edit = editJsonText(query);
      if (edit) editXhrResponses(requestTests(varargs(rest).propsToMatch || ''), edit);
    },

    // Trusted: text replaced in the answers to the requests propsToMatch picks.
    'trusted-replace-fetch-response'(pattern, replacement, propsToMatch) {
      const edit = replacer(pattern, replacement);
      if (edit) editFetchResponses(requestTests(propsToMatch || ''), edit);
    },
    'trusted-replace-xhr-response'(pattern, replacement, propsToMatch) {
      const edit = replacer(pattern, replacement);
      if (edit) editXhrResponses(requestTests(propsToMatch || ''), edit);
    },

    // Trusted: what a function is handed (argument argPos) edited by a query
    // before it gets it, on a copy: JSON.stringify, say, writing a request.
    'trusted-edit-inbound-object'(chain, argPos, query) {
      const q = jsonQuery(query), at = ownerOf(chain);
      if (!q || !at) return;
      const pos = parseInt(argPos, 10) || 0;
      const clone = win.structuredClone;
      wrap(at.owner, at.name, (target, self, args) => {
        const value = args[pos];
        if (value !== null && typeof value === 'object' && q.matches(value)) {
          let copy = null;
          try { copy = clone ? apply(clone, win, [value]) : fromJson(toJson(value)); }
          catch (e) { try { copy = fromJson(toJson(value)); } catch (x) { } }
          if (copy !== null) {
            q.apply(copy);
            args = Array.from(args);
            args[pos] = copy;
          }
        }
        return apply(target, self, args);
      });
    },

    // Trusted: a frame added through method (Node.prototype.appendChild) gets
    // this window's prop (its trapped fetch), so the page can't take a clean
    // one from a frame it makes.
    'trusted-prevent-dom-bypass'(method, prop) {
      const at = ownerOf(method);
      if (!at || !prop) return;
      const share = frame => {
        try {
          const w = frame.contentWindow;
          if (w && w !== win) defineProperty(w, prop, { configurable: true, writable: true, value: win[prop] });
        } catch (e) { }
      };
      wrap(at.owner, at.name, (target, self, args) => {
        const result = apply(target, self, args);
        try {
          for (const node of args) {
            if (!node || (node.nodeType !== 1 && node.nodeType !== 11)) continue;
            if (node.nodeName === 'IFRAME') share(node);
            else if (node.querySelectorAll) for (const f of node.querySelectorAll('iframe')) share(f);
          }
        } catch (e) { }
        return result;
      });
    },

    // Trusted: as no-fetch-if, with any answer text.
    'trusted-prevent-fetch'(needle, body) { stopFetches(needle, body, true); },

    // Trusted: text replaced in the page's own elements of a kind (its inline
    // scripts, say) as they arrive, before a script runs. Options after:
    // sedCount n (stop after n), condition /re/ (only text it matches),
    // excludes /re/ (never text it matches: one already edited, say).
    'replace-node-text'(nodeName, pattern, replacement, ...rest) {
      const edit = replacer(pattern, replacement);
      if (!nodeName || !edit || !Observer) return;
      const options = varargs(rest);
      const most = parseInt(options.sedCount, 10) || 0;
      const condition = options.condition ? toPattern(options.condition) : null;
      const excludes = options.excludes ? toPattern(options.excludes) : null;
      const nameRe = /^\/.+\/[a-z]*$/.test(nodeName) ? toPattern(nodeName) : null;
      const wanted = nodeName.toLowerCase();
      const nameOk = n => nameRe ? nameRe(n) : n === wanted;
      const edited = new WeakSet();
      let count = 0, observer = null;
      const change = node => {
        if (!node || edited.has(node) || !nameOk(node.nodeName.toLowerCase())) return;
        const text = node.textContent;
        if (!text || (condition && !condition(text)) || (excludes && excludes(text))) return;
        const next = edit(text);
        if (next === text) return;
        edited.add(node);
        try { node.textContent = node.nodeName === 'SCRIPT' ? scriptText(next) : next; } catch (e) { return; }
        if (most > 0 && ++count >= most && observer) observer.disconnect();
      };
      const check = node => {
        change(node);
        // A script's text arrives as a text node after the script itself.
        if (node.nodeType === 3) change(node.parentNode);
      };
      observer = new Observer(records => {
        for (const r of records) for (const node of r.addedNodes) check(node);
      });
      observer.observe(doc, { childList: true, subtree: true });
      if (doc.documentElement) {
        const walker = doc.createTreeWalker(doc.documentElement, NodeFilter.SHOW_ELEMENT);
        for (let n = walker.currentNode; n; n = walker.nextNode()) change(n);
      }
    },

    'set-local-storage-item': storageSetter('localStorage'),
    'set-session-storage-item': storageSetter('sessionStorage'),

    'set-cookie'(name, value, path) {
      if (!name || !/^[^\s;=,]+$/.test(name)) return;
      value = value === undefined ? '' : String(value);
      if (!harmless.test(value)) return;
      try {
        if (doc.cookie.split(';').some(c => c.trim().split('=')[0] === name)) return;
        let cookie = name + '=' + encodeURIComponent(value);
        if (path !== 'none') cookie += '; path=' + (path && path.startsWith('/') ? path : '/');
        doc.cookie = cookie;
      } catch (e) { }
    },

    'remove-cookie'(needle) {
      const ok = toPattern(needle);
      const clear = () => {
        let all;
        try { all = doc.cookie; } catch (e) { return; }
        if (!all) return;
        const domains = [''];
        for (let h = location.hostname; h.includes('.'); h = h.slice(h.indexOf('.') + 1)) domains.push(h, '.' + h);
        for (const part of all.split(';')) {
          const eq = part.indexOf('=');
          const name = (eq < 0 ? part : part.slice(0, eq)).trim();
          if (!name || !ok(name)) continue;
          for (const d of domains)
            for (const p of ['/', '']) {
              try {
                doc.cookie = name + '=; max-age=0; expires=Thu, 01 Jan 1970 00:00:00 GMT'
                  + (d ? '; domain=' + d : '') + (p ? '; path=' + p : '');
              } catch (e) { }
            }
        }
      };
      clear();
      listen(win, 'beforeunload', clear);
      listen(doc, 'visibilitychange', () => { if (doc.visibilityState === 'hidden') clear(); });
    },

    'remove-attr'(attrs, selector, behavior) {
      const names = String(attrs || '').split(/\s*\|\s*/).filter(Boolean);
      if (!names.length) return;
      const sel = selector || names.map(a => '[' + a + ']').join(',');
      whenReady(() => {
        let found;
        try { found = doc.querySelectorAll(sel); } catch (e) { return; }
        for (const el of found) for (const a of names) if (el.hasAttribute(a)) el.removeAttribute(a);
      }, behavior, names);
    },

    'remove-class'(classes, selector, behavior) {
      const names = String(classes || '').split(/\s*\|\s*/).filter(Boolean);
      if (!names.length) return;
      const sel = selector || names.map(c => '.' + CSS.escape(c)).join(',');
      whenReady(() => {
        let found;
        try { found = doc.querySelectorAll(sel); } catch (e) { return; }
        for (const el of found) el.classList.remove(...names);
      }, behavior, ['class']);
    },

    'href-sanitizer'(selector, source) {
      if (!selector) return;
      source = source || 'text';
      const web = s => {
        try {
          const u = new URL(String(s).trim());
          return u.protocol === 'https:' || u.protocol === 'http:' ? u.href : null;
        } catch (e) { return null; }
      };
      whenReady(() => {
        let links;
        try { links = doc.querySelectorAll(selector); } catch (e) { return; }
        for (const a of links) {
          if (!a.hasAttribute('href')) continue;
          let to = null;
          if (source === 'text') to = web(a.textContent);
          else if (source.startsWith('?')) {
            try { to = web(new URL(a.href).searchParams.get(source.slice(1)) || ''); } catch (e) { }
          } else if (/^\[.+\]$/.test(source)) to = web(a.getAttribute(source.slice(1, -1)) || '');
          if (to && to !== a.href) a.setAttribute('href', to);
        }
      }, 'stay', ['href']);
    },

    'nowebrtc'() {
      if (!win.RTCPeerConnection) return;
      const done = () => Promise.resolve();
      const Fake = function RTCPeerConnection() { };
      Fake.prototype = {
        close() { }, createDataChannel() { return {}; }, createOffer: done, createAnswer: done,
        setLocalDescription: done, setRemoteDescription: done, addIceCandidate: done,
        addEventListener() { }, removeEventListener() { },
      };
      for (const name of ['RTCPeerConnection', 'webkitRTCPeerConnection'])
        if (win[name]) try { win[name] = Fake; } catch (e) { }
    },

    'nofab'() {
      const Fab = function () { };
      Fab.prototype = {
        check() { }, clearEvent() { }, emitEvent() { }, setOption() { },
        on(detected, fn) { if (!detected && typeof fn === 'function') fn(); return this; },
        onDetected() { return this; },
        onNotDetected(fn) { if (typeof fn === 'function') fn(); return this; },
      };
      const instance = new Fab();
      const fixed = (name, value) => {
        try { defineProperty(win, name, { configurable: true, get() { return value; }, set() { } }); } catch (e) { }
      };
      for (const name of ['FuckAdBlock', 'BlockAdBlock', 'SniffAdBlock']) fixed(name, Fab);
      for (const name of ['fuckAdBlock', 'blockAdBlock', 'sniffAdBlock']) fixed(name, instance);
    },
  };

  for (const call of calls) {
    if (!Array.isArray(call)) continue;
    const fn = lib[call[0]];
    if (typeof fn !== 'function') continue;
    try { fn(...call.slice(1)); } catch (e) { }
  }
})
