using DataAccessLayer.Repositories;
using DataAccessLayer.UnitOfWork;
using Moq;
using WebApi.Schedule;
using WebApi.Services;

namespace WebApi.Tests.Unit;

[TestClass]
public class ScheduleServiceTests
{
    [TestMethod]
    public async Task GetAsync_MapsPageClampsFreeSeatsAndCreatesContinuationToken()
    {
        var from = new DateTime(2030, 5, 10, 10, 0, 0, DateTimeKind.Utc);
        var to = from.AddHours(2);
        var startsAt = from.AddMinutes(30);
        var rows = new List<ScheduleItemData>
        {
            new()
            {
                ClassId = 1,
                Title = "First",
                StartsAt = startsAt,
                DurationMinutes = 45,
                RoomId = 3,
                RoomName = "Hall A",
                Capacity = 5,
                ActiveSeats = 2,
                MySeats = 1
            },
            new()
            {
                ClassId = 2,
                Title = "Second",
                StartsAt = startsAt.AddMinutes(10),
                DurationMinutes = 60,
                RoomId = 4,
                RoomName = "Hall B",
                Capacity = 2,
                ActiveSeats = 5,
                MySeats = 0
            },
            new()
            {
                ClassId = 3,
                Title = "Third",
                StartsAt = startsAt.AddMinutes(20),
                DurationMinutes = 30,
                RoomId = 3,
                RoomName = "Hall A",
                Capacity = 5,
                ActiveSeats = 0,
                MySeats = 0
            }
        };

        var classRepository = new Mock<IClassRepository>();
        var unitOfWork = new Mock<IUnitOfWork>();

        classRepository
            .Setup(x => x.GetSchedulePageAsync(
                42,
                from,
                to,
                3,
                null,
                null,
                3,
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(rows);
        unitOfWork.SetupGet(x => x.Class).Returns(classRepository.Object);

        var service = new ScheduleService(unitOfWork.Object);

        var response = await service.GetAsync(42, from, to, 3, 2, null);

        Assert.AreEqual(2, response.Items.Count);
        Assert.AreEqual(3, response.Items[0].FreeSeats);
        Assert.AreEqual(1, response.Items[0].MySeats);
        Assert.AreEqual(0, response.Items[1].FreeSeats);
        Assert.AreEqual("Hall B", response.Items[1].Room.Name);
        Assert.IsNotNull(response.ContinuationToken);

        Assert.IsTrue(ScheduleCursorCodec.TryDecode(response.ContinuationToken!, out var cursor));
        Assert.IsNotNull(cursor);
        Assert.AreEqual(rows[1].StartsAt, cursor!.StartsAt);
        Assert.AreEqual(rows[1].ClassId, cursor.ClassId);
    }

    [TestMethod]
    public async Task GetAsync_WhenNoMoreRows_ReturnsNullTokenAndPassesCursor()
    {
        var from = new DateTime(2030, 5, 10, 10, 0, 0, DateTimeKind.Utc);
        var to = from.AddHours(2);
        var cursor = new ScheduleCursor(from.AddMinutes(15), 7);
        var rows = new List<ScheduleItemData>
        {
            new()
            {
                ClassId = 8,
                Title = "Only",
                StartsAt = from.AddMinutes(30),
                DurationMinutes = 45,
                RoomId = 3,
                RoomName = "Hall A",
                Capacity = 5,
                ActiveSeats = 1,
                MySeats = 2
            }
        };

        var classRepository = new Mock<IClassRepository>();
        var unitOfWork = new Mock<IUnitOfWork>();

        classRepository
            .Setup(x => x.GetSchedulePageAsync(
                42,
                from,
                to,
                null,
                cursor.StartsAt,
                cursor.ClassId,
                2,
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(rows);
        unitOfWork.SetupGet(x => x.Class).Returns(classRepository.Object);

        var service = new ScheduleService(unitOfWork.Object);

        var response = await service.GetAsync(42, from, to, null, 1, cursor);

        Assert.AreEqual(1, response.Items.Count);
        Assert.IsNull(response.ContinuationToken);
        Assert.AreEqual(2, response.Items[0].MySeats);
        Assert.AreEqual(8, response.Items[0].ClassId);
    }
}
