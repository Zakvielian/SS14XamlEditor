export function decodeXmlEntities(text: string): string {
  if (!text.includes('&')) return text;
  return text
    .replace(/&lt;/g, '<')
    .replace(/&gt;/g, '>')
    .replace(/&quot;/g, '"')
    .replace(/&apos;/g, "'")
    .replace(/&amp;/g, '&');
}

// Matches {Loc key}, {Loc 'key'}, {Loc "key"}, and optional Fluent arguments: {Loc key, arg=val}
const LOC_EXACT_RE =
  /^\{Loc\s+(?:'([^']+)'|"([^"]+)"|([^\s,}'"]+))(?:\s*,[^}]*)?\s*\}$/i;
const LOC_GLOBAL_RE =
  /\{Loc\s+(?:'([^']+)'|"([^"]+)"|([^\s,}'"]+))(?:\s*,[^}]*)?\s*\}/gi;

export function parseLocKey(raw: string): string | null {
  const match = decodeXmlEntities(raw).trim().match(LOC_EXACT_RE);
  if (!match) return null;
  return match[1] ?? match[2] ?? match[3] ?? null;
}

export function extractLocKeysFromText(content: string): string[] {
  const decoded = decodeXmlEntities(content);
  const keys = new Set<string>();
  LOC_GLOBAL_RE.lastIndex = 0;
  let match: RegExpExecArray | null;
  while ((match = LOC_GLOBAL_RE.exec(decoded)) !== null) {
    const key = match[1] ?? match[2] ?? match[3];
    if (key) keys.add(key);
  }
  return Array.from(keys).sort();
}
