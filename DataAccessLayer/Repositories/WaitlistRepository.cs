using Common.Database.Repositories.Generic;
using DataAccessLayer.Entities;
using Microsoft.EntityFrameworkCore;

namespace DataAccessLayer.Repositories;

public class WaitlistRepository : GenericRepository<WaitlistEntry>, IWaitlistRepository
{
    public WaitlistRepository(DbSet<WaitlistEntry> dbSet)
        : base(dbSet)
    {
    }

    public async Task<List<WaitlistEntry>> GetWaitingForUpdateAsync(long classId, CancellationToken ct = default)
    {
        return await _dbSet
            .FromSqlInterpolated($"""
                SELECT * FROM waitlist_entries
                WHERE class_id = {classId} AND status = {WaitlistStatuses.Waiting}
                ORDER BY created_at, id
                FOR UPDATE
                """)
            .ToListAsync(ct);
    }
}
