using Microsoft.SemanticKernel;
using Microsoft.SemanticKernel.Agents;
using Microsoft.SemanticKernel.Agents.Chat;
using Microsoft.SemanticKernel.ChatCompletion;

namespace Pat.Aca.HangmanApi.SemanticKernel
{
#pragma warning disable SKEXP0110 // Type is for evaluation purposes only and is subject to change or removal in future updates. Suppress this diagnostic to proceed.
    public sealed class HangmanTerminationStrategy : Microsoft.SemanticKernel.Agents.Chat.TerminationStrategy
#pragma warning restore SKEXP0110 // Type is for evaluation purposes only and is subject to change or removal in future updates. Suppress this diagnostic to proceed.
    {
        public IReadOnlyList<Agent> Agents { get; init; } = [];

        public Func<ChatMessageContent, int, bool> Condition { get; init; } = (_, _) => false;

        protected override Task<bool> ShouldAgentTerminateAsync(
            Agent agent,
            IReadOnlyList<ChatMessageContent> history,
            CancellationToken cancellationToken)
        {
            return Task.FromResult(
                Agents.Contains(agent) &&
                history.Any(m => Condition(m, history.Count)));
        }
    }
}
