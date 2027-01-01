import {
  memo,
  useCallback,
  useEffect,
  useLayoutEffect,
  useMemo,
  useRef,
  useState,
  type CSSProperties,
  type MouseEvent,
  type ReactNode,
  type RefObject,
} from 'react';
import type { TranslationKey } from '../i18n/translations';
import type { CodeBehindHints, ControlHint, FontSpec, StylesCatalog } from '../types';
import { decodeXmlEntities, parseLocKey } from '../utils/loc';
import {
  buildIndexedStylesheet,
  matchControlStyle,
  matchSyntheticElementStyle,
  multiplyColors,
  ss14ColorToCss,
  styleBoxToCss,
  type IndexedStylesheet,
} from '../utils/styleMatcher';
import { useRsiMeta, useTintedTextureUrl } from '../utils/textureTintCache';
import type { XamlElementNode } from '../utils/xamlAst';
import { findControlInCatalog, type ResolvedCatalog } from '../utils/xamlCatalog';

interface XamlCanvasProps {
  docKey: string;
  root: XamlElementNode | null;
  selectedPath: string | null;
  catalog: ResolvedCatalog | null;
  locEntries: Record<string, string>;
  availableLocales: string[];
  previewLocale: string;
  onChangePreviewLocale: (locale: string) => void;
  stylesCatalog: StylesCatalog | null;
  codeBehindHints: CodeBehindHints | null;
  activeThemeName: string;
  onChangeThemeName: (name: string) => void;
  gamePreview: boolean;
  onChangeGamePreview: (next: boolean) => void;
  style?: CSSProperties;
  t: (key: TranslationKey, params?: Record<string, string | number>) => string;
  onSelect: (path: string) => void;
}

interface ParsedThickness {
  left: number;
  top: number;
  right: number;
  bottom: number;
}

type ParentLayoutKind = 'vertical-box' | 'horizontal-box' | 'grid' | 'layout' | 'control' | 'other';
type CanvasNavMode = 'trackpad' | 'mouse';

const NAV_MODE_KEY = 'ss14_xaml_editor_canvas_nav';
const MIN_ZOOM = 0.15;
const MAX_ZOOM = 3.0;

function parseBool(value: string | undefined, fallback = false): boolean {
  if (!value) return fallback;
  const low = value.trim().toLowerCase();
  if (low === 'true') return true;
  if (low === 'false') return false;
  return fallback;
}

function parseNum(value: string | undefined): number | undefined {
  if (!value) return undefined;
  const n = Number(value.trim());
  return Number.isFinite(n) ? n : undefined;
}

function parseVector2(value: string | null | undefined): [number, number] | null {
  if (!value) return null;
  const parts = value
    .trim()
    .split(/[\s,]+/)
    .map(Number);
  if (parts.length === 2 && parts.every((n) => Number.isFinite(n))) {
    return [parts[0], parts[1]];
  }
  return null;
}

function parseThickness(value: string | undefined): ParsedThickness | null {
  if (!value) return null;
  const parts = value
    .trim()
    .split(/[\s,]+/)
    .map(Number);
  if (parts.some((n) => !Number.isFinite(n))) return null;

  if (parts.length === 1) {
    return { left: parts[0], top: parts[0], right: parts[0], bottom: parts[0] };
  }
  if (parts.length === 2) {
    return { left: parts[0], top: parts[1], right: parts[0], bottom: parts[1] };
  }
  if (parts.length === 4) {
    return { left: parts[0], top: parts[1], right: parts[2], bottom: parts[3] };
  }
  return null;
}

interface DisplayTextInfo {
  text: string;
  isUnresolvedLoc: boolean;
}

function resolveDisplayText(
  raw: string | null | undefined,
  fallback: string,
  locEntries: Record<string, string>,
  previewLocale: string
): DisplayTextInfo {
  if (!raw) return { text: fallback, isUnresolvedLoc: false };
  const decoded = decodeXmlEntities(raw);
  const key = parseLocKey(raw);
  if (!key) {
    return { text: decoded, isUnresolvedLoc: false };
  }

  if (previewLocale === 'raw') {
    return { text: key, isUnresolvedLoc: true };
  }

  const translated = locEntries[key];
  if (translated !== undefined) {
    return { text: translated, isUnresolvedLoc: false };
  }

  return { text: key, isUnresolvedLoc: true };
}

function OptionTriangle({
  gamePreview,
  indexedTheme,
  catalog,
  effectiveModulateSelf,
}: {
  gamePreview: boolean;
  indexedTheme: IndexedStylesheet | null;
  catalog: ResolvedCatalog | null;
  effectiveModulateSelf: string | null;
}) {
  const staticColors = indexedTheme?.staticColors;
  const matched = useMemo(
    () =>
      gamePreview
        ? matchSyntheticElementStyle('TextureRect', ['optionTriangle'], indexedTheme, catalog)
        : null,
    [gamePreview, indexedTheme, catalog]
  );
  const texUrl = useTintedTextureUrl(
    gamePreview ? (matched?.texturePath ?? null) : null,
    multiplyColors(matched?.modulateSelf, effectiveModulateSelf, staticColors),
    gamePreview
  );

  if (gamePreview && texUrl) {
    return <img src={texUrl} alt="▾" className="rt-option-triangle-img" />;
  }
  return <span className="rt-option-triangle">▾</span>;
}

function renderRichTextMarkup(
  text: string,
  staticColors?: Record<string, string>
): ReactNode {
  if (!text.includes('[')) return text;

  const tokenRe = /\[(\/?)(color|bold|italic|b|i|font)(?:=([^\]]+)|\s+size=(\d+))?\]/gi;
  const nodes: ReactNode[] = [];
  const styleStack: Array<{ tag: string; style: CSSProperties }> = [];

  let lastIdx = 0;
  let match: RegExpExecArray | null;
  let keyCounter = 0;

  const normalizeTag = (raw: string): string => {
    const t = raw.toLowerCase();
    if (t === 'b') return 'bold';
    if (t === 'i') return 'italic';
    return t;
  };

  while ((match = tokenRe.exec(text)) !== null) {
    if (match.index > lastIdx) {
      const chunk = text.slice(lastIdx, match.index);
      const merged: CSSProperties = Object.assign({}, ...styleStack.map((s) => s.style));
      nodes.push(
        styleStack.length > 0 ? (
          <span key={keyCounter++} style={merged}>
            {chunk}
          </span>
        ) : (
          chunk
        )
      );
    }

    const isClose = match[1] === '/';
    const tag = normalizeTag(match[2]);
    const argVal = match[3];
    const fontSizeArg = match[4];

    if (isClose) {
      for (let idx = styleStack.length - 1; idx >= 0; idx--) {
        if (styleStack[idx].tag === tag) {
          styleStack.splice(idx, 1);
          break;
        }
      }
    } else if (tag === 'color' && argVal) {
      const col = ss14ColorToCss(argVal, staticColors);
      styleStack.push({ tag, style: col ? { color: col } : {} });
    } else if (tag === 'bold') {
      styleStack.push({ tag, style: { fontWeight: 700 } });
    } else if (tag === 'italic') {
      styleStack.push({ tag, style: { fontStyle: 'italic' } });
    } else if (tag === 'font' && fontSizeArg) {
      styleStack.push({ tag, style: { fontSize: `${Number(fontSizeArg)}px` } });
    } else {
      styleStack.push({ tag, style: {} });
    }

    lastIdx = tokenRe.lastIndex;
  }

  if (lastIdx < text.length) {
    const tail = text.slice(lastIdx);
    const merged: CSSProperties = Object.assign({}, ...styleStack.map((s) => s.style));
    nodes.push(
      styleStack.length > 0 ? (
        <span key={keyCounter++} style={merged}>
          {tail}
        </span>
      ) : (
        tail
      )
    );
  }

  return nodes.length > 0 ? nodes : text;
}

function isWindowControl(localName: string, catalog: ResolvedCatalog | null): boolean {
  if (
    localName === 'DefaultWindow' ||
    localName === 'FancyWindow' ||
    localName === 'BaseWindow' ||
    localName === 'SS14Window'
  ) {
    return true;
  }

  if (catalog && catalog.raw.isReady) {
    const ctrl = findControlInCatalog(catalog, localName, null).control;
    if (ctrl) {
      return ctrl.inheritanceChain.some(
        (b) => b === 'BaseWindow' || b === 'DefaultWindow' || b === 'FancyWindow'
      );
    }
  }

  return localName.endsWith('Window');
}

function isFancyWindowControl(localName: string, catalog: ResolvedCatalog | null): boolean {
  if (localName === 'FancyWindow') return true;
  if (catalog && catalog.raw.isReady) {
    const ctrl = findControlInCatalog(catalog, localName, null).control;
    if (ctrl) {
      return ctrl.inheritanceChain.includes('FancyWindow');
    }
  }
  return false;
}

function computeCommonStyle(
  node: XamlElementNode,
  parentKind: ParentLayoutKind,
  isGamePreview: boolean,
  hint: ControlHint | null
): CSSProperties {
  const style: CSSProperties = {};
  const attrs = node.attrMap;

  const margin = parseThickness(attrs['Margin']);
  if (margin) {
    style.margin = `${margin.top}px ${margin.right}px ${margin.bottom}px ${margin.left}px`;
  }

  const minSize = parseVector2(attrs['MinSize'] ?? (isGamePreview ? hint?.minSize : null));
  const setSize = parseVector2(attrs['SetSize'] ?? (isGamePreview ? hint?.setSize : null));
  const maxSize = parseVector2(attrs['MaxSize']);

  const minW = parseNum(attrs['MinWidth'] ?? (isGamePreview ? hint?.minWidth : null)) ?? minSize?.[0];
  const minH = parseNum(attrs['MinHeight'] ?? (isGamePreview ? hint?.minHeight : null)) ?? minSize?.[1];
  const setW = parseNum(attrs['SetWidth'] ?? (isGamePreview ? hint?.setWidth : null)) ?? setSize?.[0];
  const setH = parseNum(attrs['SetHeight'] ?? (isGamePreview ? hint?.setHeight : null)) ?? setSize?.[1];
  const maxW = parseNum(attrs['MaxWidth']) ?? maxSize?.[0];
  const maxH = parseNum(attrs['MaxHeight']) ?? maxSize?.[1];

  if (minW !== undefined) style.minWidth = `${minW}px`;
  if (minH !== undefined) style.minHeight = `${minH}px`;
  if (setW !== undefined) style.width = `${setW}px`;
  if (setH !== undefined) style.height = `${setH}px`;
  if (maxW !== undefined) style.maxWidth = `${maxW}px`;
  if (maxH !== undefined) style.maxHeight = `${maxH}px`;

  const hExpand = parseBool(attrs['HorizontalExpand']);
  const vExpand = parseBool(attrs['VerticalExpand']);
  const stretchRatio = parseNum(attrs['SizeFlagsStretchRatio']) ?? 1;
  const hAlign = attrs['HorizontalAlignment'];
  const vAlign = attrs['VerticalAlignment'];

  if (parentKind === 'horizontal-box') {
    if (hExpand) {
      style.flexGrow = stretchRatio;
      style.flexShrink = 1;
      style.flexBasis = '0%';
      style.minWidth = style.minWidth ?? (node.localName === 'OptionButton' ? '48px' : '0px');
    } else if (
      node.localName === 'Button' ||
      node.localName === 'OptionButton' ||
      node.localName === 'CheckBox' ||
      node.localName === 'TextureButton'
    ) {
      style.flexShrink = 1;
      style.minWidth = style.minWidth ?? '0px';
    }
    if (vAlign === 'Top') style.alignSelf = 'flex-start';
    else if (vAlign === 'Center') style.alignSelf = 'center';
    else if (vAlign === 'Bottom') style.alignSelf = 'flex-end';
    else if (vAlign === 'Stretch' || vExpand) style.alignSelf = 'stretch';
  } else if (parentKind === 'vertical-box') {
    if (vExpand) {
      style.flexGrow = stretchRatio;
      style.flexShrink = 1;
      style.flexBasis = '0%';
      style.minHeight = style.minHeight ?? '0px';
    }
    if (hAlign === 'Left') style.alignSelf = 'flex-start';
    else if (hAlign === 'Center') style.alignSelf = 'center';
    else if (hAlign === 'Right') style.alignSelf = 'flex-end';
    else if (hAlign === 'Stretch' || hExpand) style.alignSelf = 'stretch';
  } else if (parentKind === 'layout') {
    const hasAnchor =
      attrs['LayoutContainer.AnchorLeft'] !== undefined ||
      attrs['LayoutContainer.AnchorTop'] !== undefined ||
      attrs['LayoutContainer.AnchorRight'] !== undefined ||
      attrs['LayoutContainer.AnchorBottom'] !== undefined;

    if (hasAnchor) {
      style.position = 'absolute';
      const aL = parseNum(attrs['LayoutContainer.AnchorLeft']) ?? 0;
      const aT = parseNum(attrs['LayoutContainer.AnchorTop']) ?? 0;
      const aR = parseNum(attrs['LayoutContainer.AnchorRight']);
      const aB = parseNum(attrs['LayoutContainer.AnchorBottom']);
      const mL = parseNum(attrs['LayoutContainer.MarginLeft']) ?? 0;
      const mT = parseNum(attrs['LayoutContainer.MarginTop']) ?? 0;
      const mR = parseNum(attrs['LayoutContainer.MarginRight']) ?? 0;
      const mB = parseNum(attrs['LayoutContainer.MarginBottom']) ?? 0;

      style.left = `calc(${aL * 100}% + ${mL}px)`;
      style.top = `calc(${aT * 100}% + ${mT}px)`;
      if (aR !== undefined) {
        style.right = `calc(${(1 - aR) * 100}% - ${mR}px)`;
      }
      if (aB !== undefined) {
        style.bottom = `calc(${(1 - aB) * 100}% - ${mB}px)`;
      }
    } else {
      // Без анкоров раскладываем слои в одной ячейке CSS Grid, чтобы LayoutContainer обнимал детей по размеру
      style.gridArea = '1 / 1';
      const mL = parseNum(attrs['LayoutContainer.MarginLeft']);
      const mT = parseNum(attrs['LayoutContainer.MarginTop']);
      const hasExplicitPos = mL !== undefined || mT !== undefined;

      if (mL !== undefined) style.marginLeft = `${mL}px`;
      if (mT !== undefined) style.marginTop = `${mT}px`;

      if (hAlign === 'Left') style.justifySelf = 'start';
      else if (hAlign === 'Right') style.justifySelf = 'end';
      else if (hAlign === 'Stretch' || hExpand) style.justifySelf = 'stretch';
      else style.justifySelf = hasExplicitPos ? 'start' : 'center';

      if (vAlign === 'Top') style.alignSelf = 'start';
      else if (vAlign === 'Bottom') style.alignSelf = 'end';
      else if (vAlign === 'Stretch' || vExpand) style.alignSelf = 'stretch';
      else style.alignSelf = hasExplicitPos ? 'start' : 'center';
    }
  } else if (parentKind === 'control') {
    style.gridArea = '1 / 1';
    const hasFixedW = setW !== undefined || maxW !== undefined;
    const hasFixedH = setH !== undefined || maxH !== undefined;

    if (hAlign === 'Left') style.justifySelf = 'start';
    else if (hAlign === 'Right') style.justifySelf = 'end';
    else if (hAlign === 'Center') style.justifySelf = 'center';
    else style.justifySelf = hasFixedW ? 'center' : 'stretch';

    if (vAlign === 'Top') style.alignSelf = 'start';
    else if (vAlign === 'Bottom') style.alignSelf = 'end';
    else if (vAlign === 'Center') style.alignSelf = 'center';
    else style.alignSelf = hasFixedH ? 'center' : 'stretch';
  } else if (parentKind === 'other') {
    if (hExpand && !style.width) style.width = '100%';
    if (vExpand && !style.height) style.height = '100%';
  }

  if (attrs['Visible'] && !parseBool(attrs['Visible'], true)) {
    if (isGamePreview) {
      style.display = 'none';
    } else {
      style.opacity = 0.35;
    }
  }

  if (parseBool(attrs['RectClipContent'])) {
    style.overflow = 'hidden';
  }

  return style;
}

interface CanvasNodeProps {
  node: XamlElementNode;
  parentNode: XamlElementNode | null;
  ancestorNodes: XamlElementNode[];
  parentKind: ParentLayoutKind;
  isRoot?: boolean;
  isSelected: boolean;
  selectedPath: string | null;
  showGuides: boolean;
  gamePreview: boolean;
  mockCount: number;
  activeTabs: Record<string, number>;
  setActiveTabs: (updater: (prev: Record<string, number>) => Record<string, number>) => void;
  spacePressedRef: RefObject<boolean>;
  catalog: ResolvedCatalog | null;
  indexedTheme: IndexedStylesheet | null;
  codeBehindHints: CodeBehindHints | null;
  defaultFont: FontSpec | null;
  locEntries: Record<string, string>;
  previewLocale: string;
  onSelect: (path: string) => void;
}

const CanvasNode = memo(function CanvasNode(props: CanvasNodeProps) {
  const {
    node,
    parentNode,
    ancestorNodes,
    parentKind,
    isRoot = false,
    isSelected,
    selectedPath,
    showGuides,
    gamePreview,
    mockCount,
    activeTabs,
    setActiveTabs,
    spacePressedRef,
    catalog,
    indexedTheme,
    codeBehindHints,
    defaultFont,
    locEntries,
    previewLocale,
    onSelect,
  } = props;

  const attrs = node.attrMap;
  const name = node.localName;
  const staticColors = indexedTheme?.staticColors;
  const controlHint =
    gamePreview && attrs['Name'] ? (codeBehindHints?.controls[attrs['Name']] ?? null) : null;
  const isWinRoot = isRoot && isWindowControl(name, catalog);
  const isFancyWin = isWinRoot && isFancyWindowControl(name, catalog);

  const matchedStyle = useMemo(
    () =>
      gamePreview
        ? matchControlStyle(node, parentNode, indexedTheme, catalog, ancestorNodes)
        : null,
    [gamePreview, node, parentNode, ancestorNodes, indexedTheme, catalog]
  );

  // Стили шапки, заголовка, фона и кнопки закрытия окна из таблицы стилей сборки (только для корневого окна в Игровом виде)
  const windowHeaderMatched = useMemo(() => {
    if (!gamePreview || !isWinRoot) return null;
    const primary = matchSyntheticElementStyle(
      'PanelContainer',
      [isFancyWin ? 'WindowHeader' : 'windowHeader'],
      indexedTheme,
      catalog
    );
    if (primary.matchedRuleCount > 0) return primary;
    return matchSyntheticElementStyle(
      'PanelContainer',
      [isFancyWin ? 'windowHeader' : 'WindowHeader'],
      indexedTheme,
      catalog
    );
  }, [gamePreview, isWinRoot, isFancyWin, indexedTheme, catalog]);

  const windowTitleMatched = useMemo(() => {
    if (!gamePreview || !isWinRoot) return null;
    const primary = matchSyntheticElementStyle(
      'Label',
      [isFancyWin ? 'WindowTitle' : 'windowTitle'],
      indexedTheme,
      catalog
    );
    if (primary.matchedRuleCount > 0) return primary;
    return matchSyntheticElementStyle(
      'Label',
      [isFancyWin ? 'windowTitle' : 'WindowTitle'],
      indexedTheme,
      catalog
    );
  }, [gamePreview, isWinRoot, isFancyWin, indexedTheme, catalog]);

  const windowPanelMatched = useMemo(() => {
    if (!gamePreview || !isWinRoot) return null;
    const primary = matchSyntheticElementStyle(
      'PanelContainer',
      [isFancyWin ? 'WindowPanel' : 'windowPanel'],
      indexedTheme,
      catalog
    );
    if (primary.matchedRuleCount > 0) return primary;
    return matchSyntheticElementStyle(
      'PanelContainer',
      [isFancyWin ? 'windowPanel' : 'WindowPanel'],
      indexedTheme,
      catalog
    );
  }, [gamePreview, isWinRoot, isFancyWin, indexedTheme, catalog]);

  const windowCloseMatched = useMemo(() => {
    if (!gamePreview || !isWinRoot) return null;
    const primary = matchSyntheticElementStyle(
      'TextureButton',
      [isFancyWin ? 'WindowCloseButton' : 'windowCloseButton'],
      indexedTheme,
      catalog
    );
    if (primary.matchedRuleCount > 0) return primary;
    return matchSyntheticElementStyle(
      'TextureButton',
      [isFancyWin ? 'windowCloseButton' : 'WindowCloseButton'],
      indexedTheme,
      catalog
    );
  }, [gamePreview, isWinRoot, isFancyWin, indexedTheme, catalog]);

  const isCheckBox = name === 'CheckBox';
  const checkBoxPressed = isCheckBox && parseBool(attrs['Pressed']);
  const checkBoxIconMatched = useMemo(
    () =>
      gamePreview && isCheckBox
        ? matchSyntheticElementStyle(
            'TextureRect',
            checkBoxPressed ? ['checkBox', 'checkBoxChecked'] : ['checkBox'],
            indexedTheme,
            catalog
          )
        : null,
    [gamePreview, isCheckBox, checkBoxPressed, indexedTheme, catalog]
  );

  // В RobustToolbox ActualModulateSelf = ModulateSelfOverride ?? hint ?? rule.modulateSelf,
  // и он УМНОЖАЕТСЯ на StyleBoxTexture.Modulate / цвета StyleBoxFlat.
  const effectiveModulateSelf = attrs['ModulateSelfOverride']
    ? matchedStyle?.modulateSelf ?? null
    : (gamePreview ? controlHint?.modulateSelf : null) ?? matchedStyle?.modulateSelf ?? null;

  const styleBoxTexModulate = multiplyColors(
    matchedStyle?.styleBox?.kind === 'texture' ? matchedStyle.styleBox.modulate : null,
    effectiveModulateSelf,
    staticColors
  );
  const styleBoxTexUrl = useTintedTextureUrl(
    gamePreview && matchedStyle?.styleBox?.kind === 'texture'
      ? matchedStyle.styleBox.texturePath
      : null,
    styleBoxTexModulate,
    gamePreview
  );

  const tabInactiveTexModulate = multiplyColors(
    matchedStyle?.inactiveStyleBox?.kind === 'texture'
      ? matchedStyle.inactiveStyleBox.modulate
      : null,
    effectiveModulateSelf,
    staticColors
  );
  const tabInactiveTexUrl = useTintedTextureUrl(
    gamePreview && name === 'TabContainer' && matchedStyle?.inactiveStyleBox?.kind === 'texture'
      ? matchedStyle.inactiveStyleBox.texturePath
      : null,
    tabInactiveTexModulate,
    gamePreview && name === 'TabContainer'
  );

  const progressFgModulate = multiplyColors(
    matchedStyle?.foregroundStyleBox?.kind === 'texture'
      ? matchedStyle.foregroundStyleBox.modulate
      : null,
    effectiveModulateSelf,
    staticColors
  );
  const progressFgTexUrl = useTintedTextureUrl(
    gamePreview &&
      (name === 'ProgressBar' || name === 'Slider') &&
      matchedStyle?.foregroundStyleBox?.kind === 'texture'
      ? matchedStyle.foregroundStyleBox.texturePath
      : null,
    progressFgModulate,
    gamePreview && (name === 'ProgressBar' || name === 'Slider')
  );

  const windowHeaderTexUrl = useTintedTextureUrl(
    gamePreview && windowHeaderMatched?.styleBox?.kind === 'texture'
      ? windowHeaderMatched.styleBox.texturePath
      : null,
    multiplyColors(
      windowHeaderMatched?.styleBox?.modulate,
      windowHeaderMatched?.modulateSelf,
      staticColors
    ),
    gamePreview
  );

  const windowPanelTexUrl = useTintedTextureUrl(
    gamePreview && windowPanelMatched?.styleBox?.kind === 'texture'
      ? windowPanelMatched.styleBox.texturePath
      : null,
    multiplyColors(
      windowPanelMatched?.styleBox?.modulate,
      windowPanelMatched?.modulateSelf,
      staticColors
    ),
    gamePreview
  );

  const windowCloseTexUrl = useTintedTextureUrl(
    gamePreview ? (windowCloseMatched?.texturePath ?? null) : null,
    windowCloseMatched?.modulateSelf ?? '#4B596A',
    gamePreview
  );

  const checkBoxTexUrl = useTintedTextureUrl(
    gamePreview && isCheckBox ? (checkBoxIconMatched?.texturePath ?? null) : null,
    multiplyColors(checkBoxIconMatched?.modulateSelf, effectiveModulateSelf, staticColors),
    gamePreview && isCheckBox
  );

  const isTexBtnNode = name === 'TextureButton';
  const btnDisabled = parseBool(attrs['Disabled']);
  const btnPressed = parseBool(attrs['Pressed']);
  const rawTexPath =
    (isTexBtnNode
      ? (btnDisabled ? attrs['TextureDisabled'] : null) ??
        (btnPressed ? attrs['TexturePressed'] : null) ??
        attrs['TextureNormal'] ??
        attrs['TexturePath']
      : attrs['TexturePath'] ?? attrs['TextureNormal']) ??
    matchedStyle?.texturePath ??
    null;

  const isRsiPath = Boolean(rawTexPath && rawTexPath.toLowerCase().includes('.rsi'));
  const combinedTexModulate = multiplyColors(attrs['Modulate'], effectiveModulateSelf, staticColors);
  const directTexUrl = useTintedTextureUrl(
    gamePreview && !isRsiPath ? rawTexPath : null,
    combinedTexModulate,
    gamePreview
  );
  const rsiMeta = useRsiMeta(
    gamePreview && isRsiPath ? rawTexPath : null,
    attrs['State'] ?? null,
    gamePreview
  );
  const rsiTintedUrl = useTintedTextureUrl(
    gamePreview && isRsiPath ? (rsiMeta?.imageUrl ?? null) : null,
    combinedTexModulate,
    gamePreview && isRsiPath
  );

  const [texLoadFailed, setTexLoadFailed] = useState(false);
  const [texNaturalSize, setTexNaturalSize] = useState<{ w: number; h: number } | null>(null);

  useEffect(() => {
    setTexLoadFailed(false);
    setTexNaturalSize(null);
  }, [rawTexPath, directTexUrl]);

  const childAncestors = useMemo(() => [node, ...ancestorNodes], [node, ancestorNodes]);

  if (node.isPropertyElement) return null;

  const visualChildren = node.children.filter((c) => !c.isPropertyElement);
  const effectiveSelected = !gamePreview && isSelected;

  const layoutStyle = computeCommonStyle(node, parentKind, gamePreview, controlHint);
  const themeBoxCss =
    gamePreview && name !== 'TabContainer'
      ? styleBoxToCss(
          matchedStyle?.styleBox ?? null,
          styleBoxTexUrl,
          staticColors,
          effectiveModulateSelf
        )
      : {};

  const fontCss: CSSProperties = {};
  const explicitFont = gamePreview ? (controlHint?.font ?? matchedStyle?.font ?? null) : null;
  const effectiveFont = explicitFont ?? (gamePreview && isRoot ? defaultFont : null);
  if (effectiveFont) {
    fontCss.fontFamily = `"${effectiveFont.familyName}", -apple-system, BlinkMacSystemFont, 'Segoe UI', sans-serif`;
    fontCss.fontSize = `${effectiveFont.size}px`;
    // Загруженный .ttf уже имеет нужную жирность/курсив — отключаем синтетический faux-bold/italic
    fontCss.fontWeight = 400;
    fontCss.fontStyle = 'normal';
  }
  const rawFontColor = attrs['FontColorOverride']
    ? matchedStyle?.fontColor ?? attrs['FontColorOverride']
    : (gamePreview ? controlHint?.fontColor : null) ?? matchedStyle?.fontColor ?? null;
  // В RobustToolbox ModulateSelfOverride/modulate-self влияет на отрисовку самого контрола:
  // у Label/RichTextLabel модулирует текст, а у Button/PanelContainer/CheckBox — только фон/рамку, не дочерний текст.
  const shouldModulateFont = name === 'Label' || name === 'RichTextLabel';
  const effectiveFontColor = ss14ColorToCss(
    shouldModulateFont
      ? multiplyColors(rawFontColor, effectiveModulateSelf, staticColors)
      : rawFontColor,
    staticColors
  );
  if (effectiveFontColor) {
    fontCss.color = effectiveFontColor;
  }

  const baseStyle: CSSProperties = {
    ...themeBoxCss,
    ...fontCss,
    ...layoutStyle,
  };

  const handleClick = (e: MouseEvent) => {
    if (spacePressedRef.current) return;
    e.stopPropagation();
    onSelect(node.path);
  };

  const wrapperClass = [
    'rt-node',
    effectiveSelected ? 'rt-selected' : '',
    showGuides && !gamePreview ? 'rt-guides' : '',
    gamePreview && matchedStyle?.styleBox ? 'rt-themed' : '',
  ]
    .filter(Boolean)
    .join(' ');

  const badgeLabel = `${node.localName}${attrs['Name'] ? `#${attrs['Name']}` : ''}`;

  const renderChild = (child: XamlElementNode, childKind: ParentLayoutKind) => (
    <CanvasNode
      key={child.path}
      node={child}
      parentNode={node}
      ancestorNodes={childAncestors}
      parentKind={childKind}
      isSelected={selectedPath === child.path}
      selectedPath={selectedPath}
      showGuides={showGuides}
      gamePreview={gamePreview}
      mockCount={mockCount}
      activeTabs={activeTabs}
      setActiveTabs={setActiveTabs}
      spacePressedRef={spacePressedRef}
      catalog={catalog}
      indexedTheme={indexedTheme}
      codeBehindHints={codeBehindHints}
      defaultFont={defaultFont}
      locEntries={locEntries}
      previewLocale={previewLocale}
      onSelect={onSelect}
    />
  );

  if (isWinRoot) {
    const effectiveTitleAttr =
      attrs['Title'] ?? (gamePreview ? (codeBehindHints?.titleText ?? null) : null);
    const titleInfo = resolveDisplayText(effectiveTitleAttr, name, locEntries, previewLocale);
    const winPanelBox = windowPanelMatched?.styleBox ?? null;
    const isFlatWinPanel = winPanelBox?.kind === 'flat';
    const windowPanelCss = gamePreview
      ? styleBoxToCss(
          winPanelBox,
          windowPanelTexUrl,
          staticColors,
          windowPanelMatched?.modulateSelf,
          { omitPadding: isFlatWinPanel }
        )
      : {};
    const windowBodyStyle: CSSProperties = {};
    if (gamePreview && isFlatWinPanel && winPanelBox) {
      const pt = winPanelBox.paddingTop != null && winPanelBox.paddingTop >= 0 ? winPanelBox.paddingTop : 0;
      const pr = winPanelBox.paddingRight != null && winPanelBox.paddingRight >= 0 ? winPanelBox.paddingRight : 0;
      const pb = winPanelBox.paddingBottom != null && winPanelBox.paddingBottom >= 0 ? winPanelBox.paddingBottom : 0;
      const pl = winPanelBox.paddingLeft != null && winPanelBox.paddingLeft >= 0 ? winPanelBox.paddingLeft : 0;
      if (pt > 0 || pr > 0 || pb > 0 || pl > 0) {
        windowBodyStyle.padding = `${pt}px ${pr}px ${pb}px ${pl}px`;
      }
    }
    const windowHeaderCss = gamePreview
      ? styleBoxToCss(
          windowHeaderMatched?.styleBox ?? null,
          windowHeaderTexUrl,
          staticColors,
          windowHeaderMatched?.modulateSelf
        )
      : {};

    const titleStyle: CSSProperties = {};
    if (gamePreview) {
      const tFont = codeBehindHints?.titleFont ?? windowTitleMatched?.font ?? null;
      if (tFont) {
        titleStyle.fontFamily = `"${tFont.familyName}", -apple-system, BlinkMacSystemFont, 'Segoe UI', sans-serif`;
        titleStyle.fontSize = `${tFont.size}px`;
        titleStyle.fontWeight = 400;
        titleStyle.fontStyle = 'normal';
      }
      const tColor = ss14ColorToCss(windowTitleMatched?.fontColor, staticColors);
      if (tColor) titleStyle.color = tColor;
    }

    const winStyle: CSSProperties = {
      ...windowPanelCss,
      ...baseStyle,
      minWidth: baseStyle.minWidth ?? '360px',
      minHeight: baseStyle.minHeight ?? '220px',
    };

    return (
      <div
        data-badge={badgeLabel}
        className={`${wrapperClass} rt-window ${
          gamePreview && (matchedStyle?.styleBox || windowPanelMatched?.styleBox) ? 'rt-themed' : ''
        }`}
        style={winStyle}
        onClick={handleClick}
      >
        <div className="rt-window-header" style={windowHeaderCss}>
          <span
            className={`rt-window-title ${titleInfo.isUnresolvedLoc ? 'rt-loc-text' : ''}`}
            style={titleStyle}
            title={titleInfo.text}
          >
            {titleInfo.text}
          </span>
          {gamePreview && windowCloseTexUrl ? (
            <img src={windowCloseTexUrl} alt="×" className="rt-window-close-img" />
          ) : (
            <span className="rt-window-close">×</span>
          )}
        </div>
        <div className="rt-window-body" style={windowBodyStyle}>
          {visualChildren.map((child) => renderChild(child, 'control'))}
        </div>
      </div>
    );
  }

  // 2. TabContainer
  if (name === 'TabContainer') {
    const currentTab = Math.min(
      activeTabs[node.path] ?? parseNum(attrs['CurrentTab']) ?? 0,
      Math.max(0, visualChildren.length - 1)
    );
    const activeChild = visualChildren[currentTab] ?? null;
    const tabsVisible = parseBool(attrs['TabsVisible'], true);
    const activeTabStyle: CSSProperties = gamePreview
      ? {
          ...styleBoxToCss(
            matchedStyle?.styleBox ?? null,
            styleBoxTexUrl,
            staticColors,
            effectiveModulateSelf
          ),
          ...(matchedStyle?.fontColor
            ? {
                color: ss14ColorToCss(matchedStyle.fontColor, staticColors),
              }
            : {}),
        }
      : {};
    const inactiveTabStyle: CSSProperties = gamePreview
      ? {
          ...styleBoxToCss(
            matchedStyle?.inactiveStyleBox ?? null,
            tabInactiveTexUrl,
            staticColors,
            effectiveModulateSelf
          ),
          ...(matchedStyle?.inactiveFontColor
            ? {
                color: ss14ColorToCss(matchedStyle.inactiveFontColor, staticColors),
              }
            : {}),
        }
      : {};

    return (
      <div
        data-badge={badgeLabel}
        className={`${wrapperClass} rt-tab-container`}
        style={baseStyle}
        onClick={handleClick}
      >
        {tabsVisible && (
          <div className="rt-tab-strip">
            {visualChildren.map((child, idx) => {
              const rawTitle =
                child.attrMap['TabContainer.TabTitle'] ||
                child.attrMap['Name'] ||
                `Tab ${idx + 1}`;
              const info = resolveDisplayText(rawTitle, `Tab ${idx + 1}`, locEntries, previewLocale);
              const isActive = idx === currentTab;
              return (
                <button
                  key={child.path}
                  type="button"
                  style={isActive ? activeTabStyle : inactiveTabStyle}
                  className={`rt-tab-btn ${isActive ? 'active' : ''} ${
                    info.isUnresolvedLoc ? 'rt-loc-text' : ''
                  }`}
                  onClick={(e) => {
                    e.stopPropagation();
                    setActiveTabs((prev) => ({ ...prev, [node.path]: idx }));
                    if (!gamePreview) onSelect(child.path);
                  }}
                >
                  {info.text}
                </button>
              );
            })}
          </div>
        )}
        <div className="rt-tab-body">
          {activeChild ? (
            renderChild(activeChild, 'control')
          ) : !gamePreview ? (
            <div className="rt-empty-slot">Empty TabContainer</div>
          ) : null}
        </div>
      </div>
    );
  }

  // 3. BoxContainer / SplitContainer
  if (name === 'BoxContainer' || name === 'SplitContainer') {
    const isHorizontal =
      name === 'SplitContainer' ||
      (attrs['Orientation'] ?? 'Horizontal').toLowerCase() === 'horizontal';
    const sep = parseNum(attrs['SeparationOverride']) ?? 4;
    const boxStyle: CSSProperties = {
      ...baseStyle,
      display: 'flex',
      flexDirection: isHorizontal ? 'row' : 'column',
      gap: `${sep}px`,
    };

    const childKind: ParentLayoutKind = isHorizontal ? 'horizontal-box' : 'vertical-box';
    const showMocks = visualChildren.length === 0 && mockCount > 0 && Boolean(attrs['Name']);

    return (
      <div
        data-badge={badgeLabel}
        className={`${wrapperClass} rt-box ${
          visualChildren.length === 0 && !gamePreview ? 'rt-empty-container' : ''
        }`}
        style={boxStyle}
        onClick={handleClick}
      >
        {visualChildren.length > 0 ? (
          visualChildren.map((child) => renderChild(child, childKind))
        ) : showMocks ? (
          Array.from({ length: mockCount }, (_, idx) => (
            <div key={idx} className="rt-mock-item">
              {attrs['Name']} #{idx + 1}
            </div>
          ))
        ) : !gamePreview ? (
          <div className="rt-empty-slot">
            {attrs['Name'] ? `${name} (${attrs['Name']})` : name}
          </div>
        ) : null}
      </div>
    );
  }

  // 4. GridContainer
  if (name === 'GridContainer') {
    const cols = Math.max(1, parseNum(attrs['Columns']) ?? 1);
    const hSep = parseNum(attrs['HSeparationOverride']) ?? 4;
    const vSep = parseNum(attrs['VSeparationOverride']) ?? 4;
    const gridStyle: CSSProperties = {
      ...baseStyle,
      display: 'grid',
      gridTemplateColumns: `repeat(${cols}, minmax(0, 1fr))`,
      columnGap: `${hSep}px`,
      rowGap: `${vSep}px`,
      alignContent: 'start',
    };

    const showMocks = visualChildren.length === 0 && mockCount > 0;

    return (
      <div
        data-badge={badgeLabel}
        className={`${wrapperClass} rt-grid ${
          visualChildren.length === 0 && !gamePreview ? 'rt-empty-container' : ''
        }`}
        style={gridStyle}
        onClick={handleClick}
      >
        {visualChildren.length > 0 ? (
          visualChildren.map((child) => renderChild(child, 'grid'))
        ) : showMocks ? (
          Array.from({ length: mockCount }, (_, idx) => (
            <div key={idx} className="rt-mock-card">
              {attrs['Name'] || 'GridItem'} #{idx + 1}
            </div>
          ))
        ) : !gamePreview ? (
          <div className="rt-empty-slot" style={{ gridColumn: `1 / span ${cols}` }}>
            GridContainer ({cols} cols){attrs['Name'] ? ` — ${attrs['Name']}` : ''}
          </div>
        ) : null}
      </div>
    );
  }

  // 5. ScrollContainer
  if (name === 'ScrollContainer') {
    const hScroll = parseBool(attrs['HScrollEnabled'], true);
    const vScroll = parseBool(attrs['VScrollEnabled'], true);
    const scrollStyle: CSSProperties = {
      ...baseStyle,
      overflowX: hScroll ? 'auto' : 'hidden',
      overflowY: vScroll ? 'auto' : 'hidden',
    };

    return (
      <div
        data-badge={badgeLabel}
        className={`${wrapperClass} rt-scroll`}
        style={scrollStyle}
        onClick={handleClick}
      >
        {visualChildren.length > 0 ? (
          visualChildren.map((child) => renderChild(child, 'vertical-box'))
        ) : !gamePreview ? (
          <div className="rt-empty-slot">ScrollContainer</div>
        ) : null}
      </div>
    );
  }

  // 6. PanelContainer / CenterContainer / LayoutContainer / StripeBack
  if (
    name === 'PanelContainer' ||
    name === 'CenterContainer' ||
    name === 'LayoutContainer' ||
    name === 'StripeBack'
  ) {
    const containerStyle: CSSProperties = { ...baseStyle };
    if (name === 'CenterContainer') {
      containerStyle.display = 'flex';
      containerStyle.alignItems = 'center';
      containerStyle.justifyContent = 'center';
    } else if (name === 'LayoutContainer') {
      containerStyle.position = 'relative';
      containerStyle.display = 'grid';
    }

    const childKind: ParentLayoutKind = name === 'LayoutContainer' ? 'layout' : 'vertical-box';
    const isPanel = name === 'PanelContainer' || name === 'StripeBack';
    const panelClass = isPanel
      ? gamePreview && !matchedStyle?.styleBox
        ? 'rt-panel-transparent'
        : 'rt-panel'
      : 'rt-box';

    return (
      <div
        data-badge={badgeLabel}
        className={`${wrapperClass} ${panelClass}`}
        style={containerStyle}
        onClick={handleClick}
      >
        {visualChildren.length > 0 ? (
          visualChildren.map((child) => renderChild(child, childKind))
        ) : !gamePreview ? (
          <div className="rt-empty-slot">
            {attrs['Name'] ? `${name} (${attrs['Name']})` : name}
          </div>
        ) : null}
      </div>
    );
  }

  // 7. CheckBox
  if (name === 'CheckBox') {
    const info = resolveDisplayText(
      attrs['Text'] || controlHint?.text,
      '',
      locEntries,
      previewLocale
    );
    const checked = parseBool(attrs['Pressed']);
    const disabled = parseBool(attrs['Disabled']);
    return (
      <div
        data-badge={badgeLabel}
        className={`${wrapperClass} rt-checkbox ${disabled ? 'rt-disabled' : ''}`}
        style={baseStyle}
        onClick={handleClick}
      >
        {gamePreview && checkBoxTexUrl ? (
          <img src={checkBoxTexUrl} alt={checked ? '✓' : ''} className="rt-checkbox-img" />
        ) : (
          <span className={`rt-checkbox-box ${checked ? 'checked' : ''}`}>
            {checked ? '✓' : ''}
          </span>
        )}
        <span
          className={`rt-checkbox-text ${info.isUnresolvedLoc ? 'rt-loc-text' : ''}`}
          title={info.text || undefined}
        >
          {info.text || (gamePreview ? '' : 'CheckBox')}
        </span>
      </div>
    );
  }

  // DoNotMeasure always measures as (0, 0) in RobustToolbox (used for hidden measurement templates)
  if (name === 'DoNotMeasure') {
    if (gamePreview) return null;
    return (
      <div
        data-badge={badgeLabel}
        className={`${wrapperClass} rt-do-not-measure`}
        onClick={handleClick}
      />
    );
  }

  if (name === 'OptionButton') {
    const info = resolveDisplayText(
      attrs['Text'] || controlHint?.text,
      gamePreview ? '' : name,
      locEntries,
      previewLocale
    );
    const disabled = parseBool(attrs['Disabled']);
    const pressed = parseBool(attrs['Pressed']);
    return (
      <div
        data-badge={badgeLabel}
        className={`${wrapperClass} rt-button rt-option-button ${disabled ? 'rt-disabled' : ''} ${
          pressed ? 'rt-pressed' : ''
        }`}
        style={baseStyle}
        onClick={handleClick}
      >
        <span
          className={`rt-button-text ${info.isUnresolvedLoc ? 'rt-loc-text' : ''}`}
          title={info.text || undefined}
        >
          {info.text}
        </span>
        <OptionTriangle
          gamePreview={gamePreview}
          indexedTheme={indexedTheme}
          catalog={catalog}
          effectiveModulateSelf={effectiveModulateSelf}
        />
      </div>
    );
  }

  if (name === 'Button' || name === 'TextureButton' || name.endsWith('Button')) {
    const info = resolveDisplayText(
      attrs['Text'] || controlHint?.text,
      visualChildren.length > 0 || gamePreview || name === 'TextureButton' ? '' : name,
      locEntries,
      previewLocale
    );
    const disabled = parseBool(attrs['Disabled']);
    const pressed = parseBool(attrs['Pressed']);
    const isTexBtn = name === 'TextureButton' && directTexUrl && !texLoadFailed;
    const textAlign = attrs['TextAlign']?.toLowerCase();
    const buttonStyle: CSSProperties = { ...baseStyle };
    if (textAlign === 'left') {
      buttonStyle.justifyContent = 'flex-start';
      buttonStyle.textAlign = 'left';
    } else if (textAlign === 'right') {
      buttonStyle.justifyContent = 'flex-end';
      buttonStyle.textAlign = 'right';
    } else if (textAlign === 'center') {
      buttonStyle.justifyContent = 'center';
      buttonStyle.textAlign = 'center';
    }

    return (
      <div
        data-badge={badgeLabel}
        className={`${wrapperClass} rt-button ${disabled ? 'rt-disabled' : ''} ${
          pressed ? 'rt-pressed' : ''
        } ${isTexBtn ? 'rt-texture-button' : ''}`}
        style={buttonStyle}
        onClick={handleClick}
      >
        {isTexBtn ? (
          <img
            src={directTexUrl}
            alt={rawTexPath ?? name}
            className="rt-tex-img"
            onError={() => setTexLoadFailed(true)}
          />
        ) : visualChildren.length > 0 ? (
          visualChildren.map((child) => renderChild(child, 'horizontal-box'))
        ) : (
          <span
            className={`rt-button-text ${info.isUnresolvedLoc ? 'rt-loc-text' : ''}`}
            title={info.text || undefined}
          >
            {info.text}
          </span>
        )}
      </div>
    );
  }

  // 9. Label / RichTextLabel
  if (name === 'Label' || name === 'RichTextLabel') {
    const info = resolveDisplayText(
      attrs['Text'] || node.textContent || controlHint?.text,
      gamePreview ? '' : name,
      locEntries,
      previewLocale
    );
    const align = attrs['Align']?.toLowerCase();
    const vAlign = attrs['VAlign']?.toLowerCase();
    const clipText = parseBool(attrs['ClipText']);
    const labelStyle: CSSProperties = { ...baseStyle };
    if (align === 'center') {
      labelStyle.textAlign = 'center';
      labelStyle.justifyContent = 'center';
    } else if (align === 'right') {
      labelStyle.textAlign = 'right';
      labelStyle.justifyContent = 'flex-end';
    }
    if (vAlign === 'top') {
      labelStyle.alignItems = 'flex-start';
    } else if (vAlign === 'bottom') {
      labelStyle.alignItems = 'flex-end';
    } else if (vAlign === 'center') {
      labelStyle.alignItems = 'center';
    }
    if (clipText) {
      labelStyle.overflow = 'hidden';
    }

    return (
      <div
        data-badge={badgeLabel}
        className={`${wrapperClass} rt-label ${info.isUnresolvedLoc ? 'rt-loc-text' : ''}`}
        style={labelStyle}
        onClick={handleClick}
      >
        <span className={`rt-label-text ${clipText ? 'rt-label-clip' : ''}`}>
          {name === 'RichTextLabel' ? renderRichTextMarkup(info.text, staticColors) : info.text}
        </span>
      </div>
    );
  }

  // 10. LineEdit / TextEdit
  if (name === 'LineEdit' || name === 'TextEdit') {
    const valInfo = resolveDisplayText(attrs['Text'] || controlHint?.text, '', locEntries, previewLocale);
    const phInfo = resolveDisplayText(attrs['PlaceHolder'], '', locEntries, previewLocale);
    const display = valInfo.text || phInfo.text || ' ';
    const isPlaceholder = !valInfo.text && Boolean(phInfo.text);
    return (
      <div
        data-badge={badgeLabel}
        className={`${wrapperClass} rt-line-edit ${isPlaceholder ? 'rt-placeholder' : ''} ${
          name === 'TextEdit' ? 'rt-text-edit' : ''
        }`}
        style={baseStyle}
        onClick={handleClick}
      >
        <span className="rt-line-edit-text">{display}</span>
      </div>
    );
  }

  // 11. TextureRect (учёт TextureScale * naturalSize как в RobustToolbox)
  if (name === 'TextureRect') {
    const scaleVec = parseVector2(attrs['TextureScale']);
    const sx = scaleVec?.[0] ?? 1;
    const sy = scaleVec?.[1] ?? 1;
    const stretch = (attrs['Stretch'] ?? 'Keep').toLowerCase();

    if (isRsiPath && (rsiTintedUrl || rsiMeta?.imageUrl) && rsiMeta) {
      const w = Math.round(rsiMeta.frameWidth * sx);
      const h = Math.round(rsiMeta.frameHeight * sy);
      const frameUrl = rsiTintedUrl ?? rsiMeta.imageUrl!;
      const rsiStyle: CSSProperties = {
        ...baseStyle,
        width: baseStyle.width ?? `${w}px`,
        height: baseStyle.height ?? `${h}px`,
        minWidth: baseStyle.minWidth ?? `${w}px`,
        minHeight: baseStyle.minHeight ?? `${h}px`,
      };
      return (
        <div
          data-badge={badgeLabel}
          className={`${wrapperClass} rt-texture-rect rt-texture-loaded`}
          style={rsiStyle}
          onClick={handleClick}
        >
          <div
            className="rt-rsi-frame"
            style={{
              width: `${w}px`,
              height: `${h}px`,
              backgroundImage: `url("${frameUrl}")`,
              backgroundPosition: '0 0',
              backgroundRepeat: 'no-repeat',
              backgroundSize: scaleVec ? `${sx * 100}% ${sy * 100}%` : undefined,
            }}
          />
        </div>
      );
    }

    if (directTexUrl && !texLoadFailed) {
      if (stretch === 'tile') {
        const tileStyle: CSSProperties = {
          ...baseStyle,
          minWidth: baseStyle.minWidth ?? '32px',
          minHeight: baseStyle.minHeight ?? '32px',
          backgroundImage: `url("${directTexUrl}")`,
          backgroundRepeat: 'repeat',
          backgroundSize:
            scaleVec && texNaturalSize
              ? `${Math.round(texNaturalSize.w * sx)}px ${Math.round(texNaturalSize.h * sy)}px`
              : undefined,
          imageRendering: 'pixelated',
        };
        return (
          <div
            data-badge={badgeLabel}
            className={`${wrapperClass} rt-texture-rect rt-texture-loaded`}
            style={tileStyle}
            onClick={handleClick}
          />
        );
      }

      const scaledW = texNaturalSize ? Math.round(texNaturalSize.w * sx) : undefined;
      const scaledH = texNaturalSize ? Math.round(texNaturalSize.h * sy) : undefined;
      const nonUniformScale = Math.abs(sx - sy) > 0.01;

      const objectFit: CSSProperties['objectFit'] =
        nonUniformScale || stretch === 'scale'
          ? 'fill'
          : stretch === 'keepaspectcovered'
            ? 'cover'
            : stretch === 'keepaspect' || stretch === 'keepaspectcentered'
              ? 'contain'
              : 'none';

      const objectPosition =
        stretch.includes('centered') || stretch === 'keepaspectcovered'
          ? 'center center'
          : 'left top';

      const texWrapStyle: CSSProperties = {
        ...baseStyle,
        width: baseStyle.width ?? (scaledW !== undefined ? `${scaledW}px` : undefined),
        height: baseStyle.height ?? (scaledH !== undefined ? `${scaledH}px` : undefined),
        minWidth: baseStyle.minWidth ?? (scaledW !== undefined ? `${scaledW}px` : '16px'),
        minHeight: baseStyle.minHeight ?? (scaledH !== undefined ? `${scaledH}px` : '16px'),
      };

      return (
        <div
          data-badge={badgeLabel}
          className={`${wrapperClass} rt-texture-rect rt-texture-loaded`}
          style={texWrapStyle}
          onClick={handleClick}
        >
          <img
            src={directTexUrl}
            alt={rawTexPath ?? 'TextureRect'}
            className="rt-tex-img"
            style={{ objectFit, objectPosition }}
            onLoad={(e) => {
              const w = e.currentTarget.naturalWidth;
              const h = e.currentTarget.naturalHeight;
              if (w > 0 && h > 0) {
                setTexNaturalSize((prev) =>
                  prev && prev.w === w && prev.h === h ? prev : { w, h }
                );
              }
            }}
            onError={() => setTexLoadFailed(true)}
          />
        </div>
      );
    }

    const fallbackTexStyle: CSSProperties = {
      ...baseStyle,
      minWidth: baseStyle.minWidth ?? '32px',
      minHeight: baseStyle.minHeight ?? '32px',
    };
    return (
      <div
        data-badge={badgeLabel}
        className={`${wrapperClass} rt-texture-rect`}
        style={fallbackTexStyle}
        onClick={handleClick}
      >
        {!gamePreview && <span className="rt-tex-label">{rawTexPath || 'TextureRect'}</span>}
      </div>
    );
  }

  // 12. ProgressBar / Slider
  if (name === 'ProgressBar' || name === 'Slider') {
    const min = parseNum(attrs['MinValue']) ?? 0;
    const max = parseNum(attrs['MaxValue']) ?? 100;
    const val = parseNum(attrs['Value']) ?? (min + max) / 2;
    const pct = max > min ? Math.max(0, Math.min(100, ((val - min) / (max - min)) * 100)) : 50;
    const fillCss: CSSProperties = gamePreview
      ? styleBoxToCss(
          matchedStyle?.foregroundStyleBox ?? null,
          progressFgTexUrl,
          staticColors,
          effectiveModulateSelf
        )
      : {};

    return (
      <div
        data-badge={badgeLabel}
        className={`${wrapperClass} rt-progress`}
        style={baseStyle}
        onClick={handleClick}
      >
        <div className="rt-progress-fill" style={{ ...fillCss, width: `${pct}%` }} />
      </div>
    );
  }

  // 13. Lines, Separators and Spacers (HLine, VLine, HSeparator, VSeparator, HighDivider, LowDivider, HSpacer, VSpacer)
  if (name === 'HLine' || name === 'HSeparator' || name === 'HighDivider' || name === 'LowDivider') {
    const thickness = parseNum(attrs['Thickness']) ?? (name === 'HighDivider' ? 2 : 1);
    const lineColor = ss14ColorToCss(
      multiplyColors(attrs['Color'], effectiveModulateSelf, staticColors),
      staticColors
    );
    const lineStyle: CSSProperties = {
      ...baseStyle,
      height: `${thickness}px`,
      backgroundColor: lineColor ?? baseStyle.backgroundColor ?? '#484f66',
      width: baseStyle.width ?? '100%',
    };
    return (
      <div
        data-badge={badgeLabel}
        className={`${wrapperClass} rt-hline`}
        style={lineStyle}
        onClick={handleClick}
      />
    );
  }

  if (name === 'VLine' || name === 'VSeparator') {
    const thickness = parseNum(attrs['Thickness']) ?? 1;
    const lineColor = ss14ColorToCss(
      multiplyColors(attrs['Color'], effectiveModulateSelf, staticColors),
      staticColors
    );
    const lineStyle: CSSProperties = {
      ...baseStyle,
      width: `${thickness}px`,
      backgroundColor: lineColor ?? baseStyle.backgroundColor ?? '#484f66',
    };
    return (
      <div
        data-badge={badgeLabel}
        className={`${wrapperClass} rt-vline`}
        style={lineStyle}
        onClick={handleClick}
      />
    );
  }

  if (name === 'HSpacer' || name === 'VSpacer') {
    const spacing = parseNum(attrs['Spacing']) ?? 8;
    const spacerStyle: CSSProperties = {
      ...baseStyle,
      flexShrink: 0,
      minWidth: name === 'HSpacer' ? `${spacing}px` : baseStyle.minWidth,
      minHeight: name === 'VSpacer' ? `${spacing}px` : baseStyle.minHeight,
    };
    return (
      <div
        data-badge={badgeLabel}
        className={wrapperClass}
        style={spacerStyle}
        onClick={handleClick}
      />
    );
  }

  // 14. Кастомный контрол сборки
  return (
    <div
      data-badge={badgeLabel}
      className={`${wrapperClass} ${gamePreview ? 'rt-custom-preview' : 'rt-custom'}`}
      style={baseStyle}
      onClick={handleClick}
    >
      {visualChildren.length > 0 ? (
        visualChildren.map((child) => renderChild(child, 'vertical-box'))
      ) : !gamePreview ? (
        <div className="rt-empty-slot">
          {node.rawName}
          {attrs['Name'] ? ` (${attrs['Name']})` : ''}
        </div>
      ) : null}
    </div>
  );
});

export function XamlCanvas({
  docKey,
  root,
  selectedPath,
  catalog,
  locEntries,
  availableLocales,
  previewLocale,
  onChangePreviewLocale,
  stylesCatalog,
  codeBehindHints,
  activeThemeName,
  onChangeThemeName,
  gamePreview,
  onChangeGamePreview,
  style,
  t,
  onSelect,
}: XamlCanvasProps) {
  const [zoom, setZoom] = useState(1);
  const [showGuides, setShowGuides] = useState(true);
  const [mockCount, setMockCount] = useState(0);
  const [activeTabs, setActiveTabs] = useState<Record<string, number>>({});
  const [stageSize, setStageSize] = useState<{ width: number; height: number }>({
    width: 1400,
    height: 1000,
  });
  const [isPanning, setIsPanning] = useState(false);
  const [navMode, setNavModeState] = useState<CanvasNavMode>(() => {
    const saved = localStorage.getItem(NAV_MODE_KEY);
    return saved === 'mouse' || saved === 'trackpad' ? saved : 'trackpad';
  });

  const navModeRef = useRef<CanvasNavMode>(navMode);
  navModeRef.current = navMode;

  const toggleNavMode = () => {
    const next: CanvasNavMode = navMode === 'trackpad' ? 'mouse' : 'trackpad';
    localStorage.setItem(NAV_MODE_KEY, next);
    setNavModeState(next);
  };

  const indexedTheme = useMemo<IndexedStylesheet | null>(() => {
    if (!gamePreview || !stylesCatalog || activeThemeName === '__wireframe__') return null;
    const found =
      stylesCatalog.themes.find((th) => th.name === activeThemeName) ??
      stylesCatalog.themes[0] ??
      null;
    return buildIndexedStylesheet(found, stylesCatalog.staticColors, stylesCatalog.staticFonts);
  }, [gamePreview, stylesCatalog, activeThemeName]);

  const defaultFont = useMemo<FontSpec | null>(() => {
    if (!gamePreview || !stylesCatalog || stylesCatalog.fonts.length === 0) return null;
    return (
      stylesCatalog.fonts.find((f) => f.path.toLowerCase().includes('notosans-regular')) ??
      stylesCatalog.fonts[0]
    );
  }, [gamePreview, stylesCatalog]);

  const shellRef = useRef<HTMLDivElement | null>(null);
  const viewportRef = useRef<HTMLDivElement | null>(null);
  const stageRef = useRef<HTMLDivElement | null>(null);
  const rootHolderRef = useRef<HTMLDivElement | null>(null);
  const zoomRef = useRef(zoom);
  zoomRef.current = zoom;

  const pendingScrollRef = useRef<{ left: number; top: number } | null>(null);
  const panStateRef = useRef<{
    startX: number;
    startY: number;
    startScrollLeft: number;
    startScrollTop: number;
  } | null>(null);
  const spacePressedRef = useRef(false);
  const centeredDocKeyRef = useRef<string | null>(null);

  useEffect(() => {
    const stageEl = stageRef.current;
    if (!stageEl) return;

    const updateSize = () => {
      const w = Math.max(1, stageEl.offsetWidth);
      const h = Math.max(1, stageEl.offsetHeight);
      setStageSize((prev) => (prev.width === w && prev.height === h ? prev : { width: w, height: h }));
    };

    updateSize();
    const ro = new ResizeObserver(updateSize);
    ro.observe(stageEl);
    return () => ro.disconnect();
  }, [root]);

  const applyZoomWithAnchor = useCallback(
    (nextZoomRaw: number, clientX?: number, clientY?: number) => {
      const nextZoom = Math.max(MIN_ZOOM, Math.min(MAX_ZOOM, Number(nextZoomRaw.toFixed(3))));
      const prevZoom = zoomRef.current;
      if (Math.abs(nextZoom - prevZoom) < 0.0001) return;

      const viewport = viewportRef.current;
      if (viewport) {
        const rect = viewport.getBoundingClientRect();
        const cursorX = clientX !== undefined ? clientX - rect.left : rect.width / 2;
        const cursorY = clientY !== undefined ? clientY - rect.top : rect.height / 2;

        const stageX = (viewport.scrollLeft + cursorX) / prevZoom;
        const stageY = (viewport.scrollTop + cursorY) / prevZoom;

        pendingScrollRef.current = {
          left: stageX * nextZoom - cursorX,
          top: stageY * nextZoom - cursorY,
        };
      }

      setZoom(nextZoom);
    },
    []
  );

  useLayoutEffect(() => {
    const pending = pendingScrollRef.current;
    const viewport = viewportRef.current;
    if (!pending || !viewport) return;
    pendingScrollRef.current = null;
    viewport.scrollLeft = Math.max(0, pending.left);
    viewport.scrollTop = Math.max(0, pending.top);
  }, [zoom, stageSize]);

  useEffect(() => {
    const shell = shellRef.current;
    if (!shell) return;

    const onShellWheel = (e: WheelEvent) => {
      if (e.ctrlKey || e.metaKey) {
        e.preventDefault();
      }
    };

    shell.addEventListener('wheel', onShellWheel, { passive: false });
    return () => shell.removeEventListener('wheel', onShellWheel);
  }, []);

  useEffect(() => {
    const viewport = viewportRef.current;
    if (!viewport) return;

    const onWheel = (e: WheelEvent) => {
      const isPinchOrCtrl = e.ctrlKey || e.metaKey;
      const shouldZoom = isPinchOrCtrl || navModeRef.current === 'mouse';

      if (!shouldZoom) {
        return;
      }

      e.preventDefault();
      e.stopPropagation();

      const dy = e.deltaMode === 1 ? e.deltaY * 16 : e.deltaY;
      if (dy === 0) return;

      const sensitivity = isPinchOrCtrl && Math.abs(dy) < 40 ? 0.012 : 0.0018;
      const factor = Math.max(0.75, Math.min(1.33, Math.exp(-dy * sensitivity)));
      applyZoomWithAnchor(zoomRef.current * factor, e.clientX, e.clientY);
    };

    viewport.addEventListener('wheel', onWheel, { passive: false });
    return () => viewport.removeEventListener('wheel', onWheel);
  }, [applyZoomWithAnchor]);

  const centerCanvas = useCallback((targetZoom?: number): boolean => {
    const viewport = viewportRef.current;
    const holder = rootHolderRef.current;
    if (!viewport || !holder || viewport.clientWidth === 0 || viewport.clientHeight === 0) {
      return false;
    }

    const z = targetZoom ?? zoomRef.current;
    const centerX = holder.offsetLeft + holder.offsetWidth / 2;
    const centerY = holder.offsetTop + holder.offsetHeight / 2;

    viewport.scrollLeft = Math.max(0, centerX * z - viewport.clientWidth / 2);
    viewport.scrollTop = Math.max(0, centerY * z - viewport.clientHeight / 2);
    return true;
  }, []);

  useEffect(() => {
    if (!root) return;
    if (centeredDocKeyRef.current === docKey) return;

    let cancelled = false;
    let rafId = 0;
    let attempts = 0;

    const tick = () => {
      if (cancelled) return;
      attempts++;
      if (centerCanvas()) {
        centeredDocKeyRef.current = docKey;
        return;
      }
      if (attempts < 30) {
        rafId = requestAnimationFrame(tick);
      }
    };

    rafId = requestAnimationFrame(tick);

    return () => {
      cancelled = true;
      cancelAnimationFrame(rafId);
    };
  }, [docKey, root, centerCanvas]);

  useEffect(() => {
    const onKeyDown = (e: KeyboardEvent) => {
      if (e.code !== 'Space') return;
      const target = e.target as HTMLElement | null;
      if (
        target &&
        (target.tagName === 'INPUT' ||
          target.tagName === 'TEXTAREA' ||
          target.tagName === 'SELECT' ||
          target.isContentEditable)
      ) {
        return;
      }
      spacePressedRef.current = true;
    };

    const onKeyUp = (e: KeyboardEvent) => {
      if (e.code === 'Space') {
        spacePressedRef.current = false;
      }
    };

    window.addEventListener('keydown', onKeyDown);
    window.addEventListener('keyup', onKeyUp);
    return () => {
      window.removeEventListener('keydown', onKeyDown);
      window.removeEventListener('keyup', onKeyUp);
    };
  }, []);

  useEffect(() => {
    if (!isPanning) return;

    const onMouseMove = (e: globalThis.MouseEvent) => {
      const pan = panStateRef.current;
      const viewport = viewportRef.current;
      if (!pan || !viewport) return;

      viewport.scrollLeft = pan.startScrollLeft - (e.clientX - pan.startX);
      viewport.scrollTop = pan.startScrollTop - (e.clientY - pan.startY);
    };

    const onMouseUp = () => {
      panStateRef.current = null;
      setIsPanning(false);
    };

    window.addEventListener('mousemove', onMouseMove);
    window.addEventListener('mouseup', onMouseUp);
    return () => {
      window.removeEventListener('mousemove', onMouseMove);
      window.removeEventListener('mouseup', onMouseUp);
    };
  }, [isPanning]);

  const handleViewportMouseDown = (e: MouseEvent<HTMLDivElement>) => {
    const viewport = viewportRef.current;
    if (!viewport) return;

    if (e.button === 1 || (e.button === 0 && spacePressedRef.current)) {
      e.preventDefault();
      panStateRef.current = {
        startX: e.clientX,
        startY: e.clientY,
        startScrollLeft: viewport.scrollLeft,
        startScrollTop: viewport.scrollTop,
      };
      setIsPanning(true);
    }
  };

  return (
    <div ref={shellRef} className="designer-canvas-shell" style={style}>
      <div className="canvas-toolbar">
        <div className="canvas-toolbar-group" title={t('designer.zoomTooltip')}>
          <button
            type="button"
            className="panel-btn"
            onClick={() => applyZoomWithAnchor(zoom - 0.15)}
          >
            −
          </button>
          <span className="canvas-zoom-label">{Math.round(zoom * 100)}%</span>
          <button
            type="button"
            className="panel-btn"
            onClick={() => applyZoomWithAnchor(zoom + 0.15)}
          >
            +
          </button>
          <button
            type="button"
            className="panel-btn"
            onClick={() => applyZoomWithAnchor(1)}
          >
            100%
          </button>
          <button
            type="button"
            className="panel-btn"
            disabled={!root}
            onClick={() => centerCanvas()}
            title={t('designer.centerTooltip')}
          >
            ⌖ {t('designer.center')}
          </button>
        </div>

        <div className="canvas-toolbar-group">
          <button
            type="button"
            className={`panel-btn ${gamePreview ? 'panel-btn-active' : ''}`}
            onClick={() => onChangeGamePreview(!gamePreview)}
            title={t('designer.gamePreviewTooltip')}
          >
            {t('designer.gamePreview')}
          </button>

          {gamePreview && (
            <>
              <select
                className="canvas-select"
                value={previewLocale}
                onChange={(e) => onChangePreviewLocale(e.target.value)}
                title={t('designer.localeTooltip')}
              >
                <option value="raw">{t('designer.localeRaw')}</option>
                {availableLocales.map((loc) => (
                  <option key={loc} value={loc}>
                    {loc}
                  </option>
                ))}
              </select>

              <select
                className="canvas-select"
                value={activeThemeName}
                onChange={(e) => onChangeThemeName(e.target.value)}
                title={t('designer.themeTooltip')}
              >
                <option value="__wireframe__">{t('designer.themeWireframe')}</option>
                {(stylesCatalog?.themes ?? []).map((th) => (
                  <option key={th.name} value={th.name}>
                    {th.name} ({th.rules.length})
                  </option>
                ))}
              </select>
            </>
          )}

          <button
            type="button"
            className="panel-btn"
            onClick={toggleNavMode}
            title={
              navMode === 'trackpad'
                ? t('designer.navTrackpadTooltip')
                : t('designer.navMouseTooltip')
            }
          >
            {navMode === 'trackpad' ? t('designer.navTrackpad') : t('designer.navMouse')}
          </button>

          {!gamePreview && (
            <label className="canvas-toggle">
              <input
                type="checkbox"
                checked={showGuides}
                onChange={(e) => setShowGuides(e.target.checked)}
              />
              {t('designer.guides')}
            </label>
          )}

          <label className="canvas-mock-control" title={t('designer.mockTooltip')}>
            <span>{t('designer.mocks')}:</span>
            <input
              type="range"
              min={0}
              max={8}
              value={mockCount}
              onChange={(e) => setMockCount(Number(e.target.value))}
            />
            <span className="canvas-mock-val">{mockCount}</span>
          </label>
        </div>
      </div>

      <div
        ref={viewportRef}
        className={`canvas-viewport ${isPanning ? 'is-panning' : ''} ${
          gamePreview ? 'game-preview' : ''
        }`}
        onMouseDown={handleViewportMouseDown}
        onClick={() => {
          if (root && !spacePressedRef.current && !gamePreview) onSelect(root.path);
        }}
      >
        {root ? (
          <div
            className="canvas-sizer"
            style={{
              width: `${Math.round(stageSize.width * zoom)}px`,
              height: `${Math.round(stageSize.height * zoom)}px`,
            }}
          >
            <div
              ref={stageRef}
              className="canvas-stage"
              style={{
                transform: `scale(${zoom})`,
                transformOrigin: '0 0',
              }}
            >
              <div ref={rootHolderRef} className="canvas-root-holder">
                <CanvasNode
                  node={root}
                  parentNode={null}
                  ancestorNodes={[]}
                  parentKind="other"
                  isRoot
                  isSelected={selectedPath === root.path}
                  selectedPath={selectedPath}
                  showGuides={showGuides}
                  gamePreview={gamePreview}
                  mockCount={mockCount}
                  activeTabs={activeTabs}
                  setActiveTabs={setActiveTabs}
                  spacePressedRef={spacePressedRef}
                  catalog={catalog}
                  indexedTheme={indexedTheme}
                  codeBehindHints={codeBehindHints}
                  defaultFont={defaultFont}
                  locEntries={locEntries}
                  previewLocale={previewLocale}
                  onSelect={onSelect}
                />
              </div>
            </div>
          </div>
        ) : (
          <div className="canvas-empty">{t('designer.invalidXaml')}</div>
        )}
      </div>
    </div>
  );
}
