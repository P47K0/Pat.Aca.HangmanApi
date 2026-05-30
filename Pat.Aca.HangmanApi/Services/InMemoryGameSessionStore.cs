using Pat.Aca.HangmanApi.Domain;
using Pat.Aca.HangmanApi.Services;
using System.Collections.Concurrent;

namespace Pat.Aca.HangmanApi.Services;

public sealed class InMemoryGameSessionStore : IGameSessionStore
{
    private readonly ConcurrentDictionary<string, HangmanGameSession> _sessions = new();

    public void Add(HangmanGameSession session) => _sessions[session.GameId] = session;

    public HangmanGameSession? GetById(string gameId)
        => _sessions.TryGetValue(gameId, out var session) ? session : null;

    public void Remove(string gameId)
        => _sessions.TryRemove(gameId, out _);
}