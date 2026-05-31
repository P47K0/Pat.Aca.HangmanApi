using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Pat.Aca.HangmanApi.Domain;
using Pat.Aca.HangmanApi.Services;

namespace Pat.Aca.HangmanApi.Controllers;

[ApiController]
[Route("api/hangman")]
public sealed class HangmanController : ControllerBase
{
    private readonly IHangmanRunner _runner;
    private readonly IConfiguration _configuration;

    public HangmanController(IHangmanRunner runner, IConfiguration configuration)
    {
        _runner = runner;
        _configuration = configuration;
    }

    [HttpPost("create")]
    public ActionResult<CreateGameResponse> Create()
    {
        var gameId = _runner.CreateGame();
        return Ok(new CreateGameResponse { GameId = gameId });
    }

    [EnableRateLimiting("start-game")]
    [HttpPost("{gameId}/start")]
    public async Task<ActionResult> Start(string gameId, CancellationToken cancellationToken)
    {
        var expectedApiKey = _configuration["ProxyApiKey"];
        var actualApiKey = Request.Headers["X-Api-Key"].FirstOrDefault();

        if (string.IsNullOrWhiteSpace(actualApiKey) || actualApiKey != expectedApiKey)
        {
            return Unauthorized(new { message = "Unauthorized" });
        }

        var result = await _runner.StartGameAsync(gameId, cancellationToken);
                
        if (result == StartGameStatus.NotFound)
        {
            return NotFound(new { message = $"Game '{gameId}' not found." });
        }

        if (result == StartGameStatus.AlreadyStarted)        
        {
            return Conflict(new { message = $"Game '{gameId}' has already been started." });
        }

        
        if (result != StartGameStatus.Started)
        {
            return Conflict(new { message = $"Game '{gameId}' could not be started." });
        }

        return Accepted(new
        {
            gameId,
            status = "started"
        });
    }

    [HttpPost("{gameId}/stop")]
    public async Task<ActionResult> Stop(string gameId)
    {
        var result = await _runner.StopGameAsync(gameId);
        if (result == StopGameStatus.NotFound)
        {
            return NotFound(new { message = $"Game '{gameId}' not found." });
        }

        if (result == StopGameStatus.AlreadyStopped)
        {
            return Conflict(new { message = $"Game '{gameId}' has already been stopped." });
        }

        return Ok(new
        {
            gameId,
            status = "stopped"
        });
    }

    [HttpGet("{gameId}/status")]
    public ActionResult<HangmanStatusDto> Status(string gameId)
    {
        var result = _runner.GetStatus(gameId);
        if (result == null)
        {
            return NotFound(new { message = $"Game '{gameId}' not found." });
        }

        var status = _runner.GetStatus(gameId);

        return Ok(status);
    }
}