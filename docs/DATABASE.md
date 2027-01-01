# Database setup and recovery

BIOT-009 starts from M2 commit `466d9fd267a21fdb419900a9752f6f807aceec7a`. The API owns migrations. Web, MAUI and controllers do not open the database.

## Choose one provider

- SQLite is the default. Standalone development uses `app.db` in the API working directory. Aspire supplies its own SQLite resource. Set `ConnectionStrings__BrewDb` to an explicit file such as `Data Source=/data/brewiot.db` for a standalone deployment. Mount the whole writable directory for the database and its journal. Linux containers require an absolute path on a separate, non-volatile mount. Avoid symlinks and paths with spaces. Verify actual persistence by recreating the container and checking the same database. The mount guard alone cannot verify the storage lifecycle.
- For PostgreSQL set `Database__Provider=Postgres` and `ConnectionStrings__BrewDb` on the API or development AppHost. Use a protected configuration source with a connection string containing Host, Database, Username and credentials. For remote connections verify the server certificate and hostname. Use an existing database or the optional local service below. Changing providers creates or upgrades the selected schema. It copies no data.
- For local Compose development set `BREWIOT_POSTGRES_PASSWORD_FILE` to an absolute path outside the checkout containing a strong password. Run `docker compose -f compose.postgres.yaml --profile postgres up -d --wait`. The service uses a named volume and loopback port 5432. The initial database and bootstrap user are both `brewiot`. Use separate least-privilege credentials in deployment. Stop with `docker compose -f compose.postgres.yaml --profile postgres stop`. Keep the volume.

## Fresh installation

Point the API at a new SQLite file or empty PostgreSQL database. Each provider has one initial migration. Startup applies it before listening. To initialise the schema without serving HTTP, run

```sh
dotnet run --project server/BrewIoT.Server.ApiService --no-launch-profile -- --migrate-only
```

## Backup, restore and provider transfer

1. Schedule downtime, confirm all controllers are idle with no outstanding lease or uncertain dispatch, and freeze writes. Record the build, provider, migration history and counts per table. Keep a protected copy of the configuration and source.
2. SQLite uses the SQLite online backup API or `sqlite3 /data/brewiot.db ".backup '/backup/brewiot.db'"`. Restore to a **new** file and run `PRAGMA integrity_check` and `PRAGMA foreign_key_check`. Expect ok and no violations. A live copy of only the main file can omit WAL changes.
3. For PostgreSQL use matching client tools and protected libpq configuration. Run `pg_dump -Fc -f backup.dump brewiot`, then `createdb brew_restore` and `pg_restore --exit-on-error -d brew_restore backup.dump`. Check role ownership and privileges. Rehearse the API upgrade against the restored database in isolation before production.
4. For a provider change, create an empty target using the target migrations. Use a separately verified transfer tool on a rehearsal copy. Provider-native dumps are for same-provider recovery. Import recipe roots, revisions, profiles and steps, ingredient details and plans, devices and policies, batches and measurements, then jobs, stages, readings, events and commands in foreign-key order. Preserve all IDs, sequence counters, UTC ticks, scaled values and snapshot bytes. Keep target migration history provider-specific.
5. Compare counts, IDs, foreign keys, ordering, policy acknowledgements, measured values, terminal state and immutable snapshots. Confirm no lease or pending dispatch. Exercise both clients on an isolated copy. Require a successful dry run and operator sign-off before switching production configuration. No production cross-provider transfer tool is included in this milestone.
6. Retain the original read-only. Before accepting target writes, rollback by reverting configuration and binaries to the verified source. After target writes, freeze and reconcile deltas before rollback. Never dual-write or drop the source during verification.

## Reproduce checks

Use [the two-provider test setup](RECIPES.md). Both suites apply the initial migration to an empty database and check for model drift. Build the server and run `python3 scripts/smoke-api.py` for SQLite. For PostgreSQL set `BREWIOT_SMOKE_POSTGRES` to a dedicated **empty disposable database**. CI restores both backups and checks revision counts.
