using WebApi.Contracts.Enrollments;

namespace WebApi.Services;

public interface IEnrollmentService
{
    Task<EnrollmentCreatedResponse> CreateAsync(
        long userId,
        long classId,
        int seats,
        string idempotencyKey,
        CancellationToken ct = default);
}
