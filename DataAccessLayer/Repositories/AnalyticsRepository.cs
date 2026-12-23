using Common.Database.Repositories.Generic;
using DataAccessLayer.Entities;
using Microsoft.EntityFrameworkCore;

namespace DataAccessLayer.Repositories;

public class AnalyticsRepository : GenericRepository<Class>, IAnalyticsRepository
{
    private readonly ClubDbContext _context;

    public AnalyticsRepository(ClubDbContext context)
        : base(context.Set<Class>())
    {
        _context = context;
    }

    public async Task<List<AnalyticsLoadData>> GetLoadAsync(
        DateOnly from,
        DateOnly to,
        long? roomId,
        CancellationToken ct = default)
    {
        var database = _context.Database;

        if (roomId.HasValue)
        {
            var room = roomId.Value;

            return await database
                .SqlQuery<AnalyticsLoadData>($"""
                    SELECT
                        (c.starts_at AT TIME ZONE 'UTC')::date AS "Date",
                        c.room_id AS "RoomId",
                        r.name AS "RoomName",
                        COUNT(*)::int AS "ClassesCount",
                        SUM(c.capacity)::int AS "TotalCapacity",
                        COALESCE(SUM(e.booked), 0)::int AS "BookedSeats"
                    FROM classes c
                    INNER JOIN rooms r ON r.id = c.room_id
                    LEFT JOIN (
                        SELECT class_id, SUM(seats) AS booked
                        FROM enrollments
                        WHERE status = {EnrollmentStatuses.Active}
                        GROUP BY class_id
                    ) e ON e.class_id = c.id
                    WHERE c.is_cancelled = FALSE
                        AND (c.starts_at AT TIME ZONE 'UTC')::date >= {from}
                        AND (c.starts_at AT TIME ZONE 'UTC')::date <= {to}
                        AND c.room_id = {room}
                    GROUP BY (c.starts_at AT TIME ZONE 'UTC')::date, c.room_id, r.name
                    ORDER BY (c.starts_at AT TIME ZONE 'UTC')::date, c.room_id
                    """)
                .ToListAsync(ct);
        }

        return await database
            .SqlQuery<AnalyticsLoadData>($"""
                SELECT
                    (c.starts_at AT TIME ZONE 'UTC')::date AS "Date",
                    c.room_id AS "RoomId",
                    r.name AS "RoomName",
                    COUNT(*)::int AS "ClassesCount",
                    SUM(c.capacity)::int AS "TotalCapacity",
                    COALESCE(SUM(e.booked), 0)::int AS "BookedSeats"
                FROM classes c
                INNER JOIN rooms r ON r.id = c.room_id
                LEFT JOIN (
                    SELECT class_id, SUM(seats) AS booked
                    FROM enrollments
                    WHERE status = {EnrollmentStatuses.Active}
                    GROUP BY class_id
                ) e ON e.class_id = c.id
                WHERE c.is_cancelled = FALSE
                    AND (c.starts_at AT TIME ZONE 'UTC')::date >= {from}
                    AND (c.starts_at AT TIME ZONE 'UTC')::date <= {to}
                GROUP BY (c.starts_at AT TIME ZONE 'UTC')::date, c.room_id, r.name
                ORDER BY (c.starts_at AT TIME ZONE 'UTC')::date, c.room_id
                """)
            .ToListAsync(ct);
    }
}
