export interface WorkspaceInfo {
  rootPath: string;
  name: string;
  isSs14Repository: boolean;
}

export interface FileNode {
  name: string;
  relativePath: string;
  isDirectory: boolean;
  extension: string;
}

export interface FileContent {
  relativePath: string;
  content: string;
}

export interface FsEntry {
  name: string;
  fullPath: string;
}

export interface FsBrowseResult {
  currentPath: string;
  parentPath: string | null;
  canGoUp: boolean;
  directories: FsEntry[];
}

export interface LogEntry {
  id: string;
  timestamp: string;
  level: 'info' | 'warn' | 'error';
  source: string;
  message: string;
  details?: string | null;
}

export interface OpenTab {
  relativePath: string;
  name: string;
  content: string;
  savedContent: string;
  lineEnding: '\r\n' | '\n';
}

export interface ClipboardEntry {
  relativePath: string;
  name: string;
  isDirectory: boolean;
  mode: 'copy' | 'cut';
}

export interface PasteEntryResult {
  created: FileNode;
  oldRelativePath: string;
  moved: boolean;
}

export interface TreeHistoryState {
  canUndo: boolean;
  canRedo: boolean;
  undoDescription: string | null;
  redoDescription: string | null;
}

export interface TreeHistoryResult {
  action: 'undo' | 'redo';
  operationType: 'create' | 'delete' | 'copy' | 'move';
  activeRelativePath: string | null;
  activeIsDirectory: boolean;
  removedRelativePath: string | null;
  removedIsDirectory: boolean;
  affectedDirectories: string[];
  history: TreeHistoryState;
}

export type PropertyValueKind =
  | 'string'
  | 'bool'
  | 'number'
  | 'vector2'
  | 'thickness'
  | 'color'
  | 'enum'
  | 'object';

export interface ControlProperty {
  name: string;
  typeName: string;
  valueKind: PropertyValueKind;
  enumKey: string | null;
  isAttached: boolean;
  ownerType: string | null;
}

export interface ControlEvent {
  name: string;
  handlerType: string;
}

export interface ControlInfo {
  name: string;
  fullName: string;
  namespace: string;
  baseType: string | null;
  isAbstract: boolean;
  sourceFile: string | null;
  properties: ControlProperty[];
  attachedProperties: ControlProperty[];
  events: ControlEvent[];
}

export interface ControlCatalog {
  isReady: boolean;
  isScanning: boolean;
  scannedFilesCount: number;
  controlsCount: number;
  enumsCount: number;
  elapsedMs: number;
  error: string | null;
  enums: Record<string, string[]>;
  defaultXmlnsNamespaces: string[];
  controls: ControlInfo[];
}

export interface XamlDiagnostic {
  from: number;
  to: number;
  line: number;
  column: number;
  severity: 'error' | 'warning';
  message: string;
  quickFix?: {
    label: string;
    replacement: string;
  };
}

export interface LocalizationIndex {
  isReady: boolean;
  isScanning: boolean;
  availableLocales: string[];
  totalFilesCount: number;
  totalKeysCount: number;
  elapsedMs: number;
  error: string | null;
}

export interface LocalizationBundle {
  locale: string;
  keysCount: number;
  entries: Record<string, string>;
}

export interface StyleBoxDef {
  kind: 'flat' | 'texture' | 'empty';
  backgroundColor?: string | null;
  borderColor?: string | null;
  borderTop?: number | null;
  borderRight?: number | null;
  borderBottom?: number | null;
  borderLeft?: number | null;
  paddingTop?: number | null;
  paddingRight?: number | null;
  paddingBottom?: number | null;
  paddingLeft?: number | null;
  texturePath?: string | null;
  modulate?: string | null;
  patchTop?: number | null;
  patchRight?: number | null;
  patchBottom?: number | null;
  patchLeft?: number | null;
}

export interface FontSpec {
  path: string;
  size: number;
  familyName: string;
}

export interface StyleSelectorParent {
  elementType: string | null;
  classes: string[];
  identifier?: string | null;
  pseudos?: string[] | null;
}

export interface StyleRule {
  elementType: string | null;
  classes: string[];
  pseudo: string | null;
  parentElementType: string | null;
  parentClasses: string[];
  styleBox: StyleBoxDef | null;
  fontColor: string | null;
  modulateSelf: string | null;
  font: FontSpec | null;
  sourceFile: string | null;
  identifier?: string | null;
  texturePath?: string | null;
  pseudos?: string[] | null;
  parentIdentifier?: string | null;
  parentPseudos?: string[] | null;
  parents?: StyleSelectorParent[] | null;
  inactiveStyleBox?: StyleBoxDef | null;
  inactiveFontColor?: string | null;
  foregroundStyleBox?: StyleBoxDef | null;
}

export interface StylesheetTheme {
  name: string;
  sourceFile: string | null;
  rules: StyleRule[];
}

export interface StylesCatalog {
  isReady: boolean;
  isScanning: boolean;
  scannedFilesCount: number;
  rulesCount: number;
  elapsedMs: number;
  error: string | null;
  fonts: FontSpec[];
  themes: StylesheetTheme[];
  staticColors?: Record<string, string>;
  staticFonts?: Record<string, FontSpec>;
}

export interface ControlHint {
  setSize?: string | null;
  minSize?: string | null;
  setWidth?: string | null;
  setHeight?: string | null;
  minWidth?: string | null;
  minHeight?: string | null;
  text?: string | null;
  fontColor?: string | null;
  modulateSelf?: string | null;
  font?: FontSpec | null;
}

export interface CodeBehindHints {
  titleFont: FontSpec | null;
  titleText?: string | null;
  controls: Record<string, ControlHint>;
}

export interface RsiMeta {
  rsiPath: string;
  selectedState: string | null;
  imageUrl: string | null;
  frameWidth: number;
  frameHeight: number;
  states: string[];
}
export type CodeBehindHandlerStyle = 'method' | 'event';

export interface CodeBehindEventOption {
  controlName: string;
  controlType: string;
  eventName: string;
  handlerType: string;
  isPrimary: boolean;
  isAlreadySubscribed: boolean;
  suggestedHandlerName: string;
}

export interface CodeBehindTabOption {
  controlName: string;
  tabTitleAttr: string | null;
  isAlreadySetInCode: boolean;
  suggestedLocKey: string;
}

export interface CodeBehindInspectResult {
  xamlRelativePath: string;
  csRelativePath: string;
  csExists: boolean;
  hasSyntaxErrors: boolean;
  syntaxError: string | null;
  namespaceName: string;
  className: string;
  baseTypeName: string;
  baseTypeNamespace: string | null;
  hasGenerateTypedNameReferences: boolean;
  hasRobustXamlLoader: boolean;
  events: CodeBehindEventOption[];
  tabs: CodeBehindTabOption[];
}

export interface CodeBehindEventBinding {
  controlName: string;
  eventName: string;
  handlerName?: string;
}

export interface CodeBehindTabTitle {
  controlName: string;
  locKey: string;
}

export interface CodeBehindGenerateRequest {
  xamlRelativePath: string;
  xamlContent: string;
  handlerStyle: CodeBehindHandlerStyle;
  bindings: CodeBehindEventBinding[];
  tabTitles?: CodeBehindTabTitle[];
  namespaceOverride?: string;
  classNameOverride?: string;
}

export interface CodeBehindPreviewResult {
  csRelativePath: string;
  fileExists: boolean;
  hasChanges: boolean;
  originalContent: string;
  generatedContent: string;
  addedUsings: string[];
  addedSubscriptions: string[];
  addedMembers: string[];
  skippedDuplicates: string[];
  warnings: string[];
}

export interface CodeBehindApplyResult {
  csRelativePath: string;
  created: boolean;
  content: string;
}
