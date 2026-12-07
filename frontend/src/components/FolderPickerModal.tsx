import { useCallback, useEffect, useState } from 'react';
import { api } from '../api';
import type { TranslationKey } from '../i18n/translations';
import type { FsBrowseResult } from '../types';

interface FolderPickerModalProps {
  initialPath?: string;
  t: (key: TranslationKey, params?: Record<string, string | number>) => string;
  onSelect: (fullPath: string) => void;
  onClose: () => void;
}

export function FolderPickerModal({
  initialPath,
  t,
  onSelect,
  onClose,
}: FolderPickerModalProps) {
  const [data, setData] = useState<FsBrowseResult | null>(null);
  const [pathInput, setPathInput] = useState(initialPath || '');
  const [error, setError] = useState<string | null>(null);
  const [loading, setLoading] = useState(false);

  const loadPath = useCallback(async (target?: string) => {
    setLoading(true);
    setError(null);
    try {
      const res = await api.browseFs(target);
      setData(res);
      setPathInput(res.currentPath);
    } catch (e) {
      setError(e instanceof Error ? e.message : String(e));
    } finally {
      setLoading(false);
    }
  }, []);

  useEffect(() => {
    void loadPath(initialPath || undefined);
  }, [initialPath, loadPath]);

  useEffect(() => {
    const onKeyDown = (e: KeyboardEvent) => {
      if (e.key === 'Escape') onClose();
    };
    window.addEventListener('keydown', onKeyDown);
    return () => window.removeEventListener('keydown', onKeyDown);
  }, [onClose]);

  const handleGoUp = () => {
    if (!data?.canGoUp) return;
    void loadPath(data.parentPath ?? '');
  };

  return (
    <div className="modal-backdrop" onMouseDown={onClose}>
      <div className="modal-window" onMouseDown={(e) => e.stopPropagation()}>
        <div className="modal-header">
          <span>{t('picker.title')}</span>
          <button className="icon-btn" onClick={onClose}>✕</button>
        </div>

        <div className="picker-nav">
          <button
            className="panel-btn"
            disabled={!data?.canGoUp || loading}
            onClick={handleGoUp}
          >
            ↑ {t('picker.up')}
          </button>
          <button
            className="panel-btn"
            disabled={loading}
            onClick={() => void loadPath('')}
          >
            {t('picker.drives')}
          </button>
          <input
            className="picker-path-input"
            type="text"
            value={pathInput}
            onChange={(e) => setPathInput(e.target.value)}
            onKeyDown={(e) => e.key === 'Enter' && void loadPath(pathInput)}
          />
          <button className="panel-btn" onClick={() => void loadPath(pathInput)}>
            {t('picker.go')}
          </button>
        </div>

        {error && <div className="picker-error">{error}</div>}

        <div className="picker-list">
          {data && data.directories.length === 0 ? (
            <div className="picker-empty">{t('picker.empty')}</div>
          ) : (
            data?.directories.map((dir) => (
              <div
                key={dir.fullPath}
                className="picker-row"
                onClick={() => void loadPath(dir.fullPath)}
              >
                <span className="picker-icon">▸</span>
                <span>{dir.name}</span>
              </div>
            ))
          )}
        </div>

        <div className="modal-footer">
          <button className="panel-btn" onClick={onClose}>
            {t('picker.cancel')}
          </button>
          <button
            className="titlebar-btn accent"
            disabled={!data?.currentPath}
            onClick={() => data?.currentPath && onSelect(data.currentPath)}
          >
            {t('picker.selectCurrent')}
          </button>
        </div>
      </div>
    </div>
  );
}