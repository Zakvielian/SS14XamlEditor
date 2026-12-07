using Microsoft.AspNetCore.Mvc;
using SS14XamlEditor.Backend.Models;
using SS14XamlEditor.Backend.Services;

namespace SS14XamlEditor.Backend.Controllers;

[ApiController]
[Route("api/catalog")]
public sealed class CatalogController(
    WorkspaceService workspace,
    ControlCatalogService catalog) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<ControlCatalogDto>> GetCatalog(
        [FromQuery] bool wait = true,
        CancellationToken cancellationToken = default)
    {
        try
        {
            return Ok(await catalog.GetCatalogAsync(wait, cancellationToken));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return StatusCode(499);
        }
    }

    [HttpPost("rescan")]
    public async Task<ActionResult<ControlCatalogDto>> Rescan(CancellationToken cancellationToken = default)
    {
        var current = workspace.GetCurrentWorkspace();
        if (current == null)
            return BadRequest(new { error = "Workspace is not opened." });

        try
        {
            return Ok(await catalog.RescanAsync(current.RootPath, cancellationToken));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return StatusCode(499);
        }
    }
}