# Recipe persistence (BIOT-007)

The M2 branch starts at M1 commit `4db8618e03e464b7570cc9e9694ba710248a4c0a`.
The API still uses SQLite and the existing integer recipe tables. The additive migration creates separate UUID-based beer recipes and versions. Provider selection and legacy conversion belong to BIOT-009. HTTP operations belong to BIOT-010.

## Write boundary

Use `RecipeStore` with a fresh context per operation. Supply a new `BeerRecipe` only when inserting its first draft. Revisions start at one. A unique index arbitrates simultaneous inserts. Read results are detached snapshots. Store timestamps as UTC ticks and quantities as scaled integers using `RecipeRules`. Validation rejects precision loss before saving.

Pass the last concurrency token when editing a draft profile or publishing. Keep the profile ID and any referenced step IDs. The store rotates the token, temporarily moves step positions above the old and new ranges, validates the proposed graph, and commits all changes together. Publication freezes the version and its children through the store. Direct tracked recipe writes are rejected. Raw SQL and bulk updates bypass the change tracker, so keep them inside the persistence boundary.

A published recipe may omit a profile. Publication grants no permission to run a device. Ingredient additions, packaging and manual process steps are descriptive only.

## Verification

Run `dotnet test tests/BrewIoT.Recipes.Tests`. SQLite uses a temporary file and upgrades a seeded legacy database. Set `BREWIOT_TEST_POSTGRES` to an Npgsql connection string for a disposable database with permission to create schemas. The test creates and removes its own randomly named schema. Without that variable the PostgreSQL test reports a skip. CI supplies a PostgreSQL 17 service.

Both provider tests apply migrations and check for model drift. When changing mappings, scaffold both contexts from `server/BrewIoT.Server.Data` with dotnet-ef 11.0.1 and review the generated SQL before deployment.

```sh
dotnet ef migrations add ChangeName --context BrewContext --output-dir Migrations
dotnet ef migrations add ChangeName --context PostgresBrewContext --output-dir Migrations/Postgres
```
