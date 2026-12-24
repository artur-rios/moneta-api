# Backup and restore

Moneta keeps one thing that cannot be rebuilt: its PostgreSQL database. It holds the sellers, their customers,
subscriptions, payments and invoices, and the payment companies' credentials each seller entered, encrypted under
`MONETA_SECRETS_KEY` (IR-07). The production database is backed up every night by yggdrasil's backup and copied to
the other server (IR-24 of the
[Operations & Infrastructure Document](https://git.techcraftsmen.net/artur-rios/moneta-docs/src/branch/develop/docs/requirements/Operations%20%26%20Infrastructure%20Document.md)).

A dump holds personal data and encrypted credentials: keep it as private as the server. It is useless without the
secrets key that was current when it was taken (or a later one it was rotated to), which yggdrasil's variables store
holds and backs up as its own item (`vars`).

> **Owner's task.** Test the restore once, end to end, before the first release, and record the date here. Until
> then this procedure is written but unproven.
>
> Restore last tested: 2026-12-23, data-level. The night's `postgres-moneta-api-production-db-1.sql.gz` was
> restored into a throwaway PostgreSQL 19 container on the Application Server, with no network, and every table's
> row count matched the live database's. Starting the API on it, and so reading its credentials with the secrets
> key, was not part of it.

## Nightly backup

yggdrasil's backup (`ygg backup run`, at 03:30 on the Application Server) dumps each item of
`/etc/yggdrasil/backup.conf` into `~/backups/<YYYY-MM-DD>/` and sends the days to the DevOps Server. Moneta's
production database is one `postgres` item, on its stack's database container, as heimdall-api's and fortuna-api's
are:

```text
postgres moneta-api-production-db-1 postgres
```

It becomes `postgres-moneta-api-production-db-1.sql.gz`, a `pg_dumpall` of the container. Add the line once the
`moneta` system is deployed (IR-26), then check it the next morning with `ygg backup list`: the newest day must be
`complete`. How the backup runs, what it keeps and how its files travel are in yggdrasil's
[hosts.md, Backups and restore](https://git.techcraftsmen.net/artur-rios/yggdrasil/src/branch/develop/docs/hosts.md#7-backups-and-restore).

## Restore

All of this runs as `ygg` on the Application Server.

1. **Find the day.** The server's own `~/backups/<date>/`, or, after losing the machine, the copy on the DevOps
   Server in `~/received/from-apps/<date>/`, fetched as yggdrasil's hosts.md says.

2. **Stop the API**, so nothing writes while the database is put back, and leave its database container running:

   ```bash
   docker stop moneta-api-production-api-1
   ```

3. **Empty the database and restore the dump.** The dump recreates the roles and databases it holds, so it goes
   into the `postgres` maintenance database:

   ```bash
   docker exec moneta-api-production-db-1 dropdb -U postgres --if-exists moneta
   gunzip -c ~/backups/<date>/postgres-moneta-api-production-db-1.sql.gz \
     | docker exec -i moneta-api-production-db-1 psql -U postgres -d postgres
   ```

   `psql` reports that the roles already exist: harmless, they are the container's own.

4. **Check the secrets key.** The API must run with the key the stored secrets were encrypted under, or a later
   one they were rotated to. With the variables store restored from the same night (`vars`), it is.

5. **Start the API.** Its entrypoint applies any migration newer than the backup (`--migrate`), then it starts:

   ```bash
   docker start moneta-api-production-api-1
   ```

   Check it:

   - `GET /healthcheck` answers `200` with `database` and `secrets` both `Healthy`;
   - `/internal/health` on the metrics port shows the scheduler `Healthy` within two minutes;
   - a seller signs in and sees a customer and a payment recorded before the backup.

The container names follow yggdrasil's `<application>-<environment>-<service>-<n>`, and `moneta` stands for the
database `MONETA_DATA_CONNECTIONSTRING` names: `docker ps` and the stack's variables show the real ones, which the
`moneta` system (IR-26) sets.

## Testing the restore

Restore the latest dump into a scratch environment, never over production: a homologation stack, or a PostgreSQL
container of the same version (`docker run -d --name moneta-restore-test -e POSTGRES_PASSWORD=… postgres:<version>`)
with the API pointed at it. Go through steps 3 to 5 there, record the date above and the time the restore took,
then remove the scratch container.
