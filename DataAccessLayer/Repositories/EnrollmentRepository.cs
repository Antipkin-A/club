using Common.Database.Repositories.Generic;
using DataAccessLayer.Entities;
using Microsoft.EntityFrameworkCore;

namespace DataAccessLayer.Repositories;

public class EnrollmentRepository : GenericRepository<Enrollment>, IEnrollmentRepository
{
    public EnrollmentRepository(DbSet<Enrollment> dbSet)
        : base(dbSet)
    {
    }

    public async Task<List<Enrollment>> GetByUserAsync(long userId, CancellationToken ct = default)
    {
        return await _dbSet
            .Where(x => x.UserId == userId)
            .ToListAsync(ct);
    }

    public async Task<int> GetActiveSeatsAsync(long classId, CancellationToken ct = default)
    {
        return await _dbSet
            .Where(x => x.ClassId == classId && x.Status == EnrollmentStatuses.Active)
            .SumAsync(x => (int?)x.Seats, ct) ?? 0;
    }

    public async Task<Enrollment?> GetAsNoTrackingAsync(long id, CancellationToken ct = default)
    {
        return await _dbSet
            .AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == id, ct);
    }

    public async Task<Enrollment?> GetForUpdateAsync(long id, CancellationToken ct = default)
    {
        var enrollments = await _dbSet
            .FromSqlInterpolated($"SELECT * FROM enrollments WHERE id = {id} FOR UPDATE")
            .ToListAsync(ct);

        return enrollments.FirstOrDefault();
    }
}
