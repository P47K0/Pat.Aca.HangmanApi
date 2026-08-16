using Microsoft.SemanticKernel.ChatCompletion;

namespace Pat.Aca.HangmanApi.Domain;

public sealed class HangmanGameSession
{
    public HangmanGameSession(string? gameId)
    {
        GameId = gameId ?? Guid.NewGuid().ToString("N");
    }

    public string GameId { get; init; }

    public string SecretWord { get; set; } = string.Empty;
    public char[] RevealedWord { get; set; } = [];
    public HashSet<char> Guessed { get; } = [];
    public int Wrongs { get; set; }
    public int MaxWrongs { get; init; } = 6;

    public int MaxGuesses { get; init; } = 12;

    public int GuessCount { get; set; }

    public bool IsStarted { get; set; }
    public bool IsCompleted { get; set; }
    public bool IsStopped { get; set; }
    public string? Winner { get; set; }

    /// <summary>Whether this game's turn rotation includes a human player alongside AgentA/AgentB.</summary>
    public bool IncludeHuman { get; init; } = true;

    /// <summary>When the game was started; used to enforce the overall game time limit.</summary>
    public DateTime? StartedAtUtc { get; set; }

    public string CurrentState { get; set; } = "STATE: Waiting to start";

    public List<HangmanTurnEvent> Events { get; } = [];

    public ChatHistory SharedChat { get; } = new();

    public CancellationTokenSource? CancellationTokenSource { get; set; }
    public Task? RunningTask { get; set; }

    /// <summary>Name of the player whose turn is currently in progress, if any.</summary>
    public string? CurrentTurnPlayer { get; set; }

    /// <summary>
    /// Set by the game loop while waiting on the human player's move; completed by
    /// <see cref="Services.IHangmanRunner.SubmitHumanGuessAsync"/> when the frontend posts a guess.
    /// Null whenever it is not the human's turn.
    /// </summary>
    public TaskCompletionSource<string>? PendingHumanGuess { get; set; }
}