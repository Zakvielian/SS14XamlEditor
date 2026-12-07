import { useEffect, useMemo, useState, type CSSProperties, type ReactNode } from 'react';
import type { Locale, TranslationKey } from '../i18n/translations';
import type { ControlProperty } from '../types';
import { getCustomAttrDoc, getPropertyDoc, type PropertyDoc } from '../utils/propertyDocs';
import type { XamlElementNode } from '../utils/xamlAst';
import { findControlInCatalog, type ResolvedCatalog } from '../utils/xamlCatalog';

interface PropertyInspectorProps {
  node: XamlElementNode | null;
  parentNode: XamlElementNode | null;
  catalog: ResolvedCatalog | null;
  locale: Locale;
  style?: CSSProperties;
  t: (key: TranslationKey, params?: Record<string, string | number>) => string;
  onSetAttribute: (nodePath: string, attrName: string, value: string) => void;
  onRemoveAttribute: (nodePath: string, attrName: string) => void;
  onWireEvent?: (controlName: string, eventName: string) => void;
  onClose?: () => void;
}

const COMMON_PRIORITY = [
  'Name',
  'Title',
  'Text',
  'PlaceHolder',
  'Orientation',
  'Columns',
  'Margin',
  'MinSize',
  'SetSize',
  'MinWidth',
  'MinHeight',
  'HorizontalExpand',
  'VerticalExpand',
  'HorizontalAlignment',
  'VerticalAlignment',
  'Visible',
  'Disabled',
  'Pressed',
  'StyleClasses',
  'ToolTip',
  'TexturePath',
  'Stretch',
];

function parseClrNs(uri: string | undefined): string | null {
  if (!uri || !uri.startsWith('clr-namespace:')) return null;
  const rest = uri.slice('clr-namespace:'.length);
  const semi = rest.indexOf(';');
  return (semi >= 0 ? rest.slice(0, semi) : rest).trim() || null;
}

function buildNativeTooltip(
  attrKey: string,
  typeName: string | null,
  doc: PropertyDoc,
  formatLabel: string
): string {
  const header = typeName
    ? `${attrKey} (${typeName}) — ${doc.title}`
    : `${attrKey} — ${doc.title}`;
  return doc.format
    ? `${header}\n${doc.description}\n${formatLabel}: ${doc.format}`
    : `${header}\n${doc.description}`;
}

export function PropertyInspector({
  node,
  parentNode,
  catalog,
  locale,
  style,
  t,
  onSetAttribute,
  onRemoveAttribute,
  onWireEvent,
  onClose,
}: PropertyInspectorProps) {
  const [filter, setFilter] = useState('');
  const [customAttrName, setCustomAttrName] = useState('');
  const [customAttrVal, setCustomAttrVal] = useState('');
  const [openHelpKey, setOpenHelpKey] = useState<string | null>(null);

  useEffect(() => {
    setOpenHelpKey(null);
  }, [node?.path]);

  const resolvedControl = useMemo(() => {
    if (!node || !catalog || !catalog.raw.isReady || node.isPropertyElement) return null;
    const nsUri = node.prefix ? node.xmlns[node.prefix] : undefined;
    const clrNs = parseClrNs(nsUri);
    return findControlInCatalog(catalog, node.localName, clrNs).control;
  }, [node, catalog]);

  const parentResolved = useMemo(() => {
    if (!parentNode || !catalog || !catalog.raw.isReady || parentNode.isPropertyElement) {
      return null;
    }
    const nsUri = parentNode.prefix ? parentNode.xmlns[parentNode.prefix] : undefined;
    const clrNs = parseClrNs(nsUri);
    return findControlInCatalog(catalog, parentNode.localName, clrNs).control;
  }, [parentNode, catalog]);

  const { commonProps, otherProps } = useMemo(() => {
    if (!resolvedControl) {
      return { commonProps: [] as ControlProperty[], otherProps: [] as ControlProperty[] };
    }

    const q = filter.trim().toLowerCase();
    const all = Array.from(resolvedControl.allProperties.values());
    const filtered = q
      ? all.filter((p) => {
          const doc = getPropertyDoc(p, p.name, catalog, locale);
          return (
            p.name.toLowerCase().includes(q) ||
            p.typeName.toLowerCase().includes(q) ||
            doc.title.toLowerCase().includes(q)
          );
        })
      : all;

    const commonSet = new Set(COMMON_PRIORITY);
    const common = filtered
      .filter((p) => commonSet.has(p.name))
      .sort((a, b) => COMMON_PRIORITY.indexOf(a.name) - COMMON_PRIORITY.indexOf(b.name));

    const other = filtered
      .filter((p) => !commonSet.has(p.name))
      .sort((a, b) => a.name.localeCompare(b.name));

    return { commonProps: common, otherProps: other };
  }, [resolvedControl, filter, catalog, locale]);

  const attachedProps = useMemo(() => {
    if (!parentResolved) return [];
    const q = filter.trim().toLowerCase();
    const list = Array.from(parentResolved.allAttachedProperties.values());
    return list
      .filter((p) => {
        if (!q) return true;
        const fullKey = `${p.ownerType}.${p.name}`;
        const doc = getPropertyDoc(p, fullKey, catalog, locale);
        return (
          fullKey.toLowerCase().includes(q) ||
          doc.title.toLowerCase().includes(q)
        );
      })
      .sort((a, b) => a.name.localeCompare(b.name));
  }, [parentResolved, filter, catalog, locale]);

  const eventsList = useMemo(() => {
    if (!resolvedControl) return [];
    return Array.from(resolvedControl.allEvents.values()).sort((a, b) =>
      a.name.localeCompare(b.name)
    );
  }, [resolvedControl]);

  if (!node) {
    return (
      <aside className="designer-inspector" style={style}>
        <div className="designer-panel-header">
          <span>{t('designer.inspector')}</span>
          {onClose && (
            <button className="icon-btn" onClick={onClose} title={t('designer.hidePanel')}>
              ×
            </button>
          )}
        </div>
        <div className="inspector-empty">{t('designer.selectElement')}</div>
      </aside>
    );
  }

  const toggleHelp = (key: string) => {
    setOpenHelpKey((curr) => (curr === key ? null : key));
  };

  const renderDocCard = (attrKey: string, typeName: string | null, doc: PropertyDoc) => {
    const visibleEnums = doc.enumValues ? doc.enumValues.slice(0, 14) : [];
    const hiddenEnumCount = doc.enumValues
      ? Math.max(0, doc.enumValues.length - visibleEnums.length)
      : 0;

    return (
      <div className="inspector-doc-card">
        <div className="inspector-doc-header">
          <span className="inspector-doc-title">{doc.title}</span>
          {typeName && <span className="inspector-doc-type">{typeName}</span>}
        </div>
        <div className="inspector-doc-desc">{doc.description}</div>
        {doc.format && (
          <div className="inspector-doc-line">
            <span className="inspector-doc-k">{t('inspector.docFormat')}:</span> {doc.format}
          </div>
        )}
        {visibleEnums.length > 0 && (
          <div className="inspector-doc-line">
            <span className="inspector-doc-k">{t('inspector.docValues')}:</span>{' '}
            <span className="inspector-doc-chips">
              {visibleEnums.map((val) => (
                <button
                  key={val}
                  type="button"
                  className="inspector-doc-chip"
                  title={t('inspector.docApplyValue')}
                  onClick={() => onSetAttribute(node.path, attrKey, val)}
                >
                  {val}
                </button>
              ))}
              {hiddenEnumCount > 0 && (
                <span className="inspector-doc-more">+{hiddenEnumCount}</span>
              )}
            </span>
          </div>
        )}
        {doc.examples && doc.examples.length > 0 && visibleEnums.length === 0 && (
          <div className="inspector-doc-line">
            <span className="inspector-doc-k">{t('inspector.docExamples')}:</span>{' '}
            <span className="inspector-doc-chips">
              {doc.examples.map((ex) => (
                <button
                  key={ex}
                  type="button"
                  className="inspector-doc-chip"
                  title={t('inspector.docApplyExample')}
                  onClick={() => onSetAttribute(node.path, attrKey, ex)}
                >
                  {ex}
                </button>
              ))}
            </span>
          </div>
        )}
      </div>
    );
  };

  const renderPropertyEditor = (prop: ControlProperty, attrKey: string) => {
    const currentValue = node.attrMap[attrKey];
    const hasValue = currentValue !== undefined;
    const isMarkup = hasValue && currentValue.trim().startsWith('{');
    const doc = getPropertyDoc(prop, attrKey, catalog, locale);
    const isHelpOpen = openHelpKey === attrKey;
    const nativeTooltip = buildNativeTooltip(attrKey, prop.typeName, doc, t('inspector.docFormat'));

    let editorControl: ReactNode;

    if (prop.valueKind === 'bool' && !isMarkup) {
      const boolState = currentValue?.trim().toLowerCase();
      editorControl = (
        <select
          className="inspector-select"
          value={boolState === 'true' ? 'True' : boolState === 'false' ? 'False' : ''}
          onChange={(e) => {
            if (!e.target.value) onRemoveAttribute(node.path, attrKey);
            else onSetAttribute(node.path, attrKey, e.target.value);
          }}
        >
          <option value="">—</option>
          <option value="True">True</option>
          <option value="False">False</option>
        </select>
      );
    } else if (prop.valueKind === 'enum' && prop.enumKey && catalog && !isMarkup) {
      const enumValues = catalog.raw.enums[prop.enumKey] ?? [];
      editorControl = (
        <select
          className="inspector-select"
          value={currentValue ?? ''}
          onChange={(e) => {
            if (!e.target.value) onRemoveAttribute(node.path, attrKey);
            else onSetAttribute(node.path, attrKey, e.target.value);
          }}
        >
          <option value="">—</option>
          {hasValue && !enumValues.includes(currentValue) && (
            <option value={currentValue}>{currentValue}</option>
          )}
          {enumValues.map((val) => (
            <option key={val} value={val}>
              {val}
            </option>
          ))}
        </select>
      );
    } else if (prop.valueKind === 'color' && !isMarkup) {
      const hexMatch = currentValue?.trim().match(/^#[0-9a-fA-F]{6}$/);
      editorControl = (
        <div className="inspector-color-wrap">
          <input
            type="color"
            className="inspector-color-swatch"
            value={hexMatch ? currentValue.trim() : '#ffffff'}
            onChange={(e) => onSetAttribute(node.path, attrKey, e.target.value)}
          />
          <input
            type="text"
            className="inspector-input"
            value={currentValue ?? ''}
            placeholder="#RRGGBB"
            onChange={(e) => onSetAttribute(node.path, attrKey, e.target.value)}
          />
        </div>
      );
    } else {
      const placeholder =
        prop.valueKind === 'vector2'
          ? t('inspector.placeholderVector2')
          : prop.valueKind === 'thickness'
            ? t('inspector.placeholderThickness')
            : prop.typeName;

      editorControl = (
        <input
          type="text"
          className="inspector-input"
          value={currentValue ?? ''}
          placeholder={placeholder}
          onChange={(e) => onSetAttribute(node.path, attrKey, e.target.value)}
        />
      );
    }

    return (
      <div key={attrKey} className="inspector-prop-wrap">
        <div className={`inspector-row ${hasValue ? 'has-value' : ''}`}>
          <label
            className="inspector-label inspector-label-clickable"
            title={nativeTooltip}
            onClick={() => toggleHelp(attrKey)}
          >
            {attrKey}
          </label>
          <div className="inspector-control">{editorControl}</div>
          <button
            type="button"
            className={`inspector-help-btn ${isHelpOpen ? 'active' : ''}`}
            onClick={() => toggleHelp(attrKey)}
            title={t('inspector.docHelpTooltip', { title: doc.title })}
          >
            ?
          </button>
          <button
            type="button"
            className="inspector-clear"
            disabled={!hasValue}
            onClick={() => onRemoveAttribute(node.path, attrKey)}
            title={t('designer.clearProp')}
          >
            ×
          </button>
        </div>
        {isHelpOpen && renderDocCard(attrKey, prop.typeName, doc)}
      </div>
    );
  };

  const extraDefinedAttrs = node.attrs.filter((a) => {
    if (a.name === 'xmlns' || a.name.startsWith('xmlns:')) return false;
    if (resolvedControl?.allProperties.has(a.name)) return false;
    if (a.name.includes('.') && parentResolved) {
      const propPart = a.name.slice(a.name.indexOf('.') + 1);
      if (parentResolved.allAttachedProperties.has(propPart)) return false;
    }
    return true;
  });

  const handleAddCustomAttr = () => {
    const cleanName = customAttrName.trim();
    if (!cleanName) return;
    onSetAttribute(node.path, cleanName, customAttrVal);
    setCustomAttrName('');
    setCustomAttrVal('');
  };

  return (
    <aside className="designer-inspector" style={style}>
      <div className="designer-panel-header">
        <span>{t('designer.inspector')}</span>
        {onClose && (
          <button className="icon-btn" onClick={onClose} title={t('designer.hidePanel')}>
            ×
          </button>
        )}
      </div>

      <div className="inspector-head">
        <div className="inspector-tag-title">{node.rawName}</div>
        {resolvedControl && (
          <div className="inspector-ns" title={resolvedControl.info.fullName}>
            {resolvedControl.info.namespace}
          </div>
        )}
        <input
          className="inspector-input inspector-filter"
          type="text"
          value={filter}
          onChange={(e) => setFilter(e.target.value)}
          placeholder={t('designer.filterProps')}
        />
      </div>

      <div className="inspector-scroll">
        {attachedProps.length > 0 && (
          <div className="inspector-section">
            <div className="inspector-section-title">
              {t('designer.attachedSection', { owner: parentResolved!.info.name })}
            </div>
            {attachedProps.map((ap) =>
              renderPropertyEditor(ap, `${ap.ownerType}.${ap.name}`)
            )}
          </div>
        )}

        {commonProps.length > 0 && (
          <div className="inspector-section">
            <div className="inspector-section-title">{t('designer.commonProps')}</div>
            {commonProps.map((p) => renderPropertyEditor(p, p.name))}
          </div>
        )}

        {extraDefinedAttrs.length > 0 && (
          <div className="inspector-section">
            <div className="inspector-section-title">{t('designer.customAttrs')}</div>
            {extraDefinedAttrs.map((a) => {
              const doc = getCustomAttrDoc(a.name, locale);
              const helpKey = `custom::${a.name}`;
              const isHelpOpen = openHelpKey === helpKey;
              return (
                <div key={a.name} className="inspector-prop-wrap">
                  <div className="inspector-row has-value">
                    <label
                      className="inspector-label inspector-label-clickable"
                      title={buildNativeTooltip(a.name, null, doc, t('inspector.docFormat'))}
                      onClick={() => toggleHelp(helpKey)}
                    >
                      {a.name}
                    </label>
                    <div className="inspector-control">
                      <input
                        type="text"
                        className="inspector-input"
                        value={a.value}
                        onChange={(e) => onSetAttribute(node.path, a.name, e.target.value)}
                      />
                    </div>
                    <button
                      type="button"
                      className={`inspector-help-btn ${isHelpOpen ? 'active' : ''}`}
                      onClick={() => toggleHelp(helpKey)}
                      title={t('inspector.docHelpTooltip', { title: doc.title })}
                    >
                      ?
                    </button>
                    <button
                      type="button"
                      className="inspector-clear"
                      onClick={() => onRemoveAttribute(node.path, a.name)}
                      title={t('designer.clearProp')}
                    >
                      ×
                    </button>
                  </div>
                  {isHelpOpen && renderDocCard(a.name, null, doc)}
                </div>
              );
            })}
          </div>
        )}

        {otherProps.length > 0 && (
          <div className="inspector-section">
            <div className="inspector-section-title">
              {t('designer.allProps', { count: otherProps.length })}
            </div>
            {otherProps.map((p) => renderPropertyEditor(p, p.name))}
          </div>
        )}

        <div className="inspector-section">
          <div className="inspector-section-title">{t('designer.addAttr')}</div>
          <div className="inspector-add-attr">
            <input
              type="text"
              className="inspector-input"
              placeholder="Name"
              value={customAttrName}
              onChange={(e) => setCustomAttrName(e.target.value)}
              onKeyDown={(e) => e.key === 'Enter' && handleAddCustomAttr()}
            />
            <input
              type="text"
              className="inspector-input"
              placeholder="Value"
              value={customAttrVal}
              onChange={(e) => setCustomAttrVal(e.target.value)}
              onKeyDown={(e) => e.key === 'Enter' && handleAddCustomAttr()}
            />
            <button type="button" className="panel-btn" onClick={handleAddCustomAttr}>
              +
            </button>
          </div>
        </div>

        {eventsList.length > 0 && (
          <div className="inspector-section">
            <div className="inspector-section-title">
              {t('designer.eventsSection', { count: eventsList.length })}
            </div>
            {!node.attrMap['Name']?.trim() && onWireEvent && (
              <div className="inspector-event-hint">{t('codebehind.needNameForEvent')}</div>
            )}
            <div className="inspector-events-list">
              {eventsList.map((ev) => {
                const ctrlName = node.attrMap['Name']?.trim() ?? '';
                return (
                  <div key={ev.name} className="inspector-event-row">
                    <span className="prop-event">{ev.name}</span>
                    <span className="prop-type">{ev.handlerType}</span>
                    {onWireEvent && (
                      <button
                        type="button"
                        className="icon-btn inspector-event-wire"
                        disabled={!ctrlName}
                        title={
                          ctrlName
                            ? t('codebehind.wireEventTooltip', { event: `${ctrlName}.${ev.name}` })
                            : t('codebehind.needNameForEvent')
                        }
                        onClick={() => ctrlName && onWireEvent(ctrlName, ev.name)}
                      >
                        +
                      </button>
                    )}
                  </div>
                );
              })}
            </div>
          </div>
        )}
      </div>
    </aside>
  );
}
