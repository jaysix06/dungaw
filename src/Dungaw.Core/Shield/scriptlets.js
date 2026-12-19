// Dungaw's scriptlets: small scripts the filter lists ask for by name, run in a
// page before any of its own. The names and arguments are uBlock Origin's, so
// the lists' rules work as written; this code is Dungaw's own (MIT), written
// from what each scriptlet is documented to do. Nothing here sends anything
// anywhere. The "trusted" ones can set any value, click, and add HTML or code
// the list gives them (replace-node-text, trusted-create-html), so
// ScriptletFilters takes them from uBlock's own lists only, as uBlock does.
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
  const nativeAtob = win.atob, nativeBtoa = win.btoa;

  // Text for a script element, or HTML to parse, on a page that only takes them
  // through a Trusted Types policy (YouTube's do): one policy of Dungaw's, made
  // the first time.
  let scriptPolicy;
  const policy = () => {
    if (scriptPolicy === undefined) {
      scriptPolicy = null;
      try {
        if (win.trustedTypes && win.trustedTypes.createPolicy)
          scriptPolicy = win.trustedTypes.createPolicy('dungaw-scriptlets', { createScript: s => s, createHTML: s => s });
      } catch (e) { }
    }
    return scriptPolicy;
  };
  const scriptText = text => policy() ? scriptPolicy.createScript(text) : text;
  const htmlText = text => policy() ? scriptPolicy.createHTML(text) : text;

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
    // "v2:" in front names the version of the syntax; this reads the one there is.
    const q = String(query || '').trim().replace(/^v\d+:/, '');
    if (!q) return null;
    let i = q[0] === '$' ? 1 : 0;
    const steps = [];
    const readKey = () => {
      const start = i;
      // A key given as /regex/flags, which may hold dots and brackets of its own.
      if (q[i] === '/') {
        let j = i + 1;
        while (j < q.length && q[j] !== '/') j += q[j] === '\\' ? 2 : 1;
        if (j < q.length) {
          j++;
          while (j < q.length && /[a-z]/.test(q[j])) j++;
          i = j;
          return q.slice(start, i);
        }
      }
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
        const re = /^\/(.+)\/([a-z]*)$/s.exec(key);
        if (re) {
          let keyRe;
          try { keyRe = new RegExp(re[1], re[2]); } catch (e) { return null; }
          steps.push({ kind: 'keyRe', re: keyRe });
        } else steps.push({ kind: 'key', key });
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
            case 'keyRe': for (const [k, x] of children(v)) if (step.re.test(String(k))) next.push({ parent: v, key: k, value: x }); break;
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
      // Whether it only takes things out: all the ordinary (untrusted) edits may do.
      removes: op === 'remove',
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
  const jsonTextEdit = q => text => {
    let o;
    try { o = fromJson(text); } catch (e) { return text; }
    return q.apply(o) ? toJson(o) : text;
  };

  // The fetches needle picks answered at once, without asking the server: with
  // bodyText's empty answers, or (anyBody, for trusted-prevent-fetch only) any text.
  // responseProps (trusted only): the made-up answer's own, as JSON:
  // {"headers": {...}, "type": "cors", "status": 200, "statusText": "OK"}.
  const stopFetches = (needle, directive, anyBody, responseProps) => {
    if (!needle || typeof win.fetch !== 'function') return;
    const tests = requestTests(needle);
    let props = {};
    if (anyBody && responseProps) { try { props = fromJson(responseProps) || {}; } catch (e) { } }
    wrap(win, 'fetch', (target, self, args) => {
      let details;
      try { details = fetchDetails(args); } catch (e) { return apply(target, self, args); }
      if (!passes(tests, details)) return apply(target, self, args);
      const special = /^(emptyObj|emptyArr|length:.*)?$/.test(directive || '');
      const init = { status: 200, statusText: 'OK' };
      if (typeof props.status === 'number') init.status = props.status;
      if (typeof props.statusText === 'string') init.statusText = props.statusText;
      if (props.headers && typeof props.headers === 'object') init.headers = props.headers;
      let response;
      try { response = new Response(anyBody && !special ? String(directive) : bodyText(directive), init); }
      catch (e) { response = new Response(bodyText(directive), { status: 200, statusText: 'OK' }); }
      try {
        defineProperty(response, 'url', { value: details.url });
        defineProperty(response, 'type', { value: typeof props.type === 'string' ? props.type : 'basic' });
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

  // A query for the ordinary edits, which may only take things out; null otherwise.
  const removalQuery = query => {
    const q = jsonQuery(query);
    return q && q.removes ? q : null;
  };
  // The ordinary edits take things out; the trusted ones may set them too.
  const editQuery = (query, trusted) => trusted ? jsonQuery(query) : removalQuery(query);
  // Which requests: "propsToMatch, /api/" after the scriptlet's own arguments,
  // or the pattern alone.
  const propsOf = rest => rest.length % 2 === 1 ? rest[0] : (varargs(rest).propsToMatch || '');

  // What JSON.parse (and a Response's json()) hands the page, edited. Options
  // after: matches /re/ (only JSON text it matches).
  const jsonEdit = trusted => (query, ...rest) => {
    const q = editQuery(query, trusted);
    if (!q) return;
    const textOk = varargs(rest).matches ? toPattern(varargs(rest).matches) : null;
    const edit = o => { if (o !== null && typeof o === 'object') q.apply(o); return o; };
    wrap(JSON, 'parse', (target, self, args) => {
      const result = apply(target, self, args);
      if (textOk && !textOk(String(args[0]))) return result;
      return edit(result);
    });
    if (win.Response && !textOk) wrap(Response.prototype, 'json', (target, self, args) => apply(target, self, args).then(edit));
  };

  // The answers to the fetches and XMLHttpRequests propsToMatch picks, edited
  // before the page reads them.
  const jsonEditFetchResponse = trusted => (query, ...rest) => {
    const q = editQuery(query, trusted);
    if (q) editFetchResponses(requestTests(propsOf(rest)), jsonTextEdit(q));
  };
  const jsonEditXhrResponse = trusted => (query, ...rest) => {
    const q = editQuery(query, trusted);
    if (q) editXhrResponses(requestTests(propsOf(rest)), jsonTextEdit(q));
  };

  // What a page sends as a fetch's JSON body, edited first.
  const jsonEditFetchRequest = trusted => (query, ...rest) => {
    const q = editQuery(query, trusted);
    if (!q || typeof win.fetch !== 'function') return;
    const tests = requestTests(propsOf(rest));
    wrap(win, 'fetch', (target, self, args) => {
      try {
        const init = args[1];
        if (init && typeof init.body === 'string' && passes(tests, fetchDetails(args))) {
          const o = fromJson(init.body);
          if (q.apply(o)) {
            args = Array.from(args);
            args[1] = Object.assign({}, init, { body: toJson(o) });
          }
        }
      } catch (e) { }
      return apply(target, self, args);
    });
  };

  // The values the trusted scriptlets can set: set-constant's, any number,
  // json:<JSON>, or {"value": <JSON>}. Null for anything else.
  const trustedValue = raw => {
    raw = raw === undefined ? 'undefined' : String(raw);
    const c = constant(raw);
    if (c) return c;
    if (/^-?\d+(?:\.\d+)?$/.test(raw)) return { value: Number(raw) };
    if (raw.startsWith('json:')) { try { return { value: fromJson(raw.slice(5)) }; } catch (e) { return null; } }
    if (raw.startsWith('{') && raw.endsWith('}')) {
      try { const o = fromJson(raw); if (o && typeof o === 'object' && own(o, 'value')) return { value: o.value }; } catch (e) { }
    }
    return null;
  };
  // A value as a function returning it, a callback, or a promise ("as, function").
  const shaped = (value, as) => {
    switch (as) {
      case 'function': case 'asFunction': return function () { return value; };
      case 'callback': case 'asCallback': return function () { return function () { return value; }; };
      case 'resolved': case 'asResolved': return Promise.resolve(value);
      case 'rejected': case 'asRejected': { const p = Promise.reject(value); p.catch(() => { }); return p; }
    }
    return value;
  };
  // window's chain fixed at value, whatever the page sets it to.
  const fixValue = (chain, value) => {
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
  };

  // $now$ and the like, for the trusted storage and cookie setters.
  const stamped = value => {
    value = value === undefined ? '' : String(value);
    if (value === '$now$') return String(Date.now());
    if (value === '$currentDate$') return String(new Date());
    if (value === '$currentISODate$') return new Date().toISOString();
    return value;
  };

  // A cookie's value as the page sees it; null without one.
  const cookieValue = name => {
    try {
      for (const part of doc.cookie.split(';')) {
        const eq = part.indexOf('=');
        if ((eq < 0 ? part : part.slice(0, eq)).trim() === name) return eq < 0 ? '' : part.slice(eq + 1).trim();
      }
    } catch (e) { }
    return null;
  };

  // A list of selectors, split at the commas between them (not those inside
  // brackets, parentheses or quotes).
  const splitSelectors = text => {
    const out = [];
    let depth = 0, quote = '', start = 0;
    for (let i = 0; i < text.length; i++) {
      const c = text[i];
      if (quote) { if (c === '\\') i++; else if (c === quote) quote = ''; continue; }
      if (c === '"' || c === "'") quote = c;
      else if (c === '(' || c === '[') depth++;
      else if (c === ')' || c === ']') depth--;
      else if (c === ',' && depth === 0) { out.push(text.slice(start, i).trim()); start = i + 1; }
    }
    out.push(text.slice(start).trim());
    return out.filter(Boolean);
  };

  // A function off window replaced by a Proxy whose call and new go through
  // handler(call, self, args), call(args) doing what the function would have.
  // While handler does its own work, the function is itself again: wrapping
  // String.prototype.includes, say, which the handler's own checks use.
  const wrapCallable = (chain, handler) => {
    const at = ownerOf(chain);
    if (!at) return false;
    let original;
    try { original = at.owner[at.name]; } catch (e) { return false; }
    if (typeof original !== 'function') return false;
    let busy = false;
    const through = (run, direct) => {
      if (busy) return direct();
      busy = true;
      try { return run(); } finally { busy = false; }
    };
    const plain = fn => a => { busy = false; try { return fn(a); } finally { busy = true; } };
    try {
      at.owner[at.name] = new Proxy(original, {
        apply: (t, self, args) => through(
          () => handler(plain(a => apply(t, self, a)), self, Array.from(args)),
          () => apply(t, self, args)),
        construct: (t, args, nt) => through(
          () => handler(plain(a => Reflect.construct(t, a, nt)), undefined, Array.from(args)),
          () => Reflect.construct(t, args, nt)),
      });
    } catch (e) { return false; }
    return at.owner[at.name] !== original;
  };

  // The requests an address pattern picks (all of them when it's empty).
  const urlTests = pattern => pattern ? [['url', toPattern(pattern)]] : [];

  // An XML answer (a DASH manifest, a VAST ad list) with what selector finds
  // taken out: a CSS selector, or xpath(...), which can find attributes too.
  // Only when the document has what needed finds, if given. As it came otherwise.
  const pruneXml = (selector, needed) => {
    if (!selector || !win.DOMParser || !win.XMLSerializer) return null;
    const find = (xml, sel) => {
      const x = /^xpath\((.+)\)$/s.exec(sel);
      if (!x) { try { return Array.from(xml.querySelectorAll(sel)); } catch (e) { return []; } }
      const out = [];
      try {
        const r = xml.evaluate(x[1], xml, null, XPathResult.ORDERED_NODE_SNAPSHOT_TYPE, null);
        for (let k = 0; k < r.snapshotLength; k++) out.push(r.snapshotItem(k));
      } catch (e) { }
      return out;
    };
    return text => {
      if (typeof text !== 'string' || !/^\s*</.test(text)) return text;
      let xml;
      try { xml = new DOMParser().parseFromString(text, 'text/xml'); } catch (e) { return text; }
      if (!xml || xml.querySelector('parsererror')) return text;
      if (needed && find(xml, needed).length === 0) return text;
      const found = find(xml, selector);
      if (!found.length) return text;
      for (const n of found) {
        try {
          if (n.nodeType === 2) n.ownerElement.removeAttributeNode(n);
          else if (n.parentNode) n.parentNode.removeChild(n);
        } catch (e) { }
      }
      try { return new XMLSerializer().serializeToString(xml); } catch (e) { return text; }
    };
  };

  // An M3U8 playlist with the ad segments pattern finds taken out. A pattern
  // with the m or s flag works on the whole text; any other, line by line: a
  // segment's address with the #EXTINF before it, or a tag line (with the
  // address after it, for #EXTINF).
  const pruneM3u = pattern => {
    if (!pattern) return null;
    const m = /^\/(.+)\/([dgimsuvy]*)$/s.exec(String(pattern));
    let whole = null, line;
    if (m && /[ms]/.test(m[2])) {
      try { whole = new RegExp(m[1], m[2].includes('g') ? m[2] : m[2] + 'g'); } catch (e) { return null; }
    } else line = toPattern(pattern);
    return text => {
      if (typeof text !== 'string' || !text.trimStart().startsWith('#EXTM3U')) return text;
      if (whole) return text.replace(whole, '');
      const lines = text.split(/\r?\n/);
      const drop = new Set();
      for (let k = 0; k < lines.length; k++) {
        const l = lines[k];
        if (!l || !line(l)) continue;
        drop.add(k);
        if (l.startsWith('#')) {
          if (l.startsWith('#EXTINF') && k + 1 < lines.length && !lines[k + 1].startsWith('#')) drop.add(k + 1);
        } else if (k > 0 && lines[k - 1].startsWith('#EXTINF')) drop.add(k - 1);
      }
      return drop.size ? lines.filter((_, k) => !drop.has(k)).join('\n') : text;
    };
  };

  // A note at the top of the page, closed by a click: for a clipboard write
  // that was stopped. Text only; nothing in it runs.
  const notice = message => {
    const show = () => {
      if (!doc.body) return;
      const box = doc.createElement('div');
      box.setAttribute('role', 'alert');
      box.style.cssText = 'all:initial;position:fixed;z-index:2147483647;top:16px;left:50%;transform:translateX(-50%);'
        + 'max-width:min(560px,90vw);padding:12px 16px;border-radius:10px;background:#1f1f1f;color:#fff;'
        + 'font:14px/1.4 system-ui,sans-serif;box-shadow:0 8px 24px rgba(0,0,0,.35);cursor:pointer;white-space:pre-wrap;word-break:break-word';
      box.textContent = message;
      listen(box, 'click', () => box.remove());
      doc.body.appendChild(box);
      later(() => box.remove(), 15000);
    };
    if (doc.body) show(); else listen(doc, 'DOMContentLoaded', show, { once: true });
  };

  // BlockAdBlock's script, by what's in it, whatever it's called.
  const babSignatures = [
    ['blockadblock'],
    ['babasbm'],
    [/getItem\('babn'\)/],
    ['getElementById', 'String.fromCharCode', 'ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789', 'charAt',
      'DOMContentLoaded', 'AdBlock', 'addEventListener', 'doScroll', 'fromCharCode', '<<2|r>>4', 'sessionStorage',
      'clientWidth', 'localStorage', 'Math', 'random'],
  ];
  const looksLikeBab = text => babSignatures.some(sig => sig.every(t => typeof t === 'string' ? text.includes(t) : t.test(text)));

  // Handed by a trusted scriptlet to an ordinary one it builds on; no list can pass it.
  const TRUST = {};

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

  const storageSetter = (which, trusted) => (key, value) => {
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
      let v = trusted ? stamped(value) : (value === undefined ? '' : String(value));
      if (v === 'emptyArr') v = '[]';
      else if (v === 'emptyObj') v = '{}';
      else if (!trusted && !harmless.test(v)) return;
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

    // With trust (from trusted-prevent-xhr only), the answer can be any text.
    'no-xhr-if'(needle, directive, trust) {
      if (!needle || !win.XMLHttpRequest) return;
      const anyBody = trust === TRUST && !/^(emptyObj|emptyArr|length:.*)?$/.test(directive || '');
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
        const text = anyBody ? String(directive) : bodyText(directive);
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
    'json-edit-fetch-response': jsonEditFetchResponse(false),
    'json-edit-xhr-response': jsonEditXhrResponse(false),
    'trusted-json-edit-fetch-response': jsonEditFetchResponse(true),
    'trusted-json-edit-xhr-response': jsonEditXhrResponse(true),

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
    'trusted-prevent-fetch'(needle, body, responseProps) { stopFetches(needle, body, true, responseProps); },

    // Trusted: as no-xhr-if, with any answer text.
    'trusted-prevent-xhr'(needle, body) { lib['no-xhr-if'](needle, body, TRUST); },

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

    'set-local-storage-item': storageSetter('localStorage', false),
    'set-session-storage-item': storageSetter('sessionStorage', false),
    'trusted-set-local-storage-item': storageSetter('localStorage', true),
    'trusted-set-session-storage-item': storageSetter('sessionStorage', true),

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

    // BlockAdBlock, however it's renamed: its code never gets to run, through
    // eval or a timer.
    'nobab'() {
      wrap(win, 'eval', (target, self, args) => typeof args[0] === 'string' && looksLikeBab(args[0]) ? undefined : apply(target, self, args));
      wrap(win, 'setTimeout', (target, self, args) => {
        const code = sourceOf(args[0]);
        if (code && looksLikeBab(code)) return 0;
        return apply(target, self, args);
      });
    },

    'json-edit': jsonEdit(false),
    'trusted-json-edit': jsonEdit(true),
    'json-edit-fetch-request': jsonEditFetchRequest(false),
    'trusted-json-edit-fetch-request': jsonEditFetchRequest(true),

    // What json-edit-xhr-response does, for each line of a JSON-lines answer.
    'jsonl-edit-xhr-response'(query, ...rest) {
      const q = removalQuery(query);
      if (!q) return;
      editXhrResponses(requestTests(propsOf(rest)), text => {
        let changed = false;
        const lines = text.split('\n').map(line => {
          if (!line.trim()) return line;
          let o;
          try { o = fromJson(line); } catch (e) { return line; }
          if (!q.apply(o)) return line;
          changed = true;
          return toJson(o);
        });
        return changed ? lines.join('\n') : text;
      });
    },

    // When the page sets window's chain, what the query finds is taken out of it first.
    'edit-object-on-setter'(chain, query) {
      const q = removalQuery(query);
      if (!chain || !q) return;
      const edit = v => { if (v !== null && typeof v === 'object') try { q.apply(v); } catch (e) { } };
      reach(win, chain, (owner, prop) => {
        try { edit(owner[prop]); } catch (e) { }
        trapLeaf(owner, prop, null, edit);
      });
    },

    // XML answers (DASH manifests, VAST) to the requests urlPattern picks, pruned.
    'xml-prune'(selector, needed, urlPattern) {
      const edit = pruneXml(selector, needed);
      if (!edit) return;
      editFetchResponses(urlTests(urlPattern), edit);
      editXhrResponses(urlTests(urlPattern), edit);
    },
    'mpegdash-prune'(selector, urlPattern) {
      const edit = pruneXml(selector, '');
      if (!edit) return;
      editFetchResponses(urlTests(urlPattern), edit);
      editXhrResponses(urlTests(urlPattern), edit);
    },

    // M3U8 playlists the requests urlPattern picks get, without their ad segments.
    'm3u-prune'(pattern, urlPattern) {
      const edit = pruneM3u(pattern);
      if (!edit) return;
      editFetchResponses(urlTests(urlPattern), edit);
      editXhrResponses(urlTests(urlPattern), edit);
    },

    // PopAds: its names taken, so its script finds nothing to work with.
    'popads-dummy'() {
      for (const name of ['PopAds', 'popns'])
        try { delete win[name]; defineProperty(win, name, { value: {}, writable: false, configurable: false }); } catch (e) { }
    },
    // PopAds' script stopped the moment it sets them up.
    'popads.net'() {
      for (const name of ['PopAds', 'popns']) trapLeaf(win, name, null, abort);
    },

    // A <meta http-equiv="refresh"> leaves the page where it is: stopped at
    // the moment it would go (the delay given, or the page's own).
    'refresh-defuser'(delay) {
      const defuse = () => {
        const meta = doc.querySelector('meta[http-equiv="refresh" i][content]');
        if (!meta) return;
        const seconds = Math.max(parseFloat(delay === undefined || delay === '' ? meta.getAttribute('content') : delay) || 0, 0);
        later(() => { try { win.stop(); } catch (e) { } }, seconds * 1000);
      };
      if (doc.readyState !== 'loading') defuse(); else listen(doc, 'DOMContentLoaded', defuse, { once: true });
    },

    // innerHTML isn't set on what selector finds ("*": anything) when the HTML matches needle.
    'prevent-innerHTML'(selector, needle) {
      const d = getOwnPropertyDescriptor(Element.prototype, 'innerHTML');
      if (!d || !d.set) return;
      const ok = toNegatable(needle);
      const any = !selector || selector === '*';
      try {
        defineProperty(Element.prototype, 'innerHTML', {
          configurable: true, enumerable: d.enumerable, get: d.get,
          set(v) {
            let hit = false;
            try { hit = (any || this.matches(selector)) && ok(String(v)); } catch (e) { }
            if (!hit) apply(d.set, this, [v]);
          },
        });
      } catch (e) { }
    },

    // requestAnimationFrame callbacks whose code matches needle never run.
    'norafif'(needle) {
      if (needle === undefined || needle === '' || typeof win.requestAnimationFrame !== 'function') return;
      const ok = toNegatable(needle);
      wrap(win, 'requestAnimationFrame', (target, self, args) => {
        if (ok(sourceOf(args[0]))) args[0] = function () { };
        return apply(target, self, args);
      });
    },

    // set-cookie, and the page loaded again once it's set, for sites that only
    // look at their cookies as they load.
    'set-cookie-reload'(name, value, path) {
      const has = () => { try { return doc.cookie.split(';').some(c => c.trim().split('=')[0] === name); } catch (e) { return false; } };
      if (!name || has()) return;
      lib['set-cookie'](name, value, path);
      if (has()) try { location.reload(); } catch (e) { }
    },

    // An attribute set on what selector finds: to a number, true or false,
    // nothing, or another of its own attributes ("[data-src]"). Never an event
    // handler. With trust (trusted-set-attr), to any value.
    'set-attr'(selector, attr, value, trust) {
      const trusted = trust === TRUST;
      if (!selector || !attr || !/^[\w-]+$/.test(attr) || (!trusted && /^on/i.test(attr))) return;
      value = value === undefined ? '' : String(value);
      const copy = /^\[([\w-]+)\]$/.exec(value);
      if (!copy && !trusted && !/^(?:-?\d+|true|false|)$/.test(value)) return;
      whenReady(() => {
        let found;
        try { found = doc.querySelectorAll(selector); } catch (e) { return; }
        for (const el of found) {
          let v = value;
          if (copy) {
            if (!el.hasAttribute(copy[1])) continue;
            v = el.getAttribute(copy[1]);
            if (/^\s*javascript:/i.test(v)) continue;
          }
          if (el.getAttribute(attr) !== v) try { el.setAttribute(attr, v); } catch (e) { }
        }
      }, 'stay', copy ? [copy[1]] : undefined);
    },

    // What selector finds reports these values to the page's own look at its
    // style (getComputedStyle) and size (getBoundingClientRect): property,
    // value, property, value...
    'spoof-css'(selector, ...pairs) {
      if (!selector) return;
      const spoofed = {};
      const camel = s => s.replace(/-([a-z])/g, (_, c) => c.toUpperCase());
      for (let k = 0; k + 1 < pairs.length; k += 2) {
        if (pairs[k] === 'debug') continue;
        spoofed[pairs[k]] = pairs[k + 1];
        spoofed[camel(pairs[k])] = pairs[k + 1];
      }
      if (!Object.keys(spoofed).length) return;
      const hit = el => { try { return el instanceof Element && el.matches(selector); } catch (e) { return false; } };
      wrap(win, 'getComputedStyle', (target, self, args) => {
        const style = apply(target, self, args);
        if (!hit(args[0]) || args[1]) return style;
        return new Proxy(style, {
          get(t, prop) {
            if (prop === 'getPropertyValue') return name => own(spoofed, name) ? spoofed[name] : t.getPropertyValue(name);
            if (typeof prop === 'string' && own(spoofed, prop)) return spoofed[prop];
            const v = Reflect.get(t, prop, t);
            return typeof v === 'function' ? v.bind(t) : v;
          },
        });
      });
      const sizes = ['top', 'left', 'right', 'bottom', 'width', 'height', 'x', 'y'].filter(p => own(spoofed, p));
      if (sizes.length) wrap(Element.prototype, 'getBoundingClientRect', (target, self, args) => {
        const rect = apply(target, self, args);
        if (!hit(self)) return rect;
        const r = { x: rect.x, y: rect.y, top: rect.top, left: rect.left, right: rect.right, bottom: rect.bottom, width: rect.width, height: rect.height };
        for (const p of sizes) { const n = parseFloat(spoofed[p]); if (!isNaN(n)) r[p] = n; }
        return new Proxy(rect, { get: (t, p) => own(r, p) ? r[p] : (typeof t[p] === 'function' ? t[p].bind(t) : t[p]) });
      });
    },

    // Links that would open somewhere else (with a target) don't open at all.
    'disable-newtab-links'() {
      listen(doc, 'click', e => {
        for (let n = e.target; n; n = n.parentNode) {
          if (n.localName === 'a' && n.hasAttribute('target')) { e.stopPropagation(); e.preventDefault(); return; }
        }
      }, true);
    },

    'alert-buster'() {
      wrap(win, 'alert', () => undefined);
    },

    // Text matching needle (and not excludeMatches) never reaches the clipboard:
    // the commands "ClickFix" pages copy to talk people into running them.
    // Options after: domAlert "message" (${text} for what was stopped),
    // excludeMatches /re/.
    'prevent-clipboard-write'(needle, ...rest) {
      if (!needle) return;
      const options = varargs(rest);
      const ok = toPattern(needle);
      const except = options.excludeMatches ? toPattern(options.excludeMatches) : null;
      const stops = text => {
        text = String(text === undefined || text === null ? '' : text);
        if (!ok(text) || (except && except(text))) return false;
        if (options.domAlert) notice(String(options.domAlert).split('${text}').join(text.slice(0, 300)));
        return true;
      };
      const clip = win.navigator && navigator.clipboard;
      if (clip) {
        const proto = getPrototypeOf(clip);
        wrap(proto, 'writeText', (target, self, args) => stops(args[0]) ? Promise.resolve() : apply(target, self, args));
        wrap(proto, 'write', (target, self, args) => {
          const items = args[0];
          if (!Array.isArray(items) || !win.ClipboardItem) return apply(target, self, args);
          return Promise.all(items.map(item => item.types.includes('text/plain')
            ? item.getType('text/plain').then(b => b.text()) : Promise.resolve('')))
            .then(texts => texts.some(stops) ? undefined : apply(target, self, args));
        });
      }
      if (win.DataTransfer) wrap(DataTransfer.prototype, 'setData', (target, self, args) =>
        /^text(\/plain)?$/i.test(String(args[0])) && stops(args[1]) ? undefined : apply(target, self, args));
      wrap(doc, 'execCommand', (target, self, args) => {
        if (String(args[0]).toLowerCase() === 'copy') {
          let text = '';
          try {
            const a = doc.activeElement;
            text = a && typeof a.value === 'string' && typeof a.selectionStart === 'number'
              ? a.value.slice(a.selectionStart, a.selectionEnd) : String(doc.getSelection() || '');
          } catch (e) { }
          if (stops(text)) return false;
        }
        return apply(target, self, args);
      });
    },

    // A canvas of the kind given ("2d", "webgl") can't be had: for fingerprinting.
    'prevent-canvas'(contextType) {
      if (!win.HTMLCanvasElement) return;
      const ok = toNegatable(contextType);
      wrap(HTMLCanvasElement.prototype, 'getContext', (target, self, args) => ok(String(args[0])) ? null : apply(target, self, args));
    },

    // Fingerprint2 that finds nothing.
    'fingerprint2'() {
      const hash = Array.from({ length: 32 }, () => (Math.random() * 16 | 0).toString(16)).join('');
      const Fp = function () { };
      Fp.get = function (options, done) {
        if (typeof options === 'function') done = options;
        if (typeof done === 'function') later(() => done([]), 1);
      };
      Fp.getPromise = () => Promise.resolve([]);
      Fp.getV18 = (options, done) => { if (typeof options === 'function') done = options; if (typeof done === 'function') later(() => done(hash, []), 1); };
      Fp.x64hash128 = () => hash;
      Fp.prototype = { get(done) { if (typeof done === 'function') later(() => done(hash, []), 1); } };
      try { defineProperty(win, 'Fingerprint2', { configurable: true, get() { return Fp; }, set() { } }); } catch (e) { }
    },

    // The page can't take itself to an address matching needle.
    'prevent-navigation'(needle) {
      const nav = win.navigation;
      if (!needle || !nav || typeof nav.addEventListener !== 'function') return;
      const ok = toNegatable(needle);
      listen(nav, 'navigate', e => {
        try { if (e.cancelable && ok(e.destination.url)) e.preventDefault(); } catch (x) { }
      });
    },

    // A window at an address matching needle (one a page opened) closes.
    'window-close-if'(needle) {
      const ok = needle ? toPattern(needle) : () => true;
      if (ok(location.href)) try { win.close(); } catch (e) { }
    },

    // A <dialog> selector finds doesn't open.
    'prevent-dialog'(selector) {
      if (!win.HTMLDialogElement) return;
      const hit = el => { try { return !selector || el.matches(selector); } catch (e) { return false; } };
      for (const name of ['show', 'showModal'])
        wrap(HTMLDialogElement.prototype, name, (target, self, args) => hit(self) ? undefined : apply(target, self, args));
      whenReady(() => {
        for (const d of doc.querySelectorAll('dialog[open]')) if (hit(d)) try { d.close(); } catch (e) { }
      }, 'stay', ['open']);
    },

    // ------------------------------------------------ trusted (uBlock's own lists only)

    'trusted-set-attr'(selector, attr, value) { lib['set-attr'](selector, attr, value, TRUST); },

    // window's chain fixed at a value: set-constant's, any number, json:<JSON>
    // or {"value": <JSON>}. Options after: as function / callback / resolved / rejected.
    'trusted-set-constant'(chain, raw, ...rest) {
      const v = trustedValue(raw);
      if (chain && v) fixValue(chain, shaped(v.value, varargs(rest).as));
    },

    // A cookie set to any value ($now$, $currentDate$ and $currentISODate$ are
    // filled in), for offset seconds ("1day", "1year", or a number) on path
    // ("/" unless given; "none" for none). Options after: domain d, reload 1
    // (the page loaded again once it's set).
    'trusted-set-cookie'(name, value, offset, path, ...rest) {
      if (!name || !/^[^\s;=,]+$/.test(name)) return;
      const options = varargs(rest);
      let v = stamped(value);
      if (/[;\s]/.test(v)) v = encodeURIComponent(v);
      if (cookieValue(name) === v) return;
      let cookie = name + '=' + v;
      const units = { day: 86400, days: 86400, year: 31536000, years: 31536000, hour: 3600, hours: 3600, minute: 60, minutes: 60 };
      const m = /^(\d+)\s*([a-z]*)$/i.exec(String(offset || '').trim());
      if (m) {
        const seconds = +m[1] * (m[2] ? units[m[2].toLowerCase()] || 0 : 1);
        if (seconds > 0) cookie += '; expires=' + new Date(Date.now() + seconds * 1000).toUTCString();
      }
      if (path !== 'none') cookie += '; path=' + (path && path.startsWith('/') ? path : '/');
      const domain = options.domain;
      if (domain && (location.hostname === domain || location.hostname.endsWith('.' + domain))) cookie += '; domain=' + domain;
      try { doc.cookie = cookie; } catch (e) { return; }
      if ((options.reload === '1' || rest.includes(TRUST)) && cookieValue(name) === v) try { location.reload(); } catch (e) { }
    },
    'trusted-set-cookie-reload'(name, value, offset, path, ...rest) {
      lib['trusted-set-cookie'](name, value, offset, path, ...rest, TRUST);
    },

    // What a function is handed (argument argpos, or "this") replaced before it
    // gets it: by a value (as trusted-set-constant takes them), "repl:/re/text"
    // (text replaced in it) or "add:n". Options after: condition /re/ (only an
    // argument it matches).
    'trusted-replace-argument'(chain, argpos, argraw, ...rest) {
      if (!chain || argpos === undefined || argpos === '') return;
      const options = varargs(rest);
      argraw = argraw === undefined ? '' : String(argraw);
      let make;
      const repl = /^repl:(\/.+\/[dgimsuvy]*)(.*)$/s.exec(argraw);
      if (repl) {
        const edit = replacer(repl[1], repl[2]);
        if (!edit) return;
        make = v => typeof v === 'string' ? edit(v) : v;
      } else if (argraw.startsWith('add:')) {
        const delta = parseFloat(argraw.slice(4));
        if (isNaN(delta)) return;
        make = v => v + delta;
      } else {
        const v = trustedValue(argraw);
        if (!v) return;
        make = () => v.value;
      }
      const condition = options.condition !== undefined ? toPattern(options.condition) : null;
      wrapCallable(chain, (call, self, args) => {
        if (argpos === 'this') return call(args); // a call's "this" can't be swapped through a Proxy's apply
        const n = parseInt(argpos, 10);
        if (isNaN(n)) return call(args);
        const k = n >= 0 ? n : args.length + n;
        if (k < 0) return call(args);
        if (condition && !condition(String(args[k]))) return call(args);
        args[k] = make(args[k]);
        return call(args);
      });
    },

    // Text a function returns, replaced (pattern to replacement) before the
    // page gets it. Options after: condition /re/ (only text it matches),
    // encoding base64 (the text is decoded first and encoded again after).
    'trusted-replace-outbound-text'(chain, pattern, replacement, ...rest) {
      const edit = replacer(pattern, replacement);
      if (!chain || !edit) return;
      const options = varargs(rest);
      const condition = options.condition !== undefined ? toPattern(options.condition) : null;
      const base64 = options.encoding === 'base64';
      wrapCallable(chain, (call, self, args) => {
        const result = call(args);
        if (typeof result !== 'string') return result;
        let text = result;
        if (base64) { try { text = apply(nativeAtob, win, [text]); } catch (e) { return result; } }
        if (condition && !condition(text)) return result;
        let out = edit(text);
        if (out === text) return result;
        if (base64) { try { out = apply(nativeBtoa, win, [out]); } catch (e) { return result; } }
        return out;
      });
    },

    // A built-in function called with what signature describes ("|" between
    // the arguments: JSON values, /regex/, or * for any) does nothing, or
    // throws (how: abort). stack: only when the caller's stack matches it.
    'trusted-suppress-native-method'(chain, signature, how, stack) {
      if (!chain || signature === undefined || signature === '') return;
      const tests = String(signature).split('|').map(s => {
        s = s.trim();
        if (s === '' || s === '*') return () => true;
        let want;
        try { want = fromJson(s); } catch (e) { const p = toPattern(s); return v => p(String(v)); }
        if (typeof want === 'string' && /^\/.+\/[dimsuvy]*$/s.test(want)) { const p = toPattern(want); return v => p(String(v)); }
        if (want !== null && typeof want === 'object') return v => { try { return toJson(v) === toJson(want); } catch (e) { return false; } };
        return v => v === want || (typeof v === 'object' && v !== null && typeof want === 'string' && String(v) === want);
      });
      const stackOk = stack ? toNegatable(stack) : null;
      wrapCallable(chain, (call, self, args) => {
        if (!tests.every((t, i) => t(args[i])) || (stackOk && !stackOk(callerStack()))) return call(args);
        if (how === 'abort') abort();
        return undefined;
      });
    },

    // A method (HTMLAnchorElement.prototype.click) does nothing on what selector
    // finds, or throws (disposition: throw), or returns a value given.
    'trusted-override-element-method'(chain, selector, disposition) {
      const at = ownerOf(chain);
      if (!at) return;
      wrap(at.owner, at.name, (target, self, args) => {
        let hit = false;
        try { hit = !selector || (self instanceof Element && self.matches(selector)); } catch (e) { }
        if (!hit) return apply(target, self, args);
        if (disposition === 'throw') abort();
        if (disposition) { const v = trustedValue(disposition); return v ? v.value : undefined; }
        return undefined;
      });
    },

    // Clicks what each selector finds, in turn, as it appears: a cookie
    // banner's Reject, a "continue to the site" button. After delay ms (and
    // that long between clicks); gives up 10 seconds on. extraMatch:
    // "cookie:name" or "localStorage:key" (! before for "not"), all of which
    // must hold for it to start.
    'trusted-click-element'(selectors, extraMatch, delay) {
      if (!selectors) return;
      const list = splitSelectors(String(selectors));
      if (!list.length) return;
      if (extraMatch) {
        for (const token of splitSelectors(String(extraMatch))) {
          const m = /^(!)?(cookie|localStorage):(.+)$/.exec(token);
          if (!m) return;
          let has = false;
          try {
            if (m[2] === 'cookie') {
              const ok = toPattern(m[3]);
              has = doc.cookie.split(';').some(c => /^\/.+\/[a-z]*$/.test(m[3]) ? ok(c.trim()) : c.trim().split('=')[0] === m[3]);
            } else has = win.localStorage.getItem(m[3]) !== null;
          } catch (e) { }
          if (has === !!m[1]) return;
        }
      }
      const gap = Math.max(parseInt(delay, 10) || 0, 1);
      const deadline = Date.now() + gap + 10000;
      let i = 0, observer = null, waiting = false;
      const stop = () => { if (observer) observer.disconnect(); observer = null; i = list.length; };
      const next = () => {
        if (waiting || i >= list.length) return;
        if (Date.now() > deadline) { stop(); return; }
        let el = null;
        try { el = doc.querySelector(list[i]); } catch (e) { stop(); return; }
        if (!el) return;
        waiting = true;
        later(() => {
          waiting = false;
          try { el.click(); } catch (e) { }
          if (++i >= list.length) stop(); else next();
        }, gap);
      };
      const start = () => {
        if (Observer) { observer = new Observer(next); observer.observe(doc, { childList: true, subtree: true, attributes: true }); }
        next();
        later(stop, deadline - Date.now() + gap);
      };
      if (doc.readyState !== 'loading') start(); else listen(doc, 'DOMContentLoaded', start, { once: true });
    },

    // HTML of the list's own put in the element selector finds (html, head,
    // body or another), and taken out again after duration ms if given.
    'trusted-create-html'(selector, html, duration) {
      if (!selector || !html || !win.DOMParser) return;
      const insert = () => {
        let parent;
        try { parent = doc.querySelector(selector); } catch (e) { return true; }
        if (!parent) return false;
        let parsed;
        try { parsed = new DOMParser().parseFromString(htmlText(String(html)), 'text/html'); } catch (e) { return true; }
        const nodes = [...parsed.head.childNodes, ...parsed.body.childNodes];
        for (const n of nodes) try { parent.appendChild(n); } catch (e) { }
        const ms = parseInt(duration, 10);
        if (ms > 0) later(() => { for (const n of nodes) try { n.remove(); } catch (e) { } }, ms);
        return true;
      };
      if (insert()) return;
      if (doc.readyState === 'loading') listen(doc, 'DOMContentLoaded', () => { if (!insert()) later(insert, 0); }, { once: true });
    },
  };

  for (const call of calls) {
    if (!Array.isArray(call)) continue;
    const fn = lib[call[0]];
    if (typeof fn !== 'function') continue;
    try { fn(...call.slice(1)); } catch (e) { }
  }
})
