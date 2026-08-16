namespace Pat.Aca.HangmanApi.Domain;

public sealed class CreateGameResponse
{
    public string GameId { get; set; } = string.Empty;
}

public sealed class HangmanStateDto
{
    public string AgentName { get; set; } = string.Empty;
    public string GameId { get; set; } = string.Empty;
    public string State { get; set; } = string.Empty;
    public DateTime? StartedAtUtc { get; set; }
    public int TimeoutSeconds { get; set; }
}

public sealed class HangmanTurnDto
{
    public string GameId { get; set; } = string.Empty;
    public string AgentName { get; set; } = string.Empty;
    public string Message { get; set; } = string.Empty;
    public string Board { get; set; } = string.Empty;
    public DateTime TimestampUtc { get; set; }
}

public sealed class HangmanResultDto
{
    public string GameId { get; set; } = string.Empty;
    public string Winner { get; set; } = string.Empty;
    public string FinalBoard { get; set; } = string.Empty;
}

public sealed class HangmanStoppedDto
{
    public string GameId { get; set; } = string.Empty;
    public string State { get; set; } = string.Empty;

    /// <summary>"manual" (Stop endpoint called) or "timeout" (auto-ended after the game time limit).</summary>
    public string Reason { get; set; } = "manual";
}

public sealed class HangmanStatusDto
{
    public string GameId { get; set; } = string.Empty;
    public bool IsStarted { get; set; }
    public bool IsCompleted { get; set; }
    public bool IsStopped { get; set; }
    public string? Winner { get; set; }
    public string State { get; set; } = string.Empty;
    public string? CurrentTurnPlayer { get; set; }
    public bool IsWaitingForHumanGuess { get; set; }
    public bool IncludeHuman { get; set; }
    public DateTime? StartedAtUtc { get; set; }
    public int TimeoutSeconds { get; set; }
    public List<HangmanTurnDto> Turns { get; set; } = [];
}

public sealed class HumanGuessRequest
{
    public string Letter { get; set; } = string.Empty;
}

public enum StartGameStatus
{
    Started,
    NotFound,
    AlreadyStarted
}

public enum StopGameStatus
{
    Stopped,
    NotFound,
    AlreadyStopped
}

public enum SubmitHumanGuessStatus
{
    Accepted,
    NotFound,
    NotStarted,
    GameOver,
    NotHumanTurn,
    InvalidLetter
}