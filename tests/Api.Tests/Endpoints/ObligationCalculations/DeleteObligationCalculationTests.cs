using System.Net;
using AwesomeAssertions;
using Defra.WasteObligations.Api.Services.ObligationCalculations;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;

namespace Defra.WasteObligations.Api.Tests.Endpoints.ObligationCalculations;

public class DeleteObligationCalculationTests(ApiWebApplicationFactory factory, ITestOutputHelper outputHelper)
    : EndpointTestBase(factory, outputHelper)
{
    private const int ObligationYear = 2026;

    private IObligationCalculationService ObligationCalculationService { get; } =
        Substitute.For<IObligationCalculationService>();

    protected override void ConfigureTestServices(IServiceCollection services)
    {
        services.AddTransient<IObligationCalculationService>(_ => ObligationCalculationService);
    }

    [Fact]
    public async Task WhenReadOnlyUser_ShouldBeForbidden()
    {
        var client = CreateClient(testUser: TestUser.ReadOnly);

        var response = await client.DeleteAsync(
            Testing.Endpoints.ObligationCalculations.Delete(Guid.NewGuid(), ObligationYear),
            TestContext.Current.CancellationToken
        );

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task WhenWriteOnlyUserAndEndpointNotAllowed_ShouldBeNotFound()
    {
        var submitterOrganisationId = Guid.NewGuid();
        var client = CreateClient(testUser: TestUser.WriteOnly);
        ObligationCalculationService
            .Delete(submitterOrganisationId, ObligationYear, Arg.Any<CancellationToken>())
            .Returns(true);

        var response = await client.DeleteAsync(
            Testing.Endpoints.ObligationCalculations.Delete(submitterOrganisationId, ObligationYear),
            TestContext.Current.CancellationToken
        );

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        await ObligationCalculationService
            .DidNotReceive()
            .Delete(Arg.Any<Guid>(), Arg.Any<int>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task WhenNotFound_ShouldBeNotFound()
    {
        var client = CreateClient(testUser: TestUser.ReadWrite);

        var response = await client.DeleteAsync(
            Testing.Endpoints.ObligationCalculations.Delete(Guid.NewGuid(), ObligationYear),
            TestContext.Current.CancellationToken
        );

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task WhenDeleted_ShouldBeNoContent()
    {
        var submitterOrganisationId = Guid.NewGuid();
        var client = CreateClient(testUser: TestUser.ReadWrite);
        ObligationCalculationService
            .Delete(submitterOrganisationId, ObligationYear, Arg.Any<CancellationToken>())
            .Returns(true);

        var response = await client.DeleteAsync(
            Testing.Endpoints.ObligationCalculations.Delete(submitterOrganisationId, ObligationYear),
            TestContext.Current.CancellationToken
        );

        response.StatusCode.Should().Be(HttpStatusCode.NoContent);
        await ObligationCalculationService
            .Received(1)
            .Delete(submitterOrganisationId, ObligationYear, Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData("obligation-calculations")]
    [InlineData("obligation-calculations?obligationYear=2026")]
    [InlineData(
        "obligation-calculations?obligationYear=1&submitterOrganisationId=8d4b1f1e-4a39-4a5c-9d65-0f2b2f5d7a11"
    )]
    [InlineData("obligation-calculations?obligationYear=2026&submitterOrganisationId=invalid")]
    public async Task WhenInvalid_ShouldBeBadRequest(string url)
    {
        var client = CreateClient(testUser: TestUser.ReadWrite);

        var response = await client.DeleteAsync(url, TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        await ObligationCalculationService
            .DidNotReceive()
            .Delete(Arg.Any<Guid>(), Arg.Any<int>(), Arg.Any<CancellationToken>());
    }
}
