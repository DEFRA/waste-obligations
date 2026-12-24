using System.Net;
using AutoFixture;
using AwesomeAssertions;
using Defra.WasteObligations.Api.Data;
using Defra.WasteObligations.Api.Data.Entities;
using Defra.WasteObligations.Api.Services.ObligationCalculations;
using Defra.WasteObligations.Testing.Fixtures.Entities;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MongoDB.Bson;
using MongoDB.Driver;
using NSubstitute;

namespace Defra.WasteObligations.Api.IntegrationTests.Scenarios;

public class DeleteObligationCalculationTests : IntegrationTestBase
{
    [Fact]
    public async Task WhenSavedAndDeleted_ShouldRemoveCalculation()
    {
        var saved = await new ObligationCalculationService(
            new MongoDbContext(
                GetMongoApplicationDatabase(),
                Options.Create(new MongoDbOptions()),
                Substitute.For<ILogger<MongoDbContext>>()
            ),
            CreateAuditEventService()
        ).Save(
            ObligationCalculationFixture.Default().With(x => x.Id, ObjectId.Empty).Create(),
            TestContext.Current.CancellationToken
        );
        var client = CreateClient();
        var url = Testing.Endpoints.ObligationCalculations.Delete(saved.SubmitterOrganisationId, saved.ObligationYear);

        var deleteResponse = await client.DeleteAsync(url, TestContext.Current.CancellationToken);
        var repeatResponse = await client.DeleteAsync(url, TestContext.Current.CancellationToken);

        deleteResponse.StatusCode.Should().Be(HttpStatusCode.NoContent);
        repeatResponse.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (
            await GetMongoDatabase()
                .GetCollection<ObligationCalculation>(nameof(ObligationCalculation))
                .CountDocumentsAsync(x => x.Id == saved.Id, cancellationToken: TestContext.Current.CancellationToken)
        )
            .Should()
            .Be(0);
    }
}
