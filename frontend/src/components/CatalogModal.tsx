import { useEffect, useMemo, useState } from 'react';
import type { TranslationKey } from '../i18n/translations';
import type { ResolvedCatalog } from '../utils/xamlCatalog';

interface CatalogModalProps {
  catalog: ResolvedCatalog | null;
  scanning: boolean;
  t: (key: TranslationKey, params?: Record<string, string | number>) => string;
  onRescan: () => void;
  onClose: () => void;
}

export function CatalogModal({
  catalog,
  scanning,
  t,
  onRescan,
  onClose,
}: CatalogModalProps) {
  const [query, setQuery] = useState('');
  const [selectedFullName, setSelectedFullName] = useState<string | null>(null);

  useEffect(() => {
    const onKeyDown = (e: KeyboardEvent) => {
      if (e.key === 'Escape') onClose();
    };
    window.addEventListener('keydown', onKeyDown);
    return () => window.removeEventListener('keydown', onKeyDown);
  }, [onClose]);

  const filtered = useMemo(() => {
    if (!catalog) return [];
    const q = query.trim().toLowerCase();
    const list = catalog.raw.controls;
    if (!q) return list;
    return list.filter(
      (c) =>
        c.name.toLowerCase().includes(q) ||
        c.namespace.toLowerCase().includes(q)
    );
  }, [catalog, query]);

  const selected = useMemo(() => {
    if (!catalog || !selectedFullName) return null;
    return catalog.byFullName.get(selectedFullName) ?? null;
  }, [catalog, selectedFullName]);

  const propsList = useMemo(() => {
    if (!selected) return [];
    return Array.from(selected.allProperties.values()).sort((a, b) =>
      a.name.localeCompare(b.name)
    );
  }, [selected]);

  const attachedList = useMemo(() => {
    if (!selected) return [];
    return Array.from(selected.allAttachedProperties.values()).sort((a, b) =>
      a.name.localeCompare(b.name)
    );
  }, [selected]);

  const eventsList = useMemo(() => {
    if (!selected) return [];
    return Array.from(selected.allEvents.values()).sort((a, b) =>
      a.name.localeCompare(b.name)
    );
  }, [selected]);

  return (
    <div className="modal-backdrop" onMouseDown={onClose}>
      <div className="modal-window catalog-modal" onMouseDown={(e) => e.stopPropagation()}>
        <div className="modal-header">
          <span>
            {catalog
              ? t('catalog.title', {
                  count: catalog.raw.controlsCount,
                  enums: catalog.raw.enumsCount,
                  ms: catalog.raw.elapsedMs,
                })
              : t('status.roslynScanning')}
          </span>
          <div className="catalog-header-actions">
            <button className="panel-btn" disabled={scanning} onClick={onRescan}>
              {scanning ? t('catalog.scanning') : t('catalog.rescan')}
            </button>
            <button className="icon-btn" onClick={onClose}>
              ✕
            </button>
          </div>
        </div>

        <div className="catalog-body">
          <div className="catalog-left">
            <input
              className="catalog-search"
              type="text"
              autoFocus
              value={query}
              onChange={(e) => setQuery(e.target.value)}
              placeholder={t('catalog.searchPlaceholder')}
            />
            <div className="catalog-list">
              {filtered.map((c) => (
                <div
                  key={c.fullName}
                  className={`catalog-item ${selectedFullName === c.fullName ? 'selected' : ''}`}
                  onClick={() => setSelectedFullName(c.fullName)}
                >
                  <div className="catalog-item-top">
                    <span className="catalog-item-name">{c.name}</span>
                    {c.isAbstract && (
                      <span className="catalog-badge">{t('catalog.abstract')}</span>
                    )}
                  </div>
                  <div className="catalog-item-ns">{c.namespace}</div>
                </div>
              ))}
            </div>
          </div>

          <div className="catalog-right">
            {selected ? (
              <div className="catalog-details">
                <div className="catalog-detail-title">{selected.info.name}</div>
                <div className="catalog-detail-meta">
                  <div>
                    <strong>{t('catalog.inherits')}:</strong>{' '}
                    {selected.inheritanceChain.length > 0
                      ? [...selected.inheritanceChain, selected.info.name].join(' → ')
                      : selected.info.name}
                  </div>
                  {selected.info.sourceFile && (
                    <div>
                      <strong>{t('catalog.source')}:</strong> {selected.info.sourceFile}
                    </div>
                  )}
                </div>

                <div className="catalog-section">
                  <div className="catalog-section-title">
                    {t('catalog.properties', { count: propsList.length })}
                  </div>
                  {propsList.length === 0 ? (
                    <div className="catalog-empty">{t('catalog.none')}</div>
                  ) : (
                    <div className="catalog-table">
                      {propsList.map((prop) => {
                        const enumVals =
                          prop.enumKey && catalog ? catalog.raw.enums[prop.enumKey] : null;
                        return (
                          <div key={prop.name} className="catalog-prop-row">
                            <span className="prop-name">{prop.name}</span>
                            <span className="prop-type">{prop.typeName}</span>
                            {enumVals && (
                              <span className="prop-enum">[{enumVals.join(' | ')}]</span>
                            )}
                          </div>
                        );
                      })}
                    </div>
                  )}
                </div>

                {attachedList.length > 0 && (
                  <div className="catalog-section">
                    <div className="catalog-section-title">
                      {t('catalog.attached', { count: attachedList.length })}
                    </div>
                    <div className="catalog-table">
                      {attachedList.map((ap) => (
                        <div key={`${ap.ownerType}.${ap.name}`} className="catalog-prop-row">
                          <span className="prop-name">
                            {ap.ownerType}.{ap.name}
                          </span>
                          <span className="prop-type">{ap.typeName}</span>
                        </div>
                      ))}
                    </div>
                  </div>
                )}

                <div className="catalog-section">
                  <div className="catalog-section-title">
                    {t('catalog.events', { count: eventsList.length })}
                  </div>
                  {eventsList.length === 0 ? (
                    <div className="catalog-empty">{t('catalog.none')}</div>
                  ) : (
                    <div className="catalog-table">
                      {eventsList.map((ev) => (
                        <div key={ev.name} className="catalog-prop-row">
                          <span className="prop-event">{ev.name}</span>
                          <span className="prop-type">{ev.handlerType}</span>
                        </div>
                      ))}
                    </div>
                  )}
                </div>
              </div>
            ) : (
              <div className="catalog-placeholder">{t('catalog.selectControl')}</div>
            )}
          </div>
        </div>
      </div>
    </div>
  );
}