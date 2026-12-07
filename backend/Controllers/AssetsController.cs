using Microsoft.AspNetCore.Mvc;
using SS14XamlEditor.Backend.Models;
using SS14XamlEditor.Backend.Services;

namespace SS14XamlEditor.Backend.Controllers;

[ApiController]
[Route("api")]
public sealed class AssetsController(
    WorkspaceService workspace,
    AssetAndStyleService assets,
    AppLogService logs) : ControllerBase
{
    [HttpGet("localization/status")]
    public async Task<ActionResult<LocalizationIndexDto>> GetLocalizationStatus(
        [FromQuery] bool wait = true,
        CancellationToken cancellationToken = default)
    {
        try
        {
            return Ok(await assets.GetLocalizationIndexAsync(wait, cancellationToken));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return StatusCode(499);
        }
    }

    [HttpGet("localization/{locale}")]
    public async Task<ActionResult<LocalizationBundleDto>> GetLocalizationBundle(
        string locale,
        CancellationToken cancellationToken = default)
    {
        try
        {
            return Ok(await assets.GetLocalizationBundleAsync(locale, cancellationToken));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return StatusCode(499);
        }
    }

    [HttpPost("localization/resolve")]
    public async Task<ActionResult<LocalizationBundleDto>> ResolveLocalization(
        [FromBody] ResolveLocalizationRequest request,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var locale = string.IsNullOrWhiteSpace(request.Locale) ? "ru-RU" : request.Locale;
            var keys = request.Keys ?? [];
            return Ok(await assets.ResolveLocalizationKeysAsync(locale, keys, cancellationToken));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return StatusCode(499);
        }
    }

    [HttpGet("styles")]
    public async Task<ActionResult<StylesCatalogDto>> GetStyles(
        [FromQuery] bool wait = true,
        CancellationToken cancellationToken = default)
    {
        try
        {
            return Ok(await assets.GetStylesCatalogAsync(wait, cancellationToken));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return StatusCode(499);
        }
    }

    [HttpGet("files/codebehind-hints")]
    public async Task<ActionResult<CodeBehindHintsDto>> GetCodeBehindHints(
        [FromQuery] string relativePath,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(relativePath))
            return Ok(new CodeBehindHintsDto(null, null, new Dictionary<string, ControlHintDto>()));

        try
        {
            return Ok(await assets.AnalyzeCodeBehindHintsAsync(relativePath, cancellationToken));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return StatusCode(499);
        }
        catch (Exception ex)
        {
            logs.Warn("CodeBehind", $"Failed to analyze hints for '{relativePath}': {ex.Message}");
            return Ok(new CodeBehindHintsDto(null, null, new Dictionary<string, ControlHintDto>()));
        }
    }

    [HttpPost("assets/rescan")]
    public async Task<ActionResult<object>> RescanAssets(CancellationToken cancellationToken = default)
    {
        var current = workspace.GetCurrentWorkspace();
        if (current == null)
            return BadRequest(new { error = "Workspace is not opened." });

        try
        {
            assets.StartScan(current.RootPath);
            var loc = await assets.GetLocalizationIndexAsync(wait: true, cancellationToken);
            var styles = await assets.GetStylesCatalogAsync(wait: true, cancellationToken);
            return Ok(new { localization = loc, styles });
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return StatusCode(499);
        }
    }

    [HttpGet("resources/file")]
    public IActionResult GetResourceFile([FromQuery] string path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return BadRequest(new { error = "Resource path is required." });

        var resolved = assets.ResolveResourceFile(path);
        if (resolved == null)
            return NotFound(new { error = $"Resource not found: {path}" });

        var contentType = GetContentType(resolved);
        Response.Headers.CacheControl = "public, max-age=120";
        return PhysicalFile(resolved, contentType);
    }

    [HttpGet("resources/rsi-meta")]
    public ActionResult<RsiMetaDto> GetRsiMeta(
        [FromQuery] string path,
        [FromQuery] string? state = null)
    {
        if (string.IsNullOrWhiteSpace(path))
            return BadRequest(new { error = "RSI path is required." });

        try
        {
            var meta = assets.ReadRsiMeta(path, state);
            if (meta == null)
                return NotFound(new { error = $"RSI not found: {path}" });

            return Ok(meta);
        }
        catch (Exception ex)
        {
            logs.Error("Resources", $"Failed to read RSI '{path}': {ex.Message}");
            return BadRequest(new { error = ex.Message });
        }
    }

    private static string GetContentType(string fullPath)
    {
        return Path.GetExtension(fullPath).ToLowerInvariant() switch
        {
            ".png" => "image/png",
            ".jpg" or ".jpeg" => "image/jpeg",
            ".webp" => "image/webp",
            ".svg" => "image/svg+xml",
            ".gif" => "image/gif",
            ".ttf" => "font/ttf",
            ".otf" => "font/otf",
            ".woff" => "font/woff",
            ".woff2" => "font/woff2",
            ".json" => "application/json",
            _ => "application/octet-stream"
        };
    }
}
