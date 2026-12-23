using Common.Database.Repositories.Generic;
using DataAccessLayer.Entities;

namespace DataAccessLayer.Repositories;

public interface IWaitlistRepository : IGenericRepository<WaitlistEntry>
{
    Task<List<WaitlistEntry>> GetWaitingForUpdateAsync(long classId, CancellationToken ct = default);

    Task<WaitlistEntry?> GetWaitingAsync(
        long userId,
        long classId,
        CancellationToken ct = default);

    Task<int> GetWaitingPositionAsync(
        long classId,
        DateTime createdAt,
        long entryId,
        CancellationToken ct = default);

    Task<WaitlistEntry?> GetForUpdateAsync(long id, CancellationToken ct = default);
}
