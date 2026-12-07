import type { ResolvedCatalog } from './xamlCatalog';

export interface XamlAttrNode {
  name: string;
  value: string;
  quote: '"' | "'";
  attrStart: number;
  attrEnd: number;
  nameStart: number;
  nameEnd: number;
  valueStart: number;
  valueEnd: number;
}

export interface XamlElementNode {
  path: string;
  rawName: string;
  prefix: string;
  localName: string;
  isPropertyElement: boolean;
  start: number;
  end: number;
  openTagStart: number;
  openTagEnd: number;
  tagNameStart: number;
  tagNameEnd: number;
  selfClosing: boolean;
  closeTagStart: number;
  closeTagEnd: number;
  attrs: XamlAttrNode[];
  attrMap: Record<string, string>;
  xmlns: Record<string, string>;
  textContent: string;
  children: XamlElementNode[];
  parentPath: string | null;
}

export interface XamlParseResult {
  root: XamlElementNode | null;
  byPath: Map<string, XamlElementNode>;
}

function isNameChar(ch: string): boolean {
  return /[A-Za-z0-9_.:-]/.test(ch);
}

export function parseXamlAst(text: string): XamlParseResult {
  const byPath = new Map<string, XamlElementNode>();
  if (!text.trim()) {
    return { root: null, byPath };
  }

  const stack: XamlElementNode[] = [];
  let root: XamlElementNode | null = null;
  let i = 0;
  const n = text.length;

  while (i < n) {
    const lt = text.indexOf('<', i);
    if (lt < 0) {
      if (stack.length > 0) {
        const chunk = text.slice(i).trim();
        if (chunk) {
          const top = stack[stack.length - 1];
          top.textContent = top.textContent ? `${top.textContent} ${chunk}` : chunk;
        }
      }
      break;
    }

    if (lt > i && stack.length > 0) {
      const chunk = text.slice(i, lt).trim();
      if (chunk) {
        const top = stack[stack.length - 1];
        top.textContent = top.textContent ? `${top.textContent} ${chunk}` : chunk;
      }
    }

    if (text.startsWith('<!--', lt)) {
      const end = text.indexOf('-->', lt + 4);
      if (end < 0) break;
      i = end + 3;
      continue;
    }

    if (text.startsWith('<![CDATA[', lt)) {
      const end = text.indexOf(']]>', lt + 9);
      if (end < 0) break;
      if (stack.length > 0) {
        const cdata = text.slice(lt + 9, end);
        const top = stack[stack.length - 1];
        top.textContent += cdata;
      }
      i = end + 3;
      continue;
    }

    if (text.startsWith('<?', lt)) {
      const end = text.indexOf('?>', lt + 2);
      if (end < 0) break;
      i = end + 2;
      continue;
    }

    // Закрывающий тег
    if (text[lt + 1] === '/') {
      let j = lt + 2;
      while (j < n && /\s/.test(text[j])) j++;
      const nameStart = j;
      while (j < n && isNameChar(text[j])) j++;
      const closeName = text.slice(nameStart, j);
      while (j < n && /\s/.test(text[j])) j++;

      if (j < n && text[j] === '>') {
        const closeEnd = j + 1;
        const matchIdx = stack.map((s) => s.rawName).lastIndexOf(closeName);
        if (matchIdx >= 0) {
          while (stack.length - 1 > matchIdx) {
            const unclosed = stack.pop()!;
            unclosed.end = lt;
          }
          const closed = stack.pop()!;
          closed.closeTagStart = lt;
          closed.closeTagEnd = closeEnd;
          closed.end = closeEnd;
        }
        i = closeEnd;
      } else {
        i = j + 1;
      }
      continue;
    }

    // Открывающий тег
    let j = lt + 1;
    const tagNameStart = j;
    while (j < n && isNameChar(text[j])) j++;
    const rawName = text.slice(tagNameStart, j);
    const tagNameEnd = j;

    if (!rawName) {
      i = lt + 1;
      continue;
    }

    const attrs: XamlAttrNode[] = [];
    let selfClosing = false;
    let tagClosed = false;

    while (j < n) {
      while (j < n && /\s/.test(text[j])) j++;
      if (j >= n) break;

      if (text[j] === '>') {
        tagClosed = true;
        j++;
        break;
      }

      if (text[j] === '/' && text[j + 1] === '>') {
        selfClosing = true;
        tagClosed = true;
        j += 2;
        break;
      }

      if (text[j] === '<') {
        break;
      }

      const attrStart = j;
      const nameStart = j;
      while (j < n && isNameChar(text[j])) j++;
      const attrName = text.slice(nameStart, j);
      const nameEnd = j;

      if (!attrName) {
        j++;
        continue;
      }

      while (j < n && /\s/.test(text[j])) j++;
      if (text[j] !== '=') continue;
      j++;

      while (j < n && /\s/.test(text[j])) j++;
      const quote = text[j];
      if (quote !== '"' && quote !== "'") {
        while (j < n && !/[\s/>]/.test(text[j])) j++;
        continue;
      }

      j++;
      const valueStart = j;
      const valueEnd = text.indexOf(quote, valueStart);
      if (valueEnd < 0) {
        j = n;
        break;
      }

      const attrEnd = valueEnd + 1;
      attrs.push({
        name: attrName,
        value: text.slice(valueStart, valueEnd),
        quote,
        attrStart,
        attrEnd,
        nameStart,
        nameEnd,
        valueStart,
        valueEnd,
      });

      j = attrEnd;
    }

    const openTagEnd = j;
    const parent = stack.length > 0 ? stack[stack.length - 1] : null;
    const xmlns: Record<string, string> = { ...(parent?.xmlns ?? {}) };
    const attrMap: Record<string, string> = {};

    for (const a of attrs) {
      attrMap[a.name] = a.value;
      if (a.name === 'xmlns') {
        xmlns[''] = a.value;
      } else if (a.name.startsWith('xmlns:')) {
        xmlns[a.name.slice('xmlns:'.length)] = a.value;
      }
    }

    const colonIdx = rawName.indexOf(':');
    const prefix = colonIdx >= 0 ? rawName.slice(0, colonIdx) : '';
    const localName = colonIdx >= 0 ? rawName.slice(colonIdx + 1) : rawName;
    const isPropertyElement = localName.includes('.');

    const path = parent ? `${parent.path}.${parent.children.length}` : '0';

    const node: XamlElementNode = {
      path,
      rawName,
      prefix,
      localName,
      isPropertyElement,
      start: lt,
      end: openTagEnd,
      openTagStart: lt,
      openTagEnd,
      tagNameStart,
      tagNameEnd,
      selfClosing,
      closeTagStart: selfClosing ? openTagEnd : -1,
      closeTagEnd: selfClosing ? openTagEnd : -1,
      attrs,
      attrMap,
      xmlns,
      textContent: '',
      children: [],
      parentPath: parent ? parent.path : null,
    };

    if (!parent) {
      if (!root) {
        root = node;
        byPath.set(path, node);
      }
    } else {
      parent.children.push(node);
      byPath.set(path, node);
    }

    if (!selfClosing && tagClosed) {
      stack.push(node);
    }

    i = openTagEnd;
  }

  while (stack.length > 0) {
    const unclosed = stack.pop()!;
    unclosed.end = n;
  }

  return { root, byPath };
}

export function findNodeAtOffset(
  root: XamlElementNode | null,
  offset: number
): XamlElementNode | null {
  if (!root) return null;
  if (offset < root.start || offset > root.end) return null;

  for (const child of root.children) {
    const hit = findNodeAtOffset(child, offset);
    if (hit) return hit;
  }
  return root;
}

function getLineIndent(text: string, offset: number): string {
  const lineStart = text.lastIndexOf('\n', Math.max(0, offset - 1)) + 1;
  const linePrefix = text.slice(lineStart, offset);
  const match = linePrefix.match(/^([ \t]*)/);
  return match ? match[1] : '';
}

function getLineStart(text: string, offset: number): number {
  return text.lastIndexOf('\n', Math.max(0, offset - 1)) + 1;
}

function getLineEndWithNewline(text: string, offset: number): number {
  let pos = offset;
  while (pos < text.length && (text[pos] === ' ' || text[pos] === '\t')) pos++;
  if (text[pos] === '\r' && text[pos + 1] === '\n') return pos + 2;
  if (text[pos] === '\n') return pos + 1;
  return offset;
}

function escapeXmlAttr(value: string, quote: '"' | "'"): string {
  const escaped = value
    .replace(/&/g, '&amp;')
    .replace(/</g, '&lt;')
    .replace(/>/g, '&gt;');
  return quote === '"'
    ? escaped.replace(/"/g, '&quot;')
    : escaped.replace(/'/g, '&apos;');
}

function reindentBlock(block: string, targetIndent: string): string {
  const lines = block.replace(/\r\n/g, '\n').split('\n');
  let minIndent = Infinity;
  for (const line of lines) {
    if (!line.trim()) continue;
    const match = line.match(/^[ \t]*/);
    const len = match ? match[0].length : 0;
    if (len < minIndent) minIndent = len;
  }
  if (!Number.isFinite(minIndent)) minIndent = 0;

  return lines
    .map((line) => {
      if (!line.trim()) return '';
      return targetIndent + line.slice(minIndent);
    })
    .join('\n');
}

export function setXamlAttribute(
  text: string,
  nodePath: string,
  attrName: string,
  value: string
): string {
  const { byPath } = parseXamlAst(text);
  const node = byPath.get(nodePath);
  if (!node) return text;

  const existing = node.attrs.find((a) => a.name === attrName);
  if (existing) {
    const escaped = escapeXmlAttr(value, existing.quote);
    return text.slice(0, existing.valueStart) + escaped + text.slice(existing.valueEnd);
  }

  const closeTokenLen = node.selfClosing ? 2 : 1;
  let insertPos = node.openTagEnd - closeTokenLen;
  while (insertPos > node.tagNameEnd && (text[insertPos - 1] === ' ' || text[insertPos - 1] === '\t')) {
    insertPos--;
  }

  const escaped = escapeXmlAttr(value, '"');
  const openSnippet = text.slice(node.openTagStart, insertPos);
  const isMultilineOpen = openSnippet.includes('\n');

  let insertion: string;
  if (isMultilineOpen && node.attrs.length > 0) {
    const lastAttr = node.attrs[node.attrs.length - 1];
    const attrIndent = getLineIndent(text, lastAttr.attrStart);
    insertion = `\n${attrIndent}${attrName}="${escaped}"`;
  } else {
    insertion = ` ${attrName}="${escaped}"`;
  }

  return text.slice(0, insertPos) + insertion + text.slice(insertPos);
}

export function removeXamlAttribute(
  text: string,
  nodePath: string,
  attrName: string
): string {
  const { byPath } = parseXamlAst(text);
  const node = byPath.get(nodePath);
  if (!node) return text;

  const existing = node.attrs.find((a) => a.name === attrName);
  if (!existing) return text;

  let from = existing.attrStart;
  const to = existing.attrEnd;

  // Если атрибут занимает отдельную строку, удаляем всю строку целиком
  const lineStart = getLineStart(text, from);
  const beforeOnLine = text.slice(lineStart, from);
  const afterChar = text[to];
  if (beforeOnLine.trim() === '' && (afterChar === '\n' || afterChar === '\r')) {
    const lineEnd = getLineEndWithNewline(text, to);
    return text.slice(0, lineStart) + text.slice(lineEnd);
  }

  // Иначе удаляем пробел(ы) перед атрибутом
  while (from > node.tagNameEnd && (text[from - 1] === ' ' || text[from - 1] === '\t')) {
    from--;
  }

  return text.slice(0, from) + text.slice(to);
}

function ensureXmlnsForNamespace(
  text: string,
  targetNamespace: string,
  catalog: ResolvedCatalog | null
): { text: string; prefix: string | null } {
  if (!targetNamespace) return { text, prefix: null };
  if (catalog && catalog.defaultXmlnsSet.has(targetNamespace)) {
    return { text, prefix: null };
  }

  const { root } = parseXamlAst(text);
  if (!root) return { text, prefix: null };

  for (const [pfx, uri] of Object.entries(root.xmlns)) {
    if (!pfx) continue;
    if (uri.startsWith(`clr-namespace:${targetNamespace}`)) {
      return { text, prefix: pfx };
    }
  }

  // Генерируем короткий свободный префикс
  const parts = targetNamespace.split('.').filter(Boolean);
  let basePrefix = (parts[parts.length - 1] || 'custom').toLowerCase().replace(/[^a-z0-9]/g, '');
  if (!basePrefix || /^\d/.test(basePrefix)) basePrefix = 'ctrl';

  let candidate = basePrefix;
  let suffix = 2;
  while (candidate in root.xmlns || candidate === 'x') {
    candidate = `${basePrefix}${suffix++}`;
  }

  const updated = setXamlAttribute(
    text,
    root.path,
    `xmlns:${candidate}`,
    `clr-namespace:${targetNamespace}`
  );

  return { text: updated, prefix: candidate };
}

export function buildDefaultControlMarkup(tagName: string, localName: string): string {
  switch (localName) {
    case 'BoxContainer':
      return `<${tagName} Orientation="Vertical" HorizontalExpand="True">\n</${tagName}>`;
    case 'GridContainer':
      return `<${tagName} Columns="2" HorizontalExpand="True">\n</${tagName}>`;
    case 'ScrollContainer':
      return `<${tagName} HorizontalExpand="True" VerticalExpand="True">\n</${tagName}>`;
    case 'TabContainer':
      return `<${tagName} HorizontalExpand="True" VerticalExpand="True">\n</${tagName}>`;
    case 'PanelContainer':
    case 'CenterContainer':
    case 'LayoutContainer':
    case 'SplitContainer':
      return `<${tagName} HorizontalExpand="True" VerticalExpand="True">\n</${tagName}>`;
    case 'Button':
      return `<${tagName} Text="Button" />`;
    case 'CheckBox':
      return `<${tagName} Text="CheckBox" />`;
    case 'Label':
      return `<${tagName} Text="Label" />`;
    case 'RichTextLabel':
      return `<${tagName} Text="RichText" />`;
    case 'LineEdit':
      return `<${tagName} PlaceHolder="Enter text..." HorizontalExpand="True" />`;
    case 'TextureRect':
      return `<${tagName} MinSize="32 32" Stretch="KeepAspectCentered" />`;
    case 'ProgressBar':
      return `<${tagName} MinValue="0" MaxValue="100" Value="50" HorizontalExpand="True" />`;
    default:
      return `<${tagName} />`;
  }
}

export function insertChildControl(
  text: string,
  parentPath: string,
  controlName: string,
  controlNamespace: string | null,
  catalog: ResolvedCatalog | null
): { text: string; newPath: string } {
  let workingText = text;
  let prefix: string | null = null;

  if (controlNamespace) {
    const ensured = ensureXmlnsForNamespace(workingText, controlNamespace, catalog);
    workingText = ensured.text;
    prefix = ensured.prefix;
  }

  const { byPath } = parseXamlAst(workingText);
  const parent = byPath.get(parentPath);
  if (!parent) return { text, newPath: parentPath };

  const fullTag = prefix ? `${prefix}:${controlName}` : controlName;
  const rawSnippet = buildDefaultControlMarkup(fullTag, controlName);
  const parentIndent = getLineIndent(workingText, parent.openTagStart);
  const childIndent = `${parentIndent}    `;
  const indentedSnippet = reindentBlock(rawSnippet, childIndent);
  const newPath = `${parent.path}.${parent.children.length}`;

  if (parent.selfClosing) {
    // Превращаем <Tag ... /> в <Tag ...>\n    <Child />\n</Tag>
    let slashPos = parent.openTagEnd - 2;
    while (slashPos > parent.tagNameEnd && (workingText[slashPos - 1] === ' ' || workingText[slashPos - 1] === '\t')) {
      slashPos--;
    }
    const replacement = `>\n${indentedSnippet}\n${parentIndent}</${parent.rawName}>`;
    const nextText =
      workingText.slice(0, slashPos) + replacement + workingText.slice(parent.openTagEnd);
    return { text: nextText, newPath };
  }

  // Вставляем перед закрывающим тегом родителя
  const closeLineStart = getLineStart(workingText, parent.closeTagStart);
  const beforeCloseOnLine = workingText.slice(closeLineStart, parent.closeTagStart);
  let nextText: string;

  if (beforeCloseOnLine.trim() === '') {
    nextText =
      workingText.slice(0, closeLineStart) +
      `${indentedSnippet}\n` +
      workingText.slice(closeLineStart);
  } else {
    nextText =
      workingText.slice(0, parent.closeTagStart) +
      `\n${indentedSnippet}\n${parentIndent}` +
      workingText.slice(parent.closeTagStart);
  }

  return { text: nextText, newPath };
}

export function deleteXamlNode(
  text: string,
  nodePath: string
): { text: string; fallbackPath: string | null } {
  if (nodePath === '0') {
    return { text, fallbackPath: '0' };
  }

  const { byPath } = parseXamlAst(text);
  const node = byPath.get(nodePath);
  if (!node) return { text, fallbackPath: null };

  const lineStart = getLineStart(text, node.start);
  const beforeOnLine = text.slice(lineStart, node.start);
  const lineEnd = getLineEndWithNewline(text, node.end);

  let nextText: string;
  if (beforeOnLine.trim() === '' && lineEnd > node.end) {
    nextText = text.slice(0, lineStart) + text.slice(lineEnd);
  } else {
    nextText = text.slice(0, node.start) + text.slice(node.end);
  }

  return { text: nextText, fallbackPath: node.parentPath };
}

export function duplicateXamlNode(
  text: string,
  nodePath: string
): { text: string; newPath: string } {
  if (nodePath === '0') return { text, newPath: '0' };

  const { byPath } = parseXamlAst(text);
  const node = byPath.get(nodePath);
  if (!node || !node.parentPath) return { text, newPath: nodePath };

  const parent = byPath.get(node.parentPath);
  if (!parent) return { text, newPath: nodePath };

  const idx = parent.children.findIndex((c) => c.path === nodePath);
  const rawSlice = text.slice(node.start, node.end);

  // Чтобы избежать дубликата Name, убираем Name из копии или добавляем суффикс Copy
  let copySlice = rawSlice;
  const parsedCopy = parseXamlAst(copySlice).root;
  if (parsedCopy && parsedCopy.attrMap['Name']) {
    copySlice = setXamlAttribute(copySlice, '0', 'Name', `${parsedCopy.attrMap['Name']}Copy`);
  }

  const indent = getLineIndent(text, node.start);
  const indentedCopy = reindentBlock(copySlice, indent);
  const insertPos = getLineEndWithNewline(text, node.end);

  const nextText =
    insertPos > node.end
      ? text.slice(0, insertPos) + `${indentedCopy}\n` + text.slice(insertPos)
      : text.slice(0, node.end) + `\n${indentedCopy}` + text.slice(node.end);

  return { text: nextText, newPath: `${parent.path}.${idx + 1}` };
}

export function moveXamlNodeSibling(
  text: string,
  nodePath: string,
  direction: -1 | 1
): { text: string; newPath: string } {
  if (nodePath === '0') return { text, newPath: '0' };

  const { byPath } = parseXamlAst(text);
  const node = byPath.get(nodePath);
  if (!node || !node.parentPath) return { text, newPath: nodePath };

  const parent = byPath.get(node.parentPath);
  if (!parent) return { text, newPath: nodePath };

  const idx = parent.children.findIndex((c) => c.path === nodePath);
  const targetIdx = idx + direction;
  if (idx < 0 || targetIdx < 0 || targetIdx >= parent.children.length) {
    return { text, newPath: nodePath };
  }

  const first = direction < 0 ? parent.children[targetIdx] : node;
  const second = direction < 0 ? node : parent.children[targetIdx];

  const firstText = text.slice(first.start, first.end);
  const betweenText = text.slice(first.end, second.start);
  const secondText = text.slice(second.start, second.end);

  const nextText =
    text.slice(0, first.start) +
    secondText +
    betweenText +
    firstText +
    text.slice(second.end);

  return { text: nextText, newPath: `${parent.path}.${targetIdx}` };
}

export function reparentXamlNode(
  text: string,
  sourcePath: string,
  targetParentPath: string
): { text: string; newPath: string } {
  if (sourcePath === '0') return { text, newPath: sourcePath };
  if (sourcePath === targetParentPath || targetParentPath.startsWith(`${sourcePath}.`)) {
    return { text, newPath: sourcePath };
  }

  const { byPath } = parseXamlAst(text);
  const source = byPath.get(sourcePath);
  const targetParent = byPath.get(targetParentPath);
  if (!source || !targetParent) return { text, newPath: sourcePath };
  if (source.parentPath === targetParentPath) return { text, newPath: sourcePath };

  const sourceSnippet = text.slice(source.start, source.end);

  // Удаляем исходный узел и пересчитываем смещение целевого родителя
  const lineStart = getLineStart(text, source.start);
  const beforeOnLine = text.slice(lineStart, source.start);
  const lineEnd = getLineEndWithNewline(text, source.end);

  const removeFrom = beforeOnLine.trim() === '' && lineEnd > source.end ? lineStart : source.start;
  const removeTo = beforeOnLine.trim() === '' && lineEnd > source.end ? lineEnd : source.end;
  const removedLen = removeTo - removeFrom;

  const withoutSource = text.slice(0, removeFrom) + text.slice(removeTo);
  const shiftedTargetStart =
    targetParent.start > removeFrom ? targetParent.start - removedLen : targetParent.start;

  const reparsed = parseXamlAst(withoutSource);
  let newTarget: XamlElementNode | null = null;
  for (const node of reparsed.byPath.values()) {
    if (node.start === shiftedTargetStart && node.rawName === targetParent.rawName) {
      newTarget = node;
      break;
    }
  }
  if (!newTarget) return { text, newPath: sourcePath };

  const parentIndent = getLineIndent(withoutSource, newTarget.openTagStart);
  const childIndent = `${parentIndent}    `;
  const indentedSnippet = reindentBlock(sourceSnippet, childIndent);
  const newPath = `${newTarget.path}.${newTarget.children.length}`;

  if (newTarget.selfClosing) {
    let slashPos = newTarget.openTagEnd - 2;
    while (slashPos > newTarget.tagNameEnd && (withoutSource[slashPos - 1] === ' ' || withoutSource[slashPos - 1] === '\t')) {
      slashPos--;
    }
    const replacement = `>\n${indentedSnippet}\n${parentIndent}</${newTarget.rawName}>`;
    const nextText =
      withoutSource.slice(0, slashPos) + replacement + withoutSource.slice(newTarget.openTagEnd);
    return { text: nextText, newPath };
  }

  const closeLineStart = getLineStart(withoutSource, newTarget.closeTagStart);
  const beforeCloseOnLine = withoutSource.slice(closeLineStart, newTarget.closeTagStart);
  const nextText =
    beforeCloseOnLine.trim() === ''
      ? withoutSource.slice(0, closeLineStart) +
        `${indentedSnippet}\n` +
        withoutSource.slice(closeLineStart)
      : withoutSource.slice(0, newTarget.closeTagStart) +
        `\n${indentedSnippet}\n${parentIndent}` +
        withoutSource.slice(newTarget.closeTagStart);

  return { text: nextText, newPath };
}
