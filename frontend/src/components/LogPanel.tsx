import { useState, type KeyboardEvent } from 'react';
import type { TranslationKey } from '../i18n/translations';
import type { LogEntry } from '../types';

interface LogPanelProps {
  logs: LogEntry[];
  t: (key: TranslationKey, params?: Record<string, string | number>) => string;
  onRefresh: () => void;
  onClear: () => void;
  onClose: () => void;
}

function formatLogEntry(entry: LogEntry): string {
  const head = `[${entry.timestamp}] [${entry.level.toUpperCase()}] [${entry.source}] ${entry.message}`;
  return entry.details ? `${head}\n${entry.details}` : head;
}

export function LogPanel({ logs, t, onRefresh, onClear, onClose }: LogPanelProps) {
  const [selectedId, setSelectedId] = useState<string | null>(null);
  const [copiedTarget, setCopiedTarget] = useState<string | null>(null);

  const selectedEntry = logs.find((l) => l.id === selectedId) ?? null;

  const copyText = async (text: string, targetKey: string) => {
    await navigator.clipboard.writeText(text);
    setCopiedTarget(targetKey);
    setTimeout(() => {
      setCopiedTarget((curr) => (curr === targetKey ? null : curr));
    }, 1500);
  };

  const handleCopyAll = async () => {
    const text = logs.map(formatLogEntry).join('\n');
    await copyText(text || '(empty)', 'all');
  };

  const handleCopySelected = async () => {
    if (!selectedEntry) return;
    await copyText(formatLogEntry(selectedEntry), 'selected');
  };

  const handleKeyDown = (e: KeyboardEvent<HTMLElement>) => {
    if (logs.length === 0) return;

    if ((e.ctrlKey || e.metaKey) && e.code === 'KeyC') {
      const manualSelection = window.getSelection()?.toString();
      if (!manualSelection && selectedEntry) {
        e.preventDefault();
        void copyText(formatLogEntry(selectedEntry), selectedEntry.id);
      }
      return;
    }

    if (e.key === 'ArrowDown' || e.key === 'ArrowUp') {
      e.preventDefault();
      const idx = logs.findIndex((l) => l.id === selectedId);
      if (e.key === 'ArrowDown') {
        const nextIdx = idx < 0 ? 0 : Math.min(logs.length - 1, idx + 1);
        setSelectedId(logs[nextIdx].id);
      } else {
        const prevIdx = idx < 0 ? logs.length - 1 : Math.max(0, idx - 1);
        setSelectedId(logs[prevIdx].id);
      }
    }
  };

  return (
    <section className="log-panel" tabIndex={0} onKeyDown={handleKeyDown}>
      <div className="log-panel-header">
        <span className="log-panel-tab">{t('logs.title', { count: logs.length })}</span>
        <div className="log-panel-actions">
          <button className="panel-btn" onClick={onRefresh}>
            {t('logs.refresh')}
          </button>
          <button
            className="panel-btn"
            disabled={!selectedEntry}
            onClick={() => void handleCopySelected()}
          >
            {copiedTarget === 'selected' ? t('logs.copied') : t('logs.copySelected')}
          </button>
          <button className="panel-btn" onClick={() => void handleCopyAll()}>
            {copiedTarget === 'all' ? t('logs.copied') : t('logs.copyAll')}
          </button>
          <button className="panel-btn" onClick={onClear}>
            {t('logs.clear')}
          </button>
          <button className="panel-btn" onClick={onClose}>
            ✕
          </button>
        </div>
      </div>

      <div className="log-panel-body">
        {logs.length === 0 ? (
          <div className="log-empty">{t('logs.empty')}</div>
        ) : (
          logs.map((entry) => {
            const isSelected = entry.id === selectedId;
            return (
              <div
                key={entry.id}
                className={`log-row log-${entry.level} ${isSelected ? 'selected' : ''}`}
                onClick={() => setSelectedId(entry.id)}
              >
                <div className="log-line">
                  <span className="log-time">{entry.timestamp}</span>
                  <span className={`log-badge badge-${entry.level}`}>
                    {entry.level.toUpperCase()}
                  </span>
                  <span className="log-source">[{entry.source}]</span>
                  <span className="log-msg">{entry.message}</span>
                  <button
                    className="log-row-copy"
                    onClick={(e) => {
                      e.stopPropagation();
                      setSelectedId(entry.id);
                      void copyText(formatLogEntry(entry), entry.id);
                    }}
                  >
                    {copiedTarget === entry.id ? t('logs.copied') : t('logs.copyRow')}
                  </button>
                </div>
                {entry.details && <pre className="log-details">{entry.details}</pre>}
              </div>
            );
          })
        )}
      </div>
    </section>
  );
}