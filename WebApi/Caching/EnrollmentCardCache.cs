using Common.Caching;
using WebApi.Contracts.Enrollments;

namespace WebApi.Caching;

public interface IEnrollmentCardCache
{
    Task<EnrollmentCardCacheLookup> GetAsync(
        long userId,
        long enrollmentId,
        CancellationToken ct = default);

    Task SetAsync(
        long userId,
        long enrollmentId,
        string version,
        EnrollmentCardResponse response,
        CancellationToken ct = default);

    Task InvalidateAsync(IEnumerable<long> userIds, CancellationToken ct = default);
}

public class EnrollmentCardCache : IEnrollmentCardCache
{
    private const string VersionKeyPrefix = "enrollment-card:version:";
    private const string CardKeyPrefix = "enrollment-card:";

    private static readonly TimeSpan VersionTtl = TimeSpan.FromHours(1);

    private readonly ICacheService _cache;

    public EnrollmentCardCache(ICacheService cache)
    {
        _cache = cache;
    }

    public async Task<EnrollmentCardCacheLookup> GetAsync(
        long userId,
        long enrollmentId,
        CancellationToken ct = default)
    {
        var version = await _cache.GetAsync<string>(VersionKey(userId), ct) ?? "0";
        var cached = await _cache.GetAsync<EnrollmentCardResponse>(
            CardKey(userId, enrollmentId, version),
            ct);

        return new EnrollmentCardCacheLookup(cached, version);
    }

    public async Task SetAsync(
        long userId,
        long enrollmentId,
        string version,
        EnrollmentCardResponse response,
        CancellationToken ct = default)
    {
        await _cache.SetAsync(CardKey(userId, enrollmentId, version), response, ct: ct);
    }

    public async Task InvalidateAsync(IEnumerable<long> userIds, CancellationToken ct = default)
    {
        foreach (var userId in userIds.Distinct())
        {
            await _cache.SetAsync(
                VersionKey(userId),
                Guid.NewGuid().ToString("N"),
                VersionTtl,
                ct);
        }
    }

    private static string VersionKey(long userId)
    {
        return $"{VersionKeyPrefix}{userId}";
    }

    private static string CardKey(long userId, long enrollmentId, string version)
    {
        return $"{CardKeyPrefix}{userId}:{enrollmentId}:{version}";
    }
}
