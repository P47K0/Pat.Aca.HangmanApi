namespace Pat.Aca.HangmanApi.Domain
{
    public sealed class HangmanTurnEvent
    {
        public string AgentName { get; set; } = string.Empty;
        public string Message { get; set; } = string.Empty;
        public string Board { get; set; } = string.Empty;
        public DateTime TimestampUtc { get; set; }
    }
}
