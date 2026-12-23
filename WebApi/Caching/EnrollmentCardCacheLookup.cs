using WebApi.Contracts.Enrollments;

namespace WebApi.Caching;

public sealed record EnrollmentCardCacheLookup(EnrollmentCardResponse? Response, string Version);
