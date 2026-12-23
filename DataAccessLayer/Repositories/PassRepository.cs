using Common.Database.Repositories.Generic;
using DataAccessLayer.Entities;
using Microsoft.EntityFrameworkCore;

namespace DataAccessLayer.Repositories;

public class PassRepository : GenericRepository<Pass>, IPassRepository
{
    public PassRepository(DbSet<Pass> dbSet)
        : base(dbSet)
    {
    }

    public async Task<Pass?> GetByUserAsync(long userId, CancellationToken ct = default)
    {
        return await _dbSet.FirstOrDefaultAsync(x => x.UserId == userId, ct);
    }

    public async Task<Pass?> GetByUserForUpdateAsync(long userId, CancellationToken ct = default)
    {
        var passes = await _dbSet
            .FromSqlInterpolated($"SELECT * FROM passes WHERE user_id = {userId} FOR UPDATE")
            .ToListAsync(ct);

        return passes.FirstOrDefault();
    }

    public async Task<List<Pass>> GetByUsersForUpdateAsync(
        IReadOnlyCollection<long> userIds,
        CancellationToken ct = default)
    {
        if (userIds.Count == 0)
        {
            return new List<Pass>();
        }

        var ids = userIds.Distinct().OrderBy(x => x).ToArray();

        return await _dbSet
            .FromSqlInterpolated($"""
                SELECT * FROM passes
                WHERE user_id = ANY({ids})
                ORDER BY user_id
                FOR UPDATE
                """)
            .ToListAsync(ct);
    }
}
