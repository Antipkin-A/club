using Common.Database.Repositories.Generic;
using DataAccessLayer.Entities;
using Microsoft.EntityFrameworkCore;

namespace DataAccessLayer.Repositories;

public class ClassRepository : GenericRepository<Class>, IClassRepository
{
    public ClassRepository(DbSet<Class> dbSet)
        : base(dbSet)
    {
    }

    public async Task<Class?> GetWithEnrollmentsAsync(long id, CancellationToken ct = default)
    {
        return await _dbSet
            .Include(x => x.Enrollments)
            .FirstOrDefaultAsync(x => x.Id == id, ct);
    }

    public async Task<Class?> GetForUpdateAsync(long id, CancellationToken ct = default)
    {
        var classes = await _dbSet
            .FromSqlInterpolated($"SELECT * FROM classes WHERE id = {id} FOR UPDATE")
            .IgnoreQueryFilters()
            .ToListAsync(ct);

        return classes.FirstOrDefault();
    }

    public async Task<List<ScheduleItemData>> GetSchedulePageAsync(
        long userId,
        DateTime from,
        DateTime to,
        long? roomId,
        DateTime? cursorStartsAt,
        long? cursorClassId,
        int take,
        CancellationToken ct = default)
    {
        var query = _dbSet
            .AsNoTracking();

        if (cursorStartsAt.HasValue
            && cursorClassId.HasValue
            && cursorStartsAt.Value >= from)
        {
            var cursorTime = cursorStartsAt.Value;
            var cursorId = cursorClassId.Value;

            query = query.Where(x => x.StartsAt < to
                && (x.StartsAt > cursorTime || (x.StartsAt == cursorTime && x.Id > cursorId)));
        }
        else
        {
            query = query.Where(x => x.StartsAt >= from && x.StartsAt < to);
        }

        if (roomId.HasValue)
        {
            query = query.Where(x => x.RoomId == roomId.Value);
        }

        return await query
            .OrderBy(x => x.StartsAt)
            .ThenBy(x => x.Id)
            .Take(take)
            .Select(x => new ScheduleItemData
            {
                ClassId = x.Id,
                Title = x.Title,
                StartsAt = x.StartsAt,
                DurationMinutes = x.DurationMinutes,
                RoomId = x.RoomId,
                RoomName = x.Room.Name,
                Capacity = x.Capacity,
                ActiveSeats = x.Enrollments
                    .Where(e => e.Status == EnrollmentStatuses.Active)
                    .Sum(e => (int?)e.Seats) ?? 0,
                MySeats = x.Enrollments
                    .Where(e => e.Status == EnrollmentStatuses.Active && e.UserId == userId)
                    .Sum(e => (int?)e.Seats) ?? 0
            })
            .ToListAsync(ct);
    }
}
