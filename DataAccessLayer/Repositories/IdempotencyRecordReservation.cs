using DataAccessLayer.Entities;

namespace DataAccessLayer.Repositories;

public sealed record IdempotencyRecordReservation(IdempotencyRecord Record, bool Inserted);
