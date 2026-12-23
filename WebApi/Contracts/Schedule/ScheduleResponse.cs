namespace WebApi.Contracts.Schedule;

public sealed class ScheduleResponse
{
    public List<ScheduleItemResponse> Items { get; init; } = new();

    public string? ContinuationToken { get; init; }
}
