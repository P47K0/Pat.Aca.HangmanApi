using Pat.Aca.HangmanApi.Domain;

namespace Pat.Aca.HangmanApi.Hubs;

public interface IHangmanClient
{
    Task GameStarted(HangmanStateDto state);

    Task HumanTurnReady(HangmanStateDto state);

    Task TurnPlayed(HangmanTurnDto turn);
    Task GameFinished(HangmanResultDto result);
    Task GameStopped(HangmanStoppedDto result);
    Task Error(string message);
}