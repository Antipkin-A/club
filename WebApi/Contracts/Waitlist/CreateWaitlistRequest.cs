using System.ComponentModel.DataAnnotations;

namespace WebApi.Contracts.Waitlist;

public sealed class CreateWaitlistRequest
{
    [Required]
    public long? ClassId { get; init; }

    [Required]
    public int? Seats { get; init; }
}
