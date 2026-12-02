using StoreIt.Application;

namespace StoreIt.Api.Service.Tests;

/// <summary>
/// The defensive guards behind the fallback authorization policy (SPEC-003): a use case that
/// needs the current user refuses to run without one instead of persisting or deleting on behalf
/// of nobody. Unreachable over HTTP — the policy answers 401 first — so they are exercised
/// directly. The guard is the first statement, hence the collaborators are never touched.
/// </summary>
public sealed class UnauthenticatedUseCaseGuardTests
{
    private sealed class AnonymousUser : ICurrentUser
    {
        public Guid? UserId => null;
    }

    [Fact]
    public async Task CreateStorage_without_authenticated_user_throws()
    {
        var useCase = new CreateStorageUseCase(null!, new AnonymousUser(), null!);

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            useCase.ExecuteAsync("Keller", TestContext.Current.CancellationToken)
        );

        Assert.Equal("Cannot create a storage without an authenticated user.", exception.Message);
    }

    [Fact]
    public async Task DeleteAccount_without_authenticated_user_throws()
    {
        var useCase = new DeleteAccountUseCase(null!, new AnonymousUser());

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            useCase.ExecuteAsync(TestContext.Current.CancellationToken)
        );

        Assert.Equal("DeleteAccountUseCase requires an authenticated user.", exception.Message);
    }
}
