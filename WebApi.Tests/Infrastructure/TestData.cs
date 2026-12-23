using DataAccessLayer;
using DataAccessLayer.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using WebApi.Auth;

namespace WebApi.Tests.Infrastructure;

public static class TestData
{
    public static async Task<TestUser> CreateUserAsync(
        int remainingVisits = 10,
        DateOnly? validUntil = null,
        string role = "user",
        string? email = null)
    {
        return await TestApp.WithServicesAsync(async provider =>
        {
            var dbContext = provider.GetRequiredService<ClubDbContext>();
            var tokenService = provider.GetRequiredService<AccessTokenService>();

            var user = new User
            {
                Email = email ?? $"test-{Guid.NewGuid():N}@club.test",
                PasswordHash = "unused",
                Role = role,
                CreatedAt = UtcNow()
            };

            await dbContext.Users.AddAsync(user);
            await dbContext.SaveChangesAsync();

            var pass = new Pass
            {
                UserId = user.Id,
                RemainingVisits = remainingVisits,
                ValidUntil = validUntil ?? DateOnly.FromDateTime(DateTime.UtcNow.AddDays(30))
            };

            await dbContext.Passes.AddAsync(pass);
            await dbContext.SaveChangesAsync();

            var token = tokenService.Create(user).AccessToken;

            return new TestUser(user.Id, user.Email, token, pass.Id);
        });
    }

    public static async Task<long> CreateRoomAsync(string? name = null)
    {
        return await TestApp.WithDbAsync(async dbContext =>
        {
            var room = new Room
            {
                Name = name ?? $"Test room {Guid.NewGuid():N}"
            };

            await dbContext.Rooms.AddAsync(room);
            await dbContext.SaveChangesAsync();

            return room.Id;
        });
    }

    public static async Task<TestClass> CreateClassAsync(
        DateTime? startsAt = null,
        int capacity = 10,
        bool isCancelled = false,
        long? roomId = null,
        string? title = null,
        int durationMinutes = 60)
    {
        return await TestApp.WithDbAsync(async dbContext =>
        {
            var resolvedRoomId = roomId ?? await GetDefaultRoomIdAsync(dbContext);

            var scheduledClass = new Class
            {
                RoomId = resolvedRoomId,
                Title = title ?? $"Test class {Guid.NewGuid():N}",
                StartsAt = startsAt ?? UtcNow().AddHours(3),
                DurationMinutes = durationMinutes,
                Capacity = capacity,
                IsCancelled = isCancelled
            };

            await dbContext.Classes.AddAsync(scheduledClass);
            await dbContext.SaveChangesAsync();

            return new TestClass(
                scheduledClass.Id,
                scheduledClass.RoomId,
                scheduledClass.Title,
                scheduledClass.StartsAt,
                scheduledClass.DurationMinutes,
                scheduledClass.Capacity);
        });
    }

    public static async Task<Enrollment> CreateEnrollmentAsync(
        long userId,
        long classId,
        int seats = 1,
        string status = EnrollmentStatuses.Active,
        DateTime? createdAt = null,
        int refundedSeats = 0)
    {
        return await TestApp.WithDbAsync(async dbContext =>
        {
            var now = UtcNow();

            var enrollment = new Enrollment
            {
                UserId = userId,
                ClassId = classId,
                Seats = seats,
                Status = status,
                CreatedAt = createdAt ?? now,
                CancelledAt = status == EnrollmentStatuses.Cancelled ? now : null,
                RefundedSeats = refundedSeats
            };

            await dbContext.Enrollments.AddAsync(enrollment);
            await dbContext.SaveChangesAsync();

            return enrollment;
        });
    }

    public static async Task<WaitlistEntry> CreateWaitlistEntryAsync(
        long userId,
        long classId,
        int seats = 1,
        string status = WaitlistStatuses.Waiting,
        DateTime? createdAt = null,
        DateTime? cancelledAt = null)
    {
        return await TestApp.WithDbAsync(async dbContext =>
        {
            var now = UtcNow();

            var entry = new WaitlistEntry
            {
                UserId = userId,
                ClassId = classId,
                Seats = seats,
                Status = status,
                CreatedAt = createdAt ?? now,
                CancelledAt = status == WaitlistStatuses.Cancelled ? cancelledAt ?? now : cancelledAt
            };

            await dbContext.WaitlistEntries.AddAsync(entry);
            await dbContext.SaveChangesAsync();

            return entry;
        });
    }

    public static async Task<WaitlistEntry?> FindWaitlistEntryAsync(long id)
    {
        return await TestApp.WithDbAsync(async dbContext =>
            await dbContext.WaitlistEntries.FindAsync(id));
    }

    public static async Task<List<Enrollment>> GetUserClassEnrollmentsAsync(long userId, long classId)
    {
        return await TestApp.WithDbAsync(async dbContext =>
            await dbContext.Enrollments
                .Where(x => x.UserId == userId && x.ClassId == classId)
                .OrderBy(x => x.Id)
                .ToListAsync());
    }

    public static async Task<List<WaitlistEntry>> GetWaitlistEntriesAsync(long userId, long classId)
    {
        return await TestApp.WithDbAsync(async dbContext =>
            await dbContext.WaitlistEntries
                .Where(x => x.UserId == userId && x.ClassId == classId)
                .OrderBy(x => x.Id)
                .ToListAsync());
    }

    public static async Task<int> CountWaitingEntriesAsync(long classId)
    {
        return await TestApp.WithDbAsync(async dbContext =>
            await dbContext.WaitlistEntries
                .CountAsync(x => x.ClassId == classId && x.Status == WaitlistStatuses.Waiting));
    }

    public static async Task UpdatePassAsync(long passId, int remainingVisits, DateOnly validUntil)
    {
        await TestApp.WithDbAsync(async dbContext =>
        {
            var pass = await dbContext.Passes.FindAsync(passId)
                ?? throw new InvalidOperationException("Pass not found.");

            pass.RemainingVisits = remainingVisits;
            pass.ValidUntil = validUntil;

            await dbContext.SaveChangesAsync();
        });
    }

    public static async Task<int> GetPassRemainingVisitsAsync(long passId)
    {
        return await TestApp.WithDbAsync(async dbContext =>
        {
            var pass = await dbContext.Passes.FindAsync(passId)
                ?? throw new InvalidOperationException("Pass not found.");

            return pass.RemainingVisits;
        });
    }

    public static async Task<Enrollment?> FindEnrollmentAsync(long enrollmentId)
    {
        return await TestApp.WithDbAsync(async dbContext =>
        {
            return await dbContext.Enrollments.FindAsync(enrollmentId);
        });
    }

    public static async Task<int> CountUserEnrollmentsAsync(long userId)
    {
        return await TestApp.WithDbAsync(async dbContext =>
        {
            return await dbContext.Enrollments.CountAsync(x => x.UserId == userId);
        });
    }

    public static async Task<int> CountActiveSeatsAsync(long classId)
    {
        return await TestApp.WithDbAsync(async dbContext =>
        {
            return await dbContext.Enrollments
                .Where(x => x.ClassId == classId && x.Status == EnrollmentStatuses.Active)
                .SumAsync(x => (int?)x.Seats) ?? 0;
        });
    }

    private static DateTime UtcNow()
    {
        var value = DateTime.UtcNow;

        return new DateTime(value.Ticks - value.Ticks % 10, DateTimeKind.Utc);
    }

    private static async Task<long> GetDefaultRoomIdAsync(ClubDbContext dbContext)
    {
        var roomId = await dbContext.Rooms
            .OrderBy(x => x.Id)
            .Select(x => (long?)x.Id)
            .FirstOrDefaultAsync();

        if (roomId is not null)
        {
            return roomId.Value;
        }

        var room = new Room { Name = $"Test room {Guid.NewGuid():N}" };
        await dbContext.Rooms.AddAsync(room);
        await dbContext.SaveChangesAsync();

        return room.Id;
    }
}
