using Pat.Aca.HangmanApi.Domain;

namespace Pat.Aca.HangmanApi.Services
{
    public interface IHangmanRunner
    {
        string CreateGame(string? gameId = null);
        Task<HangmanStatusDto?> GetStatus(string gameId);
        Task<StartGameStatus> StartGameAsync(string gameId, CancellationToken cancellationToken = default);
        Task<StopGameStatus> StopGameAsync(string gameId);
    }
}