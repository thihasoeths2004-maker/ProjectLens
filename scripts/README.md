# ProjectLens delivery to Windows EC2 / IIS

Normal pushes and pull requests restore/build on GitHub-hosted Ubuntu. Only a
manual run from ThihaSoe packages its selected commit and schedules the EC2 runner.
Validation is the default: no site-file, database or IIS-state changes.

## Set up the runner once

1. In the private thihasoeths2004-maker/ProjectLens repository: Settings > Actions >
   Runners > New self-hosted runner > Windows > x64.
2. In the existing EC2 Systems Manager PowerShell session create/use
   C:\actions-runner (outside C:\inetpub\ProjectLens). Follow GitHub's displayed
   download, checksum verification and extraction commands in that directory.
   Never share or commit the temporary registration token.
3. Run GitHub's config.cmd command. Runner name: projectlens-ec2. Add the custom
   label projectlens-deploy. Keep the default work directory.
4. Configure as a Windows service so closing Session Manager does not stop it.
   The deployment script needs administrator privileges to manage IIS. Use an
   approved service identity. If using LocalSystem on this test server, trusted
   workflow code has full machine access; this is not isolation from the website.
5. Confirm GitHub shows Idle. Keep runner updates enabled, EC2 running, and outbound
   HTTPS connectivity to GitHub and artifact storage available.

This route uses GitHub artifacts, not S3, AWS OIDC or AWS access keys. The bucket
and policy prepared earlier can remain unused. No new incoming port is needed.

## Prepare the repository

Review/commit this workflow and scripts on ThihaSoe, excluding unrelated changes
and production settings. The Run workflow UI needs workflow_dispatch on the default
branch. If missing there, merge the reviewed workflow definition to the default
branch, then choose ThihaSoe when running; only ThihaSoe may deploy.

Existing blocker: .gitignore excludes ProjectLens.Infrastructure/Migrations/.
Startup runs Database.MigrateAsync. GitHub therefore builds without the migration
history present in previous local packages. Review/version the appropriate existing
migration history before real deployment; do not create a fresh initial migration
against the existing database. The deploy script rejects zero migration sources.
That check is not proof migrations are safe or a SQL backup exists.

Under Settings > Secrets and variables > Actions > Variables, set
PROJECTLENS_SMOKE_TEST_URL to the confirmed public HTTPS login URL (ending /login).
It must return HTTP 200 with a password field, without redirects. This smoke test
does not verify database operations, successful login, Copilot or every feature.

## Validate, then deploy

First: Actions > ProjectLens CI > Run workflow > ThihaSoe; leave both checkboxes
false. Build -> Windows publish/package -> EC2 verification of commit, file hashes,
required payload, IIS configuration and .NET runtimes. Missing migrations produce
a warning in validation; they block actual deployment.

After validation and migration review, take a current SQL backup. Run again from
ThihaSoe with deploy=true and database_backup_confirmed=true. That run builds its
exact commit, serializes IIS updates, stops ProjectLensPool, backs up the existing
site into restricted C:\Backups\ProjectLens, overlays new files, restarts the pool,
and polls the login page. Expect a short outage; do not cancel or stop EC2 mid-job.

Server web.config, appsettings*.json, .env files, certificates, uploads, logs,
App_Data and key directories are preserved. Copying overlays; it never purges, so
obsolete app files can remain. Review releases needing file removal separately.
Backups consume disk; no automatic backup deletion is configured.

## Failure and recovery

A copy or smoke-check failure makes the job fail. Once copying starts, failure
leaves the pool stopped to avoid serving a partial/broken update. The backup path
is printed without configuration contents. No automatic rollback: startup might
already have migrated SQL. Inspect logs and database compatibility before restoring
old files from the printed backup. File backup is not SQL backup. Cancellation,
timeout or power loss also requires inspecting IIS before retrying. Manually test
login and important features after the automated smoke check passes.

## Trusted workflows only

Use this runner only for trusted deployment code in the private repository. A YAML
branch condition cannot stop a repository writer from creating a different workflow
that targets the runner. Restrict write access, review workflow changes and protect
the release branch. Never send untrusted PR builds to this server. A dedicated
deployment runner with restricted access is a stronger future separation.
