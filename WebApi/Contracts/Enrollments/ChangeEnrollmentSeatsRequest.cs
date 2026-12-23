using System.ComponentModel.DataAnnotations;

namespace WebApi.Contracts.Enrollments;

public sealed class ChangeEnrollmentSeatsRequest
{
    [Required]
    public int? Seats { get; init; }
}
