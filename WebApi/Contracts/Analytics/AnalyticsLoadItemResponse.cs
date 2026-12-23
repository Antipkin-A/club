namespace WebApi.Contracts.Analytics;

public sealed class AnalyticsLoadItemResponse
{
    public DateOnly Date { get; init; }

    public AnalyticsRoomResponse Room { get; init; } = null!;

    public int ClassesCount { get; init; }

    public int TotalCapacity { get; init; }

    public int BookedSeats { get; init; }
}
