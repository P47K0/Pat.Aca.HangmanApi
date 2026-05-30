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

    public string CreateGame(string? gameId = null)
    {
        var session = new HangmanGameSession(gameId);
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

        session.CancellationTokenSource = CancellationTokenSource.CreateLinkedTokenSource(ct);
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

        var beforeState = session.CurrentState;
        session.CurrentState = "STATE: Game stopped";

        await _hubContext.Clients.Group(session.GameId).GameStopped(new HangmanStoppedDto
        {
            GameId = session.GameId,
            State = session.CurrentState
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
                State = initialState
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

            while (!session.IsCompleted && !session.IsStopped && !ct.IsCancellationRequested)
            {
                var currentAgent = turnNumber % 2 == 0 ? agentA : agentB;
                var agentName = currentAgent.Name ?? "Unknown";

                var beforeState = session.CurrentState;                

                var turnChat = BuildSingleStateChat(
                    currentAgent.Instructions ?? string.Empty,
                    beforeState);

                var responses = currentAgent.InvokeAsync(turnChat, cancellationToken: ct);

                string assistantText = string.Empty;
                await foreach (var message in responses.WithCancellation(ct))
                {
                    if (!string.IsNullOrWhiteSpace(message.Message.Content))
                    {
                        assistantText = message.Message.Content.Trim();
                    }
                }

                var updatedState = session.CurrentState;
                var changed = !string.Equals(beforeState, updatedState, StringComparison.Ordinal);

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
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error while running hangman game {GameId}", session.GameId);
            await _hubContext.Clients.Group(session.GameId).Error($"Game failed: {ex.Message}");
        }
        finally
        {
            session.RunningTask = null;

            session.CancellationTokenSource?.Dispose();
            session.CancellationTokenSource = null;
        }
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
        var accountId = _configuration["Cloudflare:AccountId"];

        if (string.IsNullOrWhiteSpace(apiKey))
        {
            throw new InvalidOperationException("Cloudflare:ApiKey is missing.");
        }

        if (string.IsNullOrWhiteSpace(accountId))
        {
            throw new InvalidOperationException("Cloudflare:AccountId is missing.");
        }

        var endpoint = new Uri($"https://api.cloudflare.com/client/v4/accounts/{accountId}/ai/v1");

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

    Task<StopGameStatus> IHangmanRunner.StopGameAsync(string gameId)
    {
        throw new NotImplementedException();
    }
}