// A tab's volume and tone (Control volume in the tab's menu). WebView2 has no
// volume of its own per view, so the page's sound goes through Web Audio here:
// gain, the preset's filters, then a limiter so a boost doesn't clip. Run when the
// page is made and again on every change; the second time it only retunes.
(() => {
  const key = '__dungawSound__TOKEN__';
  const settings = __SOUND__;
  if (typeof window[key] === 'function') { window[key](settings); return 'ok'; }

  let want = settings;
  const plain = s => s.v === 1 && s.p === 'flat';
  const AC = window.AudioContext || window.webkitAudioContext;
  const connect = AudioNode.prototype.connect;
  const disconnect = AudioNode.prototype.disconnect;

  // ---------------------------------------------------------------- the chain
  // One per audio context: the page's own (games, players) and the one made here
  // for <video> and <audio>.
  const chains = new Map();

  function chainFor(ctx) {
    let c = chains.get(ctx);
    if (c) return c;
    const peak = (f, q) => { const n = ctx.createBiquadFilter(); n.type = 'peaking'; n.frequency.value = f; n.Q.value = q; n.gain.value = 0; return n; };
    c = { ctx, input: ctx.createGain() };
    c.hp = ctx.createBiquadFilter(); c.hp.type = 'highpass'; c.hp.frequency.value = 10; c.hp.Q.value = 0.7;
    c.mud = peak(300, 1);
    c.presence = peak(2800, 1);
    c.shelf = ctx.createBiquadFilter(); c.shelf.type = 'lowshelf'; c.shelf.frequency.value = 110; c.shelf.gain.value = 0;
    c.sub = peak(60, 1.2);
    c.comp = ctx.createDynamicsCompressor();
    c.trim = ctx.createGain();
    c.gain = ctx.createGain();
    c.limiter = ctx.createDynamicsCompressor();
    c.limiter.knee.value = 0; c.limiter.attack.value = 0.003; c.limiter.release.value = 0.1;
    const order = [c.input, c.hp, c.mud, c.presence, c.shelf, c.sub, c.comp, c.trim, c.gain, c.limiter, ctx.destination];
    for (let i = 0; i < order.length - 1; i++) connect.call(order[i], order[i + 1]);
    chains.set(ctx, c);
    tune(c, false);
    return c;
  }

  function tune(c, glide = true) {
    const s = want, t = c.ctx.currentTime;
    const set = (param, value) => {
      if (glide) { param.cancelScheduledValues(t); param.setTargetAtTime(value, t, 0.04); }
      else param.value = value;
    };
    const voice = s.p === 'voice', bass = s.p === 'bass';
    set(c.gain.gain, s.v);
    set(c.hp.frequency, voice ? 120 : 10);
    set(c.mud.gain, voice ? -3 : 0);
    set(c.presence.gain, voice ? 6 : 0);
    set(c.shelf.gain, bass ? 9 : 0);
    set(c.sub.gain, bass ? 3 : 0);
    // The compressors add make-up gain of their own; the trim takes it back (the
    // limiter's is about half a decibel), so 150% is 150%.
    const loud = s.v > 1 || s.p !== 'flat';
    set(c.trim.gain, (voice ? 0.63 : bass ? 0.75 : 1) * (loud ? 0.936 : 1));
    c.comp.threshold.value = voice ? -20 : 0;
    c.comp.ratio.value = voice ? 3 : 1;
    c.comp.knee.value = voice ? 10 : 0;
    c.limiter.threshold.value = loud ? -1 : 0;
    c.limiter.ratio.value = loud ? 20 : 1;
  }

  // Pages that play through Web Audio: what they send to the speakers goes
  // through the chain instead. (Not offline contexts: those render to a buffer.)
  const outward = dest => dest instanceof AudioDestinationNode
    && !(window.OfflineAudioContext && dest.context instanceof OfflineAudioContext);
  AudioNode.prototype.connect = function (dest, ...rest) {
    if (outward(dest)) { connect.call(this, chainFor(dest.context).input, ...rest); return dest; }
    return connect.call(this, dest, ...rest);
  };
  AudioNode.prototype.disconnect = function (dest, ...rest) {
    if (outward(dest) && chains.has(dest.context)) return disconnect.call(this, chains.get(dest.context).input, ...rest);
    return disconnect.apply(this, arguments);
  };

  // ---------------------------------------------------------------- media
  let mediaCtx = null;
  const routed = new WeakSet();
  // Media that can't go through Web Audio, quietened by its own volume instead:
  // its volume before, and a weak list to reach it again.
  const softened = new WeakMap();
  const softList = new Set();

  // Web Audio hears silence from media of another site that didn't allow it
  // (no CORS): that stays out of the chain.
  function readable(el) {
    if (el.crossOrigin) return true;
    if (el.srcObject) return true;
    const src = el.currentSrc || el.src;
    if (!src) return false;
    if (/^(blob|data):/i.test(src)) return true;
    try { return new URL(src, location.href).origin === location.origin; } catch { return false; }
  }

  function soften(el) {
    if (!softened.has(el)) { softened.set(el, el.volume); softList.add(new WeakRef(el)); }
    const target = softened.get(el) * Math.min(1, want.v);
    if (Math.abs(el.volume - target) > 0.001) el.volume = target;
  }

  function unsoften(el) {
    if (!softened.has(el)) return;
    el.volume = softened.get(el);
    softened.delete(el);
  }

  function route(el) {
    if (routed.has(el)) return;
    try {
      const source = mediaCtx.createMediaElementSource(el);
      connect.call(source, chainFor(mediaCtx).input);
      routed.add(el);
      unsoften(el);
    } catch { soften(el); }
  }

  function take(el) {
    if (!(el instanceof HTMLMediaElement) || routed.has(el)) return;
    if (plain(want)) { unsoften(el); return; }
    if (!AC || !readable(el)) { soften(el); return; }
    if (!mediaCtx) { try { mediaCtx = new AC(); } catch { soften(el); return; } }
    if (mediaCtx.state === 'running') { route(el); return; }
    // Not allowed to start yet (no click on the page so far): keep it quieter by
    // its own volume until it is.
    soften(el);
    mediaCtx.resume().then(() => { if (mediaCtx.state === 'running' && !plain(want)) route(el); }, () => {});
  }

  const play = HTMLMediaElement.prototype.play;
  HTMLMediaElement.prototype.play = function () {
    try { take(this); } catch { }
    return play.apply(this, arguments);
  };
  document.addEventListener('play', e => take(e.target), true);

  // ---------------------------------------------------------------- changes
  function apply(s) {
    if (!s || typeof s.v !== 'number') return;
    want = s;
    for (const c of chains.values()) tune(c);
    for (const ref of softList) {
      const el = ref.deref();
      if (!el || !softened.has(el)) { softList.delete(ref); continue; }
      if (plain(want)) unsoften(el); else soften(el);
    }
    if (!plain(want)) document.querySelectorAll('video, audio').forEach(take);
    if (mediaCtx && mediaCtx.state !== 'running' && !plain(want)) mediaCtx.resume().catch(() => {});
  }

  Object.defineProperty(window, key, { value: apply, enumerable: false, configurable: false, writable: false });
  apply(settings);
  return 'ok';
})();
