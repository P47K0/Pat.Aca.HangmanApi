namespace Pat.Aca.HangmanApi.Services;

public interface IWordProvider
{
    Task<string> GetRandomWordAsync(CancellationToken ct = default);
}