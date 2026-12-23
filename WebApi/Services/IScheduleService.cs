using WebApi.Contracts.Schedule;
using WebApi.Schedule;

namespace WebApi.Services;

public interface IScheduleService
{
    Task<ScheduleResponse> GetAsync(
        long userId,
        DateTime from,
        DateTime to,
        long? roomId,
        int limit,
        ScheduleCursor? cursor,
        CancellationToken ct = default);
}
