import { useEffect, useMemo, useState } from 'react';
import { api } from '../api';
import type { TranslationKey } from '../i18n/translations';
import type {
  CodeBehindEventBinding,
  CodeBehindHandlerStyle,
  CodeBehindInspectResult,
  CodeBehindPreviewResult,
  CodeBehindTabTitle,
} from '../types';

interface CodeBehindModalProps {
  xamlRelativePath: string;
  xamlContent: string;
  initialBinding?: { controlName: string; eventName: string } | null;
  t: (key: TranslationKey, params?: Record<string, string | number>) => string;
  onBeforeApply?: () => Promise<boolean>;
  onApplied: (csRelativePath: string, content: string, created: boolean) => void;
  onClose: () => void;
}

interface DiffLine {
  kind: 'same' | 'add' | 'del';
  oldLine: number | null;
  newLine: number | null;
  text: string;
}

function computeLineDiff(originalText: string, generatedText: string): DiffLine[] {
  const oldLines = originalText ? originalText.replace(/\r\n/g, '\n').split('\n') : [];
  const newLines = generatedText ? generatedText.replace(/\r\n/g, '\n').split('\n') : [];

  if (oldLines.length === 0) {
    return newLines.map((text, idx) => ({
      kind: 'add',
      oldLine: null,
      newLine: idx + 1,
      text,
    }));
  }

  // Для очень больших файлов используем линейное сравнение по общему префиксу/суффиксу
  if (oldLines.length * newLines.length > 250_000) {
    const out: DiffLine[] = [];
    let prefix = 0;
    const minLen = Math.min(oldLines.length, newLines.length);
    while (prefix < minLen && oldLines[prefix] === newLines[prefix]) {
      out.push({ kind: 'same', oldLine: prefix + 1, newLine: prefix + 1, text: oldLines[prefix] });
      prefix++;
    }
    let suffix = 0;
    while (
      suffix < oldLines.length - prefix &&
      suffix < newLines.length - prefix &&
      oldLines[oldLines.length - 1 - suffix] === newLines[newLines.length - 1 - suffix]
    ) {
      suffix++;
    }
    for (let i = prefix; i < oldLines.length - suffix; i++) {
      out.push({ kind: 'del', oldLine: i + 1, newLine: null, text: oldLines[i] });
    }
    for (let j = prefix; j < newLines.length - suffix; j++) {
      out.push({ kind: 'add', oldLine: null, newLine: j + 1, text: newLines[j] });
    }
    for (let k = 0; k < suffix; k++) {
      const oi = oldLines.length - suffix + k;
      const ni = newLines.length - suffix + k;
      out.push({ kind: 'same', oldLine: oi + 1, newLine: ni + 1, text: newLines[ni] });
    }
    return out;
  }

  const m = oldLines.length;
  const n = newLines.length;
  const dp: Uint32Array[] = Array.from({ length: m + 1 }, () => new Uint32Array(n + 1));

  for (let i = m - 1; i >= 0; i--) {
    const row = dp[i];
    const nextRow = dp[i + 1];
    for (let j = n - 1; j >= 0; j--) {
      if (oldLines[i] === newLines[j]) {
        row[j] = nextRow[j + 1] + 1;
      } else {
        row[j] = nextRow[j] >= row[j + 1] ? nextRow[j] : row[j + 1];
      }
    }
  }

  const result: DiffLine[] = [];
  let i = 0;
  let j = 0;
  while (i < m && j < n) {
    if (oldLines[i] === newLines[j]) {
      result.push({ kind: 'same', oldLine: i + 1, newLine: j + 1, text: oldLines[i] });
      i++;
      j++;
    } else if (dp[i + 1][j] >= dp[i][j + 1]) {
      result.push({ kind: 'del', oldLine: i + 1, newLine: null, text: oldLines[i] });
      i++;
    } else {
      result.push({ kind: 'add', oldLine: null, newLine: j + 1, text: newLines[j] });
      j++;
    }
  }
  while (i < m) {
    result.push({ kind: 'del', oldLine: i + 1, newLine: null, text: oldLines[i] });
    i++;
  }
  while (j < n) {
    result.push({ kind: 'add', oldLine: null, newLine: j + 1, text: newLines[j] });
    j++;
  }
  return result;
}

const STYLE_STORAGE_KEY = 'ss14_xaml_editor_cb_handler_style';

export function CodeBehindModal({
  xamlRelativePath,
  xamlContent,
  initialBinding,
  t,
  onBeforeApply,
  onApplied,
  onClose,
}: CodeBehindModalProps) {
  const [inspect, setInspect] = useState<CodeBehindInspectResult | null>(null);
  const [loadingInspect, setLoadingInspect] = useState(true);
  const [error, setError] = useState<string | null>(null);

  const [namespaceInput, setNamespaceInput] = useState('');
  const [classNameInput, setClassNameInput] = useState('');
  const [handlerStyle, setHandlerStyleState] = useState<CodeBehindHandlerStyle>(() => {
    const saved = localStorage.getItem(STYLE_STORAGE_KEY);
    return saved === 'event' || saved === 'method' ? saved : 'method';
  });

  const [selectedEvents, setSelectedEvents] = useState<Set<string>>(() => {
    if (initialBinding) {
      return new Set([`${initialBinding.controlName}::${initialBinding.eventName}`]);
    }
    return new Set();
  });

  const [selectedTabs, setSelectedTabs] = useState<Set<string>>(new Set());
  const [tabLocKeys, setTabLocKeys] = useState<Record<string, string>>({});

  const [eventFilter, setEventFilter] = useState('');
  const [onlyPrimary, setOnlyPrimary] = useState(true);
  const [previewMode, setPreviewMode] = useState<'diff' | 'full'>('diff');

  const [preview, setPreview] = useState<CodeBehindPreviewResult | null>(null);
  const [loadingPreview, setLoadingPreview] = useState(false);
  const [applying, setApplying] = useState(false);

  const setHandlerStyle = (next: CodeBehindHandlerStyle) => {
    localStorage.setItem(STYLE_STORAGE_KEY, next);
    setHandlerStyleState(next);
  };

  useEffect(() => {
    let cancelled = false;
    setLoadingInspect(true);
    setError(null);

    api
      .inspectCodeBehind(xamlRelativePath, xamlContent)
      .then((res) => {
        if (cancelled) return;
        setInspect(res);
        setNamespaceInput(res.namespaceName);
        setClassNameInput(res.className);

        const initTabKeys: Record<string, string> = {};
        for (const tab of res.tabs) {
          initTabKeys[tab.controlName] = tab.suggestedLocKey;
        }
        setTabLocKeys(initTabKeys);

        if (initialBinding) {
          const match = res.events.find(
            (ev) =>
              ev.controlName === initialBinding.controlName &&
              ev.eventName === initialBinding.eventName
          );
          if (match) {
            if (!match.isPrimary) {
              setOnlyPrimary(false);
            }
            if (match.isAlreadySubscribed) {
              setSelectedEvents(new Set());
            } else {
              setSelectedEvents(new Set([`${match.controlName}::${match.eventName}`]));
            }
          }
        }
      })
      .catch((e) => {
        if (!cancelled) {
          setError(e instanceof Error ? e.message : String(e));
        }
      })
      .finally(() => {
        if (!cancelled) setLoadingInspect(false);
      });

    return () => {
      cancelled = true;
    };
  }, [xamlRelativePath, xamlContent, initialBinding]);

  const bindingsPayload = useMemo((): CodeBehindEventBinding[] => {
    const list: CodeBehindEventBinding[] = [];
    for (const key of selectedEvents) {
      const idx = key.indexOf('::');
      if (idx <= 0) continue;
      list.push({
        controlName: key.slice(0, idx),
        eventName: key.slice(idx + 2),
      });
    }
    return list;
  }, [selectedEvents]);

  const tabTitlesPayload = useMemo((): CodeBehindTabTitle[] => {
    const list: CodeBehindTabTitle[] = [];
    for (const ctrlName of selectedTabs) {
      const locKey = (tabLocKeys[ctrlName] ?? '').trim();
      if (locKey) {
        list.push({ controlName: ctrlName, locKey });
      }
    }
    return list;
  }, [selectedTabs, tabLocKeys]);

  // Автоматический предпросмотр при любом изменении настроек
  useEffect(() => {
    if (!inspect || inspect.hasSyntaxErrors) {
      setPreview(null);
      return;
    }

    let cancelled = false;
    setLoadingPreview(true);
    setError(null);

    const timer = setTimeout(() => {
      api
        .previewCodeBehind({
          xamlRelativePath,
          xamlContent,
          handlerStyle,
          bindings: bindingsPayload,
          tabTitles: tabTitlesPayload,
          namespaceOverride: !inspect.csExists ? namespaceInput : undefined,
          classNameOverride: !inspect.csExists ? classNameInput : undefined,
        })
        .then((res) => {
          if (!cancelled) setPreview(res);
        })
        .catch((e) => {
          if (!cancelled) {
            setPreview(null);
            setError(e instanceof Error ? e.message : String(e));
          }
        })
        .finally(() => {
          if (!cancelled) setLoadingPreview(false);
        });
    }, 120);

    return () => {
      cancelled = true;
      clearTimeout(timer);
    };
  }, [
    inspect,
    xamlRelativePath,
    xamlContent,
    handlerStyle,
    bindingsPayload,
    tabTitlesPayload,
    namespaceInput,
    classNameInput,
  ]);

  const filteredEvents = useMemo(() => {
    if (!inspect) return [];
    const q = eventFilter.trim().toLowerCase();
    return inspect.events.filter((ev) => {
      const key = `${ev.controlName}::${ev.eventName}`;
      if (onlyPrimary && !ev.isPrimary && !ev.isAlreadySubscribed && !selectedEvents.has(key)) {
        return false;
      }
      if (!q) return true;
      return (
        ev.controlName.toLowerCase().includes(q) ||
        ev.controlType.toLowerCase().includes(q) ||
        ev.eventName.toLowerCase().includes(q)
      );
    });
  }, [inspect, eventFilter, onlyPrimary, selectedEvents]);

  const diffLines = useMemo(() => {
    if (!preview) return [];
    return computeLineDiff(preview.originalContent, preview.generatedContent);
  }, [preview]);

  const toggleEvent = (controlName: string, eventName: string) => {
    const key = `${controlName}::${eventName}`;
    setSelectedEvents((prev) => {
      const next = new Set(prev);
      if (next.has(key)) next.delete(key);
      else next.add(key);
      return next;
    });
  };

  const toggleTab = (controlName: string) => {
    setSelectedTabs((prev) => {
      const next = new Set(prev);
      if (next.has(controlName)) next.delete(controlName);
      else next.add(controlName);
      return next;
    });
  };

  const handleApply = async () => {
    if (!inspect || !preview || applying) return;
    if (inspect.csExists && !preview.hasChanges) return;

    setApplying(true);
    setError(null);
    try {
      if (onBeforeApply) {
        const saved = await onBeforeApply();
        if (!saved) return;
      }

      const res = await api.applyCodeBehind({
        xamlRelativePath,
        xamlContent,
        handlerStyle,
        bindings: bindingsPayload,
        tabTitles: tabTitlesPayload,
        namespaceOverride: !inspect.csExists ? namespaceInput : undefined,
        classNameOverride: !inspect.csExists ? classNameInput : undefined,
      });
      onApplied(res.csRelativePath, res.content, res.created);
    } catch (e) {
      setError(e instanceof Error ? e.message : String(e));
    } finally {
      setApplying(false);
    }
  };

  const canApply =
    Boolean(inspect) &&
    Boolean(preview) &&
    !inspect?.hasSyntaxErrors &&
    !loadingPreview &&
    !applying &&
    (!inspect?.csExists || Boolean(preview?.hasChanges));

  return (
    <div className="modal-backdrop" onClick={onClose}>
      <div className="modal-window codebehind-modal" onClick={(e) => e.stopPropagation()}>
        <div className="modal-header">
          <div className="cb-header-left">
            <span>{t('codebehind.modalTitle')}</span>
            {inspect && (
              <span className={`cb-badge ${inspect.csExists ? 'cb-badge-patch' : 'cb-badge-new'}`}>
                {inspect.csExists ? t('codebehind.badgePatch') : t('codebehind.badgeNew')}
              </span>
            )}
          </div>
          <button className="icon-btn" onClick={onClose}>
            ×
          </button>
        </div>

        {loadingInspect ? (
          <div className="cb-loading">{t('codebehind.loading')}</div>
        ) : (
          <div className="cb-body">
            <div className="cb-left">
              {inspect && (
                <>
                  <div className="cb-meta-grid">
                    <label className="cb-meta-label">{t('codebehind.namespace')}</label>
                    <input
                      type="text"
                      className="inspector-input"
                      value={namespaceInput}
                      disabled={inspect.csExists}
                      onChange={(e) => setNamespaceInput(e.target.value)}
                    />
                    <label className="cb-meta-label">{t('codebehind.className')}</label>
                    <input
                      type="text"
                      className="inspector-input"
                      value={classNameInput}
                      disabled={inspect.csExists}
                      onChange={(e) => setClassNameInput(e.target.value)}
                    />
                    <span className="cb-meta-label">{t('codebehind.baseType')}</span>
                    <span className="cb-meta-static">{inspect.baseTypeName}</span>
                  </div>

                  <div className="cb-style-row">
                    <span className="cb-meta-label">{t('codebehind.styleLabel')}</span>
                    <div className="mode-switcher">
                      <button
                        type="button"
                        className={`mode-btn ${handlerStyle === 'method' ? 'active' : ''}`}
                        onClick={() => setHandlerStyle('method')}
                      >
                        {t('codebehind.styleMethod')}
                      </button>
                      <button
                        type="button"
                        className={`mode-btn ${handlerStyle === 'event' ? 'active' : ''}`}
                        onClick={() => setHandlerStyle('event')}
                      >
                        {t('codebehind.styleEvent')}
                      </button>
                    </div>
                  </div>

                  <div className="cb-section-head">
                    <span>{t('codebehind.eventsHeader', { count: filteredEvents.length })}</span>
                    <label className="filter-toggle">
                      <input
                        type="checkbox"
                        checked={onlyPrimary}
                        onChange={(e) => setOnlyPrimary(e.target.checked)}
                      />
                      {t('codebehind.onlyPrimary')}
                    </label>
                  </div>

                  <input
                    type="text"
                    className="catalog-search cb-filter"
                    placeholder={t('codebehind.filterEvents')}
                    value={eventFilter}
                    onChange={(e) => setEventFilter(e.target.value)}
                  />

                  <div className="cb-events-list">
                    {filteredEvents.length === 0 ? (
                      <div className="cb-empty">{t('codebehind.noNamedControls')}</div>
                    ) : (
                      filteredEvents.map((ev) => {
                        const key = `${ev.controlName}::${ev.eventName}`;
                        const checked = selectedEvents.has(key);
                        return (
                          <label
                            key={key}
                            className={`cb-event-item ${ev.isAlreadySubscribed ? 'is-subscribed' : ''} ${
                              checked ? 'is-checked' : ''
                            }`}
                          >
                            <input
                              type="checkbox"
                              disabled={ev.isAlreadySubscribed}
                              checked={ev.isAlreadySubscribed || checked}
                              onChange={() => toggleEvent(ev.controlName, ev.eventName)}
                            />
                            <div className="cb-event-info">
                              <div className="cb-event-top">
                                <span className="cb-ctrl-name">{ev.controlName}</span>
                                <span className="cb-dot">.</span>
                                <span className="prop-event">{ev.eventName}</span>
                                {ev.isAlreadySubscribed && (
                                  <span className="cb-sub-badge">{t('codebehind.subscribedBadge')}</span>
                                )}
                              </div>
                              <div className="cb-event-meta">
                                {ev.controlType} · {ev.handlerType}
                              </div>
                            </div>
                          </label>
                        );
                      })
                    )}
                  </div>

                  {inspect.tabs.length > 0 && (
                    <div className="cb-tabs-section">
                      <div className="cb-section-head">
                        <span>{t('codebehind.tabsHeader')}</span>
                      </div>
                      <div className="cb-tabs-list">
                        {inspect.tabs.map((tab) => {
                          const checked = selectedTabs.has(tab.controlName);
                          return (
                            <div key={tab.controlName} className="cb-tab-row">
                              <label className="cb-tab-check">
                                <input
                                  type="checkbox"
                                  disabled={tab.isAlreadySetInCode}
                                  checked={tab.isAlreadySetInCode || checked}
                                  onChange={() => toggleTab(tab.controlName)}
                                />
                                <span className="cb-ctrl-name">{tab.controlName}</span>
                                {tab.isAlreadySetInCode && (
                                  <span className="cb-sub-badge">{t('codebehind.tabSetInCode')}</span>
                                )}
                              </label>
                              {!tab.isAlreadySetInCode && (
                                <input
                                  type="text"
                                  className="inspector-input"
                                  value={tabLocKeys[tab.controlName] ?? ''}
                                  onChange={(e) =>
                                    setTabLocKeys((prev) => ({
                                      ...prev,
                                      [tab.controlName]: e.target.value,
                                    }))
                                  }
                                />
                              )}
                            </div>
                          );
                        })}
                      </div>
                    </div>
                  )}
                </>
              )}
            </div>

            <div className="cb-right">
              <div className="cb-preview-bar">
                <span className="cb-preview-path">
                  {t('codebehind.previewHeader', { path: inspect?.csRelativePath ?? '' })}
                </span>
                <div className="mode-switcher">
                  <button
                    type="button"
                    className={`mode-btn ${previewMode === 'diff' ? 'active' : ''}`}
                    onClick={() => setPreviewMode('diff')}
                  >
                    {t('codebehind.previewDiff')}
                  </button>
                  <button
                    type="button"
                    className={`mode-btn ${previewMode === 'full' ? 'active' : ''}`}
                    onClick={() => setPreviewMode('full')}
                  >
                    {t('codebehind.previewFull')}
                  </button>
                </div>
              </div>

              {inspect?.hasSyntaxErrors && inspect.syntaxError && (
                <div className="picker-error">{inspect.syntaxError}</div>
              )}

              {error && <div className="picker-error">{error}</div>}

              {preview && (
                <div className="cb-summary-bar">
                  {preview.addedUsings.length > 0 && (
                    <span className="cb-chip">
                      {t('codebehind.summaryUsings', { count: preview.addedUsings.length })}
                    </span>
                  )}
                  {preview.addedSubscriptions.length > 0 && (
                    <span className="cb-chip">
                      {t('codebehind.summaryBindings', { count: preview.addedSubscriptions.length })}
                    </span>
                  )}
                  {preview.addedMembers.length > 0 && (
                    <span className="cb-chip">
                      {t('codebehind.summaryMembers', { count: preview.addedMembers.length })}
                    </span>
                  )}
                  {preview.skippedDuplicates.length > 0 && (
                    <span className="cb-chip cb-chip-warn">
                      {t('codebehind.summarySkipped', { count: preview.skippedDuplicates.length })}
                    </span>
                  )}
                  {preview.warnings.map((w, idx) => (
                    <span key={idx} className="cb-chip cb-chip-warn">
                      {w}
                    </span>
                  ))}
                </div>
              )}

              <div className="cb-code-view">
                {!preview ? (
                  <div className="cb-empty">
                    {loadingPreview ? t('codebehind.loading') : t('codebehind.noChanges')}
                  </div>
                ) : inspect?.csExists && !preview.hasChanges ? (
                  <div className="cb-empty">{t('codebehind.noChanges')}</div>
                ) : previewMode === 'diff' ? (
                  <div className="cb-diff-lines">
                    {diffLines.map((line, idx) => (
                      <div key={idx} className={`cb-diff-line cb-diff-${line.kind}`}>
                        <span className="cb-diff-num">{line.newLine ?? ''}</span>
                        <span className="cb-diff-sign">
                          {line.kind === 'add' ? '+' : line.kind === 'del' ? '−' : ' '}
                        </span>
                        <span className="cb-diff-text">{line.text || ' '}</span>
                      </div>
                    ))}
                  </div>
                ) : (
                  <pre className="cb-full-pre">{preview.generatedContent}</pre>
                )}
              </div>
            </div>
          </div>
        )}

        <div className="modal-footer">
          <button className="panel-btn" onClick={onClose}>
            {t('codebehind.cancel')}
          </button>
          <button
            className="titlebar-btn accent"
            disabled={!canApply}
            onClick={() => void handleApply()}
          >
            {applying
              ? t('codebehind.applying')
              : inspect?.csExists
                ? t('codebehind.applyPatch')
                : t('codebehind.applyCreate')}
          </button>
        </div>
      </div>
    </div>
  );
}
