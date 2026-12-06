# ProjectLens delivery to Windows EC2 / IIS

Pushes and pull requests restore/build on GitHub Ubuntu. ThihaSoe pushes also
publish/package on GitHub Windows and validate on the EC2 runner. With repository
variable PROJECTLENS_AUTO_DEPLOY=true, ThihaSoe pushes update IIS automatically.
While that variable is absent/false, pushes validate only. Other branches and PRs
never reach this deployment job. Manual runs keep the deploy checkbox, default false.

## Existing server and runner

Repository: private thihasoeths2004-maker/ProjectLens. Default/release branch: ThihaSoe.
Runner: projectlens-ec2, labels self-hosted / Windows / X64 / projectlens-deploy.
Runner directory: C:\actions-runner. IIS site: ProjectLens. Pool: ProjectLensPool.
Website: C:\inetpub\ProjectLens. Runtime: .NET 10. Server must remain running.
The runner is a Windows service running as LocalSystem. Only trusted workflows and
repository writers may use it; that account has broad local server privileges.
Builds run on GitHub, never on the website server. Delivery uses GitHub artifacts,
not S3, AWS OIDC or AWS access keys. No new incoming runner port is required.

## One-time SQL preparation

Run ProjectLens deployment readiness manually from Actions. It installs three
scripts into C:\actions-runner\deployment-tools and reads metadata without changing
IIS or SQL data. The report does not print credentials.

In Remote Desktop, open PowerShell as Administrator using the Windows account
that also has SQL administrator access, then run:

```powershell
& "C:/actions-runner/deployment-tools/Initialize-DeploymentDatabase.ps1" -ConfigureRunner
```

This explicitly grants NT AUTHORITY\SYSTEM access to the existing application's
migration-history table, the database backup role and two msdb backup-history
tables. It does not grant SQL sysadmin, schema-edit permission or general table
SELECT access. Existing broader permissions, if any, are not revoked.
It requires local SQL Server and an existing SQL sysadmin account; otherwise stops.
It creates a uniquely named COPY_ONLY backup with CHECKSUM in SQL Server's default
backup directory, then runs RESTORE VERIFYONLY with CHECKSUM. It never restores the
database. Verification is not a full test restore; keep appropriate off-server
backups and periodically test recovery. No backup files are deleted automatically.

Rerun readiness using the runner afterwards to verify its new metadata access.

## Migration baseline

Existing migration source files are versioned. release.json records the actual
IDs from Migration attributes, rather than relying on a source-file count. Before
any live deployment, each release migration must already exist in SQL history.
New/unapplied migrations block the update for explicit database review/application.
Startup still has the existing Database.MigrateAsync behavior; this deployment
preflight does not itself apply migrations.

The existing database also records 20261004153127_InitialCreate, whose source is
missing locally. Do not invent/reapply that migration or use this partial history
to provision a fresh database. This delivery path targets the verified existing DB.

## Release sequence

1. Build the selected commit; publish win-x64 using the server's installed runtime.
2. Filter server settings/secrets/uploads from release/app; hash every payload file.
3. Upload/download that same run's artifact, including required runtime dotfiles.
4. Skip an older release if the branch has advanced. Serialize EC2 jobs; do not
   cancel a running deployment. A newer push during deployment runs afterwards.
5. Validate commit, file hashes, required files, IIS target and .NET runtime.
6. If deployment is enabled, check SQL migration IDs and create a fresh COPY_ONLY
   SQL backup with checksums. Confirm successful fresh backup metadata and nonempty
   local backup file. A failed check stops before any IIS or website-file changes.
7. Stop ProjectLensPool; back up website files to restricted C:\Backups\ProjectLens;
   overlay app files, preserving production settings, uploads, logs and key folders.
8. Restart the pool; poll PROJECTLENS_SMOKE_TEST_URL for HTTP 200 and a password
   input. Expect a short interruption. Manually test important app behavior too.

SQL backups on each deployment use CHECKSUM; RESTORE VERIFYONLY is run by the SQL
administrator during initial setup, not by the restricted runner. Site-file backup
is separate from SQL backup. Backups accumulate: review disk usage/retention.

## Activation and failure handling

PROJECTLENS_SMOKE_TEST_URL must be the confirmed HTTPS login URL. Current verified
value: https://projectlens-test.opik.net/login. This is an HTTP smoke check, not a
complete login, database, Copilot or feature test.

Keep PROJECTLENS_AUTO_DEPLOY=false through setup and first validation. After SQL
setup/readiness checks and a successful first deployment, set it to true to release
on subsequent ThihaSoe pushes. Set it back to false to return pushes to validation.
Manual deploy=true remains an explicit way to test a real release before activation.

After release copying begins, a copy or smoke-check failure leaves the pool stopped.
Inspect logs and database compatibility before recovery. No automatic file/SQL
rollback is performed. Cancellation/power loss can also leave IIS stopped. Overlay
copying never purges old application files; handle required removals separately.
