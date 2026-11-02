# Role and member project permissions

All grants remain in `RoleTeamPermissions`; there is no new access table.

| Scope | StaffId | ProjectId | PermissionId |
| --- | --- | --- | --- |
| Administrator grants to Project Manager | NULL | NULL | Existing feature |
| Explicit member/team feature | Recipient staff ID | NULL | Non-project feature |
| Explicit member/project feature | Recipient staff ID | Selected project ID | Existing project/task/External Review feature |
| Member configuration marker | Recipient staff ID | NULL | Internal `projects.access` |

`RoleId` records the member's current team role. `AssignedByStaffId` records the grantor; it is distinct from the recipient `StaffId`. `IsDelegated` identifies grants bounded by the Project Manager's current feature ceiling. Separate filtered indexes protect all four scopes, and foreign keys validate references.

## Forms

Available permissions remain visible before any selection in both views. Editing and saving require a valid target; project feature editing additionally requires selected projects. Search, visible/module bulk actions, mixed values and Cancel remain supported.

Administrators always see Project Manager selected and read-only, including before selecting teams and after clearing them. Teams are still required to edit or save permissions. They do not have a Projects dropdown.

Startup ensures exactly one Administrator and one Project Manager role definition, reusing existing IDs and canonicalizing the system-role names. Clearing an unreferenced Role table and restarting recreates these definitions once; it does not recreate deleted memberships or grants. The initializer never grants permissions or resets existing grants.

Role names are trimmed by the role editor. A persisted normalized name and unique database index also prevent case and surrounding-space variants from creating duplicate roles, including concurrent requests. Administrator and Project Manager cannot be created, renamed or deleted through Organization configuration. The unique-name migration stops with a clear error if legacy duplicates exist, rather than silently combining their permission sets.

Project Managers have the authenticated session team selected and locked. Their recipient selector is **Team members**, supports multiple selection, and contains only current eligible members of that team. Administrator, Project Manager and the actor's own accounts are protected. System roles are initialized before these options load.

Projects are loaded after member selection. Only projects in the locked team with a current individual assignment for **every** selected member are offered. Project selection chooses the scope to edit; it does not itself grant features. Changing members clears the project selection; changing scope reloads that scope's saved checkboxes. A save changes only the selected members, selected projects and submitted features. Untouched Mixed values are preserved.

## Authorization

Organization configuration has four independent grants in the **Organization configuration** group: `organization.departments.manage`, `organization.teams.manage`, `organization.roles.manage`, and `organization.phases.manage`. Any one opens the Organization page and sidebar entry; only the corresponding tabs are shown. Every save and delete checks its own grant against the current session team. Team configuration includes a department lookup without granting department editing. Holidays and permission-management grants do not imply Organization access. Administrators retain access to all four; Project Managers cannot delegate these configuration grants to members. Startup adds missing permission definitions without assigning them automatically.

Manager writes revalidate the actor, membership, session team, all recipients, each project's team and active assignments, and the actor's effective feature ceiling. Reads and writes to the old manager role-wide configuration path are blocked. The actual application service revalidates inside a serializable transaction, independent of UI checks.

After an explicit member save, the internal member configuration marker makes explicit member grants authoritative. Broad inherited role permissions and individual staffing assignments cannot silently grant features on other projects. For example, saving Java View/Edit for Alice does not grant Go View/Edit even if Alice is assigned to both projects or shares a role with someone who has broader permissions. Saving Go later does not modify Java. Revoking Go does not fall back to inherited access.

Project listing, direct project reads, task selectors and operations use the same scoped evaluation. Tasks retain their View prerequisite; project Edit requires project View. A project-specific Edit grant does not authorize creating unrelated projects. Non-project features stay member/team scoped.

External Review View/Add/Edit/Delete/Setup are project features. Every action requires View on the same project. Project Managers have no automatic External Review privileges: their own team scope follows the Administrator-approved feature grants. Their member delegation remains bounded by those grants. Explicit member grants also require a current project assignment and current matching team role. Ordinary members retain the existing task-assignee restriction for adding, editing and deleting reviews; authorized Project Managers and Administrators retain their existing task management scope.

The project selector, All projects, register, grouped rows, summaries, editor lookups, exports, sidebar and Dashboard review data use the same effective project IDs. Inactive project history remains available when authorized; the Dashboard continues to list active projects only. An explicit member configuration marker prevents legacy team/role grants or staffing alone from reopening other projects. Broad recipient External Review rows are not copied automatically to every assigned project.

Project Managers retain their authorized team role scope and Administrators retain global access. Existing unconfigured accounts and historical grants are not silently rewritten. Re-save affected accounts through the member/project form to establish the intended explicit scope.

Administrator revocation suspends dependent member features immediately; restoration reactivates their stored grants. Ending membership or a project assignment makes the corresponding member/project grants ineffective. Existing project-transfer handling removes old project grant rows. Staff deletion cleans up recipient grants atomically.

## Schema and rollout

The NayZawPyae merge preserves delegation of `externalreviews.setup` as a narrow exception to the Configuration permission restriction. Project Managers may delegate phase-mapping setup only within their administrator-granted feature ceiling. The member still needs External Review view access and a current project assignment. Standard review phase and category maintenance remain administrator-only.

For the combined NayZawPyae model, the ignored local `MergeArkarOrganizationPermissions` migration follows `MergeProjectSettings`. It preserves historical role/team grants, archives membership department mappings, and carries unambiguous department mappings onto teams. It stops transactionally for missing or conflicting team departments and invalid or duplicate normalized role/phase names. Assign departments to empty teams through a reviewed mapping before upgrading; it never chooses a department for them. Existing reviewed `Teams.DepartmentId` values are accepted and must agree with legacy membership data. Automatic downgrade is blocked to prevent losing member grants or department mappings.

The combined migration records the equivalent schema migration IDs below, so running the tracked deployment scripts afterward remains idempotent. Do not apply the branch-specific scripts first on the older combined schema. The configured application database has already been upgraded with the reviewed team department mappings; no additional schema change is needed for External Review project scope.

The local EF migration `20261101160822_MemberProjectPermissions` adds nullable recipient `StaffId`, updates filtered indexes and adds its foreign key. Earlier role rows remain unchanged with NULL StaffId. The subsequent `20261101165348_UniqueSystemRoles` migration adds normalized role-name uniqueness and validation. Neither creates a new application table. The repository intentionally ignores its local migration directory.

The tracked idempotent deployment script is `ProjectLens.Infrastructure/Schema/MemberProjectPermissions.sql`; it upgrades the preceding `roleconfigure` schema and records the same EF migration ID. Startup applies packaged migrations.

On 3 November 2026 (Asia/Rangoon), staff `25-00251`'s four existing delegated External Review View/Add/Edit/Delete rows were narrowed to VB.Net Migration. A fresh checksum-verified copy-only database backup and exact rollback rehearsal preceded the transition. Only those four `ProjectId` values changed; their original recipient, role, grantor and grant metadata, all other grants, and application data were preserved. Four explicit audit records describe the transition. Setup was not added; it remains available for future per-project delegation through the permission form. Receipts are retained locally under `artifacts/external-review-project-scope-*.json`.

`ProjectLens.Infrastructure/Schema/UniqueSystemRoles.sql` upgrades the member-permissions schema with role-name uniqueness. After that migration, normal application startup recreates missing system roles. Applying the schema script alone does not run the application initializer.

## Validation

Build: `dotnet build ProjectLens.sln --no-restore`

Checks: `dotnet run --project tests/ProjectLens.ArkarMergeChecks/ProjectLens.ArkarMergeChecks.csproj`

Checks use a uniquely named disposable SQL Server database and exercise the real services and rendered Blazor form. They reproduce inherited Java/Go access, verify explicit isolation, multi-member intersection, mixed grants, revocation, unauthorized IDs, direct reads and writes, and deployment-script idempotency. The local tests directory is ignored by repository convention.

External Review project scope is additionally covered by `tests/ProjectLens.ArkarMergeChecks` (normal run; no maintenance flags), `tests/ProjectLens.ExternalReviewFeatureChecks` and `tests/ProjectLens.DashboardChecks`. These cover the Administrator ceiling, exact member/project scope, independent actions and View prerequisites, delegated setup, stale requests, task ownership, inactive history, register/summary/export isolation and Dashboard access.
