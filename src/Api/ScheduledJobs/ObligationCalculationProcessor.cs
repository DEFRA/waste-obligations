using Defra.WasteObligations.Api.Data.Entities;
using Defra.WasteObligations.Api.Services.ObligationCalculations;
using Defra.WasteObligations.Api.Services.Scheduling;
using Defra.WasteObligations.Api.Services.WastePackaging;
using Defra.WasteObligations.Api.Utils.Metrics;
using Microsoft.Extensions.Logging;

namespace Defra.WasteObligations.Api.ScheduledJobs;

public class ObligationCalculationProcessor(
    IWastePackagingService wastePackagingService,
    IObligationCalculator calculator,
    IObligationCalculationService calculationService,
    IObligationCalculationInstructionService instructions,
    IObligationCalculationMetrics metrics,
    TimeProvider timeProvider,
    ILogger<ObligationCalculationProcessor> logger
) : IScheduledJobProcessor<ObligationCalculationInstruction>
{
    public async Task Process(ObligationCalculationInstruction work, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var instructionStart = timeProvider.GetTimestamp();
        try
        {
            await ProcessAttempt(work, cancellationToken);
        }
        finally
        {
            metrics.InstructionDuration(timeProvider.GetElapsedTime(instructionStart));
        }
    }

    private async Task ProcessAttempt(ObligationCalculationInstruction work, CancellationToken cancellationToken)
    {
        PackagingResponse response;
        var start = timeProvider.GetTimestamp();
        try
        {
            response = await wastePackagingService.Read(work.ObligationYear - 1, cancellationToken);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception) when (!cancellationToken.IsCancellationRequested)
        {
            metrics.Instruction(CalculationInstructionOutcome.PackagingFailure);
            throw;
        }
        finally
        {
            metrics.FetchDuration(timeProvider.GetElapsedTime(start));
        }
        var counts = new Dictionary<CalculationSaveOutcome, int>();
        var failed = 0;
        var matched = false;
        foreach (var item in response.Items)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                if (work.SubmitterId is not null && item.SubmitterOrganisationId != work.SubmitterId)
                    continue;

                matched = true;
                var calculation = calculator.Calculate(item, work.ObligationYear);
                var result = await calculationService.SaveWithOutcome(calculation, cancellationToken);
                metrics.Submitter(result.Outcome);
                counts[result.Outcome] = counts.GetValueOrDefault(result.Outcome) + 1;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
            {
                failed++;
                metrics.SubmitterFailed();
                logger.LogError(
                    exception,
                    "Obligation calculation failed for instruction {InstructionId}, obligation year {ObligationYear} and submitter {SubmitterId}",
                    work.Id,
                    work.ObligationYear,
                    item.SubmitterOrganisationId
                );
            }
        }

        cancellationToken.ThrowIfCancellationRequested();
        await instructions.RecordSubmitters(
            work.Id,
            new ObligationCalculationSubmitterCounts
            {
                Created = counts.GetValueOrDefault(CalculationSaveOutcome.Created),
                Updated = counts.GetValueOrDefault(CalculationSaveOutcome.Updated),
                Unchanged = counts.GetValueOrDefault(CalculationSaveOutcome.Unchanged),
                Failed = failed,
            },
            cancellationToken
        );
        metrics.Instruction(
            failed > 0 ? CalculationInstructionOutcome.SubmitterErrors : CalculationInstructionOutcome.Success
        );
        if (response.Items.Count == 0)
            logger.LogInformation(
                "No packaging data for instruction {InstructionId} and obligation year {ObligationYear}",
                work.Id,
                work.ObligationYear
            );
        else if (work.SubmitterId is not null && !matched)
            logger.LogInformation(
                "No packaging data matched instruction {InstructionId}, obligation year {ObligationYear} and submitter {SubmitterId}",
                work.Id,
                work.ObligationYear,
                work.SubmitterId
            );
    }
}
