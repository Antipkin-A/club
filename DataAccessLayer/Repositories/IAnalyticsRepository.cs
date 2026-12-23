using Common.Database.Repositories.Generic;
using DataAccessLayer.Entities;

namespace DataAccessLayer.Repositories;

public interface IAnalyticsRepository : IGenericRepository<Class>
{
    Task<List<AnalyticsLoadData>> GetLoadAsync(
        DateOnly from,
        DateOnly to,
        long? roomId,
        CancellationToken ct = default);
}
