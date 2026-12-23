using DataAccessLayer.UnitOfWork;
using WebApi.Contracts.Analytics;

namespace WebApi.Services;

public class AnalyticsService : IAnalyticsService
{
    private readonly IUnitOfWork _unitOfWork;

    public AnalyticsService(IUnitOfWork unitOfWork)
    {
        _unitOfWork = unitOfWork;
    }

    public async Task<AnalyticsLoadResponse> GetLoadAsync(
        DateOnly from,
        DateOnly to,
        long? roomId,
        CancellationToken ct = default)
    {
        var rows = await _unitOfWork.Analytics.GetLoadAsync(from, to, roomId, ct);

        var items = rows
            .Select(x => new AnalyticsLoadItemResponse
            {
                Date = x.Date,
                Room = new AnalyticsRoomResponse
                {
                    Id = x.RoomId,
                    Name = x.RoomName
                },
                ClassesCount = x.ClassesCount,
                TotalCapacity = x.TotalCapacity,
                BookedSeats = x.BookedSeats
            })
            .ToList();

        return new AnalyticsLoadResponse
        {
            Items = items
        };
    }
}
