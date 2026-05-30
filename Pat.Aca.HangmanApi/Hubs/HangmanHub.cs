using Microsoft.AspNetCore.SignalR;
using Pat.Aca.HangmanApi.Hubs;

namespace Pat.Aca.HangmanApi.Hubs;

public sealed class HangmanHub : Hub<IHangmanClient>
{
    public Task JoinGame(string gameId) => Groups.AddToGroupAsync(Context.ConnectionId, gameId);
    public Task LeaveGame(string gameId) => Groups.RemoveFromGroupAsync(Context.ConnectionId, gameId);
}