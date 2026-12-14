using Asp.Versioning;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using uGum.Enums;
using uGum.Services;

namespace uGum.Controllers;

[ApiVersion(Constants.Swagger.Version)]
[ApiExplorerSettings(GroupName = Constants.Swagger.GroupName)]
public class GumletApiController : GumletApiControllerBase
{
    private readonly IGumletService _gumletService;

    public GumletApiController(IGumletService gumletService) => _gumletService = gumletService;

    [HttpGet("status")]
    [ProducesResponseType<AssetStatus>(StatusCodes.Status200OK)]
    public Task<AssetStatus> GetStatus(string assetId) =>
        AssetStatuses.Get(_gumletService, assetId, HttpContext?.RequestAborted ?? default);

    [HttpGet("sync/{jobId:guid}")]
    public IActionResult GetSync(Guid jobId, [FromServices] SyncStore store)
    {
        var result = store.Result(jobId);
        return result == null ? NoContent() : Ok(new
        {
            assetId = result.GumletAssetId,
            playbackUrl = result.PlaybackUrl,
            failed = result.Failed
        });
    }
}
