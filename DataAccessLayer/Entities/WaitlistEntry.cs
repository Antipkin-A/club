using Common.Database.Interfaces;

namespace DataAccessLayer.Entities;

public class WaitlistEntry : IEntity
{
    public long Id { get; set; }

    public long UserId { get; set; }

    public long ClassId { get; set; }

    public int Seats { get; set; }

    public string Status { get; set; } = null!;

    public DateTime CreatedAt { get; set; }

    public DateTime? CancelledAt { get; set; }

    public bool IsWaiting => Status == WaitlistStatuses.Waiting;

    public bool IsConverted => Status == WaitlistStatuses.Converted;

    public bool IsCancelled => Status == WaitlistStatuses.Cancelled;

    public void Convert()
    {
        Status = WaitlistStatuses.Converted;
    }

    public void Cancel(DateTime now)
    {
        Status = WaitlistStatuses.Cancelled;
        CancelledAt = now;
    }
}
