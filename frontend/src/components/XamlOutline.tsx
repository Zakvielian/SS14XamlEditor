import { useMemo, useState, type CSSProperties, type DragEvent } from 'react';
import type { TranslationKey } from '../i18n/translations';
import type { XamlElementNode } from '../utils/xamlAst';
import type { ResolvedCatalog } from '../utils/xamlCatalog';

interface XamlOutlineProps {
  root: XamlElementNode | null;
  selectedPath: string | null;
  catalog: ResolvedCatalog | null;
  style?: CSSProperties;
  t: (key: TranslationKey, params?: Record<string, string | number>) => string;
  onSelect: (path: string) => void;
  onAddControl: (parentPath: string, controlName: string, controlNamespace: string | null) => void;
  onDelete: (path: string) => void;
  onDuplicate: (path: string) => void;
  onMoveSibling: (path: string, direction: -1 | 1) => void;
  onReparent: (sourcePath: string, targetParentPath: string) => void;
  onClose?: () => void;
}

const QUICK_PALETTE: Array<{ name: string; group: 'layout' | 'input' | 'display' }> = [
  { name: 'BoxContainer', group: 'layout' },
  { name: 'GridContainer', group: 'layout' },
  { name: 'ScrollContainer', group: 'layout' },
  { name: 'TabContainer', group: 'layout' },
  { name: 'PanelContainer', group: 'layout' },
  { name: 'LayoutContainer', group: 'layout' },
  { name: 'Button', group: 'input' },
  { name: 'CheckBox', group: 'input' },
  { name: 'LineEdit', group: 'input' },
  { name: 'Label', group: 'display' },
  { name: 'RichTextLabel', group: 'display' },
  { name: 'TextureRect', group: 'display' },
  { name: 'ProgressBar', group: 'display' },
  { name: 'HSeparator', group: 'display' },
];

export function XamlOutline({
  root,
  selectedPath,
  catalog,
  style,
  t,
  onSelect,
  onAddControl,
  onDelete,
  onDuplicate,
  onMoveSibling,
  onReparent,
  onClose,
}: XamlOutlineProps) {
  const [collapsed, setCollapsed] = useState<Set<string>>(() => new Set());
  const [addOpen, setAddOpen] = useState(false);
  const [paletteQuery, setPaletteQuery] = useState('');
  const [dragSourcePath, setDragSourcePath] = useState<string | null>(null);
  const [dragOverPath, setDragOverPath] = useState<string | null>(null);

  const targetParentPath = selectedPath ?? (root ? root.path : null);

  const toggleCollapse = (path: string) => {
    setCollapsed((prev) => {
      const next = new Set(prev);
      if (next.has(path)) next.delete(path);
      else next.add(path);
      return next;
    });
  };

  const catalogMatches = useMemo(() => {
    const q = paletteQuery.trim().toLowerCase();
    if (!q || !catalog || !catalog.raw.isReady) return [];
    return catalog.raw.controls
      .filter(
        (c) =>
          !c.isAbstract &&
          (c.name.toLowerCase().includes(q) || c.namespace.toLowerCase().includes(q))
      )
      .slice(0, 40);
  }, [catalog, paletteQuery]);

  const handleInsert = (name: string, ns: string | null) => {
    if (!targetParentPath) return;
    onAddControl(targetParentPath, name, ns);
    setAddOpen(false);
    setPaletteQuery('');
  };

  const handleDragStart = (e: DragEvent, path: string) => {
    if (path === '0') {
      e.preventDefault();
      return;
    }
    setDragSourcePath(path);
    e.dataTransfer.effectAllowed = 'move';
    e.dataTransfer.setData('text/plain', path);
  };

  const handleDragOver = (e: DragEvent, targetPath: string) => {
    if (!dragSourcePath) return;
    if (dragSourcePath === targetPath || targetPath.startsWith(`${dragSourcePath}.`)) {
      return;
    }
    e.preventDefault();
    e.dataTransfer.dropEffect = 'move';
    setDragOverPath(targetPath);
  };

  const handleDrop = (e: DragEvent, targetPath: string) => {
    e.preventDefault();
    const src = dragSourcePath || e.dataTransfer.getData('text/plain');
    setDragSourcePath(null);
    setDragOverPath(null);
    if (!src || src === targetPath || targetPath.startsWith(`${src}.`)) return;
    onReparent(src, targetPath);
  };

  const renderNode = (node: XamlElementNode, depth: number) => {
    const hasChildren = node.children.length > 0;
    const isCollapsed = collapsed.has(node.path);
    const isSelected = selectedPath === node.path;
    const isDropTarget = dragOverPath === node.path;
    const controlName = node.attrMap['Name'];

    return (
      <div key={node.path}>
        <div
          className={`outline-row ${isSelected ? 'selected' : ''} ${
            isDropTarget ? 'drop-target' : ''
          } ${node.isPropertyElement ? 'prop-elem' : ''}`}
          style={{ paddingLeft: `${depth * 14 + 6}px` }}
          draggable={node.path !== '0' && !node.isPropertyElement}
          onDragStart={(e) => handleDragStart(e, node.path)}
          onDragOver={(e) => handleDragOver(e, node.path)}
          onDragLeave={() => {
            if (dragOverPath === node.path) setDragOverPath(null);
          }}
          onDrop={(e) => handleDrop(e, node.path)}
          onDragEnd={() => {
            setDragSourcePath(null);
            setDragOverPath(null);
          }}
          onClick={() => onSelect(node.path)}
        >
          <span
            className="outline-caret"
            onClick={(e) => {
              if (!hasChildren) return;
              e.stopPropagation();
              toggleCollapse(node.path);
            }}
          >
            {hasChildren ? (isCollapsed ? '▸' : '▾') : '·'}
          </span>
          <span className="outline-tag">{node.rawName}</span>
          {controlName && <span className="outline-name">#{controlName}</span>}
        </div>

        {hasChildren &&
          !isCollapsed &&
          node.children.map((child) => renderNode(child, depth + 1))}
      </div>
    );
  };

  const canModifySelected = Boolean(selectedPath && selectedPath !== '0');

  return (
    <aside className="designer-outline" style={style}>
      <div className="designer-panel-header">
        <span>{t('designer.outline')}</span>
        <div className="designer-panel-actions">
          <button
            className={`icon-btn ${addOpen ? 'active' : ''}`}
            disabled={!root}
            onClick={() => setAddOpen((v) => !v)}
            title={t('designer.addControl')}
          >
            +
          </button>
          <button
            className="icon-btn"
            disabled={!canModifySelected}
            onClick={() => selectedPath && onMoveSibling(selectedPath, -1)}
            title={t('designer.moveUp')}
          >
            ↑
          </button>
          <button
            className="icon-btn"
            disabled={!canModifySelected}
            onClick={() => selectedPath && onMoveSibling(selectedPath, 1)}
            title={t('designer.moveDown')}
          >
            ↓
          </button>
          <button
            className="icon-btn"
            disabled={!canModifySelected}
            onClick={() => selectedPath && onDuplicate(selectedPath)}
            title={t('designer.duplicate')}
          >
            ⧉
          </button>
          <button
            className="icon-btn danger-icon"
            disabled={!canModifySelected}
            onClick={() => selectedPath && onDelete(selectedPath)}
            title={t('designer.deleteNode')}
          >
            ⌫
          </button>
          {onClose && (
            <button
              className="icon-btn"
              onClick={onClose}
              title={t('designer.hidePanel')}
            >
              ×
            </button>
          )}
        </div>
      </div>

      {addOpen && root && (
        <div className="palette-popover">
          <input
            className="inspector-input"
            type="text"
            autoFocus
            value={paletteQuery}
            onChange={(e) => setPaletteQuery(e.target.value)}
            placeholder={t('designer.searchControl')}
          />

          {paletteQuery.trim() ? (
            <div className="palette-results">
              {catalogMatches.length === 0 ? (
                <div className="inspector-empty">{t('search.noResults')}</div>
              ) : (
                catalogMatches.map((c) => (
                  <button
                    key={c.fullName}
                    type="button"
                    className="palette-search-row"
                    onClick={() => handleInsert(c.name, c.namespace)}
                  >
                    <span className="palette-ctrl-name">{c.name}</span>
                    <span className="palette-ctrl-ns">{c.namespace}</span>
                  </button>
                ))
              )}
            </div>
          ) : (
            <div className="palette-grid">
              {QUICK_PALETTE.map((item) => (
                <button
                  key={item.name}
                  type="button"
                  className="palette-chip"
                  onClick={() => handleInsert(item.name, null)}
                >
                  {item.name}
                </button>
              ))}
            </div>
          )}
        </div>
      )}

      <div className="outline-tree">
        {root ? (
          renderNode(root, 0)
        ) : (
          <div className="inspector-empty">{t('designer.invalidXaml')}</div>
        )}
      </div>
    </aside>
  );
}
