import { forwardRef, useEffect, useImperativeHandle, useRef, type CSSProperties } from 'react';
import { EditorState, type ChangeSpec } from '@codemirror/state';
import {
  drawSelection,
  EditorView,
  highlightActiveLine,
  keymap,
  lineNumbers,
} from '@codemirror/view';
import {
  defaultKeymap,
  history,
  historyKeymap,
  indentWithTab,
  redo,
  selectAll,
  undo,
} from '@codemirror/commands';
import { autocompletion, completionKeymap } from '@codemirror/autocomplete';
import { forceLinting, lintGutter, linter, type Diagnostic } from '@codemirror/lint';
import { indentUnit, StreamLanguage } from '@codemirror/language';
import { csharp } from '@codemirror/legacy-modes/mode/clike';
import { xml } from '@codemirror/lang-xml';
import { oneDark } from '@codemirror/theme-one-dark';
import type { XamlDiagnostic } from '../types';
import { completeXaml } from '../utils/xamlAutocomplete';
import type { ResolvedCatalog } from '../utils/xamlCatalog';

export interface CodeEditorHandle {
  undo: () => boolean;
  redo: () => boolean;
  revealOffset: (offset: number) => void;
}

interface CodeEditorProps {
  value: string;
  docKey: string;
  openTabKeys: string[];
  catalog: ResolvedCatalog | null;
  diagnostics: XamlDiagnostic[];
  visible?: boolean;
  style?: CSSProperties;
  onChange: (docKey: string, value: string) => void;
  onCursorChange?: (offset: number) => void;
}

interface CachedTabState {
  state: EditorState;
  scrollTop: number;
  scrollLeft: number;
}

function getLanguageExtension(filePath: string) {
  const lower = filePath.toLowerCase();
  if (lower.endsWith('.cs')) {
    return StreamLanguage.define(csharp);
  }
  if (lower.endsWith('.xaml') || lower.endsWith('.xml')) {
    return xml();
  }
  return [];
}

function writeTextToClipboard(text: string, view: EditorView): void {
  const fallbackCopy = () => {
    const ta = document.createElement('textarea');
    ta.value = text;
    ta.style.position = 'fixed';
    ta.style.top = '-9999px';
    ta.style.left = '-9999px';
    ta.setAttribute('readonly', '');
    document.body.appendChild(ta);
    ta.select();
    try {
      document.execCommand('copy');
    } finally {
      document.body.removeChild(ta);
      view.focus();
    }
  };

  if (navigator.clipboard && window.isSecureContext) {
    navigator.clipboard.writeText(text).catch(fallbackCopy);
  } else {
    fallbackCopy();
  }
}

function extractCopyText(state: EditorState): string {
  const nonEmpty = state.selection.ranges.filter((r) => !r.empty);
  if (nonEmpty.length > 0) {
    return nonEmpty.map((r) => state.sliceDoc(r.from, r.to)).join('\n');
  }

  const seenLines = new Set<number>();
  const lines: string[] = [];
  for (const r of state.selection.ranges) {
    const line = state.doc.lineAt(r.head);
    if (!seenLines.has(line.number)) {
      seenLines.add(line.number);
      lines.push(line.text + '\n');
    }
  }
  return lines.join('');
}

function extractCutData(state: EditorState): { text: string; changes: ChangeSpec[] } {
  const nonEmpty = state.selection.ranges.filter((r) => !r.empty);
  if (nonEmpty.length > 0) {
    return {
      text: nonEmpty.map((r) => state.sliceDoc(r.from, r.to)).join('\n'),
      changes: nonEmpty.map((r) => ({ from: r.from, to: r.to, insert: '' })),
    };
  }

  const lineNums = Array.from(
    new Set(state.selection.ranges.map((r) => state.doc.lineAt(r.head).number))
  ).sort((a, b) => a - b);

  const lineNumSet = new Set(lineNums);
  const textParts: string[] = [];
  const changes: ChangeSpec[] = [];

  for (const num of lineNums) {
    const line = state.doc.line(num);
    textParts.push(line.text + '\n');

    let from = line.from;
    let to = line.to;
    if (to < state.doc.length) {
      to += 1;
    } else if (from > 0 && !lineNumSet.has(num - 1)) {
      from -= 1;
    }

    changes.push({ from, to, insert: '' });
  }

  return { text: textParts.join(''), changes };
}

export const CodeEditor = forwardRef<CodeEditorHandle, CodeEditorProps>(function CodeEditor(
  {
    value,
    docKey,
    openTabKeys,
    catalog,
    diagnostics,
    visible = true,
    style,
    onChange,
    onCursorChange,
  },
  ref
) {
  const containerRef = useRef<HTMLDivElement | null>(null);
  const viewRef = useRef<EditorView | null>(null);
  const cacheRef = useRef(new Map<string, CachedTabState>());
  const activeDocKeyRef = useRef<string>(docKey);
  const isExternalSyncRef = useRef(false);
  const onChangeRef = useRef(onChange);
  const onCursorChangeRef = useRef(onCursorChange);
  const openTabKeysRef = useRef<Set<string>>(new Set(openTabKeys));
  const catalogRef = useRef<ResolvedCatalog | null>(catalog);
  const diagnosticsRef = useRef<XamlDiagnostic[]>(diagnostics);

  onChangeRef.current = onChange;
  onCursorChangeRef.current = onCursorChange;
  openTabKeysRef.current = new Set(openTabKeys);
  catalogRef.current = catalog;
  diagnosticsRef.current = diagnostics;

  useImperativeHandle(
    ref,
    () => ({
      undo() {
        const view = viewRef.current;
        return view ? undo(view) : false;
      },
      redo() {
        const view = viewRef.current;
        return view ? redo(view) : false;
      },
      revealOffset(offset: number) {
        const view = viewRef.current;
        if (!view) return;
        const clamped = Math.max(0, Math.min(offset, view.state.doc.length));
        view.dispatch({
          selection: { anchor: clamped },
          effects: EditorView.scrollIntoView(clamped, { y: 'center' }),
        });
      },
    }),
    []
  );

  const createEditorState = (fileKey: string, docText: string) => {
    const isXaml = fileKey.toLowerCase().endsWith('.xaml');

    const xamlExtensions = isXaml
      ? [
          lintGutter(),
          linter(
            (view): Diagnostic[] => {
              const docLen = view.state.doc.length;
              return diagnosticsRef.current.map((d) => {
                const from = Math.max(0, Math.min(d.from, docLen));
                const to = Math.max(from, Math.min(d.to, docLen));
                return {
                  from,
                  to,
                  severity: d.severity,
                  message: d.message,
                  source: 'SS14 XAML',
                  actions: d.quickFix
                    ? [
                        {
                          name: d.quickFix.label,
                          apply(editorView, aFrom, aTo) {
                            editorView.dispatch({
                              changes: { from: aFrom, to: aTo, insert: d.quickFix!.replacement },
                            });
                          },
                        },
                      ]
                    : undefined,
                };
              });
            },
            { delay: 80 }
          ),
          autocompletion({
            override: [(ctx) => completeXaml(ctx, catalogRef.current)],
          }),
        ]
      : [];

    return EditorState.create({
      doc: docText,
      extensions: [
        lineNumbers(),
        drawSelection(),
        highlightActiveLine(),
        history(),
        indentUnit.of('    '),
        getLanguageExtension(fileKey),
        oneDark,
        ...xamlExtensions,
        keymap.of([...completionKeymap, indentWithTab, ...defaultKeymap, ...historyKeymap]),
        EditorView.domEventHandlers({
          keydown(e, view) {
            if (!(e.ctrlKey || e.metaKey) || e.altKey) return false;

            if (e.code === 'KeyC' && !e.shiftKey) {
              e.preventDefault();
              const text = extractCopyText(view.state);
              writeTextToClipboard(text, view);
              return true;
            }
            if (e.code === 'KeyX' && !e.shiftKey) {
              e.preventDefault();
              const { text, changes } = extractCutData(view.state);
              writeTextToClipboard(text, view);
              if (changes.length > 0) {
                view.dispatch({ changes, userEvent: 'delete.cut' });
              }
              return true;
            }
            if (e.code === 'KeyA' && !e.shiftKey) {
              e.preventDefault();
              return selectAll(view);
            }
            if (e.code === 'KeyZ') {
              e.preventDefault();
              return e.shiftKey ? redo(view) : undo(view);
            }
            if (e.code === 'KeyY' && !e.shiftKey) {
              e.preventDefault();
              return redo(view);
            }

            return false;
          },
        }),
        EditorView.lineWrapping,
        EditorView.updateListener.of((update) => {
          if (update.docChanged && !isExternalSyncRef.current) {
            onChangeRef.current(activeDocKeyRef.current, update.state.doc.toString());
          }
          if (update.selectionSet && update.view.hasFocus && !isExternalSyncRef.current) {
            onCursorChangeRef.current?.(update.state.selection.main.head);
          }
        }),
      ],
    });
  };

  useEffect(() => {
    if (!containerRef.current) return;

    activeDocKeyRef.current = docKey;
    const view = new EditorView({
      state: createEditorState(docKey, value),
      parent: containerRef.current,
    });

    viewRef.current = view;
    const cache = cacheRef.current;

    return () => {
      view.destroy();
      viewRef.current = null;
      cache.clear();
    };
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);

  useEffect(() => {
    const view = viewRef.current;
    if (!view) return;

    const prevKey = activeDocKeyRef.current;
    if (prevKey === docKey) return;

    if (openTabKeysRef.current.has(prevKey)) {
      cacheRef.current.set(prevKey, {
        state: view.state,
        scrollTop: view.scrollDOM.scrollTop,
        scrollLeft: view.scrollDOM.scrollLeft,
      });
    }

    activeDocKeyRef.current = docKey;
    const cached = cacheRef.current.get(docKey);
    if (cached) {
      view.setState(cached.state);
      requestAnimationFrame(() => {
        if (viewRef.current === view && activeDocKeyRef.current === docKey) {
          view.scrollDOM.scrollTop = cached.scrollTop;
          view.scrollDOM.scrollLeft = cached.scrollLeft;
        }
      });
    } else {
      view.setState(createEditorState(docKey, value));
      view.scrollDOM.scrollTop = 0;
      view.scrollDOM.scrollLeft = 0;
    }
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [docKey]);

  // Двусторонняя синхронизация: применяем внешние правки (из инспектора/холста/дерева) через минимальный diff
  useEffect(() => {
    const view = viewRef.current;
    if (!view || activeDocKeyRef.current !== docKey) return;

    const currentDoc = view.state.doc.toString();
    if (currentDoc === value) return;

    let start = 0;
    const minLen = Math.min(currentDoc.length, value.length);
    while (start < minLen && currentDoc.charCodeAt(start) === value.charCodeAt(start)) {
      start++;
    }

    let endOld = currentDoc.length;
    let endNew = value.length;
    while (
      endOld > start &&
      endNew > start &&
      currentDoc.charCodeAt(endOld - 1) === value.charCodeAt(endNew - 1)
    ) {
      endOld--;
      endNew--;
    }

    isExternalSyncRef.current = true;
    try {
      view.dispatch({
        changes: { from: start, to: endOld, insert: value.slice(start, endNew) },
      });
    } finally {
      isExternalSyncRef.current = false;
    }
  }, [value, docKey]);

  useEffect(() => {
    if (visible && viewRef.current) {
      viewRef.current.requestMeasure();
    }
  }, [visible]);

  useEffect(() => {
    const view = viewRef.current;
    if (!view || !activeDocKeyRef.current.toLowerCase().endsWith('.xaml')) return;
    forceLinting(view);
  }, [diagnostics, catalog, docKey]);

  useEffect(() => {
    const openSet = new Set(openTabKeys);
    for (const key of Array.from(cacheRef.current.keys())) {
      if (!openSet.has(key)) {
        cacheRef.current.delete(key);
      }
    }
  }, [openTabKeys]);

  return <div ref={containerRef} style={style} className={`cm-host ${visible ? '' : 'is-hidden'}`} />;
});
