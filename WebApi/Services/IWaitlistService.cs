using WebApi.Contracts.Waitlist;

namespace WebApi.Services;

public interface IWaitlistService
{
    Task<WaitlistCreatedResponse> JoinAsync(
        long userId,
        long classId,
        int seats,
        string idempotencyKey,
        CancellationToken ct = default);

    Task<WaitlistCancelledResponse> CancelAsync(
        long userId,
        long waitlistEntryId,
        CancellationToken ct = default);
}
