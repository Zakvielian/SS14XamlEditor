import {
  useCallback,
  useEffect,
  useMemo,
  useRef,
  useState,
  type KeyboardEvent as ReactKeyboardEvent,
  type MouseEvent as ReactMouseEvent,
} from 'react';
import { api, isTransientBackendError } from './api';
import { CatalogModal } from './components/CatalogModal';
import { CodeBehindModal } from './components/CodeBehindModal';
import { CodeEditor, type CodeEditorHandle } from './components/CodeEditor';
import { ContextMenu, type ContextMenuItem } from './components/ContextMenu';
import { FileTree } from './components/FileTree';
import { FolderPickerModal } from './components/FolderPickerModal';
import { LogPanel } from './components/LogPanel';
import { PropertyInspector } from './components/PropertyInspector';
import { XamlCanvas } from './components/XamlCanvas';
import { XamlOutline } from './components/XamlOutline';
import { useI18n } from './i18n/useI18n';
import type {
  ClipboardEntry,
  CodeBehindHints,
  FileNode,
  LocalizationIndex,
  LogEntry,
  OpenTab,
  StylesCatalog,
  TreeHistoryResult,
  TreeHistoryState,
  WorkspaceInfo,
} from './types';
import { extractLocKeysFromText } from './utils/loc';
import { clearResourceCaches } from './utils/textureTintCache';
import {
  deleteXamlNode,
  duplicateXamlNode,
  findNodeAtOffset,
  insertChildControl,
  moveXamlNodeSibling,
  parseXamlAst,
  removeXamlAttribute,
  reparentXamlNode,
  setXamlAttribute,
} from './utils/xamlAst';
import { buildResolvedCatalog, type ResolvedCatalog } from './utils/xamlCatalog';
import { validateXaml } from './utils/xamlValidator';
import './App.css';

type EditorMode = 'code' | 'split' | 'design';
type ResizerKind = 'sidebar' | 'outline' | 'split' | 'inspector';

const STORAGE_KEY = 'ss14_xaml_editor_last_path';
const EDITOR_MODE_KEY = 'ss14_xaml_editor_mode';
const OUTLINE_VISIBLE_KEY = 'ss14_xaml_editor_outline_visible';
const INSPECTOR_VISIBLE_KEY = 'ss14_xaml_editor_inspector_visible';
const PREVIEW_LOCALE_KEY = 'ss14_xaml_editor_preview_locale';
const ACTIVE_THEME_KEY = 'ss14_xaml_editor_active_theme';

const SIDEBAR_WIDTH_KEY = 'ss14_xaml_editor_sidebar_width';
const SIDEBAR_MIN_WIDTH = 64;
const SIDEBAR_MAX_WIDTH = 700;
const SIDEBAR_DEFAULT_WIDTH = 280;

const OUTLINE_WIDTH_KEY = 'ss14_xaml_editor_outline_width';
const OUTLINE_MIN_WIDTH = 130;
const OUTLINE_MAX_WIDTH = 520;
const OUTLINE_DEFAULT_WIDTH = 230;

const INSPECTOR_WIDTH_KEY = 'ss14_xaml_editor_inspector_width';
const INSPECTOR_MIN_WIDTH = 180;
const INSPECTOR_MAX_WIDTH = 560;
const INSPECTOR_DEFAULT_WIDTH = 290;

const SPLIT_RATIO_KEY = 'ss14_xaml_editor_split_ratio';
const SPLIT_MIN_RATIO = 0.18;
const SPLIT_MAX_RATIO = 0.82;
const SPLIT_DEFAULT_RATIO = 0.48;

function nowTime(): string {
  const d = new Date();
  return d.toTimeString().slice(0, 8) + '.' + String(d.getMilliseconds()).padStart(3, '0');
}

function getParentDir(relativePath: string): string {
  const idx = relativePath.lastIndexOf('/');
  return idx >= 0 ? relativePath.slice(0, idx) : '';
}

function getAncestorDirs(relativePath: string): string[] {
  const parts = relativePath.split('/').filter(Boolean);
  const dirs = [''];
  let current = '';
  for (let i = 0; i < parts.length - 1; i++) {
    current = current ? `${current}/${parts[i]}` : parts[i];
    dirs.push(current);
  }
  return dirs;
}

function joinWorkspacePath(rootPath: string, relativePath: string): string {
  const isWindows = rootPath.includes('\\');
  const sep = isWindows ? '\\' : '/';
  const cleanRoot = rootPath.replace(/[\\/]+$/, '');
  const cleanRel = relativePath.replace(/\//g, sep);
  return cleanRel ? `${cleanRoot}${sep}${cleanRel}` : cleanRoot;
}

function cssEscapeAttr(value: string): string {
  return value.replace(/\\/g, '\\\\').replace(/"/g, '\\"');
}

export default function App() {
  const { locale, setLocale, t } = useI18n();

  const [workspace, setWorkspace] = useState<WorkspaceInfo | null>(null);
  const [onlyXaml, setOnlyXaml] = useState(true);
  const [pickerOpen, setPickerOpen] = useState(false);

  const [editorMode, setEditorModeState] = useState<EditorMode>('code');
  const [gamePreview, setGamePreview] = useState(false);
  const [selectedXamlPath, setSelectedXamlPath] = useState<string | null>('0');
  const codeEditorRef = useRef<CodeEditorHandle | null>(null);

  const [outlineVisible, setOutlineVisibleState] = useState<boolean>(
    () => localStorage.getItem(OUTLINE_VISIBLE_KEY) !== 'false'
  );
  const [inspectorVisible, setInspectorVisibleState] = useState<boolean>(
    () => localStorage.getItem(INSPECTOR_VISIBLE_KEY) !== 'false'
  );
  const didAutoOpenRef = useRef(false);

  const setEditorMode = (next: EditorMode) => {
    localStorage.setItem(EDITOR_MODE_KEY, next);
    setEditorModeState(next);
  };

  const setOutlineVisible = (next: boolean) => {
    localStorage.setItem(OUTLINE_VISIBLE_KEY, String(next));
    setOutlineVisibleState(next);
  };

  const setInspectorVisible = (next: boolean) => {
    localStorage.setItem(INSPECTOR_VISIBLE_KEY, String(next));
    setInspectorVisibleState(next);
  };

  const [catalog, setCatalog] = useState<ResolvedCatalog | null>(null);
  const [catalogScanning, setCatalogScanning] = useState(false);
  const [catalogModalOpen, setCatalogModalOpen] = useState(false);
  const [codeBehindModalOpen, setCodeBehindModalOpen] = useState(false);
  const [codeBehindInitialBinding, setCodeBehindInitialBinding] = useState<{
    controlName: string;
    eventName: string;
  } | null>(null);
  const catalogReqIdRef = useRef(0);

  const [locIndex, setLocIndex] = useState<LocalizationIndex | null>(null);
  const [locEntries, setLocEntries] = useState<Record<string, string>>({});
  const [previewLocale, setPreviewLocaleState] = useState<string>(
    () => localStorage.getItem(PREVIEW_LOCALE_KEY) || 'ru-RU'
  );
  const [stylesCatalog, setStylesCatalog] = useState<StylesCatalog | null>(null);
  const [codeBehindHints, setCodeBehindHints] = useState<CodeBehindHints | null>(null);
  const [activeThemeName, setActiveThemeNameState] = useState<string>(
    () => localStorage.getItem(ACTIVE_THEME_KEY) || 'Default (SS14 Nano)'
  );
  const [assetsScanning, setAssetsScanning] = useState(false);
  const assetsReqIdRef = useRef(0);
  const assetsRequestedForRootRef = useRef<string | null>(null);

  const setPreviewLocale = (next: string) => {
    localStorage.setItem(PREVIEW_LOCALE_KEY, next);
    setPreviewLocaleState(next);
  };

  const setActiveThemeName = (next: string) => {
    localStorage.setItem(ACTIVE_THEME_KEY, next);
    setActiveThemeNameState(next);
  };

  const [sidebarWidth, setSidebarWidth] = useState<number>(() => {
    const saved = Number(localStorage.getItem(SIDEBAR_WIDTH_KEY));
    return Number.isFinite(saved) && saved >= SIDEBAR_MIN_WIDTH && saved <= SIDEBAR_MAX_WIDTH
      ? saved
      : SIDEBAR_DEFAULT_WIDTH;
  });
  const [outlineWidth, setOutlineWidth] = useState<number>(() => {
    const saved = Number(localStorage.getItem(OUTLINE_WIDTH_KEY));
    return Number.isFinite(saved) && saved >= OUTLINE_MIN_WIDTH && saved <= OUTLINE_MAX_WIDTH
      ? saved
      : OUTLINE_DEFAULT_WIDTH;
  });
  const [inspectorWidth, setInspectorWidth] = useState<number>(() => {
    const saved = Number(localStorage.getItem(INSPECTOR_WIDTH_KEY));
    return Number.isFinite(saved) && saved >= INSPECTOR_MIN_WIDTH && saved <= INSPECTOR_MAX_WIDTH
      ? saved
      : INSPECTOR_DEFAULT_WIDTH;
  });
  const [splitRatio, setSplitRatio] = useState<number>(() => {
    const saved = Number(localStorage.getItem(SPLIT_RATIO_KEY));
    return Number.isFinite(saved) && saved >= SPLIT_MIN_RATIO && saved <= SPLIT_MAX_RATIO
      ? saved
      : SPLIT_DEFAULT_RATIO;
  });

  const [activeResizer, setActiveResizer] = useState<ResizerKind | null>(null);
  const sidebarWidthRef = useRef(sidebarWidth);
  sidebarWidthRef.current = sidebarWidth;
  const outlineWidthRef = useRef(outlineWidth);
  outlineWidthRef.current = outlineWidth;
  const inspectorWidthRef = useRef(inspectorWidth);
  inspectorWidthRef.current = inspectorWidth;
  const splitRatioRef = useRef(splitRatio);
  splitRatioRef.current = splitRatio;

  const centerSplitRef = useRef<HTMLDivElement | null>(null);
  const resizeStartRef = useRef<{
    kind: ResizerKind;
    startX: number;
    startValue: number;
    containerWidth: number;
  } | null>(null);

  const [searchQuery, setSearchQuery] = useState('');
  const [searchResults, setSearchResults] = useState<FileNode[]>([]);
  const [searchLoading, setSearchLoading] = useState(false);
  const [searchOpen, setSearchOpen] = useState(false);
  const [searchActiveIdx, setSearchActiveIdx] = useState(0);
  const searchBoxRef = useRef<HTMLDivElement | null>(null);
  const searchInputRef = useRef<HTMLInputElement | null>(null);

  const [childrenMap, setChildrenMap] = useState<Record<string, FileNode[]>>({});
  const childrenMapRef = useRef<Record<string, FileNode[]>>({});
  const [expandedDirs, setExpandedDirs] = useState<Set<string>>(new Set());
  const [selectedDir, setSelectedDir] = useState('');
  const [focusedNode, setFocusedNode] = useState<FileNode | null>(null);
  const treeContainerRef = useRef<HTMLDivElement | null>(null);

  const [clipboard, setClipboard] = useState<ClipboardEntry | null>(null);
  const [contextMenu, setContextMenu] = useState<{
    x: number;
    y: number;
    node: FileNode | null;
  } | null>(null);

  const [treeHistory, setTreeHistory] = useState<TreeHistoryState>({
    canUndo: false,
    canRedo: false,
    undoDescription: null,
    redoDescription: null,
  });
  const treeHistoryBusyRef = useRef(false);

  const [openTabs, setOpenTabs] = useState<OpenTab[]>([]);
  const [activeTabPath, setActiveTabPath] = useState<string | null>(null);

  const [status, setStatus] = useState<string>('');
  const [error, setError] = useState<string | null>(null);

  const [uiLogs, setUiLogs] = useState<LogEntry[]>([]);
  const [backendLogs, setBackendLogs] = useState<LogEntry[]>([]);
  const [logPanelOpen, setLogPanelOpen] = useState(false);
  const uiLogCounter = useRef(0);

  childrenMapRef.current = childrenMap;

  const startPanelResize = (kind: ResizerKind, e: ReactMouseEvent<HTMLDivElement>) => {
    e.preventDefault();
    const startValue =
      kind === 'sidebar'
        ? sidebarWidthRef.current
        : kind === 'outline'
          ? outlineWidthRef.current
          : kind === 'inspector'
            ? inspectorWidthRef.current
            : splitRatioRef.current;

    const containerWidth = centerSplitRef.current?.getBoundingClientRect().width ?? 800;
    resizeStartRef.current = {
      kind,
      startX: e.clientX,
      startValue,
      containerWidth,
    };
    setActiveResizer(kind);
  };

  useEffect(() => {
    if (!activeResizer) return;

    const onMouseMove = (e: MouseEvent) => {
      const start = resizeStartRef.current;
      if (!start) return;
      const dx = e.clientX - start.startX;

      if (start.kind === 'sidebar') {
        const maxAllowed = Math.max(
          SIDEBAR_MIN_WIDTH,
          Math.min(SIDEBAR_MAX_WIDTH, window.innerWidth - 260)
        );
        const next = Math.max(SIDEBAR_MIN_WIDTH, Math.min(maxAllowed, start.startValue + dx));
        setSidebarWidth(next);
      } else if (start.kind === 'outline') {
        const maxAllowed = Math.max(
          OUTLINE_MIN_WIDTH,
          Math.min(OUTLINE_MAX_WIDTH, window.innerWidth - sidebarWidthRef.current - 260)
        );
        const next = Math.max(OUTLINE_MIN_WIDTH, Math.min(maxAllowed, start.startValue + dx));
        setOutlineWidth(next);
      } else if (start.kind === 'inspector') {
        const maxAllowed = Math.max(
          INSPECTOR_MIN_WIDTH,
          Math.min(INSPECTOR_MAX_WIDTH, window.innerWidth - sidebarWidthRef.current - 260)
        );
        const next = Math.max(INSPECTOR_MIN_WIDTH, Math.min(maxAllowed, start.startValue - dx));
        setInspectorWidth(next);
      } else if (start.kind === 'split') {
        const w = Math.max(200, start.containerWidth);
        const next = Math.max(
          SPLIT_MIN_RATIO,
          Math.min(SPLIT_MAX_RATIO, start.startValue + dx / w)
        );
        setSplitRatio(next);
      }
    };

    const onMouseUp = () => {
      const start = resizeStartRef.current;
      if (start) {
        if (start.kind === 'sidebar') {
          localStorage.setItem(SIDEBAR_WIDTH_KEY, String(Math.round(sidebarWidthRef.current)));
        } else if (start.kind === 'outline') {
          localStorage.setItem(OUTLINE_WIDTH_KEY, String(Math.round(outlineWidthRef.current)));
        } else if (start.kind === 'inspector') {
          localStorage.setItem(INSPECTOR_WIDTH_KEY, String(Math.round(inspectorWidthRef.current)));
        } else if (start.kind === 'split') {
          localStorage.setItem(SPLIT_RATIO_KEY, splitRatioRef.current.toFixed(4));
        }
      }
      resizeStartRef.current = null;
      setActiveResizer(null);
    };

    document.body.style.cursor = 'col-resize';
    document.body.style.userSelect = 'none';
    window.addEventListener('mousemove', onMouseMove);
    window.addEventListener('mouseup', onMouseUp);

    return () => {
      document.body.style.cursor = '';
      document.body.style.userSelect = '';
      window.removeEventListener('mousemove', onMouseMove);
      window.removeEventListener('mouseup', onMouseUp);
    };
  }, [activeResizer]);

  const activeTab = useMemo(
    () => openTabs.find((tab) => tab.relativePath === activeTabPath) ?? null,
    [openTabs, activeTabPath]
  );

  const openTabKeys = useMemo(
    () => openTabs.map((tab) => tab.relativePath),
    [openTabs]
  );

  const isActiveXaml = Boolean(activeTab && activeTab.relativePath.toLowerCase().endsWith('.xaml'));
  const effectiveMode: EditorMode = isActiveXaml ? editorMode : 'code';
  const showDesigner = effectiveMode === 'split' || effectiveMode === 'design';
  const showCodeEditor = effectiveMode === 'code' || effectiveMode === 'split';

  const isDirty = activeTab !== null && activeTab.content !== activeTab.savedContent;

  const xamlDiagnostics = useMemo(() => {
    if (!activeTab || !isActiveXaml) return [];
    return validateXaml(activeTab.content, catalog, activeTab.relativePath);
  }, [activeTab, isActiveXaml, catalog]);

  const xamlAst = useMemo(() => {
    if (!activeTab || !isActiveXaml || !showDesigner) return null;
    return parseXamlAst(activeTab.content);
  }, [activeTab, isActiveXaml, showDesigner]);

  useEffect(() => {
    setSelectedXamlPath('0');
  }, [activeTabPath]);

  const selectedXamlNode = useMemo(() => {
    if (!xamlAst) return null;
    if (selectedXamlPath && xamlAst.byPath.has(selectedXamlPath)) {
      return xamlAst.byPath.get(selectedXamlPath) ?? null;
    }
    return xamlAst.root;
  }, [xamlAst, selectedXamlPath]);

  const selectedXamlParentNode = useMemo(() => {
    if (!xamlAst || !selectedXamlNode || !selectedXamlNode.parentPath) return null;
    return xamlAst.byPath.get(selectedXamlNode.parentPath) ?? null;
  }, [xamlAst, selectedXamlNode]);

  const xamlErrorCount = useMemo(
    () => xamlDiagnostics.filter((d) => d.severity === 'error').length,
    [xamlDiagnostics]
  );

  const xamlWarningCount = useMemo(
    () => xamlDiagnostics.filter((d) => d.severity === 'warning').length,
    [xamlDiagnostics]
  );

  const allLogs = useMemo(() => {
    return [...backendLogs, ...uiLogs].sort((a, b) => a.timestamp.localeCompare(b.timestamp));
  }, [backendLogs, uiLogs]);

  const errorCount = useMemo(
    () => allLogs.filter((l) => l.level === 'error').length,
    [allLogs]
  );

  const refreshBackendLogs = useCallback(async () => {
    try {
      const items = await api.getLogs();
      setBackendLogs(items);
    } catch {
      // ignore
    }
  }, []);

  const refreshTreeHistory = useCallback(async () => {
    try {
      const state = await api.getTreeHistory();
      setTreeHistory(state);
    } catch {
      // ignore
    }
  }, []);

  const reportError = useCallback(
    (source: string, e: unknown) => {
      const msg = e instanceof Error ? e.message : String(e);
      setError(msg);
      setUiLogs((prev) => [
        ...prev,
        {
          id: `ui-${++uiLogCounter.current}`,
          timestamp: nowTime(),
          level: 'error',
          source: `UI:${source}`,
          message: msg,
        },
      ]);
      setLogPanelOpen(true);
      void refreshBackendLogs();
    },
    [refreshBackendLogs]
  );

  const loadCatalog = useCallback(async () => {
    const reqId = ++catalogReqIdRef.current;
    setCatalogScanning(true);
    try {
      const raw = await api.getCatalog(true);
      if (reqId !== catalogReqIdRef.current) return;
      setCatalog(buildResolvedCatalog(raw));
      void refreshBackendLogs();
    } catch (e) {
      if (reqId !== catalogReqIdRef.current) return;
      reportError('RoslynCatalog', e);
    } finally {
      if (reqId === catalogReqIdRef.current) {
        setCatalogScanning(false);
      }
    }
  }, [refreshBackendLogs, reportError]);

  const handleRescanCatalog = async () => {
    if (!workspace) return;
    const reqId = ++catalogReqIdRef.current;
    setCatalogScanning(true);
    try {
      const raw = await api.rescanCatalog();
      if (reqId !== catalogReqIdRef.current) return;
      setCatalog(buildResolvedCatalog(raw));
      void refreshBackendLogs();
    } catch (e) {
      if (reqId !== catalogReqIdRef.current) return;
      reportError('RoslynRescan', e);
    } finally {
      if (reqId === catalogReqIdRef.current) {
        setCatalogScanning(false);
      }
    }
  };

  const loadAssetsAndStyles = useCallback(async () => {
    const reqId = ++assetsReqIdRef.current;
    setAssetsScanning(true);
    try {
      const [locStatus, styles] = await Promise.all([
        api.getLocalizationStatus(true),
        api.getStyles(true),
      ]);
      if (reqId !== assetsReqIdRef.current) return;

      setLocIndex(locStatus);
      setStylesCatalog(styles);

      setPreviewLocaleState((curr) => {
        if (curr === 'raw') return curr;
        if (locStatus.availableLocales.includes(curr)) return curr;
        const preferred =
          locStatus.availableLocales.find((l) => l.toLowerCase() === 'ru-ru') ??
          locStatus.availableLocales.find((l) => l.toLowerCase() === 'en-us') ??
          locStatus.availableLocales[0] ??
          'raw';
        localStorage.setItem(PREVIEW_LOCALE_KEY, preferred);
        return preferred;
      });

      setActiveThemeNameState((curr) => {
        if (curr === '__wireframe__') return curr;
        if (styles.themes.some((th) => th.name === curr)) return curr;
        const fallback = styles.themes[0]?.name;
        if (fallback) {
          localStorage.setItem(ACTIVE_THEME_KEY, fallback);
          return fallback;
        }
        return '__wireframe__';
      });

      void refreshBackendLogs();
    } catch (e) {
      if (reqId !== assetsReqIdRef.current) return;
      assetsRequestedForRootRef.current = null;
      reportError('AssetsAndStyles', e);
    } finally {
      if (reqId === assetsReqIdRef.current) {
        setAssetsScanning(false);
      }
    }
  }, [refreshBackendLogs, reportError]);

  const handleRescanAssets = async () => {
    if (!workspace) return;
    assetsRequestedForRootRef.current = workspace.rootPath;
    const reqId = ++assetsReqIdRef.current;
    setAssetsScanning(true);
    clearResourceCaches();
    try {
      const res = await api.rescanAssets();
      if (reqId !== assetsReqIdRef.current) return;
      setLocIndex(res.localization);
      setStylesCatalog(res.styles);
      void refreshBackendLogs();
    } catch (e) {
      if (reqId !== assetsReqIdRef.current) return;
      reportError('RescanAssets', e);
    } finally {
      if (reqId === assetsReqIdRef.current) {
        setAssetsScanning(false);
      }
    }
  };

  // 1. Ленивая загрузка метаданных локализации и стилей ТОЛЬКО при входе в «Игровой вид»
  useEffect(() => {
    if (!workspace || !showDesigner || !gamePreview) return;
    if (assetsRequestedForRootRef.current === workspace.rootPath) return;
    assetsRequestedForRootRef.current = workspace.rootPath;
    void loadAssetsAndStyles();
  }, [workspace, showDesigner, gamePreview, loadAssetsAndStyles]);

  // 1b. Анализ парного .xaml.cs (SetSize, дефолтные тексты и шрифты) ТОЛЬКО в «Игровом виде»
  const activeTabRelPath = activeTab?.relativePath ?? null;
  useEffect(() => {
    if (!workspace || !activeTabRelPath || !isActiveXaml || !showDesigner || !gamePreview) {
      setCodeBehindHints(null);
      return;
    }

    let cancelled = false;
    api
      .getCodeBehindHints(activeTabRelPath)
      .then((hints) => {
        if (!cancelled) setCodeBehindHints(hints);
      })
      .catch(() => {
        if (!cancelled) setCodeBehindHints(null);
      });

    return () => {
      cancelled = true;
    };
  }, [workspace, activeTabRelPath, isActiveXaml, showDesigner, gamePreview]);

  // 2. Точечный резолв ТОЛЬКО ключей {Loc ...} текущего .xaml файла + подсказок из .xaml.cs
  const activeLocKeys = useMemo(() => {
    if (!activeTab || !isActiveXaml || !showDesigner || !gamePreview) return [];
    const keys = new Set(extractLocKeysFromText(activeTab.content));
    if (codeBehindHints) {
      if (codeBehindHints.titleText) {
        for (const k of extractLocKeysFromText(codeBehindHints.titleText)) {
          keys.add(k);
        }
      }
      for (const h of Object.values(codeBehindHints.controls)) {
        if (h.text) {
          for (const k of extractLocKeysFromText(h.text)) {
            keys.add(k);
          }
        }
      }
    }
    return Array.from(keys).sort();
  }, [activeTab, isActiveXaml, showDesigner, gamePreview, codeBehindHints]);

  const activeLocKeysSig = useMemo(() => activeLocKeys.join('\u0001'), [activeLocKeys]);

  useEffect(() => {
    if (!showDesigner || !gamePreview || !locIndex?.isReady) return;
    if (previewLocale === 'raw' || activeLocKeys.length === 0) {
      setLocEntries((prev) => (Object.keys(prev).length === 0 ? prev : {}));
      return;
    }

    let cancelled = false;
    api
      .resolveLocalization(previewLocale, activeLocKeys)
      .then((bundle) => {
        if (!cancelled) setLocEntries(bundle.entries);
      })
      .catch((e) => {
        if (!cancelled) reportError('Localization', e);
      });

    return () => {
      cancelled = true;
    };
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [showDesigner, gamePreview, locIndex, previewLocale, activeLocKeysSig, reportError]);

  // 3. Регистрация @font-face ТОЛЬКО в «Игровом виде»
  useEffect(() => {
    const styleId = 'ss14-dynamic-fonts';
    let styleEl = document.getElementById(styleId) as HTMLStyleElement | null;

    if (!showDesigner || !gamePreview || !stylesCatalog || stylesCatalog.fonts.length === 0) {
      if (styleEl) styleEl.textContent = '';
      return;
    }

    if (!styleEl) {
      styleEl = document.createElement('style');
      styleEl.id = styleId;
      document.head.appendChild(styleEl);
    }

    const rules = stylesCatalog.fonts.map((f) => {
      const url = api.getResourceUrl(f.path);
      return `@font-face { font-family: "${f.familyName}"; src: url("${url}"); font-display: swap; }`;
    });
    styleEl.textContent = rules.join('\n');
  }, [showDesigner, gamePreview, stylesCatalog]);

  const handleClearLogs = async () => {
    setUiLogs([]);
    setError(null);
    try {
      await api.clearLogs();
      setBackendLogs([]);
    } catch {
      setBackendLogs([]);
    }
  };

  const loadDirectory = useCallback(async (dirPath: string, filterXaml: boolean) => {
    const nodes = await api.getTree(dirPath, filterXaml);
    childrenMapRef.current = { ...childrenMapRef.current, [dirPath]: nodes };
    setChildrenMap((prev) => ({ ...prev, [dirPath]: nodes }));
    return nodes;
  }, []);

  const scrollTreeToPath = useCallback((relativePath: string) => {
    requestAnimationFrame(() => {
      requestAnimationFrame(() => {
        const container = treeContainerRef.current;
        if (!container) return;
        const selector = `[data-tree-path="${cssEscapeAttr(relativePath)}"]`;
        const el = container.querySelector<HTMLElement>(selector);
        el?.scrollIntoView({ block: 'nearest' });
      });
    });
  }, []);

  const revealPathInTree = useCallback(
    async (relativePath: string, isDirectory = false) => {
      const ancestors = getAncestorDirs(relativePath);
      const missing = ancestors.filter((dir) => !childrenMapRef.current[dir]);

      let loadedEntries: Array<readonly [string, FileNode[]]> = [];
      if (missing.length > 0) {
        try {
          loadedEntries = await Promise.all(
            missing.map(async (dir) => [dir, await api.getTree(dir, onlyXaml)] as const)
          );
          const merged = {
            ...childrenMapRef.current,
            ...Object.fromEntries(loadedEntries),
          };
          childrenMapRef.current = merged;
          setChildrenMap(merged);
        } catch (e) {
          reportError('TreeReveal', e);
          return;
        }
      }

      const dirsToExpand = ancestors.filter((d) => d.length > 0);
      if (dirsToExpand.length > 0) {
        setExpandedDirs((prev) => {
          const next = new Set(prev);
          for (const d of dirsToExpand) next.add(d);
          return next;
        });
      }

      const parentDir = getParentDir(relativePath);
      const mergedParent =
        loadedEntries.find(([dir]) => dir === parentDir)?.[1] ??
        childrenMapRef.current[parentDir];

      const foundNode = mergedParent?.find((n) => n.relativePath === relativePath);
      const fileName = relativePath.split('/').pop() || relativePath;
      const dotIdx = fileName.lastIndexOf('.');

      setFocusedNode(
        foundNode ?? {
          name: fileName,
          relativePath,
          isDirectory,
          extension: !isDirectory && dotIdx >= 0 ? fileName.slice(dotIdx).toLowerCase() : '',
        }
      );
      setSelectedDir(isDirectory ? relativePath : parentDir);
      scrollTreeToPath(relativePath);
    },
    [onlyXaml, reportError, scrollTreeToPath]
  );

  const openWorkspaceByPath = useCallback(
    async (targetPath: string, retryTransient = false) => {
      setError(null);
      try {
        let info: WorkspaceInfo | null = null;
        const maxAttempts = retryTransient ? 8 : 1;
        for (let attempt = 1; attempt <= maxAttempts; attempt++) {
          try {
            info = await api.openWorkspace(targetPath);
            break;
          } catch (e) {
            if (attempt < maxAttempts && isTransientBackendError(e)) {
              setStatus(t('status.waitingBackend'));
              await new Promise((resolve) => setTimeout(resolve, 500));
              continue;
            }
            throw e;
          }
        }
        if (!info) return;
        localStorage.setItem(STORAGE_KEY, info.rootPath);
        clearResourceCaches();
        setWorkspace(info);
        setCatalog(null);
        setCatalogModalOpen(false);
        setCodeBehindModalOpen(false);
        setCodeBehindInitialBinding(null);
        assetsRequestedForRootRef.current = null;
        setGamePreview(false);
        setEditorMode('code');
        setLocIndex(null);
        setLocEntries({});
        setStylesCatalog(null);
        setCodeBehindHints(null);
        setPickerOpen(false);
        setSearchQuery('');
        setSearchResults([]);
        setSearchOpen(false);
        childrenMapRef.current = {};
        setChildrenMap({});
        setExpandedDirs(new Set());
        setSelectedDir('');
        setFocusedNode(null);
        setClipboard(null);
        setContextMenu(null);
        setOpenTabs([]);
        setActiveTabPath(null);
        await loadDirectory('', onlyXaml);
        setStatus(
          info.isSs14Repository
            ? t('status.openedSs14', { name: info.name })
            : t('status.openedGeneric', { name: info.name })
        );
        void refreshBackendLogs();
        void refreshTreeHistory();
        void loadCatalog();
      } catch (e) {
        reportError('OpenWorkspace', e);
      }
    },
    [loadCatalog, loadDirectory, onlyXaml, refreshBackendLogs, refreshTreeHistory, reportError, t]
  );

  useEffect(() => {
    if (didAutoOpenRef.current) return;
    didAutoOpenRef.current = true;
    const saved = localStorage.getItem(STORAGE_KEY);

    const waitForBackend = async (): Promise<boolean> => {
      if (await api.checkHealth()) return true;
      setStatus(t('status.waitingBackend'));
      for (let attempt = 0; attempt < 60; attempt++) {
        await new Promise((resolve) => setTimeout(resolve, 500));
        if (await api.checkHealth()) return true;
      }
      return false;
    };

    void (async () => {
      if (!saved) {
        if (await waitForBackend()) {
          void refreshBackendLogs();
        }
        return;
      }

      const ready = await waitForBackend();
      if (!ready) {
        void openWorkspaceByPath(saved);
        return;
      }

      await openWorkspaceByPath(saved, true);
    })();
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);

  useEffect(() => {
    const onMouseDown = (e: MouseEvent) => {
      if (searchBoxRef.current && !searchBoxRef.current.contains(e.target as Node)) {
        setSearchOpen(false);
      }
    };
    document.addEventListener('mousedown', onMouseDown);
    return () => document.removeEventListener('mousedown', onMouseDown);
  }, []);

  const handleToggleFilter = async (nextOnlyXaml: boolean) => {
    setOnlyXaml(nextOnlyXaml);
    if (!workspace) return;
    setError(null);
    try {
      const dirsToReload = ['', ...Array.from(expandedDirs)];
      const entries = await Promise.all(
        dirsToReload.map(async (dir) => [dir, await api.getTree(dir, nextOnlyXaml)] as const)
      );
      const nextMap = Object.fromEntries(entries);
      childrenMapRef.current = nextMap;
      setChildrenMap(nextMap);
    } catch (e) {
      reportError('Filter', e);
    }
  };

  const handleToggleDir = async (node: FileNode) => {
    const dirPath = node.relativePath;
    setFocusedNode(node);
    setSelectedDir(dirPath);

    const next = new Set(expandedDirs);
    if (next.has(dirPath)) {
      next.delete(dirPath);
      setExpandedDirs(next);
      return;
    }

    setError(null);
    try {
      if (!childrenMap[dirPath]) {
        await loadDirectory(dirPath, onlyXaml);
      }
      next.add(dirPath);
      setExpandedDirs(next);
    } catch (e) {
      reportError('Tree', e);
    }
  };

  const handleSelectFile = async (filePath: string) => {
    setError(null);
    setSearchOpen(false);
    setSearchQuery('');

    const existing = openTabs.find((tab) => tab.relativePath === filePath);
    setEditorMode('code');
    setGamePreview(false);

    if (existing) {
      setActiveTabPath(existing.relativePath);
      setStatus(t('status.openedFile', { path: existing.relativePath }));
      void revealPathInTree(existing.relativePath, false);
      return;
    }

    try {
      const file = await api.readFile(filePath);
      const fileName = file.relativePath.split('/').pop() || file.relativePath;
      const lineEnding: '\r\n' | '\n' = file.content.includes('\r\n') ? '\r\n' : '\n';
      const normalizedContent =
        lineEnding === '\r\n' ? file.content.replace(/\r\n/g, '\n') : file.content;

      setOpenTabs((prev) => {
        if (prev.some((tab) => tab.relativePath === file.relativePath)) {
          return prev;
        }
        return [
          ...prev,
          {
            relativePath: file.relativePath,
            name: fileName,
            content: normalizedContent,
            savedContent: normalizedContent,
            lineEnding,
          },
        ];
      });

      setActiveTabPath(file.relativePath);
      setStatus(t('status.openedFile', { path: file.relativePath }));
      void revealPathInTree(file.relativePath, false);
    } catch (e) {
      reportError('ReadFile', e);
    }
  };

  const handleActivateTab = (tabPath: string) => {
    setActiveTabPath(tabPath);
    void revealPathInTree(tabPath, false);
  };

  const handleCloseTab = (tabPath: string) => {
    const target = openTabs.find((tab) => tab.relativePath === tabPath);
    if (!target) return;

    if (
      target.content !== target.savedContent &&
      !window.confirm(t('editor.confirmCloseTab', { name: target.name }))
    ) {
      return;
    }

    const idx = openTabs.findIndex((tab) => tab.relativePath === tabPath);
    const nextTabs = openTabs.filter((tab) => tab.relativePath !== tabPath);
    setOpenTabs(nextTabs);

    if (activeTabPath === tabPath) {
      const nextActive = nextTabs[Math.min(idx, nextTabs.length - 1)]?.relativePath ?? null;
      setActiveTabPath(nextActive);
      if (nextActive) {
        void revealPathInTree(nextActive, false);
      }
    }
  };

  const handleEditorChange = useCallback((docKey: string, nextValue: string) => {
    setOpenTabs((prev) =>
      prev.map((tab) =>
        tab.relativePath === docKey ? { ...tab, content: nextValue } : tab
      )
    );
  }, []);

  const updateActiveXamlContent = useCallback(
    (nextContent: string) => {
      if (!activeTabPath) return;
      handleEditorChange(activeTabPath, nextContent);
    },
    [activeTabPath, handleEditorChange]
  );

  const handleSelectXamlNode = useCallback(
    (path: string) => {
      setSelectedXamlPath(path);
      if (showCodeEditor && xamlAst) {
        const node = xamlAst.byPath.get(path);
        if (node) {
          codeEditorRef.current?.revealOffset(node.openTagStart);
        }
      }
    },
    [showCodeEditor, xamlAst]
  );

  const handleEditorCursorChange = useCallback(
    (offset: number) => {
      if (!xamlAst?.root) return;
      const hit = findNodeAtOffset(xamlAst.root, offset);
      if (hit) {
        setSelectedXamlPath(hit.path);
      }
    },
    [xamlAst]
  );

  const handleSetXamlAttribute = useCallback(
    (nodePath: string, attrName: string, value: string) => {
      if (!activeTab) return;
      const next = setXamlAttribute(activeTab.content, nodePath, attrName, value);
      if (next !== activeTab.content) {
        updateActiveXamlContent(next);
      }
    },
    [activeTab, updateActiveXamlContent]
  );

  const handleRemoveXamlAttribute = useCallback(
    (nodePath: string, attrName: string) => {
      if (!activeTab) return;
      const next = removeXamlAttribute(activeTab.content, nodePath, attrName);
      if (next !== activeTab.content) {
        updateActiveXamlContent(next);
      }
    },
    [activeTab, updateActiveXamlContent]
  );

  const handleAddXamlControl = useCallback(
    (parentPath: string, controlName: string, controlNamespace: string | null) => {
      if (!activeTab) return;
      const { text, newPath } = insertChildControl(
        activeTab.content,
        parentPath,
        controlName,
        controlNamespace,
        catalog
      );
      if (text !== activeTab.content) {
        updateActiveXamlContent(text);
        setSelectedXamlPath(newPath);
      }
    },
    [activeTab, catalog, updateActiveXamlContent]
  );

  const handleDeleteXamlNode = useCallback(
    (nodePath: string) => {
      if (!activeTab || nodePath === '0') return;
      const { text, fallbackPath } = deleteXamlNode(activeTab.content, nodePath);
      if (text !== activeTab.content) {
        updateActiveXamlContent(text);
        setSelectedXamlPath(fallbackPath ?? '0');
      }
    },
    [activeTab, updateActiveXamlContent]
  );

  const handleDuplicateXamlNode = useCallback(
    (nodePath: string) => {
      if (!activeTab || nodePath === '0') return;
      const { text, newPath } = duplicateXamlNode(activeTab.content, nodePath);
      if (text !== activeTab.content) {
        updateActiveXamlContent(text);
        setSelectedXamlPath(newPath);
      }
    },
    [activeTab, updateActiveXamlContent]
  );

  const handleMoveXamlSibling = useCallback(
    (nodePath: string, direction: -1 | 1) => {
      if (!activeTab || nodePath === '0') return;
      const { text, newPath } = moveXamlNodeSibling(activeTab.content, nodePath, direction);
      if (text !== activeTab.content) {
        updateActiveXamlContent(text);
        setSelectedXamlPath(newPath);
      }
    },
    [activeTab, updateActiveXamlContent]
  );

  const handleReparentXamlNode = useCallback(
    (sourcePath: string, targetParentPath: string) => {
      if (!activeTab) return;
      const { text, newPath } = reparentXamlNode(activeTab.content, sourcePath, targetParentPath);
      if (text !== activeTab.content) {
        updateActiveXamlContent(text);
        setSelectedXamlPath(newPath);
      }
    },
    [activeTab, updateActiveXamlContent]
  );

  const handleDesignerKeyDown = (e: ReactKeyboardEvent<HTMLDivElement>) => {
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

    if ((e.ctrlKey || e.metaKey) && !e.altKey) {
      if (e.code === 'KeyZ') {
        e.preventDefault();
        if (e.shiftKey) codeEditorRef.current?.redo();
        else codeEditorRef.current?.undo();
        return;
      }
      if (e.code === 'KeyY' && !e.shiftKey) {
        e.preventDefault();
        codeEditorRef.current?.redo();
        return;
      }
    }

    if (e.key === 'Delete' && selectedXamlNode && selectedXamlNode.path !== '0') {
      e.preventDefault();
      handleDeleteXamlNode(selectedXamlNode.path);
    }
  };

  const handleSave = useCallback(async (): Promise<boolean> => {
    if (!activeTab || activeTab.content === activeTab.savedContent) return true;
    setError(null);
    const savingPath = activeTab.relativePath;
    const savingContent = activeTab.content;

    try {
      const diskContent =
        activeTab.lineEnding === '\r\n'
          ? savingContent.replace(/\n/g, '\r\n')
          : savingContent;
      await api.writeFile(savingPath, diskContent);
      setOpenTabs((prev) =>
        prev.map((tab) =>
          tab.relativePath === savingPath
            ? { ...tab, savedContent: savingContent }
            : tab
        )
      );
      setStatus(t('status.savedFile', { path: savingPath }));
      void refreshBackendLogs();
      return true;
    } catch (e) {
      reportError('WriteFile', e);
      return false;
    }
  }, [activeTab, refreshBackendLogs, reportError, t]);

  useEffect(() => {
    const onKeyDown = (e: KeyboardEvent) => {
      if ((e.ctrlKey || e.metaKey) && e.code === 'KeyS') {
        e.preventDefault();
        void handleSave();
        return;
      }
      if ((e.ctrlKey || e.metaKey) && e.code === 'KeyP') {
        e.preventDefault();
        if (workspace) {
          setSearchOpen(true);
          searchInputRef.current?.focus();
        }
      }
    };
    window.addEventListener('keydown', onKeyDown);
    return () => window.removeEventListener('keydown', onKeyDown);
  }, [workspace, handleSave]);

  const handleOpenCodeBehindModal = (
    binding: { controlName: string; eventName: string } | null = null
  ) => {
    if (!activeTab || !isActiveXaml) return;
    setCodeBehindInitialBinding(binding);
    setCodeBehindModalOpen(true);
  };

  const handleCodeBehindApplied = async (
    csRelativePath: string,
    diskContent: string,
    created: boolean
  ) => {
    setCodeBehindModalOpen(false);
    setCodeBehindInitialBinding(null);

    const lineEnding: '\r\n' | '\n' = diskContent.includes('\r\n') ? '\r\n' : '\n';
    const normalizedContent =
      lineEnding === '\r\n' ? diskContent.replace(/\r\n/g, '\n') : diskContent;
    const fileName = csRelativePath.split('/').pop() || csRelativePath;

    if (created) {
      const parentDir = getParentDir(csRelativePath);
      try {
        await loadDirectory(parentDir, onlyXaml);
      } catch {
        // ignore tree reload error
      }
    }

    setOpenTabs((prev) => {
      const exists = prev.some((tab) => tab.relativePath === csRelativePath);
      if (exists) {
        return prev.map((tab) =>
          tab.relativePath === csRelativePath
            ? {
                ...tab,
                content: normalizedContent,
                savedContent: normalizedContent,
                lineEnding,
              }
            : tab
        );
      }
      return [
        ...prev,
        {
          relativePath: csRelativePath,
          name: fileName,
          content: normalizedContent,
          savedContent: normalizedContent,
          lineEnding,
        },
      ];
    });

    setActiveTabPath(csRelativePath);
    setStatus(
      created
        ? t('status.codeBehindCreated', { path: csRelativePath })
        : t('status.codeBehindUpdated', { path: csRelativePath })
    );
    void revealPathInTree(csRelativePath, false);
    void refreshBackendLogs();
  };

  const handleCreateXaml = async (targetDirOverride?: string) => {
    if (!workspace) return;
    const targetDir = targetDirOverride ?? selectedDir;
    const targetLabel = targetDir || t('sidebar.rootLabel');
    const fileName = window.prompt(t('editor.createPrompt', { dir: targetLabel }));
    if (!fileName) return;

    setError(null);
    try {
      const created = await api.createXaml(targetDir, fileName);
      await loadDirectory(targetDir, onlyXaml);
      if (targetDir) {
        setExpandedDirs((prev) => new Set(prev).add(targetDir));
      }
      await handleSelectFile(created.relativePath);
      setStatus(t('status.createdFile', { path: created.relativePath }));
      void refreshBackendLogs();
      void refreshTreeHistory();
    } catch (e) {
      reportError('CreateXaml', e);
    }
  };

  const handleCopyNode = (node: FileNode) => {
    setClipboard({
      relativePath: node.relativePath,
      name: node.name,
      isDirectory: node.isDirectory,
      mode: 'copy',
    });
    setStatus(t('status.copied', { name: node.name }));
  };

  const handleCutNode = (node: FileNode) => {
    setClipboard({
      relativePath: node.relativePath,
      name: node.name,
      isDirectory: node.isDirectory,
      mode: 'cut',
    });
    setStatus(t('status.cut', { name: node.name }));
  };

  const handlePaste = async (targetDir: string) => {
    if (!clipboard) return;
    setError(null);

    try {
      const res = await api.pasteEntry(
        clipboard.relativePath,
        targetDir,
        clipboard.mode === 'cut'
      );

      const oldParent = getParentDir(res.oldRelativePath);
      const dirsToReload = new Set<string>([targetDir]);
      if (res.moved) {
        dirsToReload.add(oldParent);
      }

      await Promise.all(
        Array.from(dirsToReload).map((dir) => loadDirectory(dir, onlyXaml))
      );

      if (targetDir) {
        setExpandedDirs((prev) => new Set(prev).add(targetDir));
      }

      if (res.moved) {
        const oldPath = res.oldRelativePath;
        const newPath = res.created.relativePath;
        const oldPrefix = `${oldPath}/`;

        setOpenTabs((prev) =>
          prev.map((tab) => {
            if (tab.relativePath === oldPath) {
              return { ...tab, relativePath: newPath, name: res.created.name };
            }
            if (res.created.isDirectory && tab.relativePath.startsWith(oldPrefix)) {
              const updatedRel = `${newPath}/${tab.relativePath.slice(oldPrefix.length)}`;
              return { ...tab, relativePath: updatedRel };
            }
            return tab;
          })
        );

        setActiveTabPath((prev) => {
          if (!prev) return prev;
          if (prev === oldPath) return newPath;
          if (res.created.isDirectory && prev.startsWith(oldPrefix)) {
            return `${newPath}/${prev.slice(oldPrefix.length)}`;
          }
          return prev;
        });

        setClipboard(null);
      }

      setFocusedNode(res.created);
      setSelectedDir(res.created.isDirectory ? res.created.relativePath : targetDir);
      scrollTreeToPath(res.created.relativePath);
      setStatus(t('status.pasted', { path: res.created.relativePath }));
      void refreshBackendLogs();
      void refreshTreeHistory();
    } catch (e) {
      reportError('Paste', e);
    }
  };

  const handleDeleteNode = async (node: FileNode) => {
    const confirmMsg = node.isDirectory
      ? t('explorer.confirmDeleteFolder', { name: node.name })
      : t('explorer.confirmDeleteFile', { name: node.name });

    if (!window.confirm(confirmMsg)) return;

    setError(null);
    try {
      await api.deleteEntry(node.relativePath);

      const deletedPath = node.relativePath;
      const deletedPrefix = `${deletedPath}/`;
      const matchesDeleted = (p: string) =>
        p === deletedPath || (node.isDirectory && p.startsWith(deletedPrefix));

      setOpenTabs((prev) => {
        const nextTabs = prev.filter((tab) => !matchesDeleted(tab.relativePath));
        setActiveTabPath((currActive) => {
          if (!currActive || !matchesDeleted(currActive)) return currActive;
          return nextTabs[0]?.relativePath ?? null;
        });
        return nextTabs;
      });

      if (clipboard && matchesDeleted(clipboard.relativePath)) {
        setClipboard(null);
      }

      if (focusedNode && matchesDeleted(focusedNode.relativePath)) {
        setFocusedNode(null);
      }

      const parentDir = getParentDir(deletedPath);
      await loadDirectory(parentDir, onlyXaml);

      if (node.isDirectory) {
        setExpandedDirs((prev) => {
          const next = new Set<string>();
          for (const d of prev) {
            if (!matchesDeleted(d)) next.add(d);
          }
          return next;
        });

        setChildrenMap((prev) => {
          const next: Record<string, FileNode[]> = {};
          for (const [k, v] of Object.entries(prev)) {
            if (!matchesDeleted(k)) next[k] = v;
          }
          childrenMapRef.current = next;
          return next;
        });
      }

      setStatus(t('status.deleted', { path: deletedPath }));
      void refreshBackendLogs();
      void refreshTreeHistory();
    } catch (e) {
      reportError('Delete', e);
    }
  };

  const applyTreeHistoryResult = async (res: TreeHistoryResult) => {
    setTreeHistory(res.history);

    await Promise.all(
      res.affectedDirectories.map((dir) => loadDirectory(dir, onlyXaml))
    );

    const oldPath = res.removedRelativePath;
    const newPath = res.activeRelativePath;

    if (oldPath && newPath) {
      const oldPrefix = `${oldPath}/`;
      const newName = newPath.split('/').pop() || newPath;
      const wasOpenAtOldPath =
        !res.activeIsDirectory &&
        openTabs.some((tab) => tab.relativePath === oldPath);

      setOpenTabs((prev) =>
        prev.map((tab) => {
          if (tab.relativePath === oldPath) {
            return { ...tab, relativePath: newPath, name: newName };
          }
          if (res.activeIsDirectory && tab.relativePath.startsWith(oldPrefix)) {
            return {
              ...tab,
              relativePath: `${newPath}/${tab.relativePath.slice(oldPrefix.length)}`,
            };
          }
          return tab;
        })
      );

      setActiveTabPath((prev) => {
        if (!prev) return prev;
        if (prev === oldPath) return newPath;
        if (res.activeIsDirectory && prev.startsWith(oldPrefix)) {
          return `${newPath}/${prev.slice(oldPrefix.length)}`;
        }
        return prev;
      });

      if (!res.activeIsDirectory) {
        if (wasOpenAtOldPath) {
          setActiveTabPath(newPath);
          void revealPathInTree(newPath, false);
        } else {
          await handleSelectFile(newPath);
        }
      } else {
        void revealPathInTree(newPath, true);
      }
    } else if (newPath) {
      if (!res.activeIsDirectory) {
        await handleSelectFile(newPath);
      } else {
        void revealPathInTree(newPath, true);
      }
    } else if (oldPath) {
      const oldPrefix = `${oldPath}/`;
      const matchesRemoved = (p: string) =>
        p === oldPath || (res.removedIsDirectory && p.startsWith(oldPrefix));

      setOpenTabs((prev) => {
        const nextTabs = prev.filter((tab) => !matchesRemoved(tab.relativePath));
        setActiveTabPath((currActive) => {
          if (!currActive || !matchesRemoved(currActive)) return currActive;
          return nextTabs[0]?.relativePath ?? null;
        });
        return nextTabs;
      });

      if (focusedNode && matchesRemoved(focusedNode.relativePath)) {
        setFocusedNode(null);
      }

      if (res.removedIsDirectory) {
        setExpandedDirs((prev) => {
          const next = new Set<string>();
          for (const d of prev) {
            if (!matchesRemoved(d)) next.add(d);
          }
          return next;
        });
        setChildrenMap((prev) => {
          const next: Record<string, FileNode[]> = {};
          for (const [k, v] of Object.entries(prev)) {
            if (!matchesRemoved(k)) next[k] = v;
          }
          childrenMapRef.current = next;
          return next;
        });
      }
    }

    const labelPath = newPath ?? oldPath ?? '';
    setStatus(
      res.action === 'undo'
        ? t('status.undone', { path: labelPath })
        : t('status.redone', { path: labelPath })
    );
    void refreshBackendLogs();
  };

  const handleTreeUndo = async () => {
    if (!workspace || !treeHistory.canUndo || treeHistoryBusyRef.current) return;
    treeHistoryBusyRef.current = true;
    setError(null);
    try {
      const res = await api.undoTree();
      await applyTreeHistoryResult(res);
    } catch (e) {
      reportError('TreeUndo', e);
      void refreshTreeHistory();
    } finally {
      treeHistoryBusyRef.current = false;
    }
  };

  const handleTreeRedo = async () => {
    if (!workspace || !treeHistory.canRedo || treeHistoryBusyRef.current) return;
    treeHistoryBusyRef.current = true;
    setError(null);
    try {
      const res = await api.redoTree();
      await applyTreeHistoryResult(res);
    } catch (e) {
      reportError('TreeRedo', e);
      void refreshTreeHistory();
    } finally {
      treeHistoryBusyRef.current = false;
    }
  };

  const handleCopyPath = async (node: FileNode, relative: boolean) => {
    if (!workspace) return;
    const text = relative
      ? node.relativePath
      : joinWorkspacePath(workspace.rootPath, node.relativePath);
    try {
      await navigator.clipboard.writeText(text);
      setStatus(t('status.copiedPath', { path: text }));
    } catch (e) {
      reportError('Clipboard', e);
    }
  };

  const handleRevealInExplorer = async (node: FileNode) => {
    setError(null);
    try {
      await api.revealInExplorer(node.relativePath);
    } catch (e) {
      reportError('RevealInExplorer', e);
    }
  };

  const handleTreeContextMenu = (e: ReactMouseEvent, node: FileNode) => {
    e.preventDefault();
    e.stopPropagation();
    setFocusedNode(node);
    setSelectedDir(node.isDirectory ? node.relativePath : getParentDir(node.relativePath));
    setContextMenu({ x: e.clientX, y: e.clientY, node });
  };

  const handleTreeBgContextMenu = (e: ReactMouseEvent) => {
    if (!workspace) return;
    e.preventDefault();
    setSelectedDir('');
    setContextMenu({ x: e.clientX, y: e.clientY, node: null });
  };

  const handleTreeKeyDown = (e: ReactKeyboardEvent<HTMLDivElement>) => {
    if (!workspace) return;

    if (e.key === 'Delete' && focusedNode) {
      e.preventDefault();
      void handleDeleteNode(focusedNode);
      return;
    }

    if ((e.ctrlKey || e.metaKey) && !e.altKey) {
      if (e.code === 'KeyZ') {
        e.preventDefault();
        e.stopPropagation();
        if (e.shiftKey) {
          void handleTreeRedo();
        } else {
          void handleTreeUndo();
        }
      } else if (e.code === 'KeyY') {
        e.preventDefault();
        e.stopPropagation();
        void handleTreeRedo();
      } else if (e.code === 'KeyC' && focusedNode) {
        e.preventDefault();
        handleCopyNode(focusedNode);
      } else if (e.code === 'KeyX' && focusedNode) {
        e.preventDefault();
        handleCutNode(focusedNode);
      } else if (e.code === 'KeyV' && clipboard) {
        e.preventDefault();
        const targetDir = focusedNode
          ? focusedNode.isDirectory
            ? focusedNode.relativePath
            : getParentDir(focusedNode.relativePath)
          : selectedDir;
        void handlePaste(targetDir);
      }
    }
  };

  const contextMenuItems = useMemo((): ContextMenuItem[] => {
    if (!contextMenu) return [];
    const node = contextMenu.node;

    if (!node) {
      return [
        {
          id: 'new-xaml-root',
          label: t('ctx.newXaml'),
          onClick: () => void handleCreateXaml(''),
        },
        {
          id: 'paste-root',
          label: t('ctx.paste'),
          shortcut: 'Ctrl+V',
          disabled: !clipboard,
          onClick: () => void handlePaste(''),
        },
      ];
    }

    const pasteDir = node.isDirectory ? node.relativePath : getParentDir(node.relativePath);
    const items: ContextMenuItem[] = [];

    if (node.isDirectory) {
      items.push(
        {
          id: 'new-xaml',
          label: t('ctx.newXaml'),
          onClick: () => void handleCreateXaml(node.relativePath),
        },
        { id: 'sep-0', separator: true }
      );
    }

    items.push(
      {
        id: 'cut',
        label: t('ctx.cut'),
        shortcut: 'Ctrl+X',
        onClick: () => handleCutNode(node),
      },
      {
        id: 'copy',
        label: t('ctx.copy'),
        shortcut: 'Ctrl+C',
        onClick: () => handleCopyNode(node),
      },
      {
        id: 'paste',
        label: t('ctx.paste'),
        shortcut: 'Ctrl+V',
        disabled: !clipboard,
        onClick: () => void handlePaste(pasteDir),
      },
      { id: 'sep-1', separator: true },
      {
        id: 'copy-path',
        label: t('ctx.copyPath'),
        onClick: () => void handleCopyPath(node, false),
      },
      {
        id: 'copy-rel-path',
        label: t('ctx.copyRelativePath'),
        onClick: () => void handleCopyPath(node, true),
      },
      {
        id: 'reveal',
        label: t('ctx.revealInExplorer'),
        onClick: () => void handleRevealInExplorer(node),
      },
      { id: 'sep-2', separator: true },
      {
        id: 'delete',
        label: t('ctx.delete'),
        shortcut: 'Delete',
        danger: true,
        onClick: () => void handleDeleteNode(node),
      }
    );

    return items;
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [contextMenu, clipboard, workspace, t]);

  useEffect(() => {
    if (!workspace || !searchOpen) return;

    const controller = new AbortController();
    setSearchLoading(true);

    const timer = setTimeout(async () => {
      try {
        const items = await api.searchFiles(searchQuery, onlyXaml, 60, controller.signal);
        setSearchResults(items);
        setSearchActiveIdx(0);
      } catch (e) {
        if (e instanceof DOMException && e.name === 'AbortError') return;
        reportError('Search', e);
      } finally {
        if (!controller.signal.aborted) {
          setSearchLoading(false);
        }
      }
    }, 60);

    return () => {
      clearTimeout(timer);
      controller.abort();
    };
  }, [workspace, searchOpen, searchQuery, onlyXaml, reportError]);

  return (
    <div className="app-shell">
      <header className="titlebar">
        <div className="titlebar-left">
          <span className="brand">{t('app.brand')}</span>
          <button
            className="titlebar-btn"
            onClick={() => setPickerOpen(true)}
            title={t('titlebar.openFolderTooltip')}
          >
            {t('titlebar.openFolder')}
          </button>
        </div>

        <div className="command-center" ref={searchBoxRef}>
          <input
            ref={searchInputRef}
            className="command-input"
            type="text"
            disabled={!workspace}
            value={searchQuery}
            onFocus={() => {
              if (workspace) setSearchOpen(true);
            }}
            onChange={(e) => {
              setSearchQuery(e.target.value);
              if (workspace) setSearchOpen(true);
            }}
            onKeyDown={(e) => {
              if (e.key === 'Escape') {
                setSearchOpen(false);
                searchInputRef.current?.blur();
              } else if (e.key === 'ArrowDown' && searchResults.length > 0) {
                e.preventDefault();
                setSearchActiveIdx((i) => Math.min(searchResults.length - 1, i + 1));
              } else if (e.key === 'ArrowUp' && searchResults.length > 0) {
                e.preventDefault();
                setSearchActiveIdx((i) => Math.max(0, i - 1));
              } else if (e.key === 'Enter' && searchResults.length > 0) {
                const chosen = searchResults[searchActiveIdx] ?? searchResults[0];
                if (chosen) void handleSelectFile(chosen.relativePath);
              }
            }}
            placeholder={
              workspace
                ? t('search.placeholder', { name: workspace.name })
                : t('search.placeholderEmpty')
            }
          />

          {searchOpen && workspace && (
            <div className="quick-open-dropdown">
              {searchLoading && searchResults.length === 0 ? (
                <div className="search-empty">{t('search.searching')}</div>
              ) : searchResults.length === 0 ? (
                <div className="search-empty">{t('search.noResults')}</div>
              ) : (
                searchResults.map((item, idx) => (
                  <div
                    key={item.relativePath}
                    className={`search-item ${idx === searchActiveIdx ? 'active' : ''}`}
                    onMouseEnter={() => setSearchActiveIdx(idx)}
                    onClick={() => void handleSelectFile(item.relativePath)}
                  >
                    <span className="search-item-name">{item.name}</span>
                    <span className="search-item-path">{item.relativePath}</span>
                  </div>
                ))
              )}
            </div>
          )}
        </div>

        <div className="titlebar-right">
          {activeTab && (
            <button
              className={`titlebar-btn ${isDirty ? 'accent' : ''}`}
              disabled={!isDirty}
              onClick={() => void handleSave()}
            >
              {t('titlebar.save')}
            </button>
          )}
        </div>
      </header>

      <div className="main-layout">
        <aside className="sidebar" style={{ width: `${sidebarWidth}px` }}>
          <div className="sidebar-title">
            <div className="sidebar-left-group">
              <button
                className="icon-btn"
                disabled={!workspace || !treeHistory.canUndo}
                onClick={() => void handleTreeUndo()}
                title={
                  treeHistory.undoDescription
                    ? t('sidebar.undoTooltip', { desc: treeHistory.undoDescription })
                    : t('sidebar.undoEmpty')
                }
              >
                ↶
              </button>
              <button
                className="icon-btn"
                disabled={!workspace || !treeHistory.canRedo}
                onClick={() => void handleTreeRedo()}
                title={
                  treeHistory.redoDescription
                    ? t('sidebar.redoTooltip', { desc: treeHistory.redoDescription })
                    : t('sidebar.redoEmpty')
                }
              >
                ↷
              </button>
              <span className="sidebar-heading">{t('sidebar.explorer')}</span>
            </div>

            <div className="sidebar-actions">
              <label className="filter-toggle" title={t('sidebar.onlyXamlTooltip')}>
                <input
                  type="checkbox"
                  checked={onlyXaml}
                  onChange={(e) => void handleToggleFilter(e.target.checked)}
                />
                XAML
              </label>
              <button
                className="icon-btn"
                disabled={!workspace}
                onClick={() => void handleCreateXaml()}
                title={t('sidebar.createXamlTooltip', {
                  dir: selectedDir || t('sidebar.rootLabel'),
                })}
              >
                +
              </button>
            </div>
          </div>

          {workspace && (
            <div className="workspace-root-row" title={workspace.rootPath}>
              ▾ {workspace.name.toUpperCase()}
            </div>
          )}

          <div
            ref={treeContainerRef}
            className="tree-container"
            tabIndex={0}
            onKeyDown={handleTreeKeyDown}
            onContextMenu={handleTreeBgContextMenu}
          >
            {workspace ? (
              <FileTree
                parentPath=""
                depth={0}
                childrenMap={childrenMap}
                expandedDirs={expandedDirs}
                focusedPath={focusedNode?.relativePath ?? null}
                cutPath={clipboard?.mode === 'cut' ? clipboard.relativePath : null}
                emptyLabel={t('tree.empty')}
                onToggleDir={(node) => void handleToggleDir(node)}
                onSelectFile={(node) => void handleSelectFile(node.relativePath)}
                onContextMenu={handleTreeContextMenu}
              />
            ) : (
              <div className="empty-sidebar">
                <p>{t('sidebar.noFolder')}</p>
                <button className="primary-btn" onClick={() => setPickerOpen(true)}>
                  {t('sidebar.openFolderBtn')}
                </button>
              </div>
            )}
          </div>
        </aside>

        <div
          className={`panel-resizer ${activeResizer === 'sidebar' ? 'resizing' : ''}`}
          onMouseDown={(e) => startPanelResize('sidebar', e)}
          onDoubleClick={() => {
            setSidebarWidth(SIDEBAR_DEFAULT_WIDTH);
            localStorage.setItem(SIDEBAR_WIDTH_KEY, String(SIDEBAR_DEFAULT_WIDTH));
          }}
        />

        <main className="editor-pane">
          <div className="editor-content-area">
            {activeTab ? (
              <>
                <div className="tabs-bar">
                  <div className="tabs-list">
                    {openTabs.map((tab) => {
                      const tabActive = tab.relativePath === activeTabPath;
                      const tabDirty = tab.content !== tab.savedContent;
                      return (
                        <div
                          key={tab.relativePath}
                          className={`tab ${tabActive ? 'active' : ''}`}
                          title={tab.relativePath}
                          onClick={() => handleActivateTab(tab.relativePath)}
                          onMouseDown={(e) => {
                            if (e.button === 1) {
                              e.preventDefault();
                              handleCloseTab(tab.relativePath);
                            }
                          }}
                        >
                          <span className="tab-name">{tab.name}</span>
                          {tabDirty && (
                            <span className="dirty-dot" title={t('editor.unsavedTooltip')}>
                              ●
                            </span>
                          )}
                          <button
                            className="tab-close"
                            title={t('editor.closeTabTooltip')}
                            onClick={(e) => {
                              e.stopPropagation();
                              handleCloseTab(tab.relativePath);
                            }}
                          >
                            ×
                          </button>
                        </div>
                      );
                    })}
                  </div>

                  {(xamlErrorCount > 0 || xamlWarningCount > 0) && (
                    <span
                      className={xamlErrorCount > 0 ? 'xml-error' : 'xml-warning'}
                      title={xamlDiagnostics[0]?.message}
                    >
                      {xamlErrorCount > 0 && t('diag.errors', { count: xamlErrorCount })}
                      {xamlErrorCount > 0 && xamlWarningCount > 0 && ' · '}
                      {xamlWarningCount > 0 && t('diag.warnings', { count: xamlWarningCount })}
                      {xamlDiagnostics[0]
                        ? ` — L${xamlDiagnostics[0].line}: ${xamlDiagnostics[0].message}`
                        : ''}
                    </span>
                  )}

                  {isActiveXaml && showDesigner && (
                    <div className="panel-toggles">
                      <button
                        type="button"
                        className={`panel-toggle-btn ${outlineVisible ? 'active' : ''}`}
                        onClick={() => setOutlineVisible(!outlineVisible)}
                        title={t('mode.toggleOutline')}
                      >
                        {t('mode.toggleOutline')}
                      </button>
                      <button
                        type="button"
                        className={`panel-toggle-btn ${inspectorVisible ? 'active' : ''}`}
                        onClick={() => setInspectorVisible(!inspectorVisible)}
                        title={t('mode.toggleInspector')}
                      >
                        {t('mode.toggleInspector')}
                      </button>
                    </div>
                  )}

                  {isActiveXaml && (
                    <button
                      type="button"
                      className="panel-toggle-btn cb-open-btn"
                      onClick={() => handleOpenCodeBehindModal(null)}
                      title={t('codebehind.btnTooltip')}
                    >
                      {t('codebehind.btnLabel')}
                    </button>
                  )}

                  {isActiveXaml && (
                    <div className="mode-switcher">
                      <button
                        type="button"
                        className={`mode-btn ${editorMode === 'code' ? 'active' : ''}`}
                        onClick={() => setEditorMode('code')}
                      >
                        {t('mode.code')}
                      </button>
                      <button
                        type="button"
                        className={`mode-btn ${editorMode === 'split' ? 'active' : ''}`}
                        onClick={() => setEditorMode('split')}
                      >
                        {t('mode.split')}
                      </button>
                      <button
                        type="button"
                        className={`mode-btn ${editorMode === 'design' ? 'active' : ''}`}
                        onClick={() => setEditorMode('design')}
                      >
                        {t('mode.design')}
                      </button>
                    </div>
                  )}
                </div>

                <div className="breadcrumbs">
                  {activeTab.relativePath.split('/').join(' › ')}
                </div>

                <div
                  className={`workspace-body mode-${effectiveMode}`}
                  tabIndex={-1}
                  onKeyDown={showDesigner ? handleDesignerKeyDown : undefined}
                >
                  {showDesigner && outlineVisible && (
                    <>
                      <XamlOutline
                        root={xamlAst?.root ?? null}
                        selectedPath={selectedXamlNode?.path ?? null}
                        catalog={catalog}
                        style={{ width: `${outlineWidth}px` }}
                        t={t}
                        onSelect={handleSelectXamlNode}
                        onAddControl={handleAddXamlControl}
                        onDelete={handleDeleteXamlNode}
                        onDuplicate={handleDuplicateXamlNode}
                        onMoveSibling={handleMoveXamlSibling}
                        onReparent={handleReparentXamlNode}
                        onClose={() => setOutlineVisible(false)}
                      />
                      <div
                        className={`panel-resizer ${activeResizer === 'outline' ? 'resizing' : ''}`}
                        onMouseDown={(e) => startPanelResize('outline', e)}
                        onDoubleClick={() => {
                          setOutlineWidth(OUTLINE_DEFAULT_WIDTH);
                          localStorage.setItem(OUTLINE_WIDTH_KEY, String(OUTLINE_DEFAULT_WIDTH));
                        }}
                      />
                    </>
                  )}

                  <div ref={centerSplitRef} className="editor-center-split">
                    <CodeEditor
                      ref={codeEditorRef}
                      docKey={activeTab.relativePath}
                      value={activeTab.content}
                      openTabKeys={openTabKeys}
                      catalog={catalog}
                      diagnostics={xamlDiagnostics}
                      visible={showCodeEditor}
                      style={
                        effectiveMode === 'split'
                          ? { flex: `${splitRatio} 1 0%`, minWidth: '140px' }
                          : { flex: '1 1 0%', minWidth: '0' }
                      }
                      onChange={handleEditorChange}
                      onCursorChange={isActiveXaml && showDesigner ? handleEditorCursorChange : undefined}
                    />

                    {effectiveMode === 'split' && (
                      <div
                        className={`panel-resizer ${activeResizer === 'split' ? 'resizing' : ''}`}
                        onMouseDown={(e) => startPanelResize('split', e)}
                        onDoubleClick={() => {
                          setSplitRatio(SPLIT_DEFAULT_RATIO);
                          localStorage.setItem(SPLIT_RATIO_KEY, String(SPLIT_DEFAULT_RATIO));
                        }}
                      />
                    )}

                    {showDesigner && (
                      <XamlCanvas
                        docKey={activeTab.relativePath}
                        root={xamlAst?.root ?? null}
                        selectedPath={selectedXamlNode?.path ?? null}
                        catalog={catalog}
                        locEntries={locEntries}
                        availableLocales={locIndex?.availableLocales ?? []}
                        previewLocale={previewLocale}
                        onChangePreviewLocale={setPreviewLocale}
                        stylesCatalog={stylesCatalog}
                        codeBehindHints={codeBehindHints}
                        activeThemeName={activeThemeName}
                        onChangeThemeName={setActiveThemeName}
                        gamePreview={gamePreview}
                        onChangeGamePreview={setGamePreview}
                        style={
                          effectiveMode === 'split'
                            ? { flex: `${1 - splitRatio} 1 0%`, minWidth: '140px' }
                            : { flex: '1 1 0%', minWidth: '0' }
                        }
                        t={t}
                        onSelect={handleSelectXamlNode}
                      />
                    )}
                  </div>

                  {showDesigner && inspectorVisible && (
                    <>
                      <div
                        className={`panel-resizer ${activeResizer === 'inspector' ? 'resizing' : ''}`}
                        onMouseDown={(e) => startPanelResize('inspector', e)}
                        onDoubleClick={() => {
                          setInspectorWidth(INSPECTOR_DEFAULT_WIDTH);
                          localStorage.setItem(INSPECTOR_WIDTH_KEY, String(INSPECTOR_DEFAULT_WIDTH));
                        }}
                      />
                      <PropertyInspector
                        node={selectedXamlNode}
                        parentNode={selectedXamlParentNode}
                        catalog={catalog}
                        locale={locale}
                        style={{ width: `${inspectorWidth}px` }}
                        t={t}
                        onSetAttribute={handleSetXamlAttribute}
                        onRemoveAttribute={handleRemoveXamlAttribute}
                        onWireEvent={(controlName, eventName) =>
                          handleOpenCodeBehindModal({ controlName, eventName })
                        }
                        onClose={() => setInspectorVisible(false)}
                      />
                    </>
                  )}
                </div>
              </>
            ) : (
              <div className="editor-welcome">
                <div className="welcome-title">{t('app.title')}</div>
                <div className="welcome-hint">{t('editor.welcomeHint')}</div>
              </div>
            )}
          </div>

          {logPanelOpen && (
            <LogPanel
              logs={allLogs}
              t={t}
              onRefresh={() => void refreshBackendLogs()}
              onClear={() => void handleClearLogs()}
              onClose={() => setLogPanelOpen(false)}
            />
          )}
        </main>
      </div>

      <footer className="statusbar">
        <div className="status-left">
          <button
            className={`status-btn ${errorCount > 0 ? 'has-errors' : ''}`}
            onClick={() => {
              const next = !logPanelOpen;
              setLogPanelOpen(next);
              if (next) void refreshBackendLogs();
            }}
            title={t('status.logsTooltip')}
          >
            ⊗ {errorCount} | {t('status.logsBtn', { count: allLogs.length })}
          </button>
          <span className={`status-text ${error ? 'status-error' : ''}`}>
            {error ? error : status || t('status.selectFolder')}
          </span>
        </div>
        <div className="status-right">
          {selectedDir && <span>{selectedDir}</span>}
          {workspace && (
            <button
              className={`status-btn ${locIndex?.error || stylesCatalog?.error ? 'has-errors' : ''}`}
              disabled={assetsScanning}
              onClick={() => void handleRescanAssets()}
              title={t('status.assetsTooltip')}
            >
              {assetsScanning
                ? t('status.assetsScanning')
                : t('status.assetsReady', {
                    loc: locIndex?.totalKeysCount ?? 0,
                    rules: stylesCatalog?.rulesCount ?? 0,
                  })}
            </button>
          )}
          {workspace && (
            <button
              className={`status-btn ${catalog?.raw.error ? 'has-errors' : ''}`}
              onClick={() => setCatalogModalOpen(true)}
              title={t('status.roslynTooltip')}
            >
              {catalogScanning
                ? t('status.roslynScanning')
                : catalog?.raw.error
                  ? t('status.roslynError')
                  : t('status.roslynReady', { count: catalog?.raw.controlsCount ?? 0 })}
            </button>
          )}
          <button
            className="status-btn"
            onClick={() => setLocale(locale === 'en' ? 'ru' : 'en')}
            title="Switch language (EN / RU)"
          >
            {locale.toUpperCase()}
          </button>
          <span>UTF-8</span>
        </div>
      </footer>

      {pickerOpen && (
        <FolderPickerModal
          initialPath={workspace?.rootPath}
          t={t}
          onSelect={(path) => void openWorkspaceByPath(path)}
          onClose={() => setPickerOpen(false)}
        />
      )}

      {catalogModalOpen && (
        <CatalogModal
          catalog={catalog}
          scanning={catalogScanning}
          t={t}
          onRescan={() => void handleRescanCatalog()}
          onClose={() => setCatalogModalOpen(false)}
        />
      )}

      {codeBehindModalOpen && activeTab && isActiveXaml && (
        <CodeBehindModal
          xamlRelativePath={activeTab.relativePath}
          xamlContent={activeTab.content}
          initialBinding={codeBehindInitialBinding}
          t={t}
          onBeforeApply={handleSave}
          onApplied={(csPath, content, created) =>
            void handleCodeBehindApplied(csPath, content, created)
          }
          onClose={() => {
            setCodeBehindModalOpen(false);
            setCodeBehindInitialBinding(null);
          }}
        />
      )}

      {contextMenu && (
        <ContextMenu
          x={contextMenu.x}
          y={contextMenu.y}
          items={contextMenuItems}
          onClose={() => setContextMenu(null)}
        />
      )}
    </div>
  );
}
