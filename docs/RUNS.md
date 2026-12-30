# Device, batch and job persistence (BIOT-008)

Implemented on M2 from `e63992de14ed019c5facf44a280ba3ed0066637a`. Both providers add UUID-based tables alongside the legacy integer tables. The [recipe migration and test instructions](RECIPES.md) apply to these tables too.

## Write path

Use `RunStore` with a factory returning a new context per operation. Controller registration creates an unacknowledged Pause revision with a proposed 30-second timeout. A later policy request requires the latest token and an idle controller. Acknowledgements belong to individual revisions. A start requires the latest acknowledged policy and the matching installed revision supplied by the caller.

The caller must reconcile fresh, authenticated device state, check compatibility and operator intent, and supply the command ID and expiry. The store persists intent only. MQTT, retry handling, physical execution and API endpoints are separate roadmap issues.

Start writes lock the controller and then the batch using updates that preserve their column values. This serializes competing policy, archive and start writes without changing last-seen time. A lease is unique by controller, batch and job. The batch constraint enforces sequential runs even across different controllers. A single transaction stores the job, ordered source-linked stages, lease and outbound v1 command. Only fermentation steps are projected. A pending job has no reported state.

An uncertain start retains the lease. A reconciled terminal event for the matching controller and job closes the command and job and removes the lease atomically. No acknowledgement timestamp is inferred. The batch remains available for subsequent runs. Archiving preserves all references. Direct tracked writes are blocked, and bulk SQL must stay within the persistence boundary.

## History

- Manual measurements use six decimal places. The local unit codes are `sg`, `pH`, `mL` and `C`. Other measurements require an explicit unit.
- Temperature readings use milli-Celsius, duty fractions use ten-thousandths, and actual batch gravities use hundred-thousandths.
- Readings and events have independent unique sequences per device and boot. The database rejects duplicates. The future subscriber must reconcile retries and out-of-order messages.

The provider suites race two starts, check mismatched references, exercise uncertain dispatch, force outbox and terminal event collisions, and read back history after sequential jobs and archive.
