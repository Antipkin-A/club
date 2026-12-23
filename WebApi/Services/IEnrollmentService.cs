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

    Task<EnrollmentCardResponse> ChangeSeatsAsync(
        long userId,
        long enrollmentId,
        int seats,
        CancellationToken ct = default);
}
