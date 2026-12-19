using System.Text;

namespace Dungaw.Shield;

/// Element hiding: turns ## rules into the stylesheet a page gets before it
/// draws its first frame, so hidden things are never seen appearing and vanishing.
///
/// Each selector gets a rule of its own, so one the engine doesn't understand
/// drops only itself, not its neighbours.
public sealed class CosmeticFilters
{
    readonly List<string> _generic;
    readonly List<(string Selector, string[] Exclude)> _genericExcept;
    readonly Dictionary<string, List<(string Selector, string[]? Exclude)>> _specific;
    readonly Dictionary<string, HashSet<string>> _exceptions;
    /// Procedural rules by site: the selector (as exceptions name it) and its steps.
    readonly Dictionary<string, List<(string Selector, string Steps, string[]? Exclude)>> _procedural;

    CosmeticFilters(List<string> generic, List<(string, string[])> genericExcept,
        Dictionary<string, List<(string, string[]?)>> specific,
        Dictionary<string, HashSet<string>> exceptions,
        Dictionary<string, List<(string, string, string[]?)>> procedural)
    {
        _generic = generic;
        _genericExcept = genericExcept;
        _specific = specific;
        _exceptions = exceptions;
        _procedural = procedural;
    }

    public int ProceduralCount => _procedural.Values.Sum(l => l.Count);

    /// What a page gets on top of the shared stylesheet: its site's own rules,
    /// the shared selectors to take back out, whether to drop the shared sheet
    /// altogether ($generichide, $elemhide), and its procedural rules' steps
    /// (JSON, for ProceduralScript).
    public sealed record PagePlan(string SpecificCss, IReadOnlyList<string> RemoveFromShared, bool NoShared,
        IReadOnlyList<string>? Procedural = null);

    /// Every generic selector, including those with ~domain exclusions (taken
    /// back out per page). Added to every page once, at document creation.
    ///
    /// Nearly all are a plain .class or #id, which every engine understands: those
    /// share rules, GroupSize to a rule, so the sheet is half the text and takes
    /// half the time to read, in every page and every frame. PruneScript knows them.
    /// Made each time it's asked for: the app keeps the script it goes into.
    public string SharedCss()
    {
        var plain = new List<string>();
        var rest = new List<string>();
        foreach (var s in _generic.Concat(_genericExcept.Select(g => g.Selector)))
            (IsPlain(s) ? plain : rest).Add(s);
        return Css(plain.Chunk(GroupSize).Select(group => string.Join(',', group)).Concat(rest));
    }

    const int GroupSize = 200;

    /// Only a .class or an #id, in plain letters: always valid, so it can't take others down with it.
    public static bool IsPlain(string selector)
    {
        if (selector.Length < 2 || selector[0] is not ('.' or '#')) return false;
        int first = selector[1] == '-' ? 2 : 1;
        if (first >= selector.Length || !(char.IsAsciiLetter(selector[first]) || selector[first] == '_')) return false;
        foreach (var c in selector.AsSpan(first))
            if (!(char.IsAsciiLetterOrDigit(c) || c is '-' or '_')) return false;
        return true;
    }

    /// Takes selectors (list) back out of the shared sheet, as an expression: a rule
    /// of its own is deleted, one of a group is left out of it.
    public const string PruneScript = """
        ((sheet, list) => {
          if (!list || !list.length) return;
          const drop = new Set(list), group = /^[.#][\w-]+(, [.#][\w-]+)+$/;
          for (let i = sheet.cssRules.length - 1; i >= 0; i--) {
            const rule = sheet.cssRules[i], text = rule.selectorText;
            if (drop.has(text)) { sheet.deleteRule(i); continue; }
            if (!group.test(text)) continue;
            const all = text.split(', '), kept = all.filter(s => !drop.has(s));
            if (!kept.length) sheet.deleteRule(i);
            else if (kept.length < all.length) rule.selectorText = kept.join(', ');
          }
        })
        """;

    /// Runs a page's procedural rules (ProceduralSelector's steps) as the page
    /// builds itself and whenever it changes after: each rule's elements are
    /// found step by step and hidden (inline display: none), or removed, or have
    /// attributes or classes taken off, as the rule's last step says. Dungaw's own.
    public const string ProceduralScript = """
        (function (rules) {
          'use strict';
          if (!Array.isArray(rules) || rules.length === 0 || window.__dungawProceduralOn) return;
          Object.defineProperty(window, '__dungawProceduralOn', { value: true });
          const doc = document;
          const regexOf = s => { const m = /^\/(.+)\/([imsu]*)$/s.exec(s); if (!m) return null; try { return new RegExp(m[1], m[2]); } catch (e) { return false; } };
          const contains = s => { const re = regexOf(s); return re === false ? () => false : re ? t => re.test(t) : t => t.includes(s); };
          const equals = s => { const re = regexOf(s); return re === false ? () => false : re ? t => re.test(t) : t => t === s; };
          const qsa = (root, sel) => { try { return Array.from(root.querySelectorAll(sel)); } catch (e) { return []; } };
          const matches = (n, sel) => { try { return n.nodeType === 1 && n.matches(sel); } catch (e) { return false; } };
          const unique = list => Array.from(new Set(list));
          const watched = new Set();
          const prepare = steps => steps.map(s => {
            const t = Object.assign({}, s);
            if (t.op === 'has-text' || t.op === 'matches-path') t.test = contains(t.arg);
            else if (t.op === 'matches-css') t.test = equals(t.value);
            else if (t.op === 'matches-attr') { t.nameTest = equals(t.name); t.valueTest = t.value == null ? null : equals(t.value); }
            else if (t.op === 'has' || t.op === 'not') t.sel = prepare(t.sel);
            else if (t.op === 'watch-attr') { if (t.attrs.length) for (const a of t.attrs) watched.add(a); else watched.add('*'); }
            else if (t.action === 'remove-attr' || t.action === 'remove-class') t.test = equals(t.arg);
            return t;
          });
          // From the whole page ('page'), within an element (:has), or the element itself (:not).
          const run = (steps, from, at) => {
            const first = steps[0];
            let nodes;
            if (from === 'page') nodes = first.css ? qsa(doc, first.css) : [doc];
            else if (from === 'below') nodes = qsa(at, first.css ? ':scope ' + first.css : '*');
            else nodes = !first.css || matches(at, first.css) ? [at] : [];
            for (let i = 1; i < steps.length && nodes.length; i++) nodes = step(steps[i], nodes);
            return nodes;
          };
          const step = (t, nodes) => {
            if ('spath' in t) {
              let out = t.spath ? nodes.filter(n => matches(n, t.spath)) : nodes;
              if (t.rest) out = unique(out.flatMap(n => qsa(n, ':scope' + t.rest)));
              return out;
            }
            if (t.action) return nodes;
            switch (t.op) {
              case 'has-text': return nodes.filter(n => t.test(n.textContent || ''));
              case 'has': return nodes.filter(n => run(t.sel, 'below', n).length > 0);
              case 'not': return nodes.filter(n => run(t.sel, 'self', n).length === 0);
              case 'upward': return unique(nodes.map(n => {
                if (t.n) { let a = n; for (let k = 0; k < t.n && a; k++) a = a.parentElement; return a; }
                try { return n.parentElement ? n.parentElement.closest(t.sel) : null; } catch (e) { return null; }
              }).filter(Boolean));
              case 'xpath': {
                const out = [];
                for (const n of nodes) {
                  let r;
                  try { r = doc.evaluate(t.arg, n, null, XPathResult.ORDERED_NODE_SNAPSHOT_TYPE, null); } catch (e) { continue; }
                  for (let k = 0; k < r.snapshotLength; k++) { const x = r.snapshotItem(k); if (x && x.nodeType === 1) out.push(x); }
                }
                return unique(out);
              }
              case 'matches-css': return nodes.filter(n => { try { return t.test(getComputedStyle(n, t.pseudo).getPropertyValue(t.prop).trim()); } catch (e) { return false; } });
              case 'matches-attr': return nodes.filter(n => n.attributes && Array.from(n.attributes).some(a => t.nameTest(a.name) && (!t.valueTest || t.valueTest(a.value))));
              case 'matches-path': return t.test(location.pathname + location.search) ? nodes : [];
              case 'min-text-length': return nodes.filter(n => (n.textContent || '').length >= t.n);
              case 'watch-attr': return nodes;
            }
            return [];
          };
          const prepared = [];
          for (const r of rules) {
            try { const steps = prepare(r); const last = steps[steps.length - 1]; prepared.push({ steps, action: last.action ? last : null }); } catch (e) { }
          }
          const apply = () => {
            for (const r of prepared) {
              let nodes;
              try { nodes = run(r.steps, 'page'); } catch (e) { continue; }
              for (const n of nodes) {
                if (!n || n.nodeType !== 1) continue;
                const a = r.action;
                try {
                  if (!a) { if (n.style.getPropertyValue('display') !== 'none' || n.style.getPropertyPriority('display') !== 'important') n.style.setProperty('display', 'none', 'important'); }
                  else if (a.action === 'remove') n.remove();
                  else if (a.action === 'remove-attr') { for (const at of Array.from(n.attributes)) if (a.test(at.name)) n.removeAttribute(at.name); }
                  else if (a.action === 'remove-class') { for (const c of Array.from(n.classList)) if (a.test(c)) n.classList.remove(c); }
                } catch (e) { }
              }
            }
          };
          let queued = false;
          const soon = () => {
            if (queued) return;
            queued = true;
            setTimeout(() => { queued = false; apply(); }, 50);
          };
          const options = { childList: true, subtree: true, characterData: true };
          if (watched.size) { options.attributes = true; if (!watched.has('*')) options.attributeFilter = Array.from(watched); }
          new MutationObserver(soon).observe(doc, options);
          if (doc.readyState !== 'loading') apply();
          else doc.addEventListener('DOMContentLoaded', apply, { once: true });
        })
        """;

    public PagePlan PlanFor(string host, PageExemption exemption = PageExemption.None)
    {
        if ((exemption & PageExemption.ElemHide) != 0) return new("", [], true);
        bool noShared = (exemption & PageExemption.GenericHide) != 0;

        var keys = KeysFor(host);
        HashSet<string>? siteExceptions = null;
        foreach (var key in keys)
            if (_exceptions.TryGetValue(key, out var set))
                (siteExceptions ??= new HashSet<string>(StringComparer.Ordinal)).UnionWith(set);

        var specific = new List<string>();
        List<string>? procedural = null;
        if ((exemption & PageExemption.SpecificHide) == 0)
            foreach (var key in keys)
            {
                if (_specific.TryGetValue(key, out var entries))
                    foreach (var (selector, exclude) in entries)
                    {
                        if (siteExceptions?.Contains(selector) == true) continue;
                        if (exclude is not null && exclude.Any(d => Domains.Matches(host, d))) continue;
                        specific.Add(selector);
                    }
                if (_procedural.TryGetValue(key, out var steps))
                    foreach (var (selector, json, exclude) in steps)
                    {
                        if (siteExceptions?.Contains(selector) == true) continue;
                        if (exclude is not null && exclude.Any(d => Domains.Matches(host, d))) continue;
                        if (!(procedural ??= []).Contains(json)) procedural.Add(json);
                    }
            }

        var remove = new List<string>();
        if (!noShared)
        {
            if (siteExceptions is not null)
                remove.AddRange(siteExceptions.Where(GenericSelectorSet.Contains));
            foreach (var (selector, exclude) in _genericExcept)
                if (exclude.Any(d => Domains.Matches(host, d)) || siteExceptions?.Contains(selector) == true)
                    remove.Add(selector);
        }
        return new(Css(specific), remove, noShared, procedural);
    }

    HashSet<string>? _genericSetCache;
    HashSet<string> GenericSelectorSet => _genericSetCache ??= new HashSet<string>(_generic, StringComparer.Ordinal);

    /// Everything a page on host ends up hiding, as one stylesheet: the shared
    /// sheet less what its plan takes out, then its own rules. For checking a plan.
    public string CssFor(string host, PageExemption exemption = PageExemption.None)
    {
        var plan = PlanFor(host, exemption);
        if (plan.NoShared) return plan.SpecificCss;
        var removed = plan.RemoveFromShared.ToHashSet(StringComparer.Ordinal);
        return Css(_generic.Concat(_genericExcept.Select(g => g.Selector)).Where(s => !removed.Contains(s))) + plan.SpecificCss;
    }

    /// The host, its parents, and its entity ("example.*"), as rules are filed.
    static List<string> KeysFor(string host)
    {
        var keys = Domains.SelfAndParents(host).ToList();
        if (Domains.EntityOf(host) is { } entity) keys.Add(entity);
        return keys;
    }

    /// One rule per selector, so a selector the engine doesn't understand drops
    /// only itself. Also what the elements you hid yourself become (HiddenElements).
    public static string Css(IEnumerable<string> selectors)
    {
        var sb = new StringBuilder();
        foreach (var s in selectors)
            sb.Append(s).Append("{display:none!important}\n");
        return sb.ToString();
    }

    public sealed class Builder
    {
        readonly List<CosmeticRule> _rules = [];

        public void Add(CosmeticRule rule) => _rules.Add(rule);

        public CosmeticFilters Build()
        {
            var genericExceptions = new HashSet<string>(StringComparer.Ordinal);
            var exceptions = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
            foreach (var r in _rules.Where(r => r.IsException))
            {
                if (r.IncludeDomains is null) { genericExceptions.Add(r.Selector); continue; }
                foreach (var d in r.IncludeDomains)
                {
                    if (!exceptions.TryGetValue(d, out var set))
                        exceptions[d] = set = new HashSet<string>(StringComparer.Ordinal);
                    set.Add(r.Selector);
                }
            }

            var generic = new List<string>();
            var seenGeneric = new HashSet<string>(StringComparer.Ordinal);
            var genericExcept = new List<(string, string[])>();
            var specific = new Dictionary<string, List<(string, string[]?)>>(StringComparer.Ordinal);
            var procedural = new Dictionary<string, List<(string, string, string[]?)>>(StringComparer.Ordinal);
            foreach (var r in _rules.Where(r => !r.IsException))
            {
                if (genericExceptions.Contains(r.Selector)) continue;
                if (r.Procedural is { } steps)
                {
                    foreach (var d in r.IncludeDomains ?? [])
                    {
                        if (!procedural.TryGetValue(d, out var list)) procedural[d] = list = [];
                        list.Add((r.Selector, steps, r.ExcludeDomains));
                    }
                    continue;
                }
                if (r.IncludeDomains is null)
                {
                    if (r.ExcludeDomains is null) { if (seenGeneric.Add(r.Selector)) generic.Add(r.Selector); }
                    else genericExcept.Add((r.Selector, r.ExcludeDomains));
                    continue;
                }
                foreach (var d in r.IncludeDomains)
                {
                    if (!specific.TryGetValue(d, out var list)) specific[d] = list = [];
                    list.Add((r.Selector, r.ExcludeDomains));
                }
            }
            // Kept for as long as Dungaw runs, and most sites have a single rule: no room left over.
            foreach (var list in specific.Values) list.TrimExcess();
            specific.TrimExcess();
            generic.TrimExcess();
            return new CosmeticFilters(generic, genericExcept, specific, exceptions, procedural);
        }
    }
}
