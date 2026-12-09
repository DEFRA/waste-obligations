using Defra.WasteObligations.Api.Data;
using Defra.WasteObligations.Api.Data.Entities;
using Defra.WasteObligations.Api.Services.WastePackaging;
using Microsoft.Extensions.Options;

namespace Defra.WasteObligations.Api.Services.ObligationCalculations;

public class ObligationCalculator(IOptions<ObligationCalculationOptions> options, TimeProvider timeProvider)
    : IObligationCalculator
{
    public ObligationCalculation Calculate(ApprovedSubmission submission, int obligationYear)
    {
        ArgumentNullException.ThrowIfNull(submission);
        Validate(submission);
        if (!options.Value.Targets.TryGetValue(obligationYear, out var targets))
        {
            throw new ArgumentOutOfRangeException(
                nameof(obligationYear),
                "No targets are configured for this obligation year"
            );
        }

        var yearDays = DateTime.IsLeapYear(obligationYear) ? 366 : 365;
        var producers = submission
            .Producers.Select(producer => CalculateProducer(producer, obligationYear, yearDays, targets))
            .ToArray();

        return new ObligationCalculation
        {
            SubmitterOrganisationId = submission.SubmitterOrganisationId,
            SubmitterType = submission.SubmitterType,
            ObligationYear = obligationYear,
            CalculatedOn = timeProvider.GetUtcNowWithoutMicroseconds(),
            Producers = producers,
        };
    }

    private static ProducerObligationCalculation CalculateProducer(
        ProducerPackaging producer,
        int obligationYear,
        int yearDays,
        Dictionary<string, double> targets
    )
    {
        var retained = new List<ProducerObligationEvent>();
        foreach (var item in producer.Events ?? [])
        {
            if (
                item.Date is DateOnly date
                && item.Code is JoinerCodes.IndependentlyRegistered or JoinerCodes.GroupRegistration
            )
            {
                retained.Add(
                    new ProducerObligationEvent
                    {
                        Code = item.Code,
                        Action = item.Action,
                        Date = date,
                    }
                );
            }
        }

        var joined = retained.Where(x => x.Action == EventAction.Joined).ToArray();
        if (joined.Length > 1)
            throw new ArgumentException("A producer cannot have multiple Joined events");

        var daysObligated = yearDays;
        if (joined.Length == 1)
        {
            var date = joined[0].Date;
            if (date.Year != obligationYear)
                throw new ArgumentException("A qualifying join date must be in the obligation year");
            daysObligated = new DateOnly(obligationYear, 12, 31).DayNumber - date.DayNumber + 1;
        }

        // Azure calculates the decimal fraction before multiplying, including its precision effects.
        var fraction = (decimal)daysObligated / yearDays;
        return new ProducerObligationCalculation
        {
            ProducerOrganisationId = producer.ProducerOrganisationId,
            DaysObligated = daysObligated,
            Events = retained,
            Materials = producer
                .Materials.SelectMany(material => CalculateMaterial(material, targets, fraction))
                .ToArray(),
        };
    }

    private static class JoinerCodes
    {
        public const int IndependentlyRegistered = 2;
        public const int GroupRegistration = 3;
    }

    private static IEnumerable<MaterialObligationCalculation> CalculateMaterial(
        MaterialWeight material,
        Dictionary<string, double> targets,
        decimal fraction
    )
    {
        var tonnes = (long)decimal.Round(material.Kilograms / 1000m, 0, MidpointRounding.AwayFromZero);
        var initialTarget = (decimal)targets[material.MaterialCode] * tonnes;
        var total = (long)decimal.Ceiling(initialTarget);
        if (material.MaterialCode == ObligationMaterials.Glass)
        {
            var remelt = (long)decimal.Ceiling(initialTarget * (decimal)targets[ObligationMaterials.GlassRemelt]);

            return
            [
                new()
                {
                    MaterialCode = ObligationMaterials.Glass,
                    InputKilograms = material.Kilograms,
                    InputTonnes = tonnes,
                    ObligationTonnes = (long)decimal.Ceiling((total - remelt) * fraction),
                },
                new()
                {
                    MaterialCode = ObligationMaterials.GlassRemelt,
                    InputKilograms = material.Kilograms,
                    InputTonnes = tonnes,
                    ObligationTonnes = (long)decimal.Ceiling(remelt * fraction),
                },
            ];
        }

        return
        [
            new()
            {
                MaterialCode = material.MaterialCode,
                InputKilograms = material.Kilograms,
                InputTonnes = tonnes,
                ObligationTonnes = (long)decimal.Ceiling(total * fraction),
            },
        ];
    }

    private static void Validate(ApprovedSubmission submission)
    {
        if (
            submission.SubmitterOrganisationId == Guid.Empty
            || !Enum.IsDefined(submission.SubmitterType)
            || submission.Producers is null
            || submission.Producers.Count == 0
        )
        {
            throw new ArgumentException("A submitter identity, type and producers are required", nameof(submission));
        }

        var producerIds = new HashSet<Guid>();
        foreach (var producer in submission.Producers)
        {
            if (
                producer is null
                || producer.ProducerOrganisationId == Guid.Empty
                || !producerIds.Add(producer.ProducerOrganisationId)
                || producer.Materials is null
                || producer.Materials.Count == 0
            )
            {
                throw new ArgumentException(
                    "Producer identities must be valid and unique, with material totals",
                    nameof(submission)
                );
            }

            var materialCodes = new HashSet<string>();
            foreach (var material in producer.Materials)
            {
                if (
                    material is null
                    || !ObligationMaterials.Inputs.Contains(material.MaterialCode)
                    || !materialCodes.Add(material.MaterialCode)
                    || material.Kilograms < 0
                )
                {
                    throw new ArgumentException(
                        "Material totals must have unique supported input codes and non-negative kilograms",
                        nameof(submission)
                    );
                }
            }
        }
    }
}
