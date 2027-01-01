import type { CSSProperties } from 'react';
import type {
  FontSpec,
  StyleBoxDef,
  StyleRule,
  StyleSelectorParent,
  StylesheetTheme,
} from '../types';
import type { XamlElementNode } from './xamlAst';
import { findControlInCatalog, type ResolvedCatalog } from './xamlCatalog';

export interface MatchedControlStyle {
  styleBox: StyleBoxDef | null;
  inactiveStyleBox: StyleBoxDef | null;
  foregroundStyleBox: StyleBoxDef | null;
  fontColor: string | null;
  inactiveFontColor: string | null;
  modulateSelf: string | null;
  font: FontSpec | null;
  texturePath: string | null;
  matchedRuleCount: number;
}

export interface IndexedStylesheet {
  theme: StylesheetTheme;
  byElement: Map<string, Array<{ rule: StyleRule; order: number }>>;
  classOnlyRules: Array<{ rule: StyleRule; order: number }>;
  staticColors: Record<string, string>;
  staticFonts: Record<string, FontSpec>;
}

interface Specificity {
  idCount: number;
  classCount: number;
  pseudoCount: number;
  typeCount: number;
  childTypeScore: number;
  parentTypeScore: number;
}

const NAMED_COLORS: Record<string, string> = {
  white: '#FFFFFFFF',
  black: '#000000FF',
  transparent: '#00000000',
  red: '#FF0000FF',
  green: '#008000FF',
  lime: '#00FF00FF',
  blue: '#0000FFFF',
  yellow: '#FFFF00FF',
  orange: '#FFA500FF',
  cyan: '#00FFFFFF',
  aqua: '#00FFFFFF',
  magenta: '#FF00FFFF',
  purple: '#800080FF',
  pink: '#FFC0CBFF',
  gray: '#808080FF',
  grey: '#808080FF',
  darkgray: '#A9A9A9FF',
  darkgrey: '#A9A9A9FF',
  lightgray: '#D3D3D3FF',
  lightgrey: '#D3D3D3FF',
  dimgray: '#696969FF',
  dimgrey: '#696969FF',
  darkslategray: '#2F4F4FFF',
  darkslategrey: '#2F4F4FFF',
  lightslategray: '#778899FF',
  lightslategrey: '#778899FF',
  slategray: '#708090FF',
  slategrey: '#708090FF',
  gainsboro: '#DCDCDCFF',
  whitesmoke: '#F5F5F5FF',
  gold: '#FFD700FF',
  silver: '#C0C0C0FF',
  brown: '#A52A2AFF',
  beige: '#F5F5DCFF',
  ivory: '#FFFFF0FF',
  wheat: '#F5DEB3FF',
  tan: '#D2B48CFF',
  crimson: '#DC143CFF',
  darkred: '#8B0000FF',
  firebrick: '#B22222FF',
  indianred: '#CD5C5CFF',
  lightcoral: '#F08080FF',
  salmon: '#FA8072FF',
  coral: '#FF7F50FF',
  tomato: '#FF6347FF',
  orangered: '#FF4500FF',
  darkorange: '#FF8C00FF',
  cornflowerblue: '#6495EDFF',
  steelblue: '#4682B4FF',
  lightsteelblue: '#B0C4DEFF',
  royalblue: '#4169E1FF',
  dodgerblue: '#1E90FFFF',
  deepskyblue: '#00BFFFFF',
  skyblue: '#87CEEBFF',
  lightblue: '#ADD8E6FF',
  navy: '#000080FF',
  darkblue: '#00008BFF',
  mediumblue: '#0000CDFF',
  midnightblue: '#191970FF',
  slateblue: '#6A5ACDFF',
  darkslateblue: '#483D8BFF',
  indigo: '#4B0082FF',
  violet: '#EE82EEFF',
  plum: '#DDA0DDFF',
  orchid: '#DA70D6FF',
  lavender: '#E6E6FAFF',
  deeppink: '#FF1493FF',
  hotpink: '#FF69B4FF',
  maroon: '#800000FF',
  darkgreen: '#006400FF',
  forestgreen: '#228B22FF',
  seagreen: '#2E8B57FF',
  mediumseagreen: '#3CB371FF',
  palegreen: '#98FB98FF',
  lightgreen: '#90EE90FF',
  springgreen: '#00FF7FFF',
  chartreuse: '#7FFF00FF',
  yellowgreen: '#9ACD32FF',
  olive: '#808000FF',
  teal: '#008080FF',
  darkcyan: '#008B8BFF',
  turquoise: '#40E0D0FF',
  lightyellow: '#FFFFE0FF',
  goldenrod: '#DAA520FF',
  khaki: '#F0E68CFF',
};

function parseNum(value: string | undefined): number | undefined {
  if (!value) return undefined;
  const n = Number(value.trim());
  return Number.isFinite(n) ? n : undefined;
}

function parseThicknessQuad(value: string | undefined): [number, number, number, number] | null {
  if (!value) return null;
  const parts = value
    .trim()
    .split(/[\s,]+/)
    .map(Number);
  if (parts.some((n) => !Number.isFinite(n))) return null;
  if (parts.length === 1) return [parts[0], parts[0], parts[0], parts[0]];
  if (parts.length === 2) return [parts[0], parts[1], parts[0], parts[1]];
  if (parts.length === 4) return [parts[0], parts[1], parts[2], parts[3]];
  return null;
}

export function resolveStaticColor(
  raw: string | null | undefined,
  staticColors?: Record<string, string>
): string | null {
  if (!raw) return null;
  const trimmed = raw.trim();
  if (!trimmed) return null;

  const staticMatch = trimmed.match(/^\{x:Static\s+(?:[A-Za-z0-9_]+:)?([A-Za-z0-9_.]+)\s*\}$/i);
  if (staticMatch) {
    const memberRef = staticMatch[1];
    if (staticColors) {
      if (staticColors[memberRef]) return staticColors[memberRef];
      const dotIdx = memberRef.lastIndexOf('.');
      if (dotIdx >= 0) {
        const shortMember = memberRef.slice(dotIdx + 1);
        if (staticColors[shortMember]) return staticColors[shortMember];
      }
    }
    return null;
  }

  return trimmed;
}

export function parseColorToRgba(
  raw: string | null | undefined,
  staticColors?: Record<string, string>
): { r: number; g: number; b: number; a: number } | null {
  const resolved = resolveStaticColor(raw, staticColors);
  if (!resolved) return null;

  const lower = resolved.toLowerCase();
  const normalized = NAMED_COLORS[lower] ?? resolved;
  const clean = normalized.trim().replace(/^#/, '');

  if (/^[0-9a-fA-F]{3}$/.test(clean)) {
    return {
      r: parseInt(clean[0] + clean[0], 16),
      g: parseInt(clean[1] + clean[1], 16),
      b: parseInt(clean[2] + clean[2], 16),
      a: 255,
    };
  }
  if (/^[0-9a-fA-F]{4}$/.test(clean)) {
    return {
      r: parseInt(clean[0] + clean[0], 16),
      g: parseInt(clean[1] + clean[1], 16),
      b: parseInt(clean[2] + clean[2], 16),
      a: parseInt(clean[3] + clean[3], 16),
    };
  }
  if (/^[0-9a-fA-F]{6}$/.test(clean)) {
    return {
      r: parseInt(clean.slice(0, 2), 16),
      g: parseInt(clean.slice(2, 4), 16),
      b: parseInt(clean.slice(4, 6), 16),
      a: 255,
    };
  }
  if (/^[0-9a-fA-F]{8}$/.test(clean)) {
    return {
      r: parseInt(clean.slice(0, 2), 16),
      g: parseInt(clean.slice(2, 4), 16),
      b: parseInt(clean.slice(4, 6), 16),
      a: parseInt(clean.slice(6, 8), 16),
    };
  }
  return null;
}

export function isNeutralWhite(
  color: string | null | undefined,
  staticColors?: Record<string, string>
): boolean {
  if (!color) return true;
  const rgba = parseColorToRgba(color, staticColors);
  if (!rgba) return false;
  return rgba.r === 255 && rgba.g === 255 && rgba.b === 255 && rgba.a === 255;
}

function toHexByte(v: number): string {
  return Math.max(0, Math.min(255, Math.round(v)))
    .toString(16)
    .toUpperCase()
    .padStart(2, '0');
}

export function multiplyColors(
  a: string | null | undefined,
  b: string | null | undefined,
  staticColors?: Record<string, string>
): string | null {
  const ra = resolveStaticColor(a, staticColors);
  const rb = resolveStaticColor(b, staticColors);
  if (!ra && !rb) return null;
  if (!ra || isNeutralWhite(ra, staticColors)) return rb ?? null;
  if (!rb || isNeutralWhite(rb, staticColors)) return ra;

  const ca = parseColorToRgba(ra, staticColors);
  const cb = parseColorToRgba(rb, staticColors);
  if (!ca) return rb;
  if (!cb) return ra;

  return `#${toHexByte((ca.r * cb.r) / 255)}${toHexByte((ca.g * cb.g) / 255)}${toHexByte((ca.b * cb.b) / 255)}${toHexByte((ca.a * cb.a) / 255)}`;
}

export function ss14ColorToCss(
  color: string | null | undefined,
  staticColors?: Record<string, string>
): string | undefined {
  const resolved = resolveStaticColor(color, staticColors);
  if (!resolved) return undefined;

  if (/^#([0-9a-fA-F]{3}|[0-9a-fA-F]{4}|[0-9a-fA-F]{6}|[0-9a-fA-F]{8})$/.test(resolved)) {
    return resolved;
  }

  if (/^[a-zA-Z]+$/.test(resolved)) {
    return resolved;
  }

  return undefined;
}

export function buildIndexedStylesheet(
  theme: StylesheetTheme | null,
  staticColors?: Record<string, string>,
  staticFonts?: Record<string, FontSpec>
): IndexedStylesheet | null {
  const colors = staticColors ?? {};
  const fonts = staticFonts ?? {};

  if (!theme || theme.rules.length === 0) {
    if (Object.keys(colors).length === 0 && Object.keys(fonts).length === 0) return null;
    return {
      theme: { name: 'StaticOnly', sourceFile: null, rules: [] },
      byElement: new Map(),
      classOnlyRules: [],
      staticColors: colors,
      staticFonts: fonts,
    };
  }

  const byElement = new Map<string, Array<{ rule: StyleRule; order: number }>>();
  const classOnlyRules: Array<{ rule: StyleRule; order: number }> = [];

  for (let i = 0; i < theme.rules.length; i++) {
    const rule = theme.rules[i];
    if (rule.elementType) {
      let bucket = byElement.get(rule.elementType);
      if (!bucket) {
        bucket = [];
        byElement.set(rule.elementType, bucket);
      }
      bucket.push({ rule, order: i });
    } else {
      classOnlyRules.push({ rule, order: i });
    }
  }

  return {
    theme,
    byElement,
    classOnlyRules,
    staticColors: colors,
    staticFonts: fonts,
  };
}

function getTypeHierarchyByName(localName: string, catalog: ResolvedCatalog | null): string[] {
  const result = [localName];
  if (!catalog || !catalog.raw.isReady) return result;

  const found = findControlInCatalog(catalog, localName, null).control;
  if (!found) return result;

  for (let i = found.inheritanceChain.length - 1; i >= 0; i--) {
    const ancestor = found.inheritanceChain[i];
    if (!result.includes(ancestor)) {
      result.push(ancestor);
    }
  }
  return result;
}

function getStyleClasses(node: XamlElementNode | null, types: string[]): Set<string> {
  const classes = new Set<string>();

  // Неявные StyleClasses, которые конструкторы контролов RobustToolbox добавляют автоматически
  if (
    types.includes('Button') ||
    types.includes('ContainerButton') ||
    types.includes('OptionButton')
  ) {
    classes.add('button');
  }
  if (types.includes('OptionButton')) {
    classes.add('optionButton');
  }
  if (types.includes('CheckBox')) {
    classes.add('checkBox');
    if (node?.attrMap['Pressed']?.trim().toLowerCase() === 'true') {
      classes.add('checkBoxChecked');
    }
  }
  if (types.includes('LineEdit') && node?.attrMap['Editable']?.trim().toLowerCase() === 'false') {
    classes.add('notEditable');
  }

  if (!node) return classes;
  const raw = node.attrMap['StyleClasses'];
  if (!raw) return classes;
  for (const cls of raw.trim().split(/\s+/)) {
    if (cls) classes.add(cls);
  }
  return classes;
}

function extractInlineStyleBox(
  node: XamlElementNode,
  staticColors?: Record<string, string>
): StyleBoxDef | null {
  for (const child of node.children) {
    if (!child.isPropertyElement) continue;
    const dot = child.localName.indexOf('.');
    const propName = dot >= 0 ? child.localName.slice(dot + 1) : child.localName;
    if (
      propName !== 'PanelOverride' &&
      propName !== 'StyleBoxOverride' &&
      propName !== 'BackgroundPanel'
    ) {
      continue;
    }

    const boxNode = child.children.find(
      (c) =>
        c.localName === 'StyleBoxFlat' ||
        c.localName === 'StyleBoxTexture' ||
        c.localName === 'StyleBoxEmpty'
    );
    if (!boxNode) continue;

    if (boxNode.localName === 'StyleBoxEmpty') {
      return { kind: 'empty' };
    }

    const a = boxNode.attrMap;
    if (boxNode.localName === 'StyleBoxFlat') {
      const borderThick = parseThicknessQuad(a['BorderThickness']);
      return {
        kind: 'flat',
        backgroundColor: resolveStaticColor(a['BackgroundColor'], staticColors),
        borderColor: resolveStaticColor(a['BorderColor'], staticColors),
        borderLeft: borderThick?.[0] ?? null,
        borderTop: borderThick?.[1] ?? null,
        borderRight: borderThick?.[2] ?? null,
        borderBottom: borderThick?.[3] ?? null,
        paddingLeft: parseNum(a['ContentMarginLeftOverride']) ?? null,
        paddingTop: parseNum(a['ContentMarginTopOverride']) ?? null,
        paddingRight: parseNum(a['ContentMarginRightOverride']) ?? null,
        paddingBottom: parseNum(a['ContentMarginBottomOverride']) ?? null,
      };
    }

    if (boxNode.localName === 'StyleBoxTexture') {
      return {
        kind: 'texture',
        texturePath: a['Texture'] ?? a['TexturePath'] ?? null,
        modulate: resolveStaticColor(a['Modulate'], staticColors),
        patchLeft: parseNum(a['PatchMarginLeft']) ?? null,
        patchTop: parseNum(a['PatchMarginTop']) ?? null,
        patchRight: parseNum(a['PatchMarginRight']) ?? null,
        patchBottom: parseNum(a['PatchMarginBottom']) ?? null,
        paddingLeft: parseNum(a['ContentMarginLeftOverride']) ?? null,
        paddingTop: parseNum(a['ContentMarginTopOverride']) ?? null,
        paddingRight: parseNum(a['ContentMarginRightOverride']) ?? null,
        paddingBottom: parseNum(a['ContentMarginBottomOverride']) ?? null,
      };
    }
  }

  return null;
}

function getActivePseudos(node: XamlElementNode): Set<string> {
  // В RobustToolbox псевдоклассы состояния кнопки взаимоисключающие:
  // disabled / pressed не накладываются одновременно с normal.
  if (node.attrMap['Disabled']?.trim().toLowerCase() === 'true') {
    return new Set(['disabled']);
  }
  if (node.attrMap['Pressed']?.trim().toLowerCase() === 'true') {
    return new Set(['pressed']);
  }
  return new Set(['normal']);
}

function getRulePseudos(rule: StyleRule): string[] {
  if (rule.pseudos && rule.pseudos.length > 0) return rule.pseudos;
  if (rule.pseudo) return [rule.pseudo];
  return [];
}

function getRuleParents(rule: StyleRule): StyleSelectorParent[] {
  if (rule.parents && rule.parents.length > 0) return rule.parents;
  if (
    rule.parentElementType ||
    rule.parentClasses.length > 0 ||
    rule.parentIdentifier ||
    (rule.parentPseudos && rule.parentPseudos.length > 0)
  ) {
    return [
      {
        elementType: rule.parentElementType,
        classes: rule.parentClasses,
        identifier: rule.parentIdentifier ?? null,
        pseudos: rule.parentPseudos ?? null,
      },
    ];
  }
  return [];
}

interface AncestorContext {
  types: string[];
  classes: Set<string>;
  identifier: string | null;
  pseudos: Set<string>;
}

function scoreRuleMatch(
  rule: StyleRule,
  types: string[],
  classes: Set<string>,
  identifier: string | null,
  pseudos: Set<string>,
  ancestors: AncestorContext[]
): Specificity | null {
  let idCount = 0;
  let classCount = 0;
  let pseudoCount = 0;
  let typeCount = 0;
  let childTypeScore = 0;
  let parentTypeScore = 0;

  if (rule.identifier) {
    if (!identifier || identifier !== rule.identifier) return null;
    idCount++;
  }

  const reqPseudos = getRulePseudos(rule);
  if (reqPseudos.length > 0) {
    for (const p of reqPseudos) {
      if (!pseudos.has(p.toLowerCase())) return null;
    }
    pseudoCount += reqPseudos.length;
  }

  if (rule.classes.length > 0) {
    for (const reqClass of rule.classes) {
      if (!classes.has(reqClass)) return null;
    }
    classCount += rule.classes.length;
  }

  if (rule.elementType) {
    const idx = types.indexOf(rule.elementType);
    if (idx < 0) return null;
    typeCount++;
    childTypeScore = Math.max(1, 100 - idx);
  }

  const reqParents = getRuleParents(rule);
  for (let i = 0; i < reqParents.length; i++) {
    const reqP = reqParents[i];
    const anc = ancestors[i];
    if (!anc) return null;

    if (reqP.identifier) {
      if (!anc.identifier || anc.identifier !== reqP.identifier) return null;
      idCount++;
    }

    if (reqP.pseudos && reqP.pseudos.length > 0) {
      for (const p of reqP.pseudos) {
        if (!anc.pseudos.has(p.toLowerCase())) return null;
      }
      pseudoCount += reqP.pseudos.length;
    }

    if (reqP.classes.length > 0) {
      for (const pCls of reqP.classes) {
        if (!anc.classes.has(pCls)) return null;
      }
      classCount += reqP.classes.length;
    }

    if (reqP.elementType) {
      const pIdx = anc.types.indexOf(reqP.elementType);
      if (pIdx < 0) return null;
      typeCount++;
      parentTypeScore += Math.max(1, 100 - pIdx);
    }
  }

  return { idCount, classCount, pseudoCount, typeCount, childTypeScore, parentTypeScore };
}

function compareSpecificity(a: Specificity, b: Specificity): number {
  return (
    a.idCount - b.idCount ||
    a.classCount - b.classCount ||
    a.pseudoCount - b.pseudoCount ||
    a.typeCount - b.typeCount ||
    a.childTypeScore - b.childTypeScore ||
    a.parentTypeScore - b.parentTypeScore
  );
}

function emptyMatchedStyle(): MatchedControlStyle {
  return {
    styleBox: null,
    inactiveStyleBox: null,
    foregroundStyleBox: null,
    fontColor: null,
    inactiveFontColor: null,
    modulateSelf: null,
    font: null,
    texturePath: null,
    matchedRuleCount: 0,
  };
}

function mergeMatchedRules(
  matched: Array<{ rule: StyleRule; spec: Specificity; order: number }>
): MatchedControlStyle {
  matched.sort((a, b) => compareSpecificity(a.spec, b.spec) || a.order - b.order);

  const out = emptyMatchedStyle();
  out.matchedRuleCount = matched.length;

  for (const { rule } of matched) {
    if (rule.styleBox) out.styleBox = rule.styleBox;
    if (rule.inactiveStyleBox) out.inactiveStyleBox = rule.inactiveStyleBox;
    if (rule.foregroundStyleBox) out.foregroundStyleBox = rule.foregroundStyleBox;
    if (rule.fontColor) out.fontColor = rule.fontColor;
    if (rule.inactiveFontColor) out.inactiveFontColor = rule.inactiveFontColor;
    if (rule.modulateSelf) out.modulateSelf = rule.modulateSelf;
    if (rule.font) out.font = rule.font;
    if (rule.texturePath) out.texturePath = rule.texturePath;
  }

  return out;
}

export function matchSyntheticElementStyle(
  elementType: string,
  classList: string[],
  indexedTheme: IndexedStylesheet | null,
  catalog: ResolvedCatalog | null,
  pseudoList?: string[]
): MatchedControlStyle {
  if (!indexedTheme || indexedTheme.theme.rules.length === 0) {
    return emptyMatchedStyle();
  }

  const types = getTypeHierarchyByName(elementType, catalog);
  const classes = new Set(classList);
  const pseudos = new Set((pseudoList && pseudoList.length > 0 ? pseudoList : ['normal']).map((p) => p.toLowerCase()));

  const candidates: Array<{ rule: StyleRule; order: number }> = [
    ...indexedTheme.classOnlyRules,
  ];
  for (const tName of types) {
    const bucket = indexedTheme.byElement.get(tName);
    if (bucket) candidates.push(...bucket);
  }

  const matched: Array<{ rule: StyleRule; spec: Specificity; order: number }> = [];
  for (const { rule, order } of candidates) {
    const spec = scoreRuleMatch(rule, types, classes, null, pseudos, []);
    if (spec) matched.push({ rule, spec, order });
  }

  return mergeMatchedRules(matched);
}

export function matchControlStyle(
  node: XamlElementNode,
  parentNode: XamlElementNode | null,
  indexedTheme: IndexedStylesheet | null,
  catalog: ResolvedCatalog | null,
  ancestorNodes?: XamlElementNode[]
): MatchedControlStyle {
  const staticColors = indexedTheme?.staticColors;
  const inlineBox = extractInlineStyleBox(node, staticColors);

  if (!indexedTheme || indexedTheme.theme.rules.length === 0) {
    return {
      ...emptyMatchedStyle(),
      styleBox: inlineBox,
      fontColor: resolveStaticColor(node.attrMap['FontColorOverride'], staticColors),
      modulateSelf: resolveStaticColor(node.attrMap['ModulateSelfOverride'], staticColors),
      matchedRuleCount: inlineBox ? 1 : 0,
    };
  }

  const types = getTypeHierarchyByName(node.localName, catalog);
  const classes = getStyleClasses(node, types);
  const identifier = node.attrMap['StyleIdentifier']?.trim() || null;
  const pseudos = getActivePseudos(node);

  const rawAncestors = ancestorNodes ?? (parentNode ? [parentNode] : []);
  const ancestors: AncestorContext[] = rawAncestors.map((ancNode) => {
    const ancTypes = getTypeHierarchyByName(ancNode.localName, catalog);
    return {
      types: ancTypes,
      classes: getStyleClasses(ancNode, ancTypes),
      identifier: ancNode.attrMap['StyleIdentifier']?.trim() || null,
      pseudos: getActivePseudos(ancNode),
    };
  });

  const candidates: Array<{ rule: StyleRule; order: number }> = [
    ...indexedTheme.classOnlyRules,
  ];
  for (const tName of types) {
    const bucket = indexedTheme.byElement.get(tName);
    if (bucket) candidates.push(...bucket);
  }

  const matched: Array<{ rule: StyleRule; spec: Specificity; order: number }> = [];
  for (const { rule, order } of candidates) {
    const spec = scoreRuleMatch(rule, types, classes, identifier, pseudos, ancestors);
    if (spec) matched.push({ rule, spec, order });
  }

  const result = mergeMatchedRules(matched);

  if (inlineBox) {
    result.styleBox = inlineBox;
    result.matchedRuleCount += 1;
  }
  if (node.attrMap['FontColorOverride']) {
    result.fontColor =
      resolveStaticColor(node.attrMap['FontColorOverride'], staticColors) ?? result.fontColor;
  }
  if (node.attrMap['ModulateSelfOverride']) {
    result.modulateSelf =
      resolveStaticColor(node.attrMap['ModulateSelfOverride'], staticColors) ?? result.modulateSelf;
  }

  return result;
}

export function styleBoxToCss(
  box: StyleBoxDef | null,
  tintedTextureUrl: string | null,
  staticColors?: Record<string, string>,
  effectiveModulateSelf?: string | null,
  options?: { omitPadding?: boolean }
): CSSProperties {
  if (!box) return {};

  const css: CSSProperties = {};
  const omitPadding = Boolean(options?.omitPadding);

  if (box.kind === 'empty') {
    css.backgroundColor = 'transparent';
    css.backgroundImage = 'none';
    css.border = 'none';
    if (!omitPadding) css.padding = '0px';
    return css;
  }

  if (box.kind === 'texture' && box.texturePath === '__transparent__') {
    css.backgroundColor = 'transparent';
    css.backgroundImage = 'none';
    css.border = 'none';
    if (!omitPadding) {
      css.paddingTop = `${Math.max(0, box.paddingTop ?? 0)}px`;
      css.paddingRight = `${Math.max(0, box.paddingRight ?? 0)}px`;
      css.paddingBottom = `${Math.max(0, box.paddingBottom ?? 0)}px`;
      css.paddingLeft = `${Math.max(0, box.paddingLeft ?? 0)}px`;
    }
    return css;
  }

  if (box.kind === 'texture' && box.texturePath === '__white__') {
    const whiteCol = multiplyColors(box.modulate ?? '#FFFFFFFF', effectiveModulateSelf, staticColors);
    css.backgroundColor = ss14ColorToCss(whiteCol, staticColors) ?? '#FFFFFF';
    css.border = 'none';
    if (!omitPadding) {
      const pt = box.paddingTop != null && box.paddingTop >= 0 ? box.paddingTop : 0;
      const pr = box.paddingRight != null && box.paddingRight >= 0 ? box.paddingRight : 0;
      const pb = box.paddingBottom != null && box.paddingBottom >= 0 ? box.paddingBottom : 0;
      const pl = box.paddingLeft != null && box.paddingLeft >= 0 ? box.paddingLeft : 0;
      css.padding = `${pt}px ${pr}px ${pb}px ${pl}px`;
    }
    return css;
  }

  if (box.kind === 'flat') {
    const bgRaw = box.backgroundColor
      ? multiplyColors(box.backgroundColor, effectiveModulateSelf, staticColors)
      : null;
    css.backgroundColor = ss14ColorToCss(bgRaw, staticColors) ?? 'transparent';

    const borderRaw = box.borderColor
      ? multiplyColors(box.borderColor, effectiveModulateSelf, staticColors)
      : null;
    const borderCol = ss14ColorToCss(borderRaw, staticColors);
    const bt = Math.max(0, box.borderTop ?? 0);
    const br = Math.max(0, box.borderRight ?? 0);
    const bb = Math.max(0, box.borderBottom ?? 0);
    const bl = Math.max(0, box.borderLeft ?? 0);
    if (borderCol && (bt > 0 || br > 0 || bb > 0 || bl > 0)) {
      css.borderStyle = 'solid';
      css.borderColor = borderCol;
      css.borderWidth = `${bt}px ${br}px ${bb}px ${bl}px`;
    } else {
      css.border = 'none';
    }

    if (!omitPadding) {
      const pt = box.paddingTop != null && box.paddingTop >= 0 ? box.paddingTop : 0;
      const pr = box.paddingRight != null && box.paddingRight >= 0 ? box.paddingRight : 0;
      const pb = box.paddingBottom != null && box.paddingBottom >= 0 ? box.paddingBottom : 0;
      const pl = box.paddingLeft != null && box.paddingLeft >= 0 ? box.paddingLeft : 0;
      css.padding = `${pt}px ${pr}px ${pb}px ${pl}px`;
    }
  } else if (box.kind === 'texture' && tintedTextureUrl) {
    const pt = Math.max(0, Math.round(box.patchTop ?? 0));
    const pr = Math.max(0, Math.round(box.patchRight ?? 0));
    const pb = Math.max(0, Math.round(box.patchBottom ?? 0));
    const pl = Math.max(0, Math.round(box.patchLeft ?? 0));

    if (pt > 0 || pr > 0 || pb > 0 || pl > 0) {
      // В RobustToolbox ContentMargin*Override < 0 (обычно -1) означает "использовать PatchMargin"
      const contentT = box.paddingTop != null && box.paddingTop >= 0 ? box.paddingTop : pt;
      const contentR = box.paddingRight != null && box.paddingRight >= 0 ? box.paddingRight : pr;
      const contentB = box.paddingBottom != null && box.paddingBottom >= 0 ? box.paddingBottom : pb;
      const contentL = box.paddingLeft != null && box.paddingLeft >= 0 ? box.paddingLeft : pl;

      css.backgroundColor = 'transparent';
      css.borderStyle = 'solid';
      css.borderColor = 'transparent';
      css.borderWidth = `${Math.max(0, Math.round(contentT))}px ${Math.max(0, Math.round(contentR))}px ${Math.max(0, Math.round(contentB))}px ${Math.max(0, Math.round(contentL))}px`;
      css.borderImageSource = `url("${tintedTextureUrl}")`;
      css.borderImageSlice = `${pt} ${pr} ${pb} ${pl} fill`;
      css.borderImageWidth = `${pt}px ${pr}px ${pb}px ${pl}px`;
      css.borderImageRepeat = 'stretch';
      if (!omitPadding) css.padding = '0px';
      css.imageRendering = 'pixelated';
    } else {
      css.backgroundColor = 'transparent';
      css.border = 'none';
      css.backgroundImage = `url("${tintedTextureUrl}")`;
      css.backgroundSize = '100% 100%';
      css.backgroundRepeat = 'no-repeat';
      css.imageRendering = 'pixelated';

      if (!omitPadding) {
        const ct = box.paddingTop != null && box.paddingTop >= 0 ? box.paddingTop : 0;
        const cr = box.paddingRight != null && box.paddingRight >= 0 ? box.paddingRight : 0;
        const cb = box.paddingBottom != null && box.paddingBottom >= 0 ? box.paddingBottom : 0;
        const cl = box.paddingLeft != null && box.paddingLeft >= 0 ? box.paddingLeft : 0;
        css.padding = `${ct}px ${cr}px ${cb}px ${cl}px`;
      }
    }
  }

  return css;
}
