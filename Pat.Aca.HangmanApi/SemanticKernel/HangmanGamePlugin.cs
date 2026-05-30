using Microsoft.SemanticKernel;
using Pat.Aca.HangmanApi.Domain;
using System.ComponentModel;

namespace Pat.Aca.HangmanApi.SemanticKernel;

public sealed class HangmanGamePlugin
{
    private readonly HangmanGameSession _session;

    public HangmanGamePlugin(HangmanGameSession session)
    {
        _session = session;
    }

    public string StartNewGame(string secretWord)
    {
        _session.SecretWord = secretWord.ToLowerInvariant();
        _session.RevealedWord = Enumerable.Repeat('_', _session.SecretWord.Length).ToArray();
        _session.Guessed.Clear();
        _session.Wrongs = 0;
        _session.IsCompleted = false;
        _session.IsStopped = false;
        _session.Winner = null;

        _session.CurrentState = BuildState();

        return _session.CurrentState;
    }

    [KernelFunction("GuessLetter")]
    public string GuessLetter(
    [Description("The agent name, e.g. AgentA or AgentB")] string agentName,
    [Description("A single lowercase letter a-z")] string letter)
    {
        if (_session.IsCompleted || _session.IsStopped)
        {
            return _session.CurrentState;
        }

        _session.GuessCount++;

        if (string.IsNullOrWhiteSpace(letter) || letter.Length != 1 || !char.IsLetter(letter[0]))
        {
            _session.CurrentState = BuildState($"Invalid move by {agentName}: '{letter}' is not a single letter");
            return FinalizeAndReturnCurrentState();
        }

        var guess = char.ToLowerInvariant(letter[0]);

        if (_session.Guessed.Contains(guess))
        {
            _session.CurrentState = BuildState($"Invalid move by {agentName}: '{guess}' was already guessed");
            return FinalizeAndReturnCurrentState();
        }

        _session.Guessed.Add(guess);

        if (_session.SecretWord.Contains(guess))
        {
            for (var i = 0; i < _session.SecretWord.Length; i++)
            {
                if (_session.SecretWord[i] == guess)
                {
                    _session.RevealedWord[i] = guess;
                }
            }

            if (!_session.RevealedWord.Contains('_'))
            {
                _session.IsCompleted = true;
                _session.Winner = agentName;
                _session.CurrentState = BuildState($"Result: {agentName} wins");
                return _session.CurrentState;
            }
        }
        else
        {
            _session.Wrongs++;

            if (_session.Wrongs >= _session.MaxWrongs)
            {
                _session.IsCompleted = true;
                _session.Winner = "Hangman";
                _session.CurrentState = BuildState($"Result: Hangman wins | Reason: max wrong guesses reached | Secret: {_session.SecretWord}");
                return _session.CurrentState;
            }
        }

        return FinalizeAndReturnCurrentState();
    }

    private string BuildState(string? result = null)
    {
        var word = string.Join(' ', _session.RevealedWord);
        var guessed = _session.Guessed.Count == 0
            ? "-"
            : string.Join(",", _session.Guessed.OrderBy(c => c));

        var state =
            $"STATE: Word: {word} | Guessed: {guessed} | Wrongs: {_session.Wrongs}/{_session.MaxWrongs} | Turns: {_session.GuessCount}/{_session.MaxGuesses}";

        if (!string.IsNullOrWhiteSpace(result))
        {
            state += $" | {result}";
        }

        return state;
    }

    private string FinalizeAndReturnCurrentState()
    {
        if (_session.GuessCount >= _session.MaxGuesses && !_session.IsCompleted)
        {
            _session.IsCompleted = true;
            _session.Winner = "Hangman";
            _session.CurrentState = BuildState($"Result: Hangman wins | Reason: max guesses reached | Secret: {_session.SecretWord}");
            return _session.CurrentState;
        }

        _session.CurrentState = BuildState();
        return _session.CurrentState;
    }
}