namespace WebApi.Contracts.Waitlist;

public sealed class WaitlistCancelledResponse
{
    public long Id { get; init; }

    public string Status { get; init; } = null!;
}
