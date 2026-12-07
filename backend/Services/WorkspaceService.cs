using System.Diagnostics;
using System.Text;
using SS14XamlEditor.Backend.Models;

namespace SS14XamlEditor.Backend.Services;

public sealed class WorkspaceService : IDisposable
{
    private const int MaxHistoryEntries = 50;

    private static readonly HashSet<string> IgnoredDirectories = new(StringComparer.OrdinalIgnoreCase)
    {
        ".git", ".vs", ".vscode", ".idea", "bin", "obj", "node_modules", "release"
    };

    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    private static readonly StringComparison PathComparison = OperatingSystem.IsWindows()
        ? StringComparison.OrdinalIgnoreCase
        : StringComparison.Ordinal;

    private static readonly StringComparer PathComparer = OperatingSystem.IsWindows()
        ? StringComparer.OrdinalIgnoreCase
        : StringComparer.Ordinal;

    private enum TreeOperationKind
    {
        Create,
        Delete,
        Copy,
        Move
    }

    private sealed class TreeHistoryEntry
    {
        public required TreeOperationKind Kind { get; init; }
        public required string PathA { get; init; }
        public string? PathB { get; init; }
        public required bool IsDirectory { get; init; }
        public string? TrashPath { get; set; }
        public required string Description { get; init; }
    }

    private readonly string _trashRoot = Path.Combine(
        Path.GetTempPath(),
        "SS14XamlEditor",
        "UndoTrash",
        Guid.NewGuid().ToString("N")
    );

    private readonly object _historyLock = new();
    private readonly LinkedList<TreeHistoryEntry> _undoStack = new();
    private readonly LinkedList<TreeHistoryEntry> _redoStack = new();

    private readonly object _indexLock = new();
    private volatile string? _rootPath;
    private List<FileNodeDto> _xamlFiles = new();
    private List<FileNodeDto> _allFiles = new();
    private Task _xamlIndexTask = Task.CompletedTask;
    private Task _fullIndexTask = Task.CompletedTask;
    private CancellationTokenSource? _indexCts;

    public WorkspaceInfoDto OpenWorkspace(string rootPath)
    {
        if (string.IsNullOrWhiteSpace(rootPath))
            throw new ArgumentException("Project path is required.");

        var normalized = Path.GetFullPath(rootPath.Trim().Trim('"'));

        if (!Directory.Exists(normalized))
            throw new DirectoryNotFoundException($"Directory not found: {normalized}");

        lock (_historyLock)
        {
            ClearAllHistoryUnsafe();
        }

        _rootPath = normalized;
        StartIndexing(normalized);

        var isSs14 = Directory.Exists(Path.Combine(normalized, "Content.Client")) ||
                     Directory.Exists(Path.Combine(normalized, "RobustToolbox"));

        var name = Path.GetFileName(normalized.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        return new WorkspaceInfoDto(normalized, string.IsNullOrEmpty(name) ? normalized : name, isSs14);
    }

    public WorkspaceInfoDto? GetCurrentWorkspace()
    {
        var current = _rootPath;
        if (current == null || !Directory.Exists(current))
            return null;

        var isSs14 = Directory.Exists(Path.Combine(current, "Content.Client")) ||
                     Directory.Exists(Path.Combine(current, "RobustToolbox"));

        var name = Path.GetFileName(current.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        return new WorkspaceInfoDto(current, string.IsNullOrEmpty(name) ? current : name, isSs14);
    }

    public TreeHistoryStateDto GetTreeHistoryState()
    {
        lock (_historyLock)
        {
            return BuildHistoryStateUnsafe();
        }
    }

    public FsBrowseResultDto BrowseFileSystem(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            if (OperatingSystem.IsWindows())
            {
                var drives = DriveInfo.GetDrives()
                    .Where(d => d.IsReady)
                    .Select(d => new FsEntryDto(
                        string.IsNullOrWhiteSpace(d.VolumeLabel) ? d.Name : $"{d.Name} ({d.VolumeLabel})",
                        d.RootDirectory.FullName))
                    .ToList();

                return new FsBrowseResultDto(string.Empty, null, false, drives);
            }

            path = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (string.IsNullOrWhiteSpace(path) || !Directory.Exists(path))
                path = "/";
        }

        var fullPath = Path.GetFullPath(path.Trim());
        if (!Directory.Exists(fullPath))
            throw new DirectoryNotFoundException($"Directory not found: {fullPath}");

        var parent = Directory.GetParent(fullPath)?.FullName;
        var canGoUp = parent != null || OperatingSystem.IsWindows();

        var dirs = new List<FsEntryDto>();
        try
        {
            foreach (var dir in Directory.EnumerateDirectories(fullPath))
            {
                var info = new DirectoryInfo(dir);
                if ((info.Attributes & FileAttributes.System) != 0)
                    continue;

                dirs.Add(new FsEntryDto(info.Name, info.FullName));
            }
        }
        catch (UnauthorizedAccessException)
        {
            // Нет прав на чтение системной папки
        }

        dirs.Sort((a, b) => StringComparer.OrdinalIgnoreCase.Compare(a.Name, b.Name));
        return new FsBrowseResultDto(fullPath, parent, canGoUp, dirs);
    }

    public List<FileNodeDto> GetChildren(string? relativePath, bool onlyXaml)
    {
        var fullDir = ResolveSafePath(relativePath);
        if (!Directory.Exists(fullDir))
            throw new DirectoryNotFoundException($"Directory not found: {relativePath}");

        var root = GetRootOrThrow();
        var result = new List<FileNodeDto>();

        var directories = Directory.EnumerateDirectories(fullDir)
            .Select(d => new DirectoryInfo(d))
            .Where(d => !IgnoredDirectories.Contains(d.Name))
            .OrderBy(d => d.Name, StringComparer.OrdinalIgnoreCase);

        foreach (var dir in directories)
        {
            result.Add(new FileNodeDto(
                dir.Name,
                ToApiRelativePath(root, dir.FullName),
                true,
                string.Empty
            ));
        }

        var files = Directory.EnumerateFiles(fullDir)
            .Select(f => new FileInfo(f))
            .Where(f => !onlyXaml || IsXamlRelated(f.Name))
            .OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase);

        foreach (var file in files)
        {
            result.Add(new FileNodeDto(
                file.Name,
                ToApiRelativePath(root, file.FullName),
                false,
                file.Extension.ToLowerInvariant()
            ));
        }

        return result;
    }

    public async Task<List<FileNodeDto>> SearchFilesAsync(
        string query,
        bool onlyXaml,
        int limit = 80,
        CancellationToken cancellationToken = default)
    {
        _ = GetRootOrThrow();

        Task waitTask;
        lock (_indexLock)
        {
            waitTask = onlyXaml ? _xamlIndexTask : _fullIndexTask;
        }

        await waitTask.WaitAsync(cancellationToken);

        List<FileNodeDto> source;
        lock (_indexLock)
        {
            source = onlyXaml ? _xamlFiles : _allFiles;
        }

        var cleanQuery = (query ?? string.Empty).Trim();
        if (cleanQuery.Length == 0)
        {
            return source
                .OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase)
                .Take(limit)
                .ToList();
        }

        var lowerQuery = cleanQuery.ToLowerInvariant();
        var terms = lowerQuery.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        var scored = new List<(FileNodeDto Node, int Score)>();

        foreach (var file in source)
        {
            var score = MatchScore(file, lowerQuery, terms);
            if (score >= 0)
            {
                scored.Add((file, score));
            }
        }

        return scored
            .OrderBy(x => x.Score)
            .ThenBy(x => x.Node.Name.Length)
            .ThenBy(x => x.Node.RelativePath, StringComparer.OrdinalIgnoreCase)
            .Take(limit)
            .Select(x => x.Node)
            .ToList();
    }

    public async Task<FileContentDto> ReadFileAsync(string relativePath)
    {
        var fullPath = ResolveSafePath(relativePath);
        if (!File.Exists(fullPath))
            throw new FileNotFoundException($"File not found: {relativePath}");

        var content = await File.ReadAllTextAsync(fullPath, Encoding.UTF8);
        return new FileContentDto(ToApiRelativePath(GetRootOrThrow(), fullPath), content);
    }

    public async Task WriteFileAsync(string relativePath, string content)
    {
        var fullPath = ResolveSafePath(relativePath);
        var dir = Path.GetDirectoryName(fullPath);
        if (dir == null || !Directory.Exists(dir))
            throw new DirectoryNotFoundException("Target directory does not exist.");

        await File.WriteAllTextAsync(fullPath, content, Utf8NoBom);
    }

    public async Task<FileNodeDto> CreateXamlFileAsync(string directoryRelativePath, string fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName))
            throw new ArgumentException("File name cannot be empty.");

        var cleanName = fileName.Trim();
        if (cleanName.Contains('/') || cleanName.Contains('\\') || cleanName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            throw new ArgumentException("File name contains invalid characters.");

        if (!cleanName.EndsWith(".xaml", StringComparison.OrdinalIgnoreCase))
            cleanName += ".xaml";

        var targetDir = ResolveSafePath(directoryRelativePath);
        if (!Directory.Exists(targetDir))
            throw new DirectoryNotFoundException("Selected directory does not exist.");

        var fullPath = Path.Combine(targetDir, cleanName);
        if (File.Exists(fullPath))
            throw new InvalidOperationException($"File '{cleanName}' already exists.");

        const string defaultTemplate = """
            <DefaultWindow xmlns="https://spacestation14.io"
                           Title="New Window"
                           MinSize="400 300">
                <BoxContainer Orientation="Vertical" HorizontalExpand="True" VerticalExpand="True" Margin="8">
                    <Label Text="Placeholder" />
                </BoxContainer>
            </DefaultWindow>
            """;

        await File.WriteAllTextAsync(fullPath, defaultTemplate + Environment.NewLine, Utf8NoBom);

        var created = new FileNodeDto(
            cleanName,
            ToApiRelativePath(GetRootOrThrow(), fullPath),
            false,
            ".xaml"
        );

        AddFileToIndex(created);

        lock (_historyLock)
        {
            PushUndoUnsafe(new TreeHistoryEntry
            {
                Kind = TreeOperationKind.Create,
                PathA = created.RelativePath,
                IsDirectory = false,
                Description = $"Create {cleanName}"
            });
        }

        return created;
    }

    public void DeleteEntry(string relativePath)
    {
        lock (_historyLock)
        {
            var root = GetRootOrThrow();
            var fullPath = ResolveSafePath(relativePath);

            if (fullPath.Equals(root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar), PathComparison))
                throw new InvalidOperationException("Cannot delete workspace root.");

            var isFile = File.Exists(fullPath);
            var isDir = !isFile && Directory.Exists(fullPath);
            if (!isFile && !isDir)
                throw new FileNotFoundException($"Path not found: {relativePath}");

            var normalizedRel = ToApiRelativePath(root, fullPath);
            var entryName = Path.GetFileName(fullPath);
            var trashPath = MoveToTrash(fullPath, isDir);

            RemoveFromIndex(normalizedRel, isDirectory: isDir);

            PushUndoUnsafe(new TreeHistoryEntry
            {
                Kind = TreeOperationKind.Delete,
                PathA = normalizedRel,
                IsDirectory = isDir,
                TrashPath = trashPath,
                Description = $"Delete {entryName}"
            });
        }
    }

    public PasteEntryResultDto PasteEntry(string sourceRelativePath, string targetDirectoryRelativePath, bool move)
    {
        lock (_historyLock)
        {
            var root = GetRootOrThrow();
            var sourceFull = ResolveSafePath(sourceRelativePath);
            var targetDirFull = ResolveSafePath(targetDirectoryRelativePath);

            if (!Directory.Exists(targetDirFull))
                throw new DirectoryNotFoundException($"Target directory not found: {targetDirectoryRelativePath}");

            var isFile = File.Exists(sourceFull);
            var isDir = !isFile && Directory.Exists(sourceFull);

            if (!isFile && !isDir)
                throw new FileNotFoundException($"Source not found: {sourceRelativePath}");

            var sourceRel = ToApiRelativePath(root, sourceFull);
            var sourceName = Path.GetFileName(sourceFull);

            if (isDir)
            {
                var sourceWithSep = sourceFull.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
                if (targetDirFull.Equals(sourceFull, PathComparison) || targetDirFull.StartsWith(sourceWithSep, PathComparison))
                    throw new InvalidOperationException("Cannot copy or move a folder into itself.");
            }

            var destFull = Path.Combine(targetDirFull, sourceName);

            if (move)
            {
                if (destFull.Equals(sourceFull, PathComparison))
                {
                    var unchanged = new FileNodeDto(
                        sourceName,
                        sourceRel,
                        isDir,
                        isDir ? string.Empty : Path.GetExtension(sourceFull).ToLowerInvariant()
                    );
                    return new PasteEntryResultDto(unchanged, sourceRel, Moved: true);
                }

                if (File.Exists(destFull) || Directory.Exists(destFull))
                    throw new InvalidOperationException($"Target already exists: {sourceName}");

                MoveEntrySafe(sourceFull, destFull, isDir);
            }
            else
            {
                destFull = GetUniqueDestinationPath(targetDirFull, sourceName, isDir);
                if (isFile)
                {
                    File.Copy(sourceFull, destFull);
                }
                else
                {
                    CopyDirectoryRecursive(sourceFull, destFull, skipIgnored: true);
                }
            }

            var destName = Path.GetFileName(destFull);
            var destRel = ToApiRelativePath(root, destFull);
            var created = new FileNodeDto(
                destName,
                destRel,
                isDir,
                isDir ? string.Empty : Path.GetExtension(destFull).ToLowerInvariant()
            );

            if (isFile)
            {
                if (move)
                    RemoveFromIndex(sourceRel, isDirectory: false);

                AddFileToIndex(created);
            }
            else
            {
                StartIndexing(root);
            }

            PushUndoUnsafe(move
                ? new TreeHistoryEntry
                {
                    Kind = TreeOperationKind.Move,
                    PathA = sourceRel,
                    PathB = destRel,
                    IsDirectory = isDir,
                    Description = $"Move {sourceName}"
                }
                : new TreeHistoryEntry
                {
                    Kind = TreeOperationKind.Copy,
                    PathA = destRel,
                    PathB = sourceRel,
                    IsDirectory = isDir,
                    Description = $"Copy {destName}"
                });

            return new PasteEntryResultDto(created, sourceRel, move);
        }
    }

    public TreeHistoryResultDto UndoTreeOperation()
    {
        lock (_historyLock)
        {
            var root = GetRootOrThrow();
            if (_undoStack.Last == null)
                throw new InvalidOperationException("Nothing to undo.");

            var entry = _undoStack.Last.Value;
            string? activeRel = null;
            string? removedRel = null;
            var affectedDirs = new HashSet<string>(PathComparer);

            switch (entry.Kind)
            {
                case TreeOperationKind.Create:
                case TreeOperationKind.Copy:
                {
                    var targetFull = ResolveSafePath(entry.PathA);
                    EnsureSourceExists(targetFull, entry.IsDirectory, entry.PathA);
                    entry.TrashPath = MoveToTrash(targetFull, entry.IsDirectory);
                    RemoveFromIndex(entry.PathA, entry.IsDirectory);

                    removedRel = entry.PathA;
                    affectedDirs.Add(GetParentRelativePath(entry.PathA));
                    break;
                }

                case TreeOperationKind.Delete:
                {
                    var destFull = ResolveSafePath(entry.PathA);
                    EnsureTrashExists(entry.TrashPath, entry.IsDirectory);
                    EnsureDestinationFree(destFull, entry.PathA);

                    RestoreFromTrash(entry.TrashPath!, destFull, entry.IsDirectory);
                    entry.TrashPath = null;
                    UpdateIndexAfterRestore(root, destFull, entry.PathA, entry.IsDirectory);

                    activeRel = entry.PathA;
                    affectedDirs.Add(GetParentRelativePath(entry.PathA));
                    break;
                }

                case TreeOperationKind.Move:
                {
                    var currentFull = ResolveSafePath(entry.PathB!);
                    var originalFull = ResolveSafePath(entry.PathA);
                    EnsureSourceExists(currentFull, entry.IsDirectory, entry.PathB!);
                    EnsureDestinationFree(originalFull, entry.PathA);

                    MoveEntrySafe(currentFull, originalFull, entry.IsDirectory);
                    UpdateIndexAfterMove(root, originalFull, entry.PathB!, entry.PathA, entry.IsDirectory);

                    activeRel = entry.PathA;
                    removedRel = entry.PathB!;
                    affectedDirs.Add(GetParentRelativePath(entry.PathA));
                    affectedDirs.Add(GetParentRelativePath(entry.PathB!));
                    break;
                }
            }

            _undoStack.RemoveLast();
            _redoStack.AddLast(entry);

            return new TreeHistoryResultDto(
                Action: "undo",
                OperationType: entry.Kind.ToString().ToLowerInvariant(),
                ActiveRelativePath: activeRel,
                ActiveIsDirectory: activeRel != null && entry.IsDirectory,
                RemovedRelativePath: removedRel,
                RemovedIsDirectory: removedRel != null && entry.IsDirectory,
                AffectedDirectories: affectedDirs.ToList(),
                History: BuildHistoryStateUnsafe()
            );
        }
    }

    public TreeHistoryResultDto RedoTreeOperation()
    {
        lock (_historyLock)
        {
            var root = GetRootOrThrow();
            if (_redoStack.Last == null)
                throw new InvalidOperationException("Nothing to redo.");

            var entry = _redoStack.Last.Value;
            string? activeRel = null;
            string? removedRel = null;
            var affectedDirs = new HashSet<string>(PathComparer);

            switch (entry.Kind)
            {
                case TreeOperationKind.Create:
                case TreeOperationKind.Copy:
                {
                    var destFull = ResolveSafePath(entry.PathA);
                    EnsureTrashExists(entry.TrashPath, entry.IsDirectory);
                    EnsureDestinationFree(destFull, entry.PathA);

                    RestoreFromTrash(entry.TrashPath!, destFull, entry.IsDirectory);
                    entry.TrashPath = null;
                    UpdateIndexAfterRestore(root, destFull, entry.PathA, entry.IsDirectory);

                    activeRel = entry.PathA;
                    affectedDirs.Add(GetParentRelativePath(entry.PathA));
                    break;
                }

                case TreeOperationKind.Delete:
                {
                    var targetFull = ResolveSafePath(entry.PathA);
                    EnsureSourceExists(targetFull, entry.IsDirectory, entry.PathA);
                    entry.TrashPath = MoveToTrash(targetFull, entry.IsDirectory);
                    RemoveFromIndex(entry.PathA, entry.IsDirectory);

                    removedRel = entry.PathA;
                    affectedDirs.Add(GetParentRelativePath(entry.PathA));
                    break;
                }

                case TreeOperationKind.Move:
                {
                    var sourceFull = ResolveSafePath(entry.PathA);
                    var destFull = ResolveSafePath(entry.PathB!);
                    EnsureSourceExists(sourceFull, entry.IsDirectory, entry.PathA);
                    EnsureDestinationFree(destFull, entry.PathB!);

                    MoveEntrySafe(sourceFull, destFull, entry.IsDirectory);
                    UpdateIndexAfterMove(root, destFull, entry.PathA, entry.PathB!, entry.IsDirectory);

                    activeRel = entry.PathB!;
                    removedRel = entry.PathA;
                    affectedDirs.Add(GetParentRelativePath(entry.PathA));
                    affectedDirs.Add(GetParentRelativePath(entry.PathB!));
                    break;
                }
            }

            _redoStack.RemoveLast();
            _undoStack.AddLast(entry);

            return new TreeHistoryResultDto(
                Action: "redo",
                OperationType: entry.Kind.ToString().ToLowerInvariant(),
                ActiveRelativePath: activeRel,
                ActiveIsDirectory: activeRel != null && entry.IsDirectory,
                RemovedRelativePath: removedRel,
                RemovedIsDirectory: removedRel != null && entry.IsDirectory,
                AffectedDirectories: affectedDirs.ToList(),
                History: BuildHistoryStateUnsafe()
            );
        }
    }

    public void RevealInFileExplorer(string relativePath)
    {
        var fullPath = ResolveSafePath(relativePath);
        if (!File.Exists(fullPath) && !Directory.Exists(fullPath))
            throw new FileNotFoundException($"Path not found: {relativePath}");

        if (OperatingSystem.IsWindows())
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = "explorer.exe",
                Arguments = $"/select,\"{fullPath}\"",
                UseShellExecute = true
            });
            return;
        }

        if (OperatingSystem.IsLinux())
        {
            var targetDir = Directory.Exists(fullPath)
                ? fullPath
                : (Path.GetDirectoryName(fullPath) ?? fullPath);

            var psi = new ProcessStartInfo
            {
                FileName = "xdg-open",
                UseShellExecute = false,
                CreateNoWindow = true
            };
            psi.ArgumentList.Add(targetDir);
            Process.Start(psi);
            return;
        }

        throw new PlatformNotSupportedException("Reveal in explorer is not supported on this OS.");
    }

    public void Dispose()
    {
        lock (_historyLock)
        {
            ClearAllHistoryUnsafe();
        }

        lock (_indexLock)
        {
            _indexCts?.Cancel();
            _indexCts?.Dispose();
            _indexCts = null;
        }
    }

    private void PushUndoUnsafe(TreeHistoryEntry entry)
    {
        ClearRedoUnsafe();
        _undoStack.AddLast(entry);

        while (_undoStack.Count > MaxHistoryEntries)
        {
            var oldest = _undoStack.First!.Value;
            _undoStack.RemoveFirst();
            DeleteTrashItem(oldest.TrashPath);
        }
    }

    private void ClearRedoUnsafe()
    {
        foreach (var item in _redoStack)
        {
            DeleteTrashItem(item.TrashPath);
        }
        _redoStack.Clear();
    }

    private void ClearAllHistoryUnsafe()
    {
        foreach (var item in _undoStack)
            DeleteTrashItem(item.TrashPath);

        foreach (var item in _redoStack)
            DeleteTrashItem(item.TrashPath);

        _undoStack.Clear();
        _redoStack.Clear();

        try
        {
            if (Directory.Exists(_trashRoot))
                Directory.Delete(_trashRoot, recursive: true);
        }
        catch
        {
            // Игнорируем ошибки очистки временной папки
        }
    }

    private TreeHistoryStateDto BuildHistoryStateUnsafe()
    {
        return new TreeHistoryStateDto(
            CanUndo: _undoStack.Count > 0,
            CanRedo: _redoStack.Count > 0,
            UndoDescription: _undoStack.Last?.Value.Description,
            RedoDescription: _redoStack.Last?.Value.Description
        );
    }

    private string MoveToTrash(string fullPath, bool isDir)
    {
        var bucketDir = Path.Combine(_trashRoot, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(bucketDir);
        var trashPath = Path.Combine(bucketDir, Path.GetFileName(fullPath));
        MoveEntrySafe(fullPath, trashPath, isDir);
        return trashPath;
    }

    private static void RestoreFromTrash(string trashPath, string destFull, bool isDir)
    {
        MoveEntrySafe(trashPath, destFull, isDir);
        DeleteTrashItem(trashPath);
    }

    private static void DeleteTrashItem(string? trashPath)
    {
        if (string.IsNullOrWhiteSpace(trashPath))
            return;

        try
        {
            var bucketDir = Path.GetDirectoryName(trashPath);
            if (!string.IsNullOrEmpty(bucketDir) && Directory.Exists(bucketDir))
            {
                Directory.Delete(bucketDir, recursive: true);
            }
        }
        catch
        {
            // Игнорируем ошибки очистки
        }
    }

    private static void EnsureSourceExists(string fullPath, bool isDir, string label)
    {
        var exists = isDir ? Directory.Exists(fullPath) : File.Exists(fullPath);
        if (!exists)
            throw new FileNotFoundException($"Source path no longer exists: {label}");
    }

    private static void EnsureTrashExists(string? trashPath, bool isDir)
    {
        var exists = !string.IsNullOrWhiteSpace(trashPath) &&
                     (isDir ? Directory.Exists(trashPath) : File.Exists(trashPath));
        if (!exists)
            throw new FileNotFoundException("Backup data for undo/redo is no longer available.");
    }

    private static void EnsureDestinationFree(string destFull, string label)
    {
        if (File.Exists(destFull) || Directory.Exists(destFull))
            throw new InvalidOperationException($"Target already exists: {label}");
    }

    private static void MoveEntrySafe(string sourceFull, string destFull, bool isDir)
    {
        var destParent = Path.GetDirectoryName(destFull);
        if (!string.IsNullOrEmpty(destParent))
            Directory.CreateDirectory(destParent);

        if (!isDir)
        {
            File.Move(sourceFull, destFull);
            return;
        }

        try
        {
            Directory.Move(sourceFull, destFull);
        }
        catch (IOException) when (!Directory.Exists(destFull))
        {
            // Перенос между разными дисками/точками монтирования
            CopyDirectoryRecursive(sourceFull, destFull, skipIgnored: false);
            Directory.Delete(sourceFull, recursive: true);
        }
    }

    private void UpdateIndexAfterRestore(string root, string destFull, string relPath, bool isDir)
    {
        if (isDir)
        {
            StartIndexing(root);
            return;
        }

        AddFileToIndex(new FileNodeDto(
            Path.GetFileName(destFull),
            relPath,
            false,
            Path.GetExtension(destFull).ToLowerInvariant()
        ));
    }

    private void UpdateIndexAfterMove(string root, string destFull, string oldRel, string newRel, bool isDir)
    {
        if (isDir)
        {
            StartIndexing(root);
            return;
        }

        RemoveFromIndex(oldRel, isDirectory: false);
        AddFileToIndex(new FileNodeDto(
            Path.GetFileName(destFull),
            newRel,
            false,
            Path.GetExtension(destFull).ToLowerInvariant()
        ));
    }

    private void AddFileToIndex(FileNodeDto dto)
    {
        lock (_indexLock)
        {
            _allFiles = [.. _allFiles, dto];
            if (IsXamlRelated(dto.Name))
            {
                _xamlFiles = [.. _xamlFiles, dto];
            }
        }
    }

    private void RemoveFromIndex(string relativePath, bool isDirectory)
    {
        var prefix = relativePath + "/";
        bool Matches(FileNodeDto f) =>
            f.RelativePath.Equals(relativePath, PathComparison) ||
            (isDirectory && f.RelativePath.StartsWith(prefix, PathComparison));

        lock (_indexLock)
        {
            _allFiles = _allFiles.Where(f => !Matches(f)).ToList();
            _xamlFiles = _xamlFiles.Where(f => !Matches(f)).ToList();
        }
    }

    private static string GetUniqueDestinationPath(string targetDir, string originalName, bool isDir)
    {
        var candidate = Path.Combine(targetDir, originalName);
        if (!File.Exists(candidate) && !Directory.Exists(candidate))
            return candidate;

        string stem;
        string ext;
        if (isDir)
        {
            stem = originalName;
            ext = string.Empty;
        }
        else if (originalName.EndsWith(".xaml.cs", StringComparison.OrdinalIgnoreCase))
        {
            stem = originalName[..^".xaml.cs".Length];
            ext = originalName[^".xaml.cs".Length..];
        }
        else
        {
            stem = Path.GetFileNameWithoutExtension(originalName);
            ext = Path.GetExtension(originalName);
        }

        for (var i = 1; i < 10_000; i++)
        {
            var suffix = i == 1 ? " copy" : $" copy {i}";
            candidate = Path.Combine(targetDir, $"{stem}{suffix}{ext}");
            if (!File.Exists(candidate) && !Directory.Exists(candidate))
                return candidate;
        }

        throw new IOException("Could not generate a unique file name.");
    }

    private static void CopyDirectoryRecursive(string sourceDir, string destDir, bool skipIgnored)
    {
        Directory.CreateDirectory(destDir);

        foreach (var file in Directory.EnumerateFiles(sourceDir))
        {
            var destFile = Path.Combine(destDir, Path.GetFileName(file));
            File.Copy(file, destFile);
        }

        foreach (var subDir in Directory.EnumerateDirectories(sourceDir))
        {
            var dirName = Path.GetFileName(subDir);
            if (skipIgnored && IgnoredDirectories.Contains(dirName))
                continue;

            CopyDirectoryRecursive(subDir, Path.Combine(destDir, dirName), skipIgnored);
        }
    }

    private void StartIndexing(string root)
    {
        lock (_indexLock)
        {
            _indexCts?.Cancel();
            _indexCts?.Dispose();
            var cts = new CancellationTokenSource();
            _indexCts = cts;
            var token = cts.Token;

            _xamlFiles = new List<FileNodeDto>();
            _allFiles = new List<FileNodeDto>();

            var xamlReadyTcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            _xamlIndexTask = xamlReadyTcs.Task;

            _fullIndexTask = Task.Run(() =>
            {
                try
                {
                    var xaml = new List<FileNodeDto>(512);
                    var codePhaseFiles = new List<FileNodeDto>(4096);
                    var deferredResourcesDirs = new List<string>();

                    ScanTree(root, root, skipTopLevelResources: true, deferredResourcesDirs, codePhaseFiles, xaml, token);

                    if (!token.IsCancellationRequested)
                    {
                        lock (_indexLock)
                        {
                            _xamlFiles = xaml;
                            _allFiles = new List<FileNodeDto>(codePhaseFiles);
                        }
                    }

                    xamlReadyTcs.TrySetResult();

                    if (!token.IsCancellationRequested && deferredResourcesDirs.Count > 0)
                    {
                        var full = new List<FileNodeDto>(codePhaseFiles);
                        foreach (var resDir in deferredResourcesDirs)
                        {
                            ScanTree(resDir, root, skipTopLevelResources: false, null, full, xaml, token);
                        }

                        if (!token.IsCancellationRequested)
                        {
                            lock (_indexLock)
                            {
                                _xamlFiles = xaml;
                                _allFiles = full;
                            }
                        }
                    }
                }
                catch (OperationCanceledException)
                {
                    xamlReadyTcs.TrySetCanceled(token);
                }
                catch (Exception ex)
                {
                    xamlReadyTcs.TrySetException(ex);
                }
            }, token);
        }
    }

    private static void ScanTree(
        string startDir,
        string root,
        bool skipTopLevelResources,
        List<string>? deferredResources,
        List<FileNodeDto> allOut,
        List<FileNodeDto> xamlOut,
        CancellationToken token)
    {
        var queue = new Queue<string>();
        queue.Enqueue(startDir);

        while (queue.Count > 0)
        {
            token.ThrowIfCancellationRequested();
            var currentDir = queue.Dequeue();

            IEnumerable<string> subDirs;
            try
            {
                subDirs = Directory.EnumerateDirectories(currentDir);
            }
            catch
            {
                continue;
            }

            foreach (var dir in subDirs)
            {
                var dirName = Path.GetFileName(dir);
                if (IgnoredDirectories.Contains(dirName))
                    continue;

                if (skipTopLevelResources &&
                    currentDir.Equals(root, PathComparison) &&
                    dirName.Equals("Resources", StringComparison.OrdinalIgnoreCase))
                {
                    deferredResources?.Add(dir);
                    continue;
                }

                queue.Enqueue(dir);
            }

            IEnumerable<string> files;
            try
            {
                files = Directory.EnumerateFiles(currentDir);
            }
            catch
            {
                continue;
            }

            foreach (var file in files)
            {
                var fileName = Path.GetFileName(file);
                var dto = new FileNodeDto(
                    fileName,
                    ToApiRelativePath(root, file),
                    false,
                    Path.GetExtension(file).ToLowerInvariant()
                );

                allOut.Add(dto);
                if (IsXamlRelated(fileName))
                {
                    xamlOut.Add(dto);
                }
            }
        }
    }

    private static int MatchScore(FileNodeDto file, string lowerQuery, string[] terms)
    {
        var nameLower = file.Name.ToLowerInvariant();
        if (nameLower == lowerQuery)
            return 0;

        if (nameLower.StartsWith(lowerQuery, StringComparison.Ordinal))
            return 1;

        var nameMatchesAll = true;
        foreach (var term in terms)
        {
            if (!nameLower.Contains(term, StringComparison.Ordinal))
            {
                nameMatchesAll = false;
                break;
            }
        }

        if (nameMatchesAll)
            return 2;

        var pathLower = file.RelativePath.ToLowerInvariant();
        var pathMatchesAll = true;
        foreach (var term in terms)
        {
            if (!pathLower.Contains(term, StringComparison.Ordinal))
            {
                pathMatchesAll = false;
                break;
            }
        }

        if (pathMatchesAll)
            return 3;

        if (terms.Length == 1 && IsSubsequence(lowerQuery, nameLower))
            return 4;

        return -1;
    }

    private static bool IsSubsequence(string needle, string haystack)
    {
        var nIdx = 0;
        for (var hIdx = 0; hIdx < haystack.Length && nIdx < needle.Length; hIdx++)
        {
            if (haystack[hIdx] == needle[nIdx])
                nIdx++;
        }
        return nIdx == needle.Length;
    }

    private static string GetParentRelativePath(string relativePath)
    {
        var idx = relativePath.LastIndexOf('/');
        return idx >= 0 ? relativePath[..idx] : string.Empty;
    }

    private string GetRootOrThrow()
    {
        return _rootPath ?? throw new InvalidOperationException("Workspace is not opened.");
    }

    private string ResolveSafePath(string? relativePath)
    {
        var root = GetRootOrThrow();
        var rootTrimmed = root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var rootWithSep = rootTrimmed + Path.DirectorySeparatorChar;

        var cleanedRel = (relativePath ?? string.Empty)
            .Replace('/', Path.DirectorySeparatorChar)
            .Replace('\\', Path.DirectorySeparatorChar)
            .TrimStart(Path.DirectorySeparatorChar);

        var combined = Path.GetFullPath(Path.Combine(rootTrimmed, cleanedRel));

        if (!combined.Equals(rootTrimmed, PathComparison) && !combined.StartsWith(rootWithSep, PathComparison))
            throw new UnauthorizedAccessException("Access outside workspace root is forbidden.");

        return combined;
    }

    private static string ToApiRelativePath(string root, string fullPath)
    {
        return Path.GetRelativePath(root, fullPath).Replace('\\', '/');
    }

    private static bool IsXamlRelated(string fileName)
    {
        return fileName.EndsWith(".xaml", StringComparison.OrdinalIgnoreCase) ||
               fileName.EndsWith(".xaml.cs", StringComparison.OrdinalIgnoreCase);
    }
}