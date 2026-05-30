using Microsoft.AspNetCore.Mvc;
using Pat.Aca.HangmanApi.Domain;
using Pat.Aca.HangmanApi.Services;

namespace Pat.Aca.HangmanApi.Controllers;

[ApiController]
[Route("api/hangman")]
public sealed class HangmanController : ControllerBase
{
    private readonly IHangmanRunner _runner;

    public HangmanController(IHangmanRunner runner)
    {
        _runner = runner;                
    }

    [HttpPost("create")]
    public ActionResult<CreateGameResponse> Create()
    {
        var gameId = _runner.CreateGame();
        return Ok(new CreateGameResponse { GameId = gameId });
    }

    [HttpPost("{gameId}/start")]
    public async Task<ActionResult> Start(string gameId, CancellationToken cancellationToken)
    {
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