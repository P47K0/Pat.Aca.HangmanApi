using Pat.Aca.HangmanApi.Domain;

namespace Pat.Aca.HangmanApi.Services;

public interface IGameSessionStore
{
    void Add(HangmanGameSession session);
    HangmanGameSession? GetById(string gameId);
    void Remove(string gameId);
}