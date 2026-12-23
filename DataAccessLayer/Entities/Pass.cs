using Common.Database.Interfaces;

namespace DataAccessLayer.Entities;

public class Pass : IEntity
{
    public long Id { get; set; }

    public long UserId { get; set; }

    public int RemainingVisits { get; set; }

    public DateOnly ValidUntil { get; set; }

    public bool IsExpired(DateOnly today)
    {
        return ValidUntil < today;
    }

    public bool CanSpend(int seats)
    {
        return RemainingVisits >= seats;
    }

    public void Spend(int seats)
    {
        RemainingVisits -= seats;
    }

    public void Refund(int seats)
    {
        RemainingVisits += seats;
    }
}
