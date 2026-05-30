using Pat.Aca.HangmanApi.Services;

namespace Pat.Aca.HangmanApi.Services;

public sealed class SimpleWordProvider : IWordProvider
{
    private static readonly string[] Words =
    [
        "apple",
        "grape",
        "melon",
        "peach",
        "mango",
        "berry",
        "lemon"
    ];

    public Task<string> GetRandomWordAsync(CancellationToken ct = default)
    {
        var word = Words[Random.Shared.Next(Words.Length)];
        return Task.FromResult(word);
    }
}