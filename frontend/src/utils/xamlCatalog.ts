import type { ControlCatalog, ControlEvent, ControlInfo, ControlProperty } from '../types';

export interface ResolvedControl {
  info: ControlInfo;
  inheritanceChain: string[];
  allProperties: Map<string, ControlProperty>;
  allAttachedProperties: Map<string, ControlProperty>;
  allEvents: Map<string, ControlEvent>;
}

export interface ResolvedCatalog {
  raw: ControlCatalog;
  byFullName: Map<string, ResolvedControl>;
  byShortName: Map<string, ResolvedControl[]>;
  defaultXmlnsSet: Set<string>;
}

export function buildResolvedCatalog(raw: ControlCatalog): ResolvedCatalog {
  const rawByFull = new Map<string, ControlInfo>();
  for (const c of raw.controls) {
    rawByFull.set(c.fullName, c);
  }

  const byFullName = new Map<string, ResolvedControl>();
  const byShortName = new Map<string, ResolvedControl[]>();

  const resolveControl = (fullName: string, visiting: Set<string>): ResolvedControl | null => {
    const cached = byFullName.get(fullName);
    if (cached) return cached;

    const info = rawByFull.get(fullName);
    if (!info || visiting.has(fullName)) return null;

    visiting.add(fullName);

    const allProperties = new Map<string, ControlProperty>();
    const allAttachedProperties = new Map<string, ControlProperty>();
    const allEvents = new Map<string, ControlEvent>();
    const inheritanceChain: string[] = [];

    if (info.baseType) {
      const parent = resolveControl(info.baseType, visiting);
      if (parent) {
        inheritanceChain.push(...parent.inheritanceChain, parent.info.name);
        for (const [k, v] of parent.allProperties) allProperties.set(k, v);
        for (const [k, v] of parent.allAttachedProperties) allAttachedProperties.set(k, v);
        for (const [k, v] of parent.allEvents) allEvents.set(k, v);
      }
    }

    for (const p of info.properties) allProperties.set(p.name, p);
    for (const ap of info.attachedProperties) allAttachedProperties.set(ap.name, ap);
    for (const ev of info.events) allEvents.set(ev.name, ev);

    visiting.delete(fullName);

    const resolved: ResolvedControl = {
      info,
      inheritanceChain,
      allProperties,
      allAttachedProperties,
      allEvents,
    };

    byFullName.set(fullName, resolved);
    return resolved;
  };

  for (const c of raw.controls) {
    const resolved = resolveControl(c.fullName, new Set());
    if (!resolved) continue;

    const list = byShortName.get(c.name) ?? [];
    list.push(resolved);
    byShortName.set(c.name, list);
  }

  return {
    raw,
    byFullName,
    byShortName,
    defaultXmlnsSet: new Set(raw.defaultXmlnsNamespaces),
  };
}

export function findControlInCatalog(
  catalog: ResolvedCatalog,
  shortName: string,
  targetNamespace: string | null
): { control: ResolvedControl | null; wrongNamespaceHint: string | null } {
  const candidates = catalog.byShortName.get(shortName);
  if (!candidates || candidates.length === 0) {
    return { control: null, wrongNamespaceHint: null };
  }

  if (targetNamespace) {
    const exact = candidates.find((c) => c.info.namespace === targetNamespace);
    if (exact) return { control: exact, wrongNamespaceHint: null };
    return { control: null, wrongNamespaceHint: candidates[0].info.namespace };
  }

  const inDefault = candidates.find((c) => catalog.defaultXmlnsSet.has(c.info.namespace));
  if (inDefault) return { control: inDefault, wrongNamespaceHint: null };

  // Контрол найден в сборке, но не входит в стандартный xmlns
  return { control: candidates[0], wrongNamespaceHint: candidates[0].info.namespace };
}

export function suggestClosestName(target: string, candidates: Iterable<string>): string | null {
  const lower = target.toLowerCase();
  let best: string | null = null;
  let bestDist = Infinity;

  for (const cand of candidates) {
    const candLower = cand.toLowerCase();
    if (Math.abs(candLower.length - lower.length) > 3) continue;

    const dist = levenshtein(lower, candLower);
    const maxAllowed = lower.length <= 4 ? 2 : 3;
    if (dist <= maxAllowed && dist < bestDist) {
      bestDist = dist;
      best = cand;
    }
  }

  return best;
}

function levenshtein(a: string, b: string): number {
  const m = a.length;
  const n = b.length;
  const dp: number[] = Array.from({ length: n + 1 }, (_, i) => i);

  for (let i = 1; i <= m; i++) {
    let prev = dp[0];
    dp[0] = i;
    for (let j = 1; j <= n; j++) {
      const temp = dp[j];
      const cost = a[i - 1] === b[j - 1] ? 0 : 1;
      dp[j] = Math.min(dp[j] + 1, dp[j - 1] + 1, prev + cost);
      prev = temp;
    }
  }

  return dp[n];
}