# Operational record hierarchy

## Decision

Operational modules use concrete EF Core entity types (`EmployeeRecord`, `ProductRecord`, and the other module records) under an abstract `OperationalRecord` base. EF maps `Kind` as the table-per-hierarchy discriminator in the existing `Records` table. Every write constructs a module-specific type. The shared base preserves list, report, audit, AI context, and relationship queries. The HTTP create/update envelope remains compatible; module details are mapped through typed `RecordDetailsDto` variants before persistence.

## Migration and rollback

`IntroduceTypedOperationalRecords` adds only a check constraint for the supported `Kind` values. It neither copies nor deletes rows, changes IDs, nor changes the tenant-scoped composite relationship key. Existing readers and the previous application version can continue to use the same table and values. Rows with an unsupported legacy kind cause the migration to fail without changing their data; inspect and resolve them before retrying. Rollback drops the check constraint and preserves records.

`AddModuleSpecificDetails` adds nullable columns for department cost center, employee job title, leave reason, product unit, supplier phone, purchase needed date, expense category, and task priority. Existing rows keep their values and receive null for the new fields. Apply the migration before deploying code that writes these properties. A rollback would drop these columns and lose values written after migration, so back up the database before rolling back.

## Tradeoff

The hierarchy gives module-specific CLR types while retaining nullable module fields in one table for API compatibility. Separate physical tables would require a broader data move and a compatibility layer for cross-module reporting and existing links. Field validity remains enforced at the API boundary; the discriminator check prevents unknown module types in the database. Both migrations must be applied and checked against SQL Server before release.
