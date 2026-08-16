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
    public ActionResult<CreateGameResponse> Create([FromQuery] bool includeHuman = true)
    {
        var gameId = _runner.CreateGame(includeHuman: includeHuman);
        return Ok(new CreateGameResponse { GameId = gameId });
    }

    [EnableRateLimiting("start-game")]
    [HttpPost("{gameId}/start")]
    public async Task<ActionResult> Start(
        string gameId,
        [FromHeader(Name = "X-Api-Key")] string? apiKey,
        CancellationToken cancellationToken)
    {
        var expectedApiKey = _configuration["ProxyApiKey"];

        if (string.IsNullOrWhiteSpace(apiKey) || apiKey != expectedApiKey)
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

    [HttpPost("{gameId}/guess")]
    public async Task<ActionResult> Guess(string gameId, [FromBody] HumanGuessRequest request)
    {
        var result = await _runner.SubmitHumanGuessAsync(gameId, request?.Letter ?? string.Empty);

        return result switch
        {
            SubmitHumanGuessStatus.Accepted => Accepted(new { gameId, status = "accepted" }),
            SubmitHumanGuessStatus.NotFound => NotFound(new { message = $"Game '{gameId}' not found." }),
            SubmitHumanGuessStatus.NotStarted => Conflict(new { message = $"Game '{gameId}' is not running." }),
            SubmitHumanGuessStatus.GameOver => Conflict(new { message = $"Game '{gameId}' has already finished." }),
            SubmitHumanGuessStatus.NotHumanTurn => Conflict(new { message = "It is not the human player's turn." }),
            SubmitHumanGuessStatus.InvalidLetter => BadRequest(new { message = "Letter must be a single a-z character." }),
            _ => Conflict(new { message = "Could not submit guess." })
        };
    }

    [HttpGet("{gameId}/status")]
    public async Task<ActionResult<HangmanStatusDto>> Status(string gameId)
    {
        var status = await _runner.GetStatus(gameId);
        if (status is null)
        {
            return NotFound(new { message = $"Game '{gameId}' not found." });
        }

        return Ok(status);
    }
}