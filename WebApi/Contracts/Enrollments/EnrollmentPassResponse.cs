namespace WebApi.Contracts.Enrollments;

public sealed class EnrollmentPassResponse
{
    public int RemainingVisits { get; init; }

    public DateOnly ValidUntil { get; init; }
}
