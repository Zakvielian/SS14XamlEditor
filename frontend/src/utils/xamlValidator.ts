import type { ControlProperty, XamlDiagnostic } from '../types';
import {
  findControlInCatalog,
  suggestClosestName,
  type ResolvedCatalog,
} from './xamlCatalog';

interface ParsedAttr {
  name: string;
  nameFrom: number;
  nameTo: number;
  value: string;
  valueFrom: number;
  valueTo: number;
  quote: '"' | "'";
}

interface OpenTagFrame {
  rawName: string;
  from: number;
  to: number;
  isPropertyElement: boolean;
  insidePropertyElement: boolean;
  xmlns: Map<string, string>;
}

const VALID_X_ATTRS = new Set(['Class', 'Name', 'TypeArguments', 'Key']);

const LOCALIZABLE_ATTRS = new Set([
  'Text',
  'Title',
  'PlaceHolder',
  'Placeholder',
  'ToolTip',
  'Tooltip',
  'TabTitle',
  'Header',
  'SubTitle',
  'Subtitle',
  'Caption',
  'Description',
  'Prompt',
  'Hint',
  'EmptyText',
  'LabelText',
  'ButtonText',
]);

const NON_LOCALIZABLE_ATTRS = new Set([
  'Name',
  'Access',
  'StyleClasses',
  'TexturePath',
  'Sprite',
  'RsiPath',
  'State',
  'FontColorOverride',
  'Modulate',
  'ModulateSelfOverride',
]);

const HAS_LETTER_RE = /\p{L}/u;
const HAS_CYRILLIC_RE = /[а-яА-ЯёЁ]/;

function buildLineStarts(text: string): number[] {
  const starts = [0];
  for (let i = 0; i < text.length; i++) {
    if (text[i] === '\n') starts.push(i + 1);
  }
  return starts;
}

function offsetToLineCol(starts: number[], offset: number): { line: number; column: number } {
  let lo = 0;
  let hi = starts.length - 1;
  while (lo <= hi) {
    const mid = (lo + hi) >> 1;
    if (starts[mid] <= offset) lo = mid + 1;
    else hi = mid - 1;
  }
  const idx = Math.max(0, hi);
  return { line: idx + 1, column: offset - starts[idx] + 1 };
}

function parseClrNamespace(uri: string): string | null {
  if (!uri.startsWith('clr-namespace:')) return null;
  const rest = uri.slice('clr-namespace:'.length);
  const semi = rest.indexOf(';');
  return (semi >= 0 ? rest.slice(0, semi) : rest).trim() || null;
}

function isMarkupExtension(value: string): boolean {
  const trimmed = value.trim();
  return trimmed.startsWith('{') && trimmed.endsWith('}');
}

function isNameChar(ch: string): boolean {
  return /[A-Za-z0-9_.:-]/.test(ch);
}

function toKebabCase(input: string): string {
  return input
    .replace(/([a-z0-9])([A-Z])/g, '$1-$2')
    .replace(/([A-Z]+)([A-Z][a-z])/g, '$1-$2')
    .replace(/[^A-Za-z0-9]+/g, '-')
    .replace(/^-+|-+$/g, '')
    .toLowerCase();
}

function derivePrefixFromFilePath(filePath?: string): string | null {
  if (!filePath) return null;
  const fileName = filePath.split(/[\\/]/).pop() ?? '';
  const stem = fileName.replace(/\.xaml$/i, '');
  const kebab = toKebabCase(stem);
  return kebab || null;
}

function buildSuggestedLocKey(
  prefix: string,
  tagLocalName: string,
  controlName: string | null,
  attrShortName: string,
  isRoot: boolean
): string {
  const attrKebab = toKebabCase(attrShortName) || 'text';
  if (isRoot) {
    return `${prefix}-${attrKebab}`;
  }

  if (controlName) {
    const nameKebab = toKebabCase(controlName);
    if (nameKebab) {
      return attrShortName === 'Text'
        ? `${prefix}-${nameKebab}`
        : `${prefix}-${nameKebab}-${attrKebab}`;
    }
  }

  const tagKebab = toKebabCase(tagLocalName) || 'control';
  return `${prefix}-${tagKebab}-${attrKebab}`;
}

export function validateXaml(
  text: string,
  catalog: ResolvedCatalog | null,
  filePath?: string
): XamlDiagnostic[] {
  const diagnostics: XamlDiagnostic[] = [];
  const lineStarts = buildLineStarts(text);

  const pushDiag = (
    from: number,
    to: number,
    severity: 'error' | 'warning',
    message: string,
    quickFix?: { label: string; replacement: string }
  ) => {
    const safeFrom = Math.max(0, Math.min(from, text.length));
    const safeTo = Math.max(safeFrom, Math.min(to, text.length));
    const { line, column } = offsetToLineCol(lineStarts, safeFrom);
    diagnostics.push({ from: safeFrom, to: safeTo, line, column, severity, message, quickFix });
  };

  if (!text.trim()) {
    pushDiag(0, 0, 'error', 'XAML file is empty.');
    return diagnostics;
  }

  let docLocPrefix = derivePrefixFromFilePath(filePath) ?? 'ui';

  const stack: OpenTagFrame[] = [];
  const seenNames = new Map<string, number>();
  let rootCount = 0;
  let i = 0;
  const n = text.length;

  while (i < n) {
    const lt = text.indexOf('<', i);
    if (lt < 0) break;

    if (text.startsWith('<!--', lt)) {
      const end = text.indexOf('-->', lt + 4);
      if (end < 0) {
        pushDiag(lt, Math.min(lt + 4, n), 'error', 'Unclosed XML comment.');
        break;
      }
      i = end + 3;
      continue;
    }

    if (text.startsWith('<![CDATA[', lt)) {
      const end = text.indexOf(']]>', lt + 9);
      if (end < 0) {
        pushDiag(lt, Math.min(lt + 9, n), 'error', 'Unclosed CDATA section.');
        break;
      }
      i = end + 3;
      continue;
    }

    if (text.startsWith('<?', lt)) {
      const end = text.indexOf('?>', lt + 2);
      if (end < 0) {
        pushDiag(lt, Math.min(lt + 2, n), 'error', 'Unclosed processing instruction.');
        break;
      }
      i = end + 2;
      continue;
    }

    if (text[lt + 1] === '/') {
      let j = lt + 2;
      while (j < n && /\s/.test(text[j])) j++;
      const nameStart = j;
      while (j < n && isNameChar(text[j])) j++;
      const closeName = text.slice(nameStart, j);
      while (j < n && /\s/.test(text[j])) j++;

      if (j >= n || text[j] !== '>') {
        pushDiag(lt, Math.min(j + 1, n), 'error', `Malformed closing tag '</${closeName}'.`);
        i = j + 1;
        continue;
      }

      if (stack.length === 0) {
        pushDiag(nameStart, j, 'error', `Unexpected closing tag '</${closeName}>'.`);
      } else {
        const top = stack[stack.length - 1];
        if (top.rawName === closeName) {
          stack.pop();
        } else {
          const matchIdx = stack.map((s) => s.rawName).lastIndexOf(closeName);
          if (matchIdx >= 0) {
            for (let k = stack.length - 1; k > matchIdx; k--) {
              const unclosed = stack.pop()!;
              pushDiag(
                unclosed.from,
                unclosed.to,
                'error',
                `Tag '<${unclosed.rawName}>' is not closed.`
              );
            }
            stack.pop();
          } else {
            pushDiag(
              nameStart,
              Math.max(nameStart + 1, nameStart + closeName.length),
              'error',
              `Mismatched closing tag '</${closeName}>', expected '</${top.rawName}>'.`
            );
          }
        }
      }

      i = j + 1;
      continue;
    }

    let j = lt + 1;
    const tagNameStart = j;
    while (j < n && isNameChar(text[j])) j++;
    const rawTagName = text.slice(tagNameStart, j);

    if (!rawTagName) {
      pushDiag(lt, Math.min(lt + 2, n), 'error', 'Expected tag name after "<".');
      i = lt + 1;
      continue;
    }

    const isRootElement = stack.length === 0;
    if (isRootElement) {
      rootCount++;
      if (rootCount > 1) {
        pushDiag(tagNameStart, j, 'error', 'XAML document can only have one root element.');
      }
    }

    const attrs: ParsedAttr[] = [];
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
        pushDiag(tagNameStart, tagNameStart + rawTagName.length, 'error', `Unclosed tag '<${rawTagName}'.`);
        break;
      }

      const attrNameStart = j;
      while (j < n && isNameChar(text[j])) j++;
      const attrName = text.slice(attrNameStart, j);
      const attrNameEnd = j;

      if (!attrName) {
        pushDiag(j, Math.min(j + 1, n), 'error', `Unexpected character '${text[j]}' in tag '<${rawTagName}>'.`);
        j++;
        continue;
      }

      while (j < n && /\s/.test(text[j])) j++;
      if (text[j] !== '=') {
        pushDiag(attrNameStart, attrNameEnd, 'error', `Expected '=' after attribute '${attrName}'.`);
        continue;
      }
      j++;

      while (j < n && /\s/.test(text[j])) j++;
      const quote = text[j];
      if (quote !== '"' && quote !== "'") {
        pushDiag(j, Math.min(j + 1, n), 'error', `Expected quoted value for attribute '${attrName}'.`);
        while (j < n && !/[\s/>]/.test(text[j])) j++;
        continue;
      }

      j++;
      const valStart = j;
      const valEnd = text.indexOf(quote, valStart);
      if (valEnd < 0) {
        pushDiag(valStart - 1, Math.min(valStart + 10, n), 'error', `Unclosed string in attribute '${attrName}'.`);
        j = n;
        break;
      }

      attrs.push({
        name: attrName,
        nameFrom: attrNameStart,
        nameTo: attrNameEnd,
        value: text.slice(valStart, valEnd),
        valueFrom: valStart,
        valueTo: valEnd,
        quote,
      });

      j = valEnd + 1;
    }

    if (!tagClosed && j >= n) {
      pushDiag(tagNameStart, tagNameStart + rawTagName.length, 'error', `Unclosed tag '<${rawTagName}'.`);
    }

    const parentFrame = stack.length > 0 ? stack[stack.length - 1] : null;
    const xmlns = new Map<string, string>(parentFrame?.xmlns ?? []);
    let controlNameAttr: string | null = null;

    for (const a of attrs) {
      if (a.name === 'xmlns') {
        xmlns.set('', a.value);
      } else if (a.name.startsWith('xmlns:')) {
        xmlns.set(a.name.slice('xmlns:'.length), a.value);
      } else if (a.name === 'Name' && a.value.trim()) {
        controlNameAttr = a.value.trim();
      } else if (isRootElement && a.name === 'x:Class' && a.value.trim()) {
        const classShort = a.value.trim().split('.').pop() ?? '';
        const kebab = toKebabCase(classShort);
        if (kebab) docLocPrefix = kebab;
      }
    }

    const colonIdx = rawTagName.indexOf(':');
    const tagPrefix = colonIdx >= 0 ? rawTagName.slice(0, colonIdx) : '';
    const tagLocalName = colonIdx >= 0 ? rawTagName.slice(colonIdx + 1) : rawTagName;
    const isPropertyElement = tagLocalName.includes('.');
    const insidePropertyElement = parentFrame?.insidePropertyElement || isPropertyElement;

    // Проверка захардкоженного текста (предлагаем шаблон {Loc '...'})
    if (!isPropertyElement && !parentFrame?.insidePropertyElement) {
      validateHardcodedLocalization({
        attrs,
        tagLocalName,
        controlNameAttr,
        docLocPrefix,
        isRootElement,
        pushDiag,
      });
    }

    // Семантическая валидация по каталогу Roslyn
    if (catalog && catalog.raw.isReady) {
      validateElementSemantics({
        rawTagName,
        tagPrefix,
        tagLocalName,
        tagFrom: tagNameStart,
        tagTo: tagNameStart + rawTagName.length,
        attrs,
        xmlns,
        isPropertyElement,
        parentInsidePropertyElement: Boolean(parentFrame?.insidePropertyElement),
        catalog,
        seenNames,
        pushDiag,
      });
    }

    if (!selfClosing && tagClosed) {
      stack.push({
        rawName: rawTagName,
        from: tagNameStart,
        to: tagNameStart + rawTagName.length,
        isPropertyElement,
        insidePropertyElement,
        xmlns,
      });
    }

    i = j;
  }

  for (const unclosed of stack) {
    pushDiag(unclosed.from, unclosed.to, 'error', `Tag '<${unclosed.rawName}>' is not closed.`);
  }

  return diagnostics;
}

interface HardcodedLocParams {
  attrs: ParsedAttr[];
  tagLocalName: string;
  controlNameAttr: string | null;
  docLocPrefix: string;
  isRootElement: boolean;
  pushDiag: (
    from: number,
    to: number,
    severity: 'error' | 'warning',
    message: string,
    quickFix?: { label: string; replacement: string }
  ) => void;
}

function validateHardcodedLocalization(p: HardcodedLocParams): void {
  const { attrs, tagLocalName, controlNameAttr, docLocPrefix, isRootElement, pushDiag } = p;

  for (const attr of attrs) {
    if (attr.name === 'xmlns' || attr.name.startsWith('xmlns:') || attr.name.startsWith('x:')) {
      continue;
    }

    const shortAttrName = attr.name.includes('.')
      ? attr.name.slice(attr.name.lastIndexOf('.') + 1)
      : attr.name;

    if (NON_LOCALIZABLE_ATTRS.has(shortAttrName)) {
      continue;
    }

    const val = attr.value.trim();
    if (!val || isMarkupExtension(val)) {
      continue;
    }

    const isDisplayAttr = LOCALIZABLE_ATTRS.has(shortAttrName);
    const hasCyrillic = HAS_CYRILLIC_RE.test(val);

    if (!hasCyrillic && !(isDisplayAttr && HAS_LETTER_RE.test(val))) {
      continue;
    }

    const suggestedKey = buildSuggestedLocKey(
      docLocPrefix,
      tagLocalName,
      controlNameAttr,
      shortAttrName,
      isRootElement
    );

    const locExpr = `{Loc '${suggestedKey}'}`;
    const replaceFrom = attr.quote === '"' ? attr.valueFrom : attr.valueFrom - 1;
    const replaceTo = attr.quote === '"' ? attr.valueTo : attr.valueTo + 1;
    const replacement = attr.quote === '"' ? locExpr : `"${locExpr}"`;

    pushDiag(
      replaceFrom,
      replaceTo,
      'warning',
      `Hardcoded text in '${attr.name}'. Consider using localization: ${attr.name}="${locExpr}"`,
      {
        label: `Replace with ${locExpr}`,
        replacement,
      }
    );
  }
}

interface SemanticParams {
  rawTagName: string;
  tagPrefix: string;
  tagLocalName: string;
  tagFrom: number;
  tagTo: number;
  attrs: ParsedAttr[];
  xmlns: Map<string, string>;
  isPropertyElement: boolean;
  parentInsidePropertyElement: boolean;
  catalog: ResolvedCatalog;
  seenNames: Map<string, number>;
  pushDiag: (from: number, to: number, severity: 'error' | 'warning', message: string) => void;
}

function validateElementSemantics(p: SemanticParams): void {
  const {
    rawTagName,
    tagPrefix,
    tagLocalName,
    tagFrom,
    tagTo,
    attrs,
    xmlns,
    isPropertyElement,
    parentInsidePropertyElement,
    catalog,
    seenNames,
    pushDiag,
  } = p;

  if (parentInsidePropertyElement) return;

  if (isPropertyElement) {
    const dotIdx = tagLocalName.indexOf('.');
    const ownerName = tagLocalName.slice(0, dotIdx);
    const propName = tagLocalName.slice(dotIdx + 1);
    const nsUri = tagPrefix ? xmlns.get(tagPrefix) : null;
    const clrNs = nsUri ? parseClrNamespace(nsUri) : null;
    const { control: owner } = findControlInCatalog(catalog, ownerName, clrNs);
    if (owner && !owner.allProperties.has(propName) && !owner.allAttachedProperties.has(propName)) {
      pushDiag(tagFrom, tagTo, 'warning', `Property '${propName}' was not found on '${ownerName}'.`);
    }
    return;
  }

  let targetNs: string | null = null;
  if (tagPrefix) {
    const uri = xmlns.get(tagPrefix);
    if (!uri) {
      pushDiag(tagFrom, tagTo, 'error', `Undeclared XML namespace prefix '${tagPrefix}'.`);
      return;
    }
    targetNs = parseClrNamespace(uri);
  }

  const { control, wrongNamespaceHint } = findControlInCatalog(catalog, tagLocalName, targetNs);

  if (!control) {
    if (wrongNamespaceHint) {
      pushDiag(
        tagFrom,
        tagTo,
        'error',
        `Control '${tagLocalName}' was not found in '${targetNs}'. Found in '${wrongNamespaceHint}'.`
      );
    } else {
      const suggestion = suggestClosestName(tagLocalName, catalog.byShortName.keys());
      const hint = suggestion ? ` Did you mean '${suggestion}'?` : '';
      pushDiag(tagFrom, tagTo, 'error', `Unknown control '${rawTagName}'.${hint}`);
    }
    return;
  }

  if (wrongNamespaceHint && !tagPrefix) {
    pushDiag(
      tagFrom,
      tagTo,
      'warning',
      `Control '${tagLocalName}' is defined in '${wrongNamespaceHint}' (not in default xmlns).`
    );
  }

  if (control.info.isAbstract) {
    pushDiag(
      tagFrom,
      tagTo,
      'error',
      `Control '${control.info.name}' is abstract and cannot be instantiated in XAML.`
    );
  }

  const seenAttrs = new Set<string>();
  for (const attr of attrs) {
    if (seenAttrs.has(attr.name)) {
      pushDiag(attr.nameFrom, attr.nameTo, 'error', `Duplicate attribute '${attr.name}'.`);
      continue;
    }
    seenAttrs.add(attr.name);

    if (attr.name === 'xmlns' || attr.name.startsWith('xmlns:')) continue;

    if (attr.name.startsWith('x:')) {
      const xProp = attr.name.slice(2);
      if (!VALID_X_ATTRS.has(xProp)) {
        pushDiag(attr.nameFrom, attr.nameTo, 'warning', `Unknown XAML directive '${attr.name}'.`);
      }
      continue;
    }

    if (attr.name === 'Name' && attr.value.trim()) {
      const val = attr.value.trim();
      if (seenNames.has(val)) {
        pushDiag(attr.valueFrom, attr.valueTo, 'error', `Duplicate control Name '${val}'.`);
      } else {
        seenNames.set(val, attr.valueFrom);
      }
    }

    if (attr.name.includes('.')) {
      const dotIdx = attr.name.indexOf('.');
      const ownerRaw = attr.name.slice(0, dotIdx);
      const attachedPropName = attr.name.slice(dotIdx + 1);
      const ownerColon = ownerRaw.indexOf(':');
      const ownerPrefix = ownerColon >= 0 ? ownerRaw.slice(0, ownerColon) : '';
      const ownerShort = ownerColon >= 0 ? ownerRaw.slice(ownerColon + 1) : ownerRaw;
      const ownerUri = ownerPrefix ? xmlns.get(ownerPrefix) : null;
      const ownerClrNs = ownerUri ? parseClrNamespace(ownerUri) : null;

      const { control: ownerCtrl } = findControlInCatalog(catalog, ownerShort, ownerClrNs);
      if (!ownerCtrl) {
        pushDiag(attr.nameFrom, attr.nameTo, 'warning', `Unknown attached property owner '${ownerRaw}'.`);
        continue;
      }

      const attachedDef = ownerCtrl.allAttachedProperties.get(attachedPropName);
      if (!attachedDef) {
        pushDiag(
          attr.nameFrom,
          attr.nameTo,
          'warning',
          `Attached property '${attachedPropName}' was not found on '${ownerShort}'.`
        );
        continue;
      }

      validateAttributeValue(attr, attachedDef, catalog, pushDiag);
      continue;
    }

    const propDef = control.allProperties.get(attr.name);
    if (!propDef) {
      const suggestion = suggestClosestName(attr.name, control.allProperties.keys());
      const hint = suggestion ? ` Did you mean '${suggestion}'?` : '';
      pushDiag(
        attr.nameFrom,
        attr.nameTo,
        'warning',
        `Unknown property '${attr.name}' on '${control.info.name}'.${hint}`
      );
      continue;
    }

    validateAttributeValue(attr, propDef, catalog, pushDiag);
  }
}

function validateAttributeValue(
  attr: ParsedAttr,
  prop: ControlProperty,
  catalog: ResolvedCatalog,
  pushDiag: (from: number, to: number, severity: 'error' | 'warning', message: string) => void
): void {
  const val = attr.value.trim();
  if (!val || isMarkupExtension(val)) return;

  if (prop.valueKind === 'bool') {
    const low = val.toLowerCase();
    if (low !== 'true' && low !== 'false') {
      pushDiag(
        attr.valueFrom,
        attr.valueTo,
        'error',
        `Property '${prop.name}' expects True or False (got '${val}').`
      );
    }
    return;
  }

  if (prop.valueKind === 'number') {
    if (!/^[+-]?\d+(\.\d+)?$/.test(val)) {
      pushDiag(
        attr.valueFrom,
        attr.valueTo,
        'warning',
        `Property '${prop.name}' expects a number (${prop.typeName}).`
      );
    }
    return;
  }

  if (prop.valueKind === 'vector2') {
    if (!/^[+-]?\d+(\.\d+)?([\s,]+[+-]?\d+(\.\d+)?)$/.test(val)) {
      pushDiag(
        attr.valueFrom,
        attr.valueTo,
        'warning',
        `Property '${prop.name}' expects Vector2 format like "400 300".`
      );
    }
    return;
  }

  if (prop.valueKind === 'thickness') {
    const parts = val.split(/[\s,]+/).filter(Boolean);
    const validCount = parts.length === 1 || parts.length === 2 || parts.length === 4;
    if (!validCount || !parts.every((p) => /^[+-]?\d+(\.\d+)?$/.test(p))) {
      pushDiag(
        attr.valueFrom,
        attr.valueTo,
        'warning',
        `Property '${prop.name}' expects Thickness (1, 2, or 4 numbers, e.g. "5" or "0 5 0 0").`
      );
    }
    return;
  }

  if (prop.valueKind === 'enum' && prop.enumKey) {
    const allowed = catalog.raw.enums[prop.enumKey];
    if (allowed && allowed.length > 0 && !allowed.includes(val)) {
      const parts = val.split(',').map((s) => s.trim()).filter(Boolean);
      const allValid = parts.length > 0 && parts.every((part) => allowed.includes(part));
      if (!allValid) {
        pushDiag(
          attr.valueFrom,
          attr.valueTo,
          'error',
          `Invalid value '${val}' for '${prop.name}'. Allowed: ${allowed.join(', ')}.`
        );
      }
    }
  }
}
