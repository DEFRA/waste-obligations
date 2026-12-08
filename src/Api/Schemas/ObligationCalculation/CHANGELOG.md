# Obligation calculation schema changelog

## v1.0

Initial persisted contract for a current submitter/year calculation, with stable ObjectId, entity version, schema version, UTC calculation time, submitter type and producer/material results. Quantities are whole 64-bit integers named `inputKilograms`, `inputTonnes` and `obligationTonnes`. `GL` and `GR` carry separate obligations and repeat the same glass input weights; those weights are not additive.

This is a new collection with no earlier persisted calculation contract or backfill. Index creation is additive and compatible with the previous application. History wraps an exact prior BSON payload without changing its schema version. No analytics events were introduced with this version. [Obligation calculation analytics events](../../../../docs/analytics-obligation-calculation-events.md) later publish this unchanged contract as `obligation_calculation_v1.0`; the original shape was unchanged at that point.

MO-700 adds required producer `daysObligated` and `events` fields in place under the explicitly authorised one-off pre-deployment exception. Events retain code 02/03, action and calendar date. No existing documents or historical audit snapshots require migration.
