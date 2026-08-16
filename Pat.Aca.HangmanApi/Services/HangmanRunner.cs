using Microsoft.AspNetCore.SignalR;
using Microsoft.SemanticKernel;
using Microsoft.SemanticKernel.Agents;
using Microsoft.SemanticKernel.ChatCompletion;
using Microsoft.SemanticKernel.Connectors.OpenAI;
using Pat.Aca.HangmanApi.Domain;
using Pat.Aca.HangmanApi.Hubs;
using Pat.Aca.HangmanApi.SemanticKernel;
using Pat.Aca.HangmanApi.Services;
using System.Text.Json;
using static System.Collections.Specialized.BitVector32;

namespace Pat.Aca.HangmanApi.Services;

public sealed class HangmanRunner : IHangmanRunner
{
    private readonly IHubContext<HangmanHub, IHangmanClient> _hubContext;
    private readonly IWordProvider _wordProvider;
    private readonly IGameSessionStore _sessionStore;
    private readonly ILogger<HangmanRunner> _logger;
    private readonly IConfiguration _configuration;

    private const string DefaultModelId = "@cf/meta/llama-3.2-3b-instruct";

    public const string HumanPlayerName = "Human";

    private static readonly string[] AgentsOnlyOrder = ["AgentA", "AgentB"];
    private static readonly string[] AgentsAndHumanOrder = ["AgentA", "AgentB", HumanPlayerName];

    /// <summary>Hard cap on how long a single game may run, so an abandoned game (e.g. a human turn
    /// nobody answers) doesn't sit alive forever on an always-on host.</summary>
    private const int GameTimeoutSeconds = 300;
    private static readonly TimeSpan GameTimeout = TimeSpan.FromSeconds(GameTimeoutSeconds);

    private const string AgentAPrompt = """
You are a chaotic Hangman player.

You must call the HangmanGame-GuessLetter function exactly once.
Do not answer from memory.
Do not describe a guess.
Do not explain anything.
After the function call, output only the returned STATE line.
Tip: The word being guessed is a fruit.

Use:
- agentName = AgentA
- letter = one random lowercase letter a-z not already guessed
""";

    private const string AgentBPrompt = """
You are AgentB playing Hangman.

You must call the HangmanGame-GuessLetter function exactly once.
Do not answer from memory.
Do not describe a guess.
Do not explain anything.
After the function call, output only the returned STATE line.
Tip: The word being guessed is a fruit.

Use:
- agentName = AgentB
- letter = one random lowercase letter a-z not already guessed
- Prefer vowels first, then common consonants
""";

    public HangmanRunner(
        IHubContext<HangmanHub, IHangmanClient> hubContext,
        IWordProvider wordProvider,
        IGameSessionStore sessionStore,
        ILogger<HangmanRunner> logger,
        IConfiguration configuration)
    {
        _hubContext = hubContext;
        _wordProvider = wordProvider;
        _sessionStore = sessionStore;
        _logger = logger;
        _configuration = configuration;
    }

    public string CreateGame(string? gameId = null, bool includeHuman = true)
    {
        var session = new HangmanGameSession(gameId) { IncludeHuman = includeHuman };
        _sessionStore.Add(session);
        return session.GameId;
    }

    public async Task<StartGameStatus> StartGameAsync(string gameId, CancellationToken ct = default)
    {
        var session = _sessionStore.GetById(gameId);
        if (session is null)
        {
            return StartGameStatus.NotFound;
        }

        if (session.IsStarted)
        {
            return StartGameStatus.AlreadyStarted;
        }

        _logger.LogInformation("StartGameAsync BEFORE: GameId={GameId}, IsStarted={IsStarted}, State={State}, Hash={Hash}",
        session.GameId, session.IsStarted, session.CurrentState, System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(session));

        session.IsStarted = true;

        _logger.LogInformation("StartGameAsync AFTER: GameId={GameId}, IsStarted={IsStarted}, State={State}, Hash={Hash}",
        session.GameId, session.IsStarted, session.CurrentState, System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(session));

        session.IsStopped = false;
        session.IsCompleted = false;
        session.Winner = null;
        session.StartedAtUtc = DateTime.UtcNow;

        session.CancellationTokenSource = CancellationTokenSource.CreateLinkedTokenSource(ct);
        session.CancellationTokenSource.CancelAfter(GameTimeout);
        session.RunningTask = Task.Run(
            () => RunGameInternalAsync(session, session.CancellationTokenSource.Token),
            session.CancellationTokenSource.Token);

        return StartGameStatus.Started;
    }

    public async Task<StopGameStatus> StopGameAsync(string gameId)
    {
        var session = _sessionStore.GetById(gameId);
        if (session is null || !session.IsStarted || session.IsCompleted || session.IsStopped)
        {
            return StopGameStatus.NotFound;        
        }

        session.IsStopped = true;
        session.CancellationTokenSource?.Cancel();

        if (session.RunningTask is not null)
        {
            try
            {
                await session.RunningTask;
            }
            catch (OperationCanceledException)
            {
            }
        }

        session.CurrentState = "STATE: Game stopped";

        await _hubContext.Clients.Group(session.GameId).GameStopped(new HangmanStoppedDto
        {
            GameId = session.GameId,
            State = session.CurrentState,
            Reason = "manual"
        });

        return StopGameStatus.Stopped;
    }

    private async Task RunGameInternalAsync(HangmanGameSession session, CancellationToken ct)
    {
        _logger.LogInformation("RunGameInternalAsync ENTER: GameId={GameId}, IsStarted={IsStarted}, State={State}, Hash={Hash}",
        session.GameId, session.IsStarted, session.CurrentState, System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(session));

        try
        {
            var word = await _wordProvider.GetRandomWordAsync(ct);

            var plugin = new HangmanGamePlugin(session);
            var initialState = plugin.StartNewGame(word);

            _logger.LogInformation(
                "Game {GameId} initial state after StartNewGame: {State}",
                session.GameId,
                initialState);

            session.SharedChat.Clear();
            session.SharedChat.AddUserMessage(initialState);

            await _hubContext.Clients.Group(session.GameId).GameStarted(new HangmanStateDto
            {
                GameId = session.GameId,
                State = initialState,
                StartedAtUtc = session.StartedAtUtc,
                TimeoutSeconds = GameTimeoutSeconds
            });

            var agentAKernel = BuildKernelWithGuessOnlyPlugin(plugin);
            var agentBKernel = BuildKernelWithGuessOnlyPlugin(plugin);

            var settings = new OpenAIPromptExecutionSettings
            {
                FunctionChoiceBehavior = FunctionChoiceBehavior.Auto(autoInvoke: true),
                Temperature = 0,
                TopP = 0.2,
                MaxTokens = 40
            };

            var agentA = new ChatCompletionAgent
            {
                Name = "AgentA",
                Instructions = AgentAPrompt,
                Kernel = agentAKernel,
                Arguments = new KernelArguments(settings)
            };

            var agentB = new ChatCompletionAgent
            {
                Name = "AgentB",
                Instructions = AgentBPrompt,
                Kernel = agentBKernel,
                Arguments = new KernelArguments(settings)
            };

            var turnNumber = 0;
            var playerOrder = session.IncludeHuman ? AgentsAndHumanOrder : AgentsOnlyOrder;

            while (!session.IsCompleted && !session.IsStopped && !ct.IsCancellationRequested)
            {
                var agentName = playerOrder[turnNumber % playerOrder.Length];
                session.CurrentTurnPlayer = agentName;

                var beforeState = session.CurrentState;

                string assistantText;
                string updatedState;
                bool changed;

                if (agentName == HumanPlayerName)
                {
                    var letter = await WaitForHumanGuessAsync(session, beforeState, ct);

                    updatedState = plugin.GuessLetter(HumanPlayerName, letter);
                    changed = !string.Equals(beforeState, updatedState, StringComparison.Ordinal);
                    assistantText = $"Human guessed '{letter}'";

                    _logger.LogInformation(
                        "Human guess applied: GameId={GameId}, Letter={Letter}, UpdatedState={UpdatedState}",
                        session.GameId,
                        letter,
                        updatedState);
                }
                else
                {
                    var currentAgent = agentName == "AgentA" ? agentA : agentB;

                    var turnChat = BuildSingleStateChat(
                        currentAgent.Instructions ?? string.Empty,
                        beforeState);

                    var responses = currentAgent.InvokeAsync(turnChat, cancellationToken: ct);

                    assistantText = string.Empty;
                    await foreach (var message in responses.WithCancellation(ct))
                    {
                        if (!string.IsNullOrWhiteSpace(message.Message.Content))
                        {
                            assistantText = message.Message.Content.Trim();
                        }
                    }

                    updatedState = session.CurrentState;
                    changed = !string.Equals(beforeState, updatedState, StringComparison.Ordinal);

                    if (!changed && TryExecuteGuessLetterFallback(plugin, assistantText, out var fallbackState))
                    {
                        updatedState = fallbackState ?? session.CurrentState;
                        changed = !string.Equals(beforeState, updatedState, StringComparison.Ordinal);

                        _logger.LogInformation(
                            "Manual fallback executed tool call: GameId={GameId}, Agent={AgentName}, UpdatedState={UpdatedState}",
                            session.GameId,
                            agentName,
                            updatedState);
                    }
                }

                _logger.LogInformation(
                    "Turn played: GameId={GameId}, Agent={AgentName}, Changed={Changed}, Before={BeforeState}, After={AfterState}, Assistant={AssistantText}",
                    session.GameId,
                    agentName,
                    changed,
                    beforeState,
                    updatedState,
                    assistantText);

                session.SharedChat.Clear();
                session.SharedChat.AddUserMessage(updatedState);

                var turn = new HangmanTurnDto
                {
                    GameId = session.GameId,
                    AgentName = agentName,
                    Message = changed ? updatedState : $"{updatedState} | Note: no state change",
                    Board = updatedState,
                    TimestampUtc = DateTime.UtcNow
                };

                session.Events.Add(new HangmanTurnEvent
                {
                    AgentName = turn.AgentName,
                    Message = turn.Message,
                    Board = turn.Board,
                    TimestampUtc = turn.TimestampUtc
                });

                await _hubContext.Clients.Group(session.GameId).TurnPlayed(turn);


                if (session.IsCompleted || session.IsStopped)
                {
                    break;
                }

                turnNumber++;
                await Task.Delay(900, ct);
            }

            if (session.IsCompleted)
            {
                await _hubContext.Clients.Group(session.GameId).GameFinished(new HangmanResultDto
                {
                    GameId = session.GameId,
                    Winner = session.Winner ?? "Unknown",
                    FinalBoard = session.CurrentState
                });
            }
        }
        catch (OperationCanceledException)
        {
            _logger.LogInformation("Game {GameId} cancelled.", session.GameId);

            // If IsStopped is already true, StopGameAsync triggered this cancellation and has
            // already broadcast GameStopped itself. Otherwise, this is the GameTimeout firing.
            if (!session.IsStopped)
            {
                session.IsStopped = true;
                session.CurrentState = "STATE: Game timed out after " + GameTimeoutSeconds / 60 + " minutes";

                await _hubContext.Clients.Group(session.GameId).GameStopped(new HangmanStoppedDto
                {
                    GameId = session.GameId,
                    State = session.CurrentState,
                    Reason = "timeout"
                });
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error while running hangman game {GameId}", session.GameId);
            await _hubContext.Clients.Group(session.GameId).Error($"Game failed: {ex.Message}");
        }
        finally
        {
            session.RunningTask = null;
            session.CurrentTurnPlayer = null;
            session.PendingHumanGuess = null;

            session.CancellationTokenSource?.Dispose();
            session.CancellationTokenSource = null;
        }
    }

    /// <summary>
    /// Suspends the game loop until the human player's guess arrives via
    /// <see cref="SubmitHumanGuessAsync"/>, or the game is stopped/cancelled.
    /// </summary>
    private async Task<string> WaitForHumanGuessAsync(HangmanGameSession session, string currentState, CancellationToken ct)
    {
        var tcs = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        session.PendingHumanGuess = tcs;

        await _hubContext.Clients.Group(session.GameId).HumanTurnReady(new HangmanStateDto
        {
            GameId = session.GameId,
            AgentName = HumanPlayerName,
            State = currentState
        });

        using var registration = ct.Register(() => tcs.TrySetCanceled(ct));

        try
        {
            return await tcs.Task;
        }
        finally
        {
            session.PendingHumanGuess = null;
        }
    }

    public Task<SubmitHumanGuessStatus> SubmitHumanGuessAsync(string gameId, string letter)
    {
        if (string.IsNullOrWhiteSpace(letter) || letter.Length != 1 || !char.IsLetter(letter[0]))
        {
            return Task.FromResult(SubmitHumanGuessStatus.InvalidLetter);
        }

        var session = _sessionStore.GetById(gameId);
        if (session is null)
        {
            return Task.FromResult(SubmitHumanGuessStatus.NotFound);
        }

        if (!session.IsStarted || session.IsStopped)
        {
            return Task.FromResult(SubmitHumanGuessStatus.NotStarted);
        }

        if (session.IsCompleted)
        {
            return Task.FromResult(SubmitHumanGuessStatus.GameOver);
        }

        var pending = session.PendingHumanGuess;
        if (pending is null || !pending.TrySetResult(letter))
        {
            return Task.FromResult(SubmitHumanGuessStatus.NotHumanTurn);
        }

        return Task.FromResult(SubmitHumanGuessStatus.Accepted);
    }

    private static ChatHistory BuildSingleStateChat(string systemPrompt, string currentState)
    {
        var chat = new ChatHistory();
        chat.AddSystemMessage(systemPrompt);
        chat.AddUserMessage(currentState);
        return chat;
    }    

    private Kernel BuildKernelWithGuessOnlyPlugin(HangmanGamePlugin plugin)
    {
        var modelId = _configuration["Cloudflare:ModelId"] ?? DefaultModelId;
        var apiKey = _configuration["Cloudflare:ApiKey"];
        var baseUrl = _configuration["Cloudflare:BaseUrl"];

        if (string.IsNullOrWhiteSpace(apiKey))
        {
            throw new InvalidOperationException("Cloudflare:ApiKey is missing.");
        }

        if (string.IsNullOrWhiteSpace(baseUrl))
        {
            throw new InvalidOperationException("Cloudflare:BaseUrl is missing.");
        }

        var endpoint = new Uri(baseUrl);

        var builder = Kernel.CreateBuilder();
        builder.AddOpenAIChatCompletion(
            modelId: modelId,
            endpoint: endpoint,
            apiKey: apiKey);

        var kernel = builder.Build();

        kernel.ImportPluginFromObject(plugin, "HangmanGame");

        return kernel;
    }

    private static bool TryExecuteGuessLetterFallback(
    HangmanGamePlugin plugin,
    string assistantText,
    out string? newState)
    {
        newState = null;

        if (string.IsNullOrWhiteSpace(assistantText))
        {
            return false;
        }

        var jsonStart = assistantText.IndexOf('{');
        if (jsonStart < 0)
        {
            return false;
        }

        var jsonCandidate = assistantText[jsonStart..].Trim();

        var firstLineBreak = jsonCandidate.IndexOfAny(['\r', '\n']);
        if (firstLineBreak >= 0)
        {
            jsonCandidate = jsonCandidate[..firstLineBreak].Trim();
        }

        try
        {
            using var doc = JsonDocument.Parse(jsonCandidate);
            var root = doc.RootElement;

            if (!root.TryGetProperty("name", out var nameProp))
            {
                return false;
            }

            var functionName = nameProp.GetString();
            if (!string.Equals(functionName, "HangmanGame-GuessLetter", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            if (!root.TryGetProperty("arguments", out var argsProp) || argsProp.ValueKind != JsonValueKind.Object)
            {
                return false;
            }

            if (!argsProp.TryGetProperty("agentName", out var agentNameProp) ||
                !argsProp.TryGetProperty("letter", out var letterProp))
            {
                return false;
            }

            var agentName = agentNameProp.GetString();
            var letter = letterProp.GetString();

            if (string.IsNullOrWhiteSpace(agentName) || string.IsNullOrWhiteSpace(letter))
            {
                return false;
            }

            newState = plugin.GuessLetter(agentName, letter);
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    public Task<HangmanStatusDto?> GetStatus(string gameId)
    {
        var session = _sessionStore.GetById(gameId);

        if (session is null)
        {
            return Task.FromResult<HangmanStatusDto?>(null);
        }

        _logger.LogInformation(
        "GetStatus: GameId={GameId}, IsStarted={IsStarted}, IsCompleted={IsCompleted}, IsStopped={IsStopped}, State={State}, Hash={Hash}",
        session.GameId,
        session.IsStarted,
        session.IsCompleted,
        session.IsStopped,
        session.CurrentState,
        System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(session));

        return Task.FromResult<HangmanStatusDto?>(new HangmanStatusDto
        {
            GameId = session.GameId,
            IsStarted = session.IsStarted,
            IsCompleted = session.IsCompleted,
            IsStopped = session.IsStopped,
            Winner = session.Winner,
            State = session.CurrentState,
            CurrentTurnPlayer = session.CurrentTurnPlayer,
            IsWaitingForHumanGuess = session.PendingHumanGuess is not null,
            IncludeHuman = session.IncludeHuman,
            StartedAtUtc = session.StartedAtUtc,
            TimeoutSeconds = GameTimeoutSeconds,
            Turns = [.. session.Events.Select(e => new HangmanTurnDto
            {
                GameId = session.GameId,
                AgentName = e.AgentName,
                Message = e.Message,
                Board = e.Board,
                TimestampUtc = e.TimestampUtc
            })]
        });
    }    
}