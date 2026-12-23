using System.Net.Http.Headers;
using DataAccessLayer;
using DataAccessLayer.UnitOfWork;
using Microsoft.Extensions.DependencyInjection;

namespace WebApi.Tests.Infrastructure;

public sealed record TestUser(long Id, string Email, string AccessToken, long PassId);

public sealed record TestClass(long Id, long RoomId, string Title, DateTime StartsAt, int DurationMinutes, int Capacity);

public static class TestApp
{
    private static readonly Lazy<ApiApplicationFactory> Factory =
        new(() => new ApiApplicationFactory(), LazyThreadSafetyMode.ExecutionAndPublication);

    public static ApiApplicationFactory Application => Factory.Value;

    public static void EnsureStarted()
    {
        _ = Application.Services;
    }

    public static async Task<HttpClient> CreateClientAsync()
    {
        EnsureStarted();

        return await Task.FromResult(Application.CreateClient());
    }

    public static async Task<HttpClient> CreateAuthorizedClientAsync(TestUser user)
    {
        var client = await CreateClientAsync();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", user.AccessToken);

        return client;
    }

    public static async Task<T> WithServicesAsync<T>(Func<IServiceProvider, Task<T>> action)
    {
        EnsureStarted();

        using var scope = Application.Services.CreateScope();

        return await action(scope.ServiceProvider);
    }

    public static async Task WithServicesAsync(Func<IServiceProvider, Task> action)
    {
        EnsureStarted();

        using var scope = Application.Services.CreateScope();

        await action(scope.ServiceProvider);
    }

    public static async Task<T> WithDbAsync<T>(Func<ClubDbContext, Task<T>> action)
    {
        return await WithServicesAsync(provider => action(provider.GetRequiredService<ClubDbContext>()));
    }

    public static async Task WithDbAsync(Func<ClubDbContext, Task> action)
    {
        await WithServicesAsync(provider => action(provider.GetRequiredService<ClubDbContext>()));
    }

    public static async Task<T> WithUnitOfWorkAsync<T>(Func<IUnitOfWork, Task<T>> action)
    {
        return await WithServicesAsync(provider => action(provider.GetRequiredService<IUnitOfWork>()));
    }

    public static async Task WithUnitOfWorkAsync(Func<IUnitOfWork, Task> action)
    {
        await WithServicesAsync(provider => action(provider.GetRequiredService<IUnitOfWork>()));
    }

    public static async Task<T> WithTransactionAsync<T>(Func<IUnitOfWork, Task<T>> action)
    {
        return await WithServicesAsync(async provider =>
        {
            var unitOfWork = provider.GetRequiredService<IUnitOfWork>();

            await using var transaction = await unitOfWork.DbContext.Database.BeginTransactionAsync();

            var result = await action(unitOfWork);

            await transaction.CommitAsync();

            return result;
        });
    }
}
