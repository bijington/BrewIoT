namespace BrewIoT.Server.Data.Legacy;

// A database-local ledger. Original integer rows remain available for reconciliation.
public sealed record LegacyMapping(string SourceTable, int SourceId, Guid TargetId, string SourceJson);
