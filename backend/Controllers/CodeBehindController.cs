using Microsoft.AspNetCore.Mvc;
using SS14XamlEditor.Backend.Models;
using SS14XamlEditor.Backend.Services;

namespace SS14XamlEditor.Backend.Controllers;

[ApiController]
[Route("api/codebehind")]
public sealed class CodeBehindController(
    CodeBehindGeneratorService generator,
    AppLogService logs) : ControllerBase
{
    [HttpPost("inspect")]
    public async Task<ActionResult<CodeBehindInspectDto>> Inspect(
        [FromBody] CodeBehindInspectRequest request,
        CancellationToken cancellationToken = default)
    {
        try
        {
            return Ok(await generator.InspectAsync(request, cancellationToken));
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            logs.Warn("CodeBehind", ex.Message);
            return BadRequest(new { error = ex.Message });
        }
    }

    [HttpPost("preview")]
    public async Task<ActionResult<CodeBehindPreviewDto>> Preview(
        [FromBody] CodeBehindGenerateRequest request,
        CancellationToken cancellationToken = default)
    {
        try
        {
            return Ok(await generator.PreviewAsync(request, cancellationToken));
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            logs.Warn("CodeBehind", ex.Message);
            return BadRequest(new { error = ex.Message });
        }
    }

    [HttpPost("apply")]
    public async Task<ActionResult<CodeBehindApplyResultDto>> Apply(
        [FromBody] CodeBehindGenerateRequest request,
        CancellationToken cancellationToken = default)
    {
        try
        {
            return Ok(await generator.ApplyAsync(request, cancellationToken));
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            logs.Error("CodeBehind", ex.Message);
            return BadRequest(new { error = ex.Message });
        }
    }
}
