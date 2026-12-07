using Microsoft.AspNetCore.Mvc;
using SS14XamlEditor.Backend.Services;

namespace SS14XamlEditor.Backend.Controllers;

[ApiController]
[Route("api/logs")]
public sealed class LogsController(AppLogService logs) : ControllerBase
{
    [HttpGet]
    public ActionResult<List<AppLogEntry>> GetLogs()
    {
        return Ok(logs.GetAll());
    }

    [HttpDelete]
    public IActionResult ClearLogs()
    {
        logs.Clear();
        return Ok(new { ok = true });
    }
}