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

    public string CurrentState { get; set; } = "STATE: Waiting to start";

    public List<HangmanTurnEvent> Events { get; } = [];

    public ChatHistory SharedChat { get; } = new();

    public CancellationTokenSource? CancellationTokenSource { get; set; }
    public Task? RunningTask { get; set; }
}