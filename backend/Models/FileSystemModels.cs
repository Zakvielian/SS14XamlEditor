namespace SS14XamlEditor.Backend.Models;

public sealed record OpenWorkspaceRequest(string RootPath);

public sealed record WorkspaceInfoDto(
    string RootPath,
    string Name,
    bool IsSs14Repository
);

public sealed record FileNodeDto(
    string Name,
    string RelativePath,
    bool IsDirectory,
    string Extension
);

public sealed record FileContentDto(
    string RelativePath,
    string Content
);

public sealed record WriteFileRequest(
    string RelativePath,
    string Content
);

public sealed record CreateXamlRequest(
    string DirectoryRelativePath,
    string FileName
);

public sealed record FsEntryDto(
    string Name,
    string FullPath
);

public sealed record FsBrowseResultDto(
    string CurrentPath,
    string? ParentPath,
    bool CanGoUp,
    List<FsEntryDto> Directories
);

public sealed record DeleteEntryRequest(string RelativePath);

public sealed record PasteEntryRequest(
    string SourceRelativePath,
    string TargetDirectoryRelativePath,
    bool Move
);

public sealed record PasteEntryResultDto(
    FileNodeDto Created,
    string OldRelativePath,
    bool Moved
);

public sealed record RevealEntryRequest(string RelativePath);

public sealed record TreeHistoryStateDto(
    bool CanUndo,
    bool CanRedo,
    string? UndoDescription,
    string? RedoDescription
);

public sealed record TreeHistoryResultDto(
    string Action,
    string OperationType,
    string? ActiveRelativePath,
    bool ActiveIsDirectory,
    string? RemovedRelativePath,
    bool RemovedIsDirectory,
    List<string> AffectedDirectories,
    TreeHistoryStateDto History
);