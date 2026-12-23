namespace WebApi.Contracts.Enrollments;

public sealed class EnrollmentClassResponse
{
    public long Id { get; init; }

    public string Title { get; init; } = null!;

    public DateTime StartsAt { get; init; }

    public int DurationMinutes { get; init; }

    public bool IsCancelled { get; init; }

    public EnrollmentRoomResponse Room { get; init; } = null!;
}
