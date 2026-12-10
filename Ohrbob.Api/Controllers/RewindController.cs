using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Ohrbob.Api.Services;
using Ohrbob.Server.Shared.Requests;

namespace Ohrbob.Api.Controllers;

[ApiController]
[Route("api/[controller]")]
public class RewindController : ControllerBase
{
    private readonly AccountService _accounts;
    private readonly RewindService _rewind;

    public RewindController(AccountService accounts, RewindService rewind)
    {
        _accounts = accounts;
        _rewind = rewind;
    }

    [EndpointSummary("Get the current account-year Rewind")]
    [EndpointDescription(@"Returns listening minutes and distinct episode, feed and station counts
for the account year to date, plus a same-length comparison against the previous
account year when it was covered by stats collection.

404 - Account not found")]
    [Authorize(Policy = Consts.GetAccountPolicy)]
    [HttpGet("account/{accountId}")]
    public async Task<ActionResult<RewindDto>> GetForAccount(string accountId)
    {
        var account = await _accounts.GetAsync(accountId);
        if (account == null) return NotFound();

        return Ok(await _rewind.GetForAccountAsync(account, DateTime.UtcNow));
    }
}
