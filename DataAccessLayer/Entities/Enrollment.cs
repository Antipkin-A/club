using Common.Database.Interfaces;

namespace DataAccessLayer.Entities;

public class Enrollment : IEntity
{
    public long Id { get; set; }

    public long UserId { get; set; }

    public long ClassId { get; set; }

    public int Seats { get; set; }

    public string Status { get; set; } = null!;

    public DateTime CreatedAt { get; set; }

    public DateTime? CancelledAt { get; set; }

    public int RefundedSeats { get; set; }

    public Class Class { get; set; } = null!;

    public bool IsActive => Status == EnrollmentStatuses.Active;

    public bool IsCancelled => Status == EnrollmentStatuses.Cancelled;

    public void ChangeSeats(int seats)
    {
        Seats = seats;
    }

    public void Cancel(DateTime now, int refundedSeats)
    {
        Status = EnrollmentStatuses.Cancelled;
        CancelledAt = now;
        RefundedSeats = refundedSeats;
    }
}
