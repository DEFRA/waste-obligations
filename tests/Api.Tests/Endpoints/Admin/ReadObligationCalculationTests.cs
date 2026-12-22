using System.Net;
using AwesomeAssertions;
using Defra.WasteObligations.Api.Data.Entities;
using Defra.WasteObligations.Api.Services.ObligationCalculations;
using Defra.WasteObligations.Testing;
using Microsoft.Extensions.DependencyInjection;
using MongoDB.Bson;
using NSubstitute;

namespace Defra.WasteObligations.Api.Tests.Endpoints.Admin;

public class ReadObligationCalculationTests(ApiWebApplicationFactory factory, ITestOutputHelper outputHelper)
    : EndpointTestBase(factory, outputHelper)
{
    private static readonly ObjectId InstructionId = ObjectId.Parse("68bc00000000000000000001");

    private IObligationCalculationInstructionService Instructions { get; } =
        Substitute.For<IObligationCalculationInstructionService>();

    protected override void ConfigureTestServices(IServiceCollection services) =>
        services.AddTransient<IObligationCalculationInstructionService>(_ => Instructions);

    [Fact]
    public async Task WhenAdmin_ShouldReturnInstructionWithTimesAndSubmitterCounts()
    {
        Instructions
            .Get(InstructionId, Arg.Any<CancellationToken>())
            .Returns(
                new ObligationCalculationInstruction
                {
                    Id = InstructionId,
                    ObligationYear = 2026,
                    CorrelationId = "request-123",
                    Status = ObligationCalculationInstructionStatus.Completed,
                    CreatedAt = new DateTime(2026, 12, 22, 9, 0, 0, DateTimeKind.Utc),
                    StartedAt = new DateTime(2026, 12, 22, 9, 0, 8, DateTimeKind.Utc),
                    CompletedAt = new DateTime(2026, 12, 22, 9, 4, 31, DateTimeKind.Utc),
                    Submitters = new ObligationCalculationSubmitterCounts
                    {
                        Created = 2,
                        Updated = 43,
                        Unchanged = 385,
                        Failed = 0,
                    },
                }
            );
        var client = CreateClient(testUser: TestUser.Admin);

        var response = await client.GetAsync(
            Testing.Endpoints.Admin.ObligationCalculation(InstructionId.ToString()),
            TestContext.Current.CancellationToken
        );

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        await VerifyJson(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task WhenNotStarted_ShouldReturnInstructionWithoutTimesOrCounts()
    {
        Instructions
            .Get(InstructionId, Arg.Any<CancellationToken>())
            .Returns(
                new ObligationCalculationInstruction
                {
                    Id = InstructionId,
                    ObligationYear = 2026,
                    CorrelationId = "request-123",
                    CreatedAt = new DateTime(2026, 12, 22, 9, 0, 0, DateTimeKind.Utc),
                }
            );
        var client = CreateClient(testUser: TestUser.Admin);

        var response = await client.GetAsync(
            Testing.Endpoints.Admin.ObligationCalculation(InstructionId.ToString()),
            TestContext.Current.CancellationToken
        );

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        await VerifyJson(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
    }

    [Theory]
    [InlineData("68bc00000000000000000002")]
    [InlineData("not-an-id")]
    public async Task WhenNotFound_ShouldReturnNotFound(string id)
    {
        var client = CreateClient(testUser: TestUser.Admin);

        var response = await client.GetAsync(
            Testing.Endpoints.Admin.ObligationCalculation(id),
            TestContext.Current.CancellationToken
        );

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task WhenNotAdmin_ShouldBeForbidden()
    {
        var client = CreateClient();

        var response = await client.GetAsync(
            Testing.Endpoints.Admin.ObligationCalculation(InstructionId.ToString()),
            TestContext.Current.CancellationToken
        );

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        await Instructions.DidNotReceiveWithAnyArgs().Get(default, TestContext.Current.CancellationToken);
    }
}
