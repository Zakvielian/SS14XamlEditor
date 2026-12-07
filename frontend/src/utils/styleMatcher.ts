import type { CSSProperties } from 'react';
import type { FontSpec, StyleBoxDef, StyleRule, StylesheetTheme } from '../types';
import type { XamlElementNode } from './xamlAst';
import { findControlInCatalog, type ResolvedCatalog } from './xamlCatalog';

export interface MatchedControlStyle {
  styleBox: StyleBoxDef | null;
  fontColor: string | null;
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
  if (types.includes('CheckBox')) {
    classes.add('checkBox');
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
      (c) => c.localName === 'StyleBoxFlat' || c.localName === 'StyleBoxTexture'
    );
    if (!boxNode) continue;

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
  const pseudos = new Set<string>(['normal']);
  if (node.attrMap['Disabled']?.trim().toLowerCase() === 'true') {
    pseudos.add('disabled');
  }
  if (node.attrMap['Pressed']?.trim().toLowerCase() === 'true') {
    pseudos.add('pressed');
  }
  return pseudos;
}

function scoreRuleMatch(
  rule: StyleRule,
  types: string[],
  classes: Set<string>,
  identifier: string | null,
  pseudos: Set<string>,
  parentTypes: string[],
  parentClasses: Set<string>
): number {
  let score = 0;

  if (rule.identifier) {
    if (!identifier || identifier !== rule.identifier) return -1;
    score += 10000;
  }

  if (rule.pseudo) {
    const p = rule.pseudo.toLowerCase();
    if (!pseudos.has(p)) return -1;
    score += p === 'normal' ? 100 : 150;
  }

  if (rule.classes.length > 0) {
    for (const reqClass of rule.classes) {
      if (!classes.has(reqClass)) return -1;
    }
    score += rule.classes.length * 200;
  }

  if (rule.elementType) {
    const idx = types.indexOf(rule.elementType);
    if (idx < 0) return -1;
    // Специфичность типа всегда ниже специфичности классов (как в RobustToolbox StyleSpecificity)
    score += Math.max(5, 50 - idx * 6);
  }

  if (rule.parentElementType || rule.parentClasses.length > 0) {
    if (rule.parentElementType) {
      const pIdx = parentTypes.indexOf(rule.parentElementType);
      if (pIdx < 0) return -1;
      score += 20;
    }
    for (const pCls of rule.parentClasses) {
      if (!parentClasses.has(pCls)) return -1;
    }
    score += rule.parentClasses.length * 100;
  }

  return score;
}

export function matchSyntheticElementStyle(
  elementType: string,
  classList: string[],
  indexedTheme: IndexedStylesheet | null,
  catalog: ResolvedCatalog | null
): MatchedControlStyle {
  if (!indexedTheme || indexedTheme.theme.rules.length === 0) {
    return {
      styleBox: null,
      fontColor: null,
      modulateSelf: null,
      font: null,
      texturePath: null,
      matchedRuleCount: 0,
    };
  }

  const types = getTypeHierarchyByName(elementType, catalog);
  const classes = new Set(classList);
  const pseudos = new Set(['normal']);

  const candidates: Array<{ rule: StyleRule; order: number }> = [
    ...indexedTheme.classOnlyRules,
  ];
  for (const tName of types) {
    const bucket = indexedTheme.byElement.get(tName);
    if (bucket) candidates.push(...bucket);
  }

  const matched: Array<{ rule: StyleRule; score: number; order: number }> = [];
  for (const { rule, order } of candidates) {
    const score = scoreRuleMatch(rule, types, classes, null, pseudos, [], new Set());
    if (score >= 0) {
      matched.push({ rule, score, order });
    }
  }

  matched.sort((a, b) => a.score - b.score || a.order - b.order);

  let styleBox: StyleBoxDef | null = null;
  let fontColor: string | null = null;
  let modulateSelf: string | null = null;
  let font: FontSpec | null = null;
  let texturePath: string | null = null;

  for (const { rule } of matched) {
    if (rule.styleBox) styleBox = rule.styleBox;
    if (rule.fontColor) fontColor = rule.fontColor;
    if (rule.modulateSelf) modulateSelf = rule.modulateSelf;
    if (rule.font) font = rule.font;
    if (rule.texturePath) texturePath = rule.texturePath;
  }

  return {
    styleBox,
    fontColor,
    modulateSelf,
    font,
    texturePath,
    matchedRuleCount: matched.length,
  };
}

export function matchControlStyle(
  node: XamlElementNode,
  parentNode: XamlElementNode | null,
  indexedTheme: IndexedStylesheet | null,
  catalog: ResolvedCatalog | null
): MatchedControlStyle {
  const staticColors = indexedTheme?.staticColors;
  const inlineBox = extractInlineStyleBox(node, staticColors);

  if (!indexedTheme || indexedTheme.theme.rules.length === 0) {
    return {
      styleBox: inlineBox,
      fontColor: resolveStaticColor(node.attrMap['FontColorOverride'], staticColors),
      modulateSelf: resolveStaticColor(node.attrMap['ModulateSelfOverride'], staticColors),
      font: null,
      texturePath: null,
      matchedRuleCount: inlineBox ? 1 : 0,
    };
  }

  const types = getTypeHierarchyByName(node.localName, catalog);
  const classes = getStyleClasses(node, types);
  const identifier = node.attrMap['StyleIdentifier']?.trim() || null;
  const pseudos = getActivePseudos(node);
  const parentTypes = parentNode ? getTypeHierarchyByName(parentNode.localName, catalog) : [];
  const parentClasses = getStyleClasses(parentNode, parentTypes);

  const candidates: Array<{ rule: StyleRule; order: number }> = [
    ...indexedTheme.classOnlyRules,
  ];
  for (const tName of types) {
    const bucket = indexedTheme.byElement.get(tName);
    if (bucket) candidates.push(...bucket);
  }

  const matched: Array<{ rule: StyleRule; score: number; order: number }> = [];
  for (const { rule, order } of candidates) {
    const score = scoreRuleMatch(
      rule,
      types,
      classes,
      identifier,
      pseudos,
      parentTypes,
      parentClasses
    );
    if (score >= 0) {
      matched.push({ rule, score, order });
    }
  }

  matched.sort((a, b) => a.score - b.score || a.order - b.order);

  let styleBox: StyleBoxDef | null = null;
  let fontColor: string | null = null;
  let modulateSelf: string | null = null;
  let font: FontSpec | null = null;
  let texturePath: string | null = null;

  for (const { rule } of matched) {
    if (rule.styleBox) styleBox = rule.styleBox;
    if (rule.fontColor) fontColor = rule.fontColor;
    if (rule.modulateSelf) modulateSelf = rule.modulateSelf;
    if (rule.font) font = rule.font;
    if (rule.texturePath) texturePath = rule.texturePath;
  }

  if (inlineBox) styleBox = inlineBox;
  if (node.attrMap['FontColorOverride']) {
    fontColor = resolveStaticColor(node.attrMap['FontColorOverride'], staticColors) ?? fontColor;
  }
  if (node.attrMap['ModulateSelfOverride']) {
    modulateSelf =
      resolveStaticColor(node.attrMap['ModulateSelfOverride'], staticColors) ?? modulateSelf;
  }

  return {
    styleBox,
    fontColor,
    modulateSelf,
    font,
    texturePath,
    matchedRuleCount: matched.length + (inlineBox ? 1 : 0),
  };
}

export function styleBoxToCss(
  box: StyleBoxDef | null,
  tintedTextureUrl: string | null,
  staticColors?: Record<string, string>
): CSSProperties {
  if (!box) return {};

  const css: CSSProperties = {};

  if (box.kind === 'flat') {
    const bg = ss14ColorToCss(box.backgroundColor, staticColors);
    if (bg) css.backgroundColor = bg;

    const borderCol = ss14ColorToCss(box.borderColor, staticColors);
    const bt = box.borderTop ?? 0;
    const br = box.borderRight ?? 0;
    const bb = box.borderBottom ?? 0;
    const bl = box.borderLeft ?? 0;
    if (borderCol && (bt > 0 || br > 0 || bb > 0 || bl > 0)) {
      css.borderStyle = 'solid';
      css.borderColor = borderCol;
      css.borderWidth = `${bt}px ${br}px ${bb}px ${bl}px`;
    } else {
      css.border = 'none';
    }

    if (
      box.paddingTop != null ||
      box.paddingRight != null ||
      box.paddingBottom != null ||
      box.paddingLeft != null
    ) {
      css.paddingTop = `${Math.max(0, box.paddingTop ?? 0)}px`;
      css.paddingRight = `${Math.max(0, box.paddingRight ?? 0)}px`;
      css.paddingBottom = `${Math.max(0, box.paddingBottom ?? 0)}px`;
      css.paddingLeft = `${Math.max(0, box.paddingLeft ?? 0)}px`;
    }
  } else if (box.kind === 'texture' && tintedTextureUrl) {
    const pt = Math.max(0, Math.round(box.patchTop ?? 0));
    const pr = Math.max(0, Math.round(box.patchRight ?? 0));
    const pb = Math.max(0, Math.round(box.patchBottom ?? 0));
    const pl = Math.max(0, Math.round(box.patchLeft ?? 0));

    if (pt > 0 || pr > 0 || pb > 0 || pl > 0) {
      const contentT = box.paddingTop ?? pt;
      const contentR = box.paddingRight ?? pr;
      const contentB = box.paddingBottom ?? pb;
      const contentL = box.paddingLeft ?? pl;

      css.backgroundColor = 'transparent';
      css.borderStyle = 'solid';
      css.borderColor = 'transparent';
      // border-width задаёт внутренний отступ контента (ContentMarginOverride),
      // а border-image-width — реальный размер 9-slice углов (PatchMargin) без раздувания высоты кнопки.
      css.borderWidth = `${Math.max(0, Math.round(contentT))}px ${Math.max(0, Math.round(contentR))}px ${Math.max(0, Math.round(contentB))}px ${Math.max(0, Math.round(contentL))}px`;
      css.borderImageSource = `url("${tintedTextureUrl}")`;
      css.borderImageSlice = `${pt} ${pr} ${pb} ${pl} fill`;
      css.borderImageWidth = `${pt}px ${pr}px ${pb}px ${pl}px`;
      css.borderImageRepeat = 'stretch';
      css.padding = '0px';
      css.imageRendering = 'pixelated';
    } else {
      css.backgroundColor = 'transparent';
      css.border = 'none';
      css.backgroundImage = `url("${tintedTextureUrl}")`;
      css.backgroundSize = '100% 100%';
      css.backgroundRepeat = 'no-repeat';
      css.imageRendering = 'pixelated';

      if (
        box.paddingTop != null ||
        box.paddingRight != null ||
        box.paddingBottom != null ||
        box.paddingLeft != null
      ) {
        css.paddingTop = `${Math.max(0, box.paddingTop ?? 0)}px`;
        css.paddingRight = `${Math.max(0, box.paddingRight ?? 0)}px`;
        css.paddingBottom = `${Math.max(0, box.paddingBottom ?? 0)}px`;
        css.paddingLeft = `${Math.max(0, box.paddingLeft ?? 0)}px`;
      }
    }
  }

  return css;
}
