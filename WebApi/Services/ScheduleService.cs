using DataAccessLayer.UnitOfWork;
using WebApi.Contracts.Schedule;
using WebApi.Schedule;

namespace WebApi.Services;

public class ScheduleService : IScheduleService
{
    private readonly IUnitOfWork _unitOfWork;

    public ScheduleService(IUnitOfWork unitOfWork)
    {
        _unitOfWork = unitOfWork;
    }

    public async Task<ScheduleResponse> GetAsync(
        long userId,
        DateTime from,
        DateTime to,
        long? roomId,
        int limit,
        ScheduleCursor? cursor,
        CancellationToken ct = default)
    {
        // решение: при равном времени начала порядок и keyset-курсор дополнительно по id занятия.
        var rows = await _unitOfWork.Class.GetSchedulePageAsync(
            userId,
            from,
            to,
            roomId,
            cursor?.StartsAt,
            cursor?.ClassId,
            limit + 1,
            ct);

        var hasMore = rows.Count > limit;
        var page = hasMore ? rows.Take(limit).ToList() : rows;
        var continuationToken = hasMore && page.Count > 0
            ? ScheduleCursorCodec.Encode(page[^1].StartsAt, page[^1].ClassId)
            : null;

        var items = page
            .Select(x => new ScheduleItemResponse
            {
                ClassId = x.ClassId,
                Title = x.Title,
                StartsAt = x.StartsAt,
                DurationMinutes = x.DurationMinutes,
                Room = new ScheduleRoomResponse
                {
                    Id = x.RoomId,
                    Name = x.RoomName
                },
                Capacity = x.Capacity,
                FreeSeats = Math.Max(0, x.Capacity - x.ActiveSeats),
                MySeats = x.MySeats
            })
            .ToList();

        return new ScheduleResponse
        {
            Items = items,
            ContinuationToken = continuationToken
        };
    }
}
