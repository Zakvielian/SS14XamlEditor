import type { MouseEvent } from 'react';
import type { FileNode } from '../types';

const MAX_TREE_DEPTH = 40;

interface FileTreeProps {
  parentPath: string;
  depth: number;
  childrenMap: Record<string, FileNode[]>;
  expandedDirs: Set<string>;
  focusedPath: string | null;
  cutPath: string | null;
  emptyLabel: string;
  visitedPaths?: Set<string>;
  onToggleDir: (node: FileNode) => void;
  onSelectFile: (node: FileNode) => void;
  onContextMenu: (e: MouseEvent, node: FileNode) => void;
}

function getNodeKindClass(node: FileNode): string {
  if (node.isDirectory) return 'tree-folder';
  const lower = node.name.toLowerCase();
  if (lower.endsWith('.xaml.cs')) return 'tree-xaml-cs';
  if (lower.endsWith('.xaml')) return 'tree-xaml';
  return 'tree-other';
}

export function FileTree({
  parentPath,
  depth,
  childrenMap,
  expandedDirs,
  focusedPath,
  cutPath,
  emptyLabel,
  visitedPaths,
  onToggleDir,
  onSelectFile,
  onContextMenu,
}: FileTreeProps) {
  if (depth > MAX_TREE_DEPTH) return null;

  const nodes = childrenMap[parentPath];
  if (!nodes) return null;

  if (nodes.length === 0) {
    return (
      <div className="tree-empty" style={{ paddingLeft: `${depth * 14 + 18}px` }}>
        {emptyLabel}
      </div>
    );
  }

  const nextVisited = new Set(visitedPaths);
  if (parentPath) {
    nextVisited.add(parentPath);
  }

  return (
    <div>
      {nodes.map((node) => {
        const isExpanded = expandedDirs.has(node.relativePath);
        const isSelected = focusedPath === node.relativePath;
        const isCut = cutPath === node.relativePath;
        const canRecurse =
          node.isDirectory &&
          isExpanded &&
          node.relativePath.length > 0 &&
          !nextVisited.has(node.relativePath);

        return (
          <div key={node.relativePath}>
            <div
              data-tree-path={node.relativePath}
              className={`tree-row ${getNodeKindClass(node)} ${
                isSelected ? 'selected' : ''
              } ${isCut ? 'is-cut' : ''}`}
              style={{ paddingLeft: `${depth * 14 + 8}px` }}
              onClick={() => (node.isDirectory ? onToggleDir(node) : onSelectFile(node))}
              onContextMenu={(e) => onContextMenu(e, node)}
            >
              <span className="tree-icon">
                {node.isDirectory ? (isExpanded ? '▾' : '▸') : '•'}
              </span>
              <span className="tree-name">{node.name}</span>
            </div>

            {canRecurse && (
              <FileTree
                parentPath={node.relativePath}
                depth={depth + 1}
                childrenMap={childrenMap}
                expandedDirs={expandedDirs}
                focusedPath={focusedPath}
                cutPath={cutPath}
                emptyLabel={emptyLabel}
                visitedPaths={nextVisited}
                onToggleDir={onToggleDir}
                onSelectFile={onSelectFile}
                onContextMenu={onContextMenu}
              />
            )}
          </div>
        );
      })}
    </div>
  );
}
