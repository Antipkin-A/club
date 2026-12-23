using DataAccessLayer.Entities;

namespace WebApi.Tests.Unit;

[TestClass]
public class EntityDomainTests
{
    [TestMethod]
    public void Class_HasStartedAndFreeSeats()
    {
        var startsAt = new DateTime(2030, 5, 10, 12, 0, 0, DateTimeKind.Utc);
        var scheduledClass = new Class { StartsAt = startsAt, Capacity = 5 };

        Assert.IsFalse(scheduledClass.HasStarted(startsAt.AddTicks(-1)));
        Assert.IsTrue(scheduledClass.HasStarted(startsAt));
        Assert.IsTrue(scheduledClass.HasStarted(startsAt.AddSeconds(1)));

        Assert.AreEqual(3, scheduledClass.FreeSeats(2));
        Assert.AreEqual(0, scheduledClass.FreeSeats(5));
        Assert.AreEqual(0, scheduledClass.FreeSeats(9));
    }

    [TestMethod]
    public void Pass_ExpiryAndVisitsOperations()
    {
        var validUntil = new DateOnly(2030, 5, 10);
        var pass = new Pass { ValidUntil = validUntil, RemainingVisits = 2 };

        Assert.IsFalse(pass.IsExpired(validUntil));
        Assert.IsFalse(pass.IsExpired(validUntil.AddDays(-1)));
        Assert.IsTrue(pass.IsExpired(validUntil.AddDays(1)));

        Assert.IsTrue(pass.CanSpend(1));
        Assert.IsTrue(pass.CanSpend(2));
        Assert.IsFalse(pass.CanSpend(3));

        pass.Spend(2);
        Assert.AreEqual(0, pass.RemainingVisits);

        pass.Refund(3);
        Assert.AreEqual(3, pass.RemainingVisits);
    }

    [TestMethod]
    public void Enrollment_ChangeSeatsAndCancel()
    {
        var enrollment = new Enrollment
        {
            Seats = 2,
            Status = EnrollmentStatuses.Active
        };

        Assert.IsTrue(enrollment.IsActive);
        Assert.IsFalse(enrollment.IsCancelled);

        enrollment.ChangeSeats(4);
        Assert.AreEqual(4, enrollment.Seats);

        var now = new DateTime(2030, 5, 10, 12, 0, 0, DateTimeKind.Utc);
        enrollment.Cancel(now, 3);

        Assert.IsTrue(enrollment.IsCancelled);
        Assert.IsFalse(enrollment.IsActive);
        Assert.AreEqual(EnrollmentStatuses.Cancelled, enrollment.Status);
        Assert.AreEqual(now, enrollment.CancelledAt);
        Assert.AreEqual(3, enrollment.RefundedSeats);
    }

    [TestMethod]
    public void WaitlistEntry_ConvertAndCancel()
    {
        var entry = new WaitlistEntry { Status = WaitlistStatuses.Waiting };

        Assert.IsTrue(entry.IsWaiting);
        Assert.IsFalse(entry.IsConverted);
        Assert.IsFalse(entry.IsCancelled);

        entry.Convert();
        Assert.IsTrue(entry.IsConverted);
        Assert.IsFalse(entry.IsWaiting);

        var now = new DateTime(2030, 5, 10, 12, 0, 0, DateTimeKind.Utc);
        entry.Cancel(now);

        Assert.IsTrue(entry.IsCancelled);
        Assert.AreEqual(WaitlistStatuses.Cancelled, entry.Status);
        Assert.AreEqual(now, entry.CancelledAt);
    }
}
