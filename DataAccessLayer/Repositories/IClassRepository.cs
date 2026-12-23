using Common.Database.Repositories.Generic;
using DataAccessLayer.Entities;

namespace DataAccessLayer.Repositories;

public interface IClassRepository : IGenericRepository<Class>
{
    Task<Class?> GetWithEnrollmentsAsync(long id, CancellationToken ct = default);

    Task<Class?> GetForUpdateAsync(long id, CancellationToken ct = default);

    Task<List<ScheduleItemData>> GetSchedulePageAsync(
        long userId,
        DateTime from,
        DateTime to,
        long? roomId,
        DateTime? cursorStartsAt,
        long? cursorClassId,
        int take,
        CancellationToken ct = default);
}
