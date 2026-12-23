namespace WebApi.Contracts.Enrollments;

public sealed class EnrollmentCardResponse
{
    public long Id { get; init; }

    public string Status { get; init; } = null!;

    public int Seats { get; init; }

    public DateTime CreatedAt { get; init; }

    public EnrollmentClassResponse Class { get; init; } = null!;

    public EnrollmentPassResponse Pass { get; init; } = null!;
}
