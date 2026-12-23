namespace WebApi.Contracts.Analytics;

public sealed class AnalyticsLoadResponse
{
    public List<AnalyticsLoadItemResponse> Items { get; init; } = new();
}
