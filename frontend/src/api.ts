import type {
  CodeBehindApplyResult,
  CodeBehindGenerateRequest,
  CodeBehindHints,
  CodeBehindInspectResult,
  CodeBehindPreviewResult,
  ControlCatalog,
  FileContent,
  FileNode,
  FsBrowseResult,
  LocalizationBundle,
  LocalizationIndex,
  LogEntry,
  PasteEntryResult,
  RsiMeta,
  StylesCatalog,
  TreeHistoryResult,
  TreeHistoryState,
  WorkspaceInfo,
} from './types';

function extractErrorMessage(status: number, data: unknown): string {
  if (data && typeof data === 'object') {
    const obj = data as {
      error?: unknown;
      title?: unknown;
      errors?: Record<string, string[]>;
    };

    if (typeof obj.error === 'string' && obj.error.trim()) {
      return obj.error;
    }

    if (obj.errors && typeof obj.errors === 'object') {
      const details = Object.entries(obj.errors)
        .flatMap(([field, msgs]) =>
          Array.isArray(msgs) ? msgs.map((m) => `${field}: ${m}`) : []
        )
        .join('; ');
      if (details) return `HTTP ${status} — ${details}`;
    }

    if (typeof obj.title === 'string' && obj.title.trim()) {
      return `HTTP ${status} — ${obj.title}`;
    }
  }

  return `HTTP ${status}`;
}

export class ApiError extends Error {
  readonly status: number;

  constructor(status: number, message: string) {
    super(message);
    this.name = 'ApiError';
    this.status = status;
  }
}

export function isTransientBackendError(err: unknown): boolean {
  if (err instanceof ApiError) {
    return err.status === 502 || err.status === 503 || err.status === 504;
  }
  return err instanceof TypeError;
}

async function request<T>(url: string, options?: RequestInit): Promise<T> {
  const response = await fetch(url, {
    headers: { 'Content-Type': 'application/json' },
    ...options,
  });

  if (!response.ok) {
    let message = `HTTP ${response.status}`;
    try {
      const data = await response.json();
      message = extractErrorMessage(response.status, data);
    } catch {
      // ignore json parse failure
    }
    throw new ApiError(response.status, message);
  }

  return response.json() as Promise<T>;
}

export const api = {
  checkHealth: async (): Promise<boolean> => {
    try {
      const response = await fetch('/api/health', { cache: 'no-store' });
      return response.ok;
    } catch {
      return false;
    }
  },

  getWorkspace: () => request<WorkspaceInfo | null>('/api/workspace/current'),

  openWorkspace: (rootPath: string) =>
    request<WorkspaceInfo>('/api/workspace/open', {
      method: 'POST',
      body: JSON.stringify({ rootPath }),
    }),

  browseFs: (path = '') => {
    const params = new URLSearchParams();
    if (path) params.set('path', path);
    return request<FsBrowseResult>(`/api/fs/browse?${params.toString()}`);
  },

  getTree: (relativePath: string, onlyXaml: boolean) => {
    const params = new URLSearchParams({
      relativePath,
      onlyXaml: String(onlyXaml),
    });
    return request<FileNode[]>(`/api/workspace/tree?${params.toString()}`);
  },

  searchFiles: (query: string, onlyXaml: boolean, limit = 80, signal?: AbortSignal) => {
    const params = new URLSearchParams({
      query,
      onlyXaml: String(onlyXaml),
      limit: String(limit),
    });
    return request<FileNode[]>(`/api/workspace/search?${params.toString()}`, { signal });
  },

  readFile: (relativePath: string) => {
    const params = new URLSearchParams({ relativePath });
    return request<FileContent>(`/api/files/read?${params.toString()}`);
  },

  writeFile: (relativePath: string, content: string) =>
    request<{ ok: boolean }>('/api/files/write', {
      method: 'POST',
      body: JSON.stringify({ relativePath, content }),
    }),

  createXaml: (directoryRelativePath: string, fileName: string) =>
    request<FileNode>('/api/files/create-xaml', {
      method: 'POST',
      body: JSON.stringify({ directoryRelativePath, fileName }),
    }),

  deleteEntry: (relativePath: string) =>
    request<{ ok: boolean }>('/api/files/delete', {
      method: 'POST',
      body: JSON.stringify({ relativePath }),
    }),

  pasteEntry: (sourceRelativePath: string, targetDirectoryRelativePath: string, move: boolean) =>
    request<PasteEntryResult>('/api/files/paste', {
      method: 'POST',
      body: JSON.stringify({ sourceRelativePath, targetDirectoryRelativePath, move }),
    }),

  revealInExplorer: (relativePath: string) =>
    request<{ ok: boolean }>('/api/files/reveal', {
      method: 'POST',
      body: JSON.stringify({ relativePath }),
    }),

  getTreeHistory: () => request<TreeHistoryState>('/api/files/history'),

  undoTree: () =>
    request<TreeHistoryResult>('/api/files/undo', {
      method: 'POST',
    }),

  redoTree: () =>
    request<TreeHistoryResult>('/api/files/redo', {
      method: 'POST',
    }),

  getCatalog: (wait = true) => request<ControlCatalog>(`/api/catalog?wait=${String(wait)}`),

  rescanCatalog: () =>
    request<ControlCatalog>('/api/catalog/rescan', {
      method: 'POST',
    }),

  getLocalizationStatus: (wait = true) =>
    request<LocalizationIndex>(`/api/localization/status?wait=${String(wait)}`),

  getLocalizationBundle: (locale: string) =>
    request<LocalizationBundle>(`/api/localization/${encodeURIComponent(locale)}`),

  resolveLocalization: (locale: string, keys: string[]) =>
    request<LocalizationBundle>('/api/localization/resolve', {
      method: 'POST',
      body: JSON.stringify({ locale, keys }),
    }),

  getStyles: (wait = true) => request<StylesCatalog>(`/api/styles?wait=${String(wait)}`),

  getCodeBehindHints: (relativePath: string) => {
    const params = new URLSearchParams({ relativePath });
    return request<CodeBehindHints>(`/api/files/codebehind-hints?${params.toString()}`);
  },

  rescanAssets: () =>
    request<{ localization: LocalizationIndex; styles: StylesCatalog }>('/api/assets/rescan', {
      method: 'POST',
    }),

  getResourceUrl: (virtualPath: string) =>
    `/api/resources/file?path=${encodeURIComponent(virtualPath)}`,

  getRsiMeta: (rsiPath: string, state?: string) => {
    const params = new URLSearchParams({ path: rsiPath });
    if (state) params.set('state', state);
    return request<RsiMeta>(`/api/resources/rsi-meta?${params.toString()}`);
  },

  inspectCodeBehind: (xamlRelativePath: string, xamlContent: string) =>
    request<CodeBehindInspectResult>('/api/codebehind/inspect', {
      method: 'POST',
      body: JSON.stringify({ xamlRelativePath, xamlContent }),
    }),

  previewCodeBehind: (payload: CodeBehindGenerateRequest) =>
    request<CodeBehindPreviewResult>('/api/codebehind/preview', {
      method: 'POST',
      body: JSON.stringify(payload),
    }),

  applyCodeBehind: (payload: CodeBehindGenerateRequest) =>
    request<CodeBehindApplyResult>('/api/codebehind/apply', {
      method: 'POST',
      body: JSON.stringify(payload),
    }),

  getLogs: () => request<LogEntry[]>('/api/logs'),

  clearLogs: () =>
    request<{ ok: boolean }>('/api/logs', {
      method: 'DELETE',
    }),
};
