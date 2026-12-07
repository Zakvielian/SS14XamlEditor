import type { Completion, CompletionContext, CompletionResult } from '@codemirror/autocomplete';
import { findControlInCatalog, type ResolvedCatalog } from './xamlCatalog';

export function completeXaml(
  context: CompletionContext,
  catalog: ResolvedCatalog | null
): CompletionResult | null {
  if (!catalog || !catalog.raw.isReady) return null;

  const doc = context.state.doc.toString();
  const pos = context.pos;
  const before = doc.slice(0, pos);

  const lastLt = before.lastIndexOf('<');
  const lastGt = before.lastIndexOf('>');
  if (lastLt < 0 || lastLt < lastGt) return null;

  const insideTag = before.slice(lastLt + 1);
  if (insideTag.startsWith('!') || insideTag.startsWith('?') || insideTag.startsWith('/')) {
    return null;
  }

  // 1. Вводим имя тега: <Box...
  if (!/\s/.test(insideTag)) {
    const colon = insideTag.indexOf(':');
    const from = lastLt + 1 + (colon >= 0 ? colon + 1 : 0);
    const options: Completion[] = [];

    for (const c of catalog.raw.controls) {
      if (c.isAbstract) continue;
      options.push({
        label: c.name,
        type: 'class',
        detail: c.namespace,
      });
    }

    return { from, options, validFor: /^[A-Za-z0-9_]*$/ };
  }

  // Извлекаем имя текущего тега
  const tagMatch = insideTag.match(/^([A-Za-z0-9_:-]+)/);
  if (!tagMatch) return null;
  const rawTagName = tagMatch[1];
  const colonIdx = rawTagName.indexOf(':');
  const localTagName = colonIdx >= 0 ? rawTagName.slice(colonIdx + 1) : rawTagName;
  const { control } = findControlInCatalog(catalog, localTagName, null);
  if (!control) return null;

  // 2. Вводим значение атрибута: Orientation="...
  const attrValMatch = insideTag.match(/([A-Za-z0-9_.:-]+)\s*=\s*(["'])([^"']*)$/);
  if (attrValMatch) {
    const attrName = attrValMatch[1];
    const typed = attrValMatch[3];
    const from = pos - typed.length;

    const prop = control.allProperties.get(attrName);
    if (!prop) return null;

    if (prop.valueKind === 'bool') {
      return {
        from,
        options: [
          { label: 'True', type: 'keyword' },
          { label: 'False', type: 'keyword' },
        ],
        validFor: /^[A-Za-z]*$/,
      };
    }

    if (prop.valueKind === 'enum' && prop.enumKey) {
      const vals = catalog.raw.enums[prop.enumKey] ?? [];
      return {
        from,
        options: vals.map((v) => ({ label: v, type: 'enum' })),
        validFor: /^[A-Za-z0-9_]*$/,
      };
    }

    return null;
  }

  // 3. Вводим имя свойства внутри тега
  const word = context.matchBefore(/[A-Za-z0-9_.]*/);
  if (!word) return null;
  if (word.from === word.to && !context.explicit) return null;

  const options: Completion[] = [];
  for (const prop of control.allProperties.values()) {
    options.push({
      label: prop.name,
      type: 'property',
      detail: prop.typeName,
      apply: (view, _completion, from, to) => {
        const insert = `${prop.name}=""`;
        view.dispatch({
          changes: { from, to, insert },
          selection: { anchor: from + insert.length - 1 },
        });
      },
    });
  }

  return {
    from: word.from,
    options,
    validFor: /^[A-Za-z0-9_.]*$/,
  };
}