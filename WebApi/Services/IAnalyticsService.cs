using WebApi.Contracts.Analytics;

namespace WebApi.Services;

public interface IAnalyticsService
{
    Task<AnalyticsLoadResponse> GetLoadAsync(
        DateOnly from,
        DateOnly to,
        long? roomId,
        CancellationToken ct = default);
}
