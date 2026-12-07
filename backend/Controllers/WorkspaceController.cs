using System.Diagnostics;
using System.Text;
using Microsoft.AspNetCore.Mvc;
using SS14XamlEditor.Backend.Models;
using SS14XamlEditor.Backend.Services;

namespace SS14XamlEditor.Backend.Controllers;

[ApiController]
[Route("api")]
public sealed class WorkspaceController(
    WorkspaceService workspace,
    AppLogService logs,
    ControlCatalogService catalog,
    AssetAndStyleService assets) : ControllerBase
{
    [HttpPost("workspace/open")]
    public ActionResult<WorkspaceInfoDto> OpenWorkspace([FromBody] OpenWorkspaceRequest request)
    {
        try
        {
            var info = workspace.OpenWorkspace(request.RootPath);
            catalog.StartScan(info.RootPath);
            assets.StartScan(info.RootPath);
            logs.Info("Workspace", $"Opened workspace: {info.RootPath} (SS14={info.IsSs14Repository})");
            return Ok(info);
        }
        catch (Exception ex) when (ex is ArgumentException or DirectoryNotFoundException)
        {
            logs.Error("Workspace", ex.Message);
            return BadRequest(new { error = ex.Message });
        }
    }

    [HttpGet("workspace/current")]
    public ActionResult<WorkspaceInfoDto?> GetCurrentWorkspace()
    {
        return Ok(workspace.GetCurrentWorkspace());
    }

    [HttpGet("workspace/tree")]
    public ActionResult<List<FileNodeDto>> GetTree(
        [FromQuery] string? relativePath = "",
        [FromQuery] bool onlyXaml = true)
    {
        try
        {
            return Ok(workspace.GetChildren(relativePath, onlyXaml));
        }
        catch (Exception ex) when (ex is InvalidOperationException or DirectoryNotFoundException or UnauthorizedAccessException)
        {
            logs.Error("Tree", ex.Message, $"relativePath={relativePath}");
            return BadRequest(new { error = ex.Message });
        }
    }

    [HttpGet("workspace/search")]
    public async Task<ActionResult<List<FileNodeDto>>> SearchFiles(
        [FromQuery] string query = "",
        [FromQuery] bool onlyXaml = true,
        [FromQuery] int limit = 80,
        CancellationToken cancellationToken = default)
    {
        try
        {
            return Ok(await workspace.SearchFilesAsync(query, onlyXaml, limit, cancellationToken));
        }
        catch (OperationCanceledException)
        {
            return Ok(new List<FileNodeDto>());
        }
        catch (Exception ex) when (ex is InvalidOperationException or UnauthorizedAccessException)
        {
            logs.Error("Search", ex.Message);
            return BadRequest(new { error = ex.Message });
        }
    }

    [HttpGet("files/read")]
    public async Task<ActionResult<FileContentDto>> ReadFile([FromQuery] string relativePath)
    {
        try
        {
            return Ok(await workspace.ReadFileAsync(relativePath));
        }
        catch (Exception ex) when (ex is InvalidOperationException or FileNotFoundException or UnauthorizedAccessException)
        {
            logs.Error("Files", ex.Message, $"read: {relativePath}");
            return BadRequest(new { error = ex.Message });
        }
    }

    [HttpPost("files/write")]
    public async Task<IActionResult> WriteFile([FromBody] WriteFileRequest request)
    {
        try
        {
            await workspace.WriteFileAsync(request.RelativePath, request.Content);
            logs.Info("Files", $"Сохранен файл: {request.RelativePath}");
            return Ok(new { ok = true });
        }
        catch (Exception ex) when (ex is InvalidOperationException or DirectoryNotFoundException or UnauthorizedAccessException)
        {
            logs.Error("Files", ex.Message, $"write: {request.RelativePath}");
            return BadRequest(new { error = ex.Message });
        }
    }

    [HttpPost("files/create-xaml")]
    public async Task<ActionResult<FileNodeDto>> CreateXaml([FromBody] CreateXamlRequest request)
    {
        try
        {
            var created = await workspace.CreateXamlFileAsync(request.DirectoryRelativePath, request.FileName);
            logs.Info("Files", $"Создан XAML: {created.RelativePath}");
            return Ok(created);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or DirectoryNotFoundException or UnauthorizedAccessException)
        {
            logs.Error("Files", ex.Message, $"create: {request.DirectoryRelativePath}/{request.FileName}");
            return BadRequest(new { error = ex.Message });
        }
    }

    [HttpGet("fs/browse")]
    public ActionResult<FsBrowseResultDto> BrowseFileSystem([FromQuery] string? path = null)
    {
        try
        {
            return Ok(workspace.BrowseFileSystem(path));
        }
        catch (Exception ex) when (ex is DirectoryNotFoundException or UnauthorizedAccessException or ArgumentException)
        {
            logs.Error("BrowseFS", ex.Message, $"path={path}");
            return BadRequest(new { error = ex.Message });
        }
    }

    [HttpPost("files/delete")]
    public IActionResult DeleteEntry([FromBody] DeleteEntryRequest request)
    {
        try
        {
            workspace.DeleteEntry(request.RelativePath);
            logs.Info("Files", $"Deleted: {request.RelativePath}");
            return Ok(new { ok = true });
        }
        catch (Exception ex) when (ex is InvalidOperationException or FileNotFoundException or DirectoryNotFoundException or UnauthorizedAccessException or IOException)
        {
            logs.Error("Files", ex.Message, $"delete: {request.RelativePath}");
            return BadRequest(new { error = ex.Message });
        }
    }

    [HttpPost("files/paste")]
    public ActionResult<PasteEntryResultDto> PasteEntry([FromBody] PasteEntryRequest request)
    {
        try
        {
            var result = workspace.PasteEntry(request.SourceRelativePath, request.TargetDirectoryRelativePath, request.Move);
            logs.Info("Files", $"{(request.Move ? "Moved" : "Copied")}: {request.SourceRelativePath} -> {result.Created.RelativePath}");
            return Ok(result);
        }
        catch (Exception ex) when (ex is InvalidOperationException or FileNotFoundException or DirectoryNotFoundException or UnauthorizedAccessException or IOException)
        {
            logs.Error("Files", ex.Message, $"paste: {request.SourceRelativePath} -> {request.TargetDirectoryRelativePath}");
            return BadRequest(new { error = ex.Message });
        }
    }

    [HttpPost("files/reveal")]
    public IActionResult RevealInExplorer([FromBody] RevealEntryRequest request)
    {
        try
        {
            workspace.RevealInFileExplorer(request.RelativePath);
            return Ok(new { ok = true });
        }
        catch (Exception ex) when (ex is InvalidOperationException or FileNotFoundException or UnauthorizedAccessException or PlatformNotSupportedException)
        {
            logs.Error("Files", ex.Message, $"reveal: {request.RelativePath}");
            return BadRequest(new { error = ex.Message });
        }
    }

    [HttpGet("files/history")]
    public ActionResult<TreeHistoryStateDto> GetTreeHistory()
    {
        return Ok(workspace.GetTreeHistoryState());
    }

    [HttpPost("files/undo")]
    public ActionResult<TreeHistoryResultDto> UndoTreeOperation()
    {
        try
        {
            var result = workspace.UndoTreeOperation();
            logs.Info("Files", $"Undo {result.OperationType}: {result.ActiveRelativePath ?? result.RemovedRelativePath}");
            return Ok(result);
        }
        catch (Exception ex) when (ex is InvalidOperationException or FileNotFoundException or DirectoryNotFoundException or UnauthorizedAccessException or IOException)
        {
            logs.Error("Files", ex.Message, "undo");
            return BadRequest(new { error = ex.Message });
        }
    }

    [HttpPost("files/redo")]
    public ActionResult<TreeHistoryResultDto> RedoTreeOperation()
    {
        try
        {
            var result = workspace.RedoTreeOperation();
            logs.Info("Files", $"Redo {result.OperationType}: {result.ActiveRelativePath ?? result.RemovedRelativePath}");
            return Ok(result);
        }
        catch (Exception ex) when (ex is InvalidOperationException or FileNotFoundException or DirectoryNotFoundException or UnauthorizedAccessException or IOException)
        {
            logs.Error("Files", ex.Message, "redo");
            return BadRequest(new { error = ex.Message });
        }
    }
}