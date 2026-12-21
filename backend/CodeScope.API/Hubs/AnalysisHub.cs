using Microsoft.AspNetCore.SignalR;

namespace CodeScope.API.Hubs;

public sealed class AnalysisHub : Hub
{
    public Task SubscribeToRun(Guid runId) =>
        Groups.AddToGroupAsync(Context.ConnectionId, GroupName(runId));

    public Task UnsubscribeFromRun(Guid runId) =>
        Groups.RemoveFromGroupAsync(Context.ConnectionId, GroupName(runId));

    public static string GroupName(Guid runId) => $"run-{runId:N}";
}
