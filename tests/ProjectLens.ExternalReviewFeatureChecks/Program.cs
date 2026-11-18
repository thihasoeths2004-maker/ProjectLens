using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using ProjectLens.Application.Services;
using ProjectLens.Domain.Entities;
using ProjectLens.Infrastructure;
using ProjectLens.Infrastructure.Auditing;
using ProjectLens.Infrastructure.Security;
using ProjectLens.Shared.Constants;
using ProjectLens.Shared.DTOs;
using ProjectLens.Shared.Exceptions;
using ProjectLens.Shared.Services;
using ProjectLens.Components.Features.ExternalReview.Models;

var passed = 0;
void Check(bool condition, string label) { if (!condition) throw new Exception(label); passed++; Console.WriteLine("PASS " + label); }
ExternalReviewPhaseOrderChecks.Run(Check);
async Task Denied(Func<Task> operation, string label)
{
    try { await operation(); }
    catch (Exception ex) when (ex is InvalidOperationException or UnauthorizedAccessException) { Check(true, label); return; }
    throw new Exception("Expected rejection: " + label);
}
async Task Unauthorized(Func<Task> operation, string label)
{
    try { await operation(); }
    catch (UnauthorizedAccessException) { Check(true, label); return; }
    throw new Exception("Expected authorization rejection: " + label);
}
async Task FieldDenied(Func<Task> operation, ExternalReviewField field, string label)
{
    try { await operation(); }
    catch (ExternalReviewValidationException ex) { Check(ex.Field == field, label); return; }
    throw new Exception("Expected field validation rejection: " + label);
}
async Task CategoryFieldDenied(Func<Task> operation, ExternalReviewCategoryField field, string label)
{
    try { await operation(); }
    catch (ExternalReviewCategoryValidationException ex) { Check(ex.Field == field, label); return; }
    throw new Exception("Expected category field validation rejection: " + label);
}

// These checks use only a generated disposable LocalDB database, never appsettings connections.
var name = "ProjectLensExternalReviewFeatureChecks_" + Guid.NewGuid().ToString("N");
if (!System.Text.RegularExpressions.Regex.IsMatch(name, "^ProjectLensExternalReviewFeatureChecks_[a-f0-9]{32}$")) throw new Exception("Unexpected database name");
var connection = $"Server=(localdb)\\MSSQLLocalDB;Database={name};Integrated Security=true;TrustServerCertificate=true;Connect Timeout=15";
var plain = new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlServer(connection).Options;
var user = new CheckUser();
var options = new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlServer(connection).AddInterceptors(new AuditSaveChangesInterceptor(user)).Options;
var factory = new CheckFactory(options);
var permissionService = new PermissionService(factory, new CheckClock());
var service = new ExternalReviewService(factory, user, permissionService, new CheckClock());
async Task SetLegacyGrants(int actor, int roleId, IReadOnlyCollection<int> teams, IReadOnlyDictionary<int,bool?> selections)
{
    if (!await permissionService.IsAdministratorAsync(actor)) throw new UnauthorizedAccessException();
    await using var seedDb = new ApplicationDbContext(plain);
    foreach (var teamId in teams)
    foreach (var selection in selections)
    {
        if (selection.Value is null) continue;
        var rows = await seedDb.RoleTeamPermissions.Where(g => g.StaffId == null && g.ProjectId == null && g.RoleId == roleId && g.TeamId == teamId && g.PermissionId == selection.Key).ToListAsync();
        if (selection.Value == false) seedDb.RemoveRange(rows);
        else if (rows.Count == 0) seedDb.Add(new RoleTeamPermission { RoleId=roleId,TeamId=teamId,PermissionId=selection.Key,AssignedByStaffId=actor,AssignedAtUtc=DateTime.UtcNow });
    }
    await seedDb.SaveChangesAsync();
}
var today = new DateOnly(2026, 10, 19);
Check(ExternalReviewRules.Today(new DateTimeOffset(2026, 10, 18, 18, 0, 0, TimeSpan.Zero)) == today, "Assignment business date follows Myanmar midnight");
Check(ExternalReviewRules.Monday(new DateOnly(2027, 1, 3)) == new DateOnly(2026, 12, 28), "Sunday remains in the previous Monday's week across years");
var yearFacts = new[] { new ExternalReviewDailyCount(new(2026,12,31),1,1,2), new ExternalReviewDailyCount(new(2027,1,1),1,1,3) };
var weeks = ExternalReviewRules.Periods(new(2026,12,1), new(2027,1,31), ExternalReviewInterval.Weekly, yearFacts);
Check(weeks.Single(p => p.Start == new DateOnly(2026,12,28)).Total == 5, "A full cross-year week combines both years' findings");
var months = ExternalReviewRules.Periods(new(2026,12,1), new(2027,1,31), ExternalReviewInterval.Monthly, yearFacts);
Check(months.Select(p => p.Total).SequenceEqual([2,3]), "Month/year buckets do not merge different months");
Check(weeks.Where(p => p.Total == 0).Any(), "Empty reporting periods are retained");
ExternalReviewChartChecks.Run(Check);
ExternalReviewBreakdownChecks.Run(Check);
ExternalReviewEditorValidationChecks.Run(Check);

// Draft date changes must never leak into the applied report before a successful Apply.
var dateFilter = new ExternalReviewDateFilter(today);
Check(dateFilter.AppliedFrom == new DateOnly(2026,8,1) && dateFilter.AppliedThrough == today && !dateFilter.HasPendingChanges,
    "Date filter starts with the existing three-month report window");
dateFilter.Select(ExternalReviewDatePreset.LastMonth, today);
Check(dateFilter.From == new DateTime(2026,9,1) && dateFilter.Through == new DateTime(2026,9,30), "Last month covers the full previous month");
Check(dateFilter.HasPendingChanges && dateFilter.AppliedFrom == new DateOnly(2026,8,1), "Selecting a shortcut does not apply draft dates");
dateFilter.Apply();
Check(dateFilter.AppliedFrom == new DateOnly(2026,9,1) && dateFilter.AppliedThrough == new DateOnly(2026,9,30) && !dateFilter.HasPendingChanges,
    "Apply commits both date boundaries and clears pending changes");
dateFilter.Select(ExternalReviewDatePreset.ThisWeek, new DateOnly(2027,1,3));
Check(dateFilter.From == new DateTime(2026,12,28) && dateFilter.Through == new DateTime(2027,1,3), "Sunday shortcut selects Monday-Sunday across a year boundary");
Check(dateFilter.IsSelected(ExternalReviewDatePreset.ThisWeek, new DateOnly(2027,1,3)) && dateFilter.AppliedFrom == new DateOnly(2026,9,1),
    "Shortcut selection reflects draft dates without changing the applied window");
dateFilter.Select(ExternalReviewDatePreset.ThisMonth, new DateOnly(2028,2,15));
Check(dateFilter.Through == new DateTime(2028,2,29), "This month includes leap day");
dateFilter.Select(ExternalReviewDatePreset.LastMonth, new DateOnly(2027,1,3));
Check(dateFilter.From == new DateTime(2026,12,1) && dateFilter.Through == new DateTime(2026,12,31), "Last month crosses January into the previous year");
dateFilter.From = dateFilter.Through = new DateTime(2026,10,21);
Check(dateFilter.Error == null, "Same-day review ranges remain valid");
dateFilter.Apply();
dateFilter.From = new DateTime(2026,10,22);
await Denied(() => { dateFilter.Apply(); return Task.CompletedTask; }, "Reversed draft dates cannot be applied");
Check(dateFilter.AppliedFrom == new DateOnly(2026,10,21) && dateFilter.AppliedThrough == new DateOnly(2026,10,21), "Invalid Apply preserves the previous report dates");
dateFilter.From = null;
Check(dateFilter.Error != null, "Missing date boundaries remain invalid");
dateFilter.From = new DateTime(2020,1,1);
Check(dateFilter.Error != null, "The existing maximum reporting window remains enforced");
dateFilter.Reset(today);
Check(dateFilter.HasPendingChanges && dateFilter.From == new DateTime(2026,8,1) && dateFilter.Through == today.ToDateTime(TimeOnly.MinValue), "Reset restores the default draft window");
dateFilter.Apply();
Check(dateFilter.IsDefault(today), "Reset and Apply restore the default report state");

// Mapping drafts count changed children rather than drag operations and retain the saved tokens.
var draftPhases = new ExternalReviewPhaseOption[] { new(10,"First",0,true), new(20,"Second",1,true), new(30,"Inactive",2,false) };
var draftChildren = new ExternalReviewChildOption[] { new(1,"Movable",10,[1]), new(2,"Locked",20,[2],3) };
var mappingDraft = new ExternalReviewMappingDraft(draftChildren);
Check(mappingDraft.ChangeCount == 0 && mappingDraft.GetChanges().Count == 0,"Mapping drafts start without pending writes");
Check(mappingDraft.TryMove(1,20,draftPhases) && mappingDraft.ChangeCount == 1,"Moving an unused phase creates one draft change");
Check(mappingDraft.GetChanges().Single().RowVersion.SequenceEqual(new byte[]{1}),"Draft saves retain the originally loaded concurrency token");
Check(mappingDraft.TryMove(1,null,draftPhases) && mappingDraft.ChangeCount == 1,"Repeated movement counts the child once and permits unlinking");
Check(mappingDraft.TryMove(1,10,draftPhases) && mappingDraft.ChangeCount == 0,"Returning to the saved mother clears the draft change");
Check(!mappingDraft.TryMove(2,10,draftPhases) && !mappingDraft.TryMove(2,null,draftPhases),"Locked phases reject both moves and unlinking");
Check(!mappingDraft.TryMove(1,30,draftPhases) && !mappingDraft.TryMove(1,99,draftPhases),"Inactive and unknown mothers reject draft movement");
Check(!mappingDraft.TryMove(999,10,draftPhases),"Unknown child phases cannot enter a draft");
mappingDraft.TryMove(1,20,draftPhases); mappingDraft.Discard();
Check(mappingDraft.ChangeCount == 0 && mappingDraft.Items[0].ReviewPhaseId == 10,"Discard restores the saved mapping snapshot");
mappingDraft.Load([new(1,"Movable",20,[3])]);
Check(mappingDraft.ChangeCount == 0 && mappingDraft.Items[0].ReviewPhaseId == 20,"A successful save becomes the new draft baseline");

try
{
    await using var db = new ApplicationDbContext(plain);
    var hasLocalMigrations = db.Database.GetMigrations().Any();
    if (hasLocalMigrations)
    {
        await db.Database.MigrateAsync();
    }
    else
    {
        // Git checkouts omit local migrations. Create the disposable schema from the model
        // and provide the four standard phases the migration would have seeded.
        await db.Database.EnsureCreatedAsync();
        db.ExternalReviewPhases.AddRange(
            new ExternalReviewPhase { Code = "ER_MANUFACTURING", Name = "製造", SortOrder = 10 },
            new ExternalReviewPhase { Code = "ER_UNIT_TEST", Name = "単体テスト", SortOrder = 20 },
            new ExternalReviewPhase { Code = "ER_DETAILED_DESIGN", Name = "詳細設計", SortOrder = 30 },
            new ExternalReviewPhase { Code = "ER_INTEGRATION_TEST", Name = "結合試験ケース作成、結合試験", SortOrder = 40 });
        await db.SaveChangesAsync();
    }
    var admin = new Staff { Name="Admin", StaffId="Admin001", Password=StaffPasswordHasher.Hash("admin") };
    var member = new Staff { Name="THS", StaffId="EXT002", Password=StaffPasswordHasher.Hash("test") };
    var former = new Staff { Name="Former member", StaffId="EXT003" };
    var other = new Staff { Name="Unassigned member", StaffId="EXT004" };
    var team = new Team { Name="Review team" }; var otherTeam = new Team { Name="Other team" };
    var role = new Role { Name="Review member" }; var department = new Department { Name="Engineering" };
    team.Department = department; otherTeam.Department = department;
    db.AddRange(admin, member, former, other, team, otherTeam, role, department);
    await db.SaveChangesAsync();
    user.Id=admin.Id;user.Team=team.Id;
    db.TeamMembers.AddRange(new TeamMember { StaffId=member.Id,TeamId=team.Id,RoleId=role.Id,IsCurrent=true },
        new TeamMember { StaffId=former.Id,TeamId=team.Id,RoleId=role.Id,IsCurrent=true });
    var project = new Project { Name="FAIMS / AD",TeamId=team.Id,IsActive=true };
    var unrelated = new Project { Name="Same-team unrelated project",TeamId=team.Id,IsActive=true };
    var foreignProject = new Project { Name="Other-team project",TeamId=otherTeam.Id,IsActive=true };
    var caseMaster = new PhaseMaster { Name="Test Case" };var execMaster = new PhaseMaster { Name="Execution" };
    var task = new Tasks { Name="ADRE014" };var task2 = new Tasks { Name="ADRE064" };
    db.AddRange(project,unrelated,foreignProject,caseMaster,execMaster,task,task2);await db.SaveChangesAsync();
    db.MemberAssignedProjects.AddRange(
        new MemberAssignedProject { ProjectId=project.Id,StaffId=member.Id,AssignedById=admin.Id,StartDate=new(2026,1,1),IsCurrent=true,EndDate=null },
        new MemberAssignedProject { ProjectId=project.Id,StaffId=former.Id,AssignedById=admin.Id,StartDate=new(2026,1,1),IsCurrent=false,EndDate=today.AddDays(-1) });
    var child = new ProjectPhase { ProjectId=project.Id,PhaseMasterId=caseMaster.Id };
    var execution = new ProjectPhase { ProjectId=project.Id,PhaseMasterId=execMaster.Id };
    var foreignChild = new ProjectPhase { ProjectId=unrelated.Id,PhaseMasterId=caseMaster.Id };
    db.AddRange(child,execution,foreignChild);await db.SaveChangesAsync();
    var detail = new TaskDetail { TaskId=task.Id,ProjectPhaseId=child.Id,StaffId=member.Id };
    var executionDetail = new TaskDetail { TaskId=task2.Id,ProjectPhaseId=execution.Id,StaffId=member.Id };
    var foreignDetail = new TaskDetail { TaskId=task.Id,ProjectPhaseId=foreignChild.Id,StaffId=other.Id };
    db.AddRange(detail,executionDetail,foreignDetail);
    foreach (var key in new[] { ExternalReviewRules.View,ExternalReviewRules.Add,ExternalReviewRules.Edit,ExternalReviewRules.Delete })
    {
        var permission = new Permission { Key=key,Name=key,Module="External Review" }; db.Add(permission);await db.SaveChangesAsync();
        db.Add(new RoleTeamPermission { TeamId=team.Id,RoleId=role.Id,PermissionId=permission.Id });
    }
    var setupDefinition = new Permission { Key=ExternalReviewRules.Setup,Name="Manage External Review setup",Module="Configuration" };
    db.Add(setupDefinition);
    await db.SaveChangesAsync();
    var initial = await service.GetLookupsAsync(project.Id);
    Check((await service.GetPermissionsAsync(project.Id)).Setup,"Administrators retain setup access without a role/team grant");
    Check((await service.GetPermissionsAsync(project.Id)).ManageCategories && (await service.GetPermissionsAsync(0)).ManageCategories,
        "Admin001 retains category configuration access through the existing administrator policy");
    Check(initial.Phases.Count==4 && initial.Children.Count==2, "Project lookups include seeded mothers and existing children");
    var unmapped = initial.Children.Single(c => c.Id == child.Id);
    Check(unmapped.ReviewPhaseId == null && unmapped.RowVersion.Length == 0, "Unmapped child lookup has no mapping concurrency token");
    Check((await service.GetLookupsAsync(0)).Children.All(c => c.ReviewPhaseId == null && c.RowVersion.Length == 0), "All-project unmapped lookups also have empty tokens");
    var mother = initial.Phases.Single(p => p.Name=="単体テスト");var dev=initial.Phases.Single(p=>p.Name=="製造");
    await service.SaveMappingAsync(project.Id,child.Id,mother.Id,unmapped.RowVersion);
    await service.SaveMappingAsync(project.Id,execution.Id,mother.Id,initial.Children.Single(c => c.Id == execution.Id).RowVersion);
    await Denied(()=>service.SaveMappingAsync(project.Id,foreignChild.Id,mother.Id,[]),"Setup rejects a different project's child phase");
    var lookups = await service.GetLookupsAsync(project.Id);
    var mappingVersion = lookups.Children.Single(c=>c.Id==execution.Id).RowVersion;
    var persistedMappingVersion = await db.ExternalReviewPhaseMappings.Where(m => m.ProjectPhaseId == execution.Id).Select(m => m.RowVersion).SingleAsync();
    Check(mappingVersion.Length == 8 && mappingVersion.SequenceEqual(persistedMappingVersion), "Mapped child lookup preserves the real SQL rowversion");
    await service.SaveMappingAsync(project.Id,execution.Id,dev.Id,mappingVersion);
    await Denied(()=>service.SaveMappingAsync(project.Id,execution.Id,mother.Id,mappingVersion), "Lookup fix retains stale mapping update protection");
    lookups = await service.GetLookupsAsync(project.Id);
    var removedMappingVersion = lookups.Children.Single(c => c.Id == execution.Id).RowVersion;
    await service.SaveMappingAsync(project.Id,execution.Id,null,removedMappingVersion);
    await Denied(()=>service.SaveMappingAsync(project.Id,execution.Id,mother.Id,removedMappingVersion), "Deleted mapping rejects a stale token instead of being recreated");
    lookups = await service.GetLookupsAsync(project.Id);
    Check(lookups.Children.Single(c => c.Id == execution.Id).RowVersion.Length == 0, "Removed mapping reloads as unmapped without a fabricated token");
    await service.SaveMappingAsync(project.Id,execution.Id,mother.Id,lookups.Children.Single(c=>c.Id==execution.Id).RowVersion);
    Check((await service.GetLookupsAsync(project.Id)).Children.Single(c=>c.Id==execution.Id).ReviewPhaseId==mother.Id,"Unused alternate-key mappings can be replaced safely");

    // A mixed batch must validate and commit together, including both alternate-key save stages.
    var batchBefore = (await service.GetLookupsAsync(project.Id)).Children;
    var batchSaved = await service.SaveMappingsAsync(project.Id,batchBefore.Select(c=>new ExternalReviewMappingSave(c.Id,dev.Id,c.RowVersion)).ToArray());
    Check(batchSaved.All(c=>c.ReviewPhaseId==dev.Id && c.RowVersion.Length==8),"Batch save returns committed mothers and real concurrency tokens");
    Check(batchSaved.All(c=>!c.RowVersion.SequenceEqual(batchBefore.Single(b=>b.Id==c.Id).RowVersion)),"Every changed batch mapping receives a fresh version");
    batchSaved = await service.SaveMappingsAsync(project.Id,batchSaved.Select(c=>new ExternalReviewMappingSave(c.Id,mother.Id,c.RowVersion)).ToArray());
    await Denied(()=>service.SaveMappingsAsync(project.Id,[new(child.Id,dev.Id,batchSaved.Single(c=>c.Id==child.Id).RowVersion),new(child.Id,mother.Id,[])]),"Duplicate children reject the entire batch");
    await Denied(()=>service.SaveMappingsAsync(project.Id,[new(child.Id,dev.Id,batchSaved.Single(c=>c.Id==child.Id).RowVersion),new(foreignChild.Id,dev.Id,[])]),"A cross-project child rejects the entire batch");
    await Denied(()=>service.SaveMappingsAsync(project.Id,[new(child.Id,dev.Id,batchSaved.Single(c=>c.Id==child.Id).RowVersion),new(execution.Id,int.MaxValue,batchSaved.Single(c=>c.Id==execution.Id).RowVersion)]),"An invalid mother rejects the entire batch");
    Check((await service.GetLookupsAsync(project.Id)).Children.All(c=>c.ReviewPhaseId==mother.Id),"Rejected batches do not save their otherwise valid rows");
    var staleBatchVersion = batchSaved.Single(c=>c.Id==execution.Id).RowVersion;
    await service.SaveMappingAsync(project.Id,execution.Id,dev.Id,staleBatchVersion);
    await Denied(()=>service.SaveMappingsAsync(project.Id,[new(child.Id,dev.Id,batchSaved.Single(c=>c.Id==child.Id).RowVersion),new(execution.Id,mother.Id,staleBatchVersion)]),"One stale mapping rejects all batch writes");
    var afterStale = (await service.GetLookupsAsync(project.Id)).Children;
    Check(afterStale.Single(c=>c.Id==child.Id).ReviewPhaseId==mother.Id && afterStale.Single(c=>c.Id==execution.Id).ReviewPhaseId==dev.Id,"Stale batch rejection preserves the other administrator's mapping");
    await service.SaveMappingAsync(project.Id,execution.Id,mother.Id,afterStale.Single(c=>c.Id==execution.Id).RowVersion);
    var beforeRollback = (await service.GetLookupsAsync(project.Id)).Children;
    var auditCountBeforeRollback = await db.AuditLogs.CountAsync();
    await db.Database.ExecuteSqlRawAsync("CREATE TRIGGER [TR_TestMappingWriteFailure] ON [ExternalReviewPhaseMappings] AFTER INSERT AS THROW 51000, 'Forced mapping write failure', 1;");
    try
    {
        try { await service.SaveMappingsAsync(project.Id,beforeRollback.Select(c=>new ExternalReviewMappingSave(c.Id,dev.Id,c.RowVersion)).ToArray()); throw new Exception("Expected SQL write failure"); }
        catch (DbUpdateException ex) when (ex.InnerException is SqlException {Number:334 or 51000}) { Check(true,"SQL insert failure exercises rollback after mapping removals"); }
    }
    finally { await db.Database.ExecuteSqlRawAsync("DROP TRIGGER [TR_TestMappingWriteFailure]"); }
    var afterRollback = (await service.GetLookupsAsync(project.Id)).Children;
    Check(afterRollback.All(c=>c.ReviewPhaseId==beforeRollback.Single(b=>b.Id==c.Id).ReviewPhaseId && c.RowVersion.SequenceEqual(beforeRollback.Single(b=>b.Id==c.Id).RowVersion)),"A SQL failure rolls back every removed mapping and preserves its version");
    Check(await db.AuditLogs.CountAsync()==auditCountBeforeRollback,"Batch rollback also removes uncommitted audit writes");
    await service.SaveCategoryAsync(project.Id,new(null,mother.Id,"PLAN","テスト計画書の不備","Test plan deficiency",10,true,[]));
    await service.SaveCategoryAsync(project.Id,new(null,mother.Id,"RESULT","テスト結果整理不正","Incorrect test results",20,true,[]));
    await service.SaveCategoryAsync(project.Id,new(null,dev.Id,"LOGIC","ロジックの誤り","Logic error",10,true,[]));
    // Cover both save paths and the valid boundaries without changing report totals.
    await CategoryFieldDenied(()=>service.SaveCategoryAsync(project.Id,new(null,dev.Id,"NEGATIVE_ORDER","Negative order check",null,-1,false,[])),ExternalReviewCategoryField.SortOrder,"Negative category sort order is rejected beside its field on creation");
    Check(!await db.ExternalReviewPhaseCategories.AnyAsync(c => c.Code == "NEGATIVE_ORDER"), "Rejected negative sort order creates no category");
    await service.SaveCategoryAsync(project.Id,new(null,dev.Id,"ORDER_CHECK","Sort order check",null,0,false,[]));
    var orderCategory = (await service.GetLookupsAsync(project.Id)).Categories.Single(c => c.Code == "ORDER_CHECK");
    Check(orderCategory.SortOrder == 0, "Zero category sort order is valid");
    await CategoryFieldDenied(()=>service.SaveCategoryAsync(project.Id,new(orderCategory.Id,dev.Id,orderCategory.Code,orderCategory.PrimaryName,null,-1,false,orderCategory.RowVersion)),ExternalReviewCategoryField.SortOrder,"Negative category sort order is rejected beside its field on edit");
    var unchangedOrderCategory = (await service.GetLookupsAsync(project.Id)).Categories.Single(c => c.Id == orderCategory.Id);
    Check(unchangedOrderCategory.SortOrder == 0 && unchangedOrderCategory.RowVersion.SequenceEqual(orderCategory.RowVersion), "Rejected sort order edit preserves the stored category and version");
    await service.SaveCategoryAsync(project.Id,new(orderCategory.Id,dev.Id,orderCategory.Code,orderCategory.PrimaryName,null,int.MaxValue,false,orderCategory.RowVersion));
    Check((await service.GetLookupsAsync(project.Id)).Categories.Single(c => c.Id == orderCategory.Id).SortOrder == int.MaxValue, "Positive category sort order remains valid through the integer maximum");
    lookups = await service.GetLookupsAsync(project.Id);
    var plan=lookups.Categories.Single(c=>c.Code=="PLAN");var result=lookups.Categories.Single(c=>c.Code=="RESULT");var logic=lookups.Categories.Single(c=>c.Code=="LOGIC");
    Check(lookups.Tasks.Count==2 && lookups.Members.Any(m=>m.Id==former.Id),"Editor options include task details and historical project members");
    await CategoryFieldDenied(()=>service.SaveCategoryAsync(project.Id,new(null,mother.Id,"plan","別の名前",null,0,true,[])),ExternalReviewCategoryField.Code,"Duplicate category codes are rejected case-insensitively beside Code");
    var categoryCountBeforeInvalid = await db.ExternalReviewPhaseCategories.CountAsync();
    ExternalReviewCategorySave ValidCategory() => new(null,mother.Id,"VALIDATION_CHECK","Validation check",null,0,true,[]);
    await CategoryFieldDenied(()=>service.SaveCategoryAsync(project.Id,ValidCategory() with {Code=" "}),ExternalReviewCategoryField.Code,"Blank category codes identify Code");
    await CategoryFieldDenied(()=>service.SaveCategoryAsync(project.Id,ValidCategory() with {PrimaryName=" "}),ExternalReviewCategoryField.PrimaryName,"Blank primary category names identify Primary name");
    await CategoryFieldDenied(()=>service.SaveCategoryAsync(project.Id,ValidCategory() with {Code="日本語"}),ExternalReviewCategoryField.Code,"Non-ASCII category codes identify Code");
    await CategoryFieldDenied(()=>service.SaveCategoryAsync(project.Id,ValidCategory() with {Code=new string('x',51)}),ExternalReviewCategoryField.Code,"Long category codes identify Code");
    await CategoryFieldDenied(()=>service.SaveCategoryAsync(project.Id,ValidCategory() with {PrimaryName=new string('x',201)}),ExternalReviewCategoryField.PrimaryName,"Long primary category names identify Primary name");
    await CategoryFieldDenied(()=>service.SaveCategoryAsync(project.Id,ValidCategory() with {SecondaryName=new string('x',301)}),ExternalReviewCategoryField.SecondaryName,"Long secondary category names identify Secondary name");
    await CategoryFieldDenied(()=>service.SaveCategoryAsync(project.Id,ValidCategory() with {PrimaryName=plan.PrimaryName}),ExternalReviewCategoryField.PrimaryName,"Duplicate primary category names identify Primary name");
    Check(await db.ExternalReviewPhaseCategories.CountAsync()==categoryCountBeforeInvalid,"Rejected category field validation never creates a record");

    var dateBeforeAssignment = new DateOnly(2025, 12, 31);
    var originalDate = new DateOnly(2026, 7, 27);
    var dateEditRequest = new ExternalReviewSave(project.Id, null, detail.Id, plan.Id, member.Id, "DATE-EDIT-CHECK", originalDate, null, null, []);
    var dateEditReview = await service.SaveAsync(dateEditRequest);
    var dateEdit = dateEditRequest with { Id = dateEditReview.Id, RowVersion = dateEditReview.RowVersion, ReviewDate = dateBeforeAssignment };
    var savedDateEdit = await service.SaveAsync(dateEdit);
    var reloadedDateEdit = await db.ExternalReviews.AsNoTracking().SingleAsync(r => r.Id == savedDateEdit.Id);
    Check(reloadedDateEdit.ReviewDate == dateBeforeAssignment && reloadedDateEdit.MemberId == member.Id,
        "A date-only edit saves outside the existing member's assignment period");
    await FieldDenied(() => service.SaveAsync(dateEditRequest with { ReviewNo = "DATE-ADD-CHECK", ReviewDate = dateBeforeAssignment }),
        ExternalReviewField.MemberId, "Creating a review still checks the member's assignment on the review date");
    executionDetail.StaffId = former.Id;
    await db.SaveChangesAsync();
    await FieldDenied(() => service.SaveAsync(dateEdit with
    {
        TaskDetailId = executionDetail.Id, CategoryId = result.Id, MemberId = former.Id, RowVersion = savedDateEdit.RowVersion
    }), ExternalReviewField.MemberId, "Changing the responsible member still checks the assignment on the review date");
    executionDetail.StaffId = member.Id;
    await db.SaveChangesAsync();
    await service.DeleteAsync(project.Id, savedDateEdit.Id, savedDateEdit.RowVersion);

    user.Id=member.Id;
    Check((await service.GetAccessAsync()).Projects.Select(p=>p.Id).ToHashSet().SetEquals([project.Id]),"Review viewers cannot inherit unassigned projects from team membership alone");
    await Unauthorized(()=>service.GetLookupsAsync(unrelated.Id),"Unassigned project lookups require an exact authorized project scope");
    await Denied(async()=>{await service.GetLookupsAsync(foreignProject.Id);},"Cross-team reads are denied");
    Check((await service.GetLookupsAsync(0)).Children.Select(c=>c.Id).ToHashSet().SetEquals([child.Id,execution.Id]),"Non-administrator all-project lookups stay within authorized projects");
    var unassignedGrants = await service.GetPermissionsAsync(unrelated.Id);
    Check(!unassignedGrants.View && !unassignedGrants.Add && !unassignedGrants.Edit && !unassignedGrants.Delete && !unassignedGrants.Setup,
        "An unassigned team project has no implicit review grants");
    var findingPermissions = await service.GetPermissionsAsync(project.Id);
    Check(!findingPermissions.Setup && !findingPermissions.ManageCategories,"Finding permissions alone do not expose setup or category configuration");
    await Unauthorized(()=>service.SaveMappingAsync(project.Id,child.Id,dev.Id,[]),"Single mapping saves require the separate setup grant");
    await Unauthorized(()=>service.SaveMappingsAsync(project.Id,[]),"Even empty batch saves require setup access");
    ExternalReviewCategorySave SetupCategory() => new(null,dev.Id,"DELEGATED_SETUP","Delegated setup category",null,0,false,[]);
    await Unauthorized(()=>service.SaveCategoryAsync(project.Id,SetupCategory()),"Category creation requires setup access at the service boundary");
    await Unauthorized(()=>service.SaveCategoryAsync(project.Id,new(logic.Id,dev.Id,logic.Code,logic.PrimaryName,null,0,false,logic.RowVersion)),"Category edits cannot bypass setup permission");

    // Exercise preserved historical role/team grants and revocation. New member delegation is covered by ArkarMergeChecks.
    var unheldRole = new Role {Name="Unheld setup role"};db.Add(unheldRole);await db.SaveChangesAsync();
    await SetLegacyGrants(admin.Id,unheldRole.Id,[team.Id],new Dictionary<int,bool?>{{setupDefinition.Id,true}});
    await SetLegacyGrants(admin.Id,role.Id,[otherTeam.Id],new Dictionary<int,bool?>{{setupDefinition.Id,true}});
    Check(!(await service.GetPermissionsAsync(project.Id)).Setup,"A different role or team's setup grant cannot enable the selected project");
    await Unauthorized(()=>service.SaveCategoryAsync(project.Id,SetupCategory()),"Shared categories cannot use an unrelated role/team setup grant");
    await SetLegacyGrants(admin.Id,role.Id,[team.Id],new Dictionary<int,bool?>{{setupDefinition.Id,true}});
    Check((await service.GetPermissionsAsync(project.Id)).Setup,"An explicitly granted current role/team enables setup for an assigned project");
    var delegatedMappings=(await service.GetLookupsAsync(project.Id)).Children;
    await service.SaveMappingAsync(project.Id,execution.Id,dev.Id,delegatedMappings.Single(c=>c.Id==execution.Id).RowVersion);
    var delegatedSaved=await service.SaveMappingsAsync(project.Id,[new(execution.Id,mother.Id,(await service.GetLookupsAsync(project.Id)).Children.Single(c=>c.Id==execution.Id).RowVersion)]);
    Check(delegatedSaved.Single(c=>c.Id==execution.Id).ReviewPhaseId==mother.Id,"Granted non-administrators can use single and transactional mapping saves");
    Check(!(await service.GetPermissionsAsync(project.Id)).ManageCategories,"A setup grant does not expose administrator-only category configuration");
    await Unauthorized(()=>service.SavePhaseAsync(project.Id,new(null,"NO_ADMIN","Unauthorized phase",null,0,true,null,[])),"Delegated setup cannot create shared mother phases");
    var protectedPhase = (await service.GetLookupsAsync(project.Id)).Phases.First();
    await Unauthorized(()=>service.SavePhaseAsync(project.Id,new(protectedPhase.Id,protectedPhase.Code,"Unauthorized rename",null,0,false,"#123456",protectedPhase.RowVersion!)),"Delegated setup cannot edit, recolor or deactivate shared mother phases");
    await Unauthorized(()=>service.SavePhaseOrderAsync(project.Id,[]),"A member with mapping Setup still cannot reorder shared phases");
    await Unauthorized(()=>service.SaveCategoryAsync(project.Id,SetupCategory()),"Delegated setup cannot create shared categories");
    await Unauthorized(()=>service.SaveCategoryAsync(project.Id,new(logic.Id,dev.Id,logic.Code,"Unauthorized edit",null,1,true,logic.RowVersion)),"Delegated setup cannot edit shared categories");
    await Unauthorized(()=>service.SaveCategoryAsync(project.Id,new(logic.Id,dev.Id,logic.Code,logic.PrimaryName,logic.SecondaryName,logic.SortOrder,false,logic.RowVersion)),"Delegated setup cannot deactivate shared categories");
    var protectedCategory = (await service.GetLookupsAsync(project.Id)).Categories.Single(c=>c.Id==logic.Id);
    Check(protectedCategory.IsActive && protectedCategory.PrimaryName==logic.PrimaryName && protectedCategory.RowVersion.SequenceEqual(logic.RowVersion) &&
        !await db.ExternalReviewPhaseCategories.AnyAsync(c=>c.Code=="DELEGATED_SETUP"),"Rejected category saves preserve data and row versions");
    await Unauthorized(()=>service.SaveMappingsAsync(unrelated.Id,[]),"Setup permission does not grant access to unassigned same-team projects");
    await Unauthorized(()=>service.SaveCategoryAsync(unrelated.Id,SetupCategory()),"Category saves require a currently assigned project context");
    await Unauthorized(()=>service.SaveCategoryAsync(foreignProject.Id,SetupCategory()),"Category saves reject cross-team project contexts");
    await Unauthorized(()=>service.SaveMappingsAsync(0,[]),"Non-administrator setup does not enable all-project operations");

    var viewDefinitionId=await db.Permissions.Where(p=>p.Key==ExternalReviewRules.View).Select(p=>p.Id).SingleAsync();
    await SetLegacyGrants(admin.Id,role.Id,[team.Id],new Dictionary<int,bool?>{{viewDefinitionId,false}});
    Check(!(await service.GetPermissionsAsync(project.Id)).Setup,"Setup still requires View external reviews");
    await Unauthorized(()=>service.SaveCategoryAsync(project.Id,SetupCategory()),"A setup grant cannot bypass the view requirement");
    await SetLegacyGrants(admin.Id,role.Id,[team.Id],new Dictionary<int,bool?>{{viewDefinitionId,true}});
    var assignment=await db.MemberAssignedProjects.SingleAsync(m=>m.ProjectId==project.Id&&m.StaffId==member.Id);
    assignment.EndDate=today.AddDays(-1);await db.SaveChangesAsync();
    await Unauthorized(()=>service.SaveMappingsAsync(project.Id,[]),"Setup rejects expired project assignments");
    await Unauthorized(()=>service.SaveCategoryAsync(project.Id,SetupCategory()),"Category setup also rejects expired assignments");
    assignment.EndDate = today;
    await db.SaveChangesAsync();
    Check((await service.GetAccessAsync()).Projects.Count == 0,
        "Setting the current project assignment's end date to today removes the project from External Review");
    await Unauthorized(() => service.GetLookupsAsync(project.Id),
        "Setting the assignment end date to today also blocks direct External Review lookups");
    assignment.EndDate = null;
    await db.SaveChangesAsync();
    var currentMembership=await db.TeamMembers.SingleAsync(m=>m.StaffId==member.Id&&m.TeamId==team.Id);
    currentMembership.IsCurrent=false;await db.SaveChangesAsync();
    await Unauthorized(()=>service.SaveMappingsAsync(project.Id,[]),"Setup rejects revoked current team membership");
    currentMembership.IsCurrent=true;await db.SaveChangesAsync();
    await SetLegacyGrants(admin.Id,role.Id,[team.Id],new Dictionary<int,bool?>{{setupDefinition.Id,false}});
    var revokedSetup=await service.GetPermissionsAsync(project.Id);
    Check(!revokedSetup.Setup&&revokedSetup.View&&revokedSetup.Add&&revokedSetup.Edit&&revokedSetup.Delete,"Revoking setup immediately removes only setup access");
    await Unauthorized(()=>service.SaveMappingsAsync(project.Id,[]),"A previously opened mapping draft cannot save after setup revocation");
    await Unauthorized(()=>service.SaveCategoryAsync(project.Id,SetupCategory()),"A previously opened category editor cannot save after setup revocation");

    // Current database membership, rather than a role claim or setup grant, controls shared category maintenance.
    var administratorRole = new Role {Name="Administrator"}; db.Add(administratorRole); await db.SaveChangesAsync();
    currentMembership.RoleId=administratorRole.Id; await db.SaveChangesAsync();
    var roleAdminPermissions=await service.GetPermissionsAsync(project.Id);
    Check(roleAdminPermissions.Setup && roleAdminPermissions.ManageCategories,"A current Administrator membership enables category configuration without setup grants");
    await service.SaveCategoryAsync(project.Id,SetupCategory());
    var roleAdminCategory=(await service.GetLookupsAsync(project.Id)).Categories.Single(c=>c.Code=="DELEGATED_SETUP");
    await service.SaveCategoryAsync(project.Id,new(roleAdminCategory.Id,dev.Id,roleAdminCategory.Code,"Administrator category edited",null,1,true,roleAdminCategory.RowVersion));
    roleAdminCategory=(await service.GetLookupsAsync(project.Id)).Categories.Single(c=>c.Id==roleAdminCategory.Id);
    await service.SaveCategoryAsync(project.Id,new(roleAdminCategory.Id,dev.Id,roleAdminCategory.Code,roleAdminCategory.PrimaryName,null,1,false,roleAdminCategory.RowVersion));
    roleAdminCategory=(await service.GetLookupsAsync(project.Id)).Categories.Single(c=>c.Id==roleAdminCategory.Id);
    Check(roleAdminCategory.PrimaryName=="Administrator category edited" && !roleAdminCategory.IsActive,"Administrator role members can create, edit, and deactivate categories");
    currentMembership.RoleId=role.Id; await db.SaveChangesAsync();
    await SetLegacyGrants(admin.Id,role.Id,[team.Id],new Dictionary<int,bool?>{{setupDefinition.Id,true}});
    user.RoleClaim="Administrator";
    var demotedPermissions=await service.GetPermissionsAsync(project.Id);
    Check(demotedPermissions.Setup && !demotedPermissions.ManageCategories,"Removing Administrator membership removes category access despite a setup grant and stale administrator claim");
    await Unauthorized(()=>service.SavePhaseAsync(project.Id,new(protectedPhase.Id,protectedPhase.Code,"Stale administrator phase edit",null,0,true,null,protectedPhase.RowVersion!)),"Mother phase saves reject revoked Administrator membership despite a stale claim");
    await Unauthorized(()=>service.SavePhaseOrderAsync(project.Id,[]),"Order saves recheck revoked Administrator membership despite a stale claim");
    await Unauthorized(()=>service.SaveCategoryAsync(project.Id,new(roleAdminCategory.Id,dev.Id,roleAdminCategory.Code,"Stale administrator edit",null,1,true,roleAdminCategory.RowVersion)),
        "A previously opened category editor cannot save after Administrator membership is removed");
    user.RoleClaim=null;
    await SetLegacyGrants(admin.Id,role.Id,[team.Id],new Dictionary<int,bool?>{{setupDefinition.Id,false}});
    ExternalReviewSave New(string number,int? taskId=null,int? categoryId=null,DateOnly? date=null) =>
        new(project.Id,null,taskId??detail.Id,categoryId??plan.Id,member.Id,number,date??new DateOnly(2026,7,27),"Missing precondition",null,[]);
    var first = await service.SaveAsync(New("228"));
    await service.SaveAsync(New("229") with { ReviewPoint=null,Remark="Zebra" });
    await service.SaveAsync(New("230") with { ReviewPoint="Missing alpha",Remark="Alpha" });
    await service.SaveAsync(New("231",executionDetail.Id,result.Id,new(2026,7,28)) with { ReviewPoint="Missing zebra",Remark="Alpha" });
    await service.SaveAsync(New("232",categoryId:result.Id,date:new(2026,8,2)) with { ReviewPoint="Missing alpha" });
    var filter = new ExternalReviewFilter(project.Id,new(2026,7,1),new(2026,8,31));
    var page = await service.GetPageAsync(new(filter,true,2,1));
    Check(page.Count==3 && page.Groups.Count==1 && page.Groups[0].Findings.Count==3,"Server paging returns a complete date/task/member group");
    Check(page.Groups[0].ReviewNumbers=="228, 229, 230","Grouped rows display individual business references");
    var single = await service.GetPageAsync(new(filter,false,0,2));
    Check(single.Count==5 && single.Rows.Count==2,"Individual findings are paged on the server");
    // Exercise real SQL ordering across page boundaries, including aggregate counts and text columns.
    var unsortedGroups = (await service.GetPageAsync(new(filter))).Groups;
    string GroupIdentity(ExternalReviewGroup group) => $"{group.ReviewDate}|{group.TaskDetailId}|{group.Findings[0].MemberId}";
    foreach (var column in Enum.GetValues<ExternalReviewGroupSort>())
    foreach (var descending in new[] { false, true })
    {
        Func<ExternalReviewGroup,IComparable> key = column switch
        {
            ExternalReviewGroupSort.ReviewDate => group => group.ReviewDate,
            ExternalReviewGroupSort.ProjectName => group => group.ProjectName,
            ExternalReviewGroupSort.TaskName => group => group.TaskName,
            ExternalReviewGroupSort.ChildPhaseName => group => group.ChildPhaseName,
            _ => group => group.Total
        };
        var expected = (descending ? unsortedGroups.OrderByDescending(key) : unsortedGroups.OrderBy(key))
            .ThenByDescending(group => group.ReviewDate).ThenBy(group => group.TaskDetailId).ThenBy(group => group.Findings[0].MemberId)
            .Select(GroupIdentity).ToArray();
        var actual = new List<string>();
        for (var skip = 0; skip < expected.Length; skip++)
        {
            var sortedPage = await service.GetPageAsync(new(filter,true,skip,1) { GroupSort=column,GroupSortDescending=descending });
            Check(sortedPage.Count==3 && sortedPage.Groups.Count==1 && sortedPage.Groups[0].Total==sortedPage.Groups[0].Findings.Count,
                $"Sorted {column} page {skip+1} keeps complete groups and the correct count (descending={descending})");
            actual.Add(GroupIdentity(sortedPage.Groups[0]));
        }
        Check(actual.SequenceEqual(expected),$"{column} sorts before pagination with stable ties (descending={descending})");
    }
    var sortedSelection = await service.GetPageAsync(new(filter with { Search="228",Drill=new(new(2026,7,27),new(2026,7,27),mother.Id,plan.Id) })
        { GroupSort=ExternalReviewGroupSort.Total,GroupSortDescending=false });
    Check(sortedSelection.Count==1 && sortedSelection.Groups.Single().ReviewNumbers=="228", "Group sorting preserves search and drill filters");
    var unchangedIndividuals = await service.GetPageAsync(new(filter,false,0,2) { GroupSort=ExternalReviewGroupSort.Total,GroupSortDescending=false });
    Check(unchangedIndividuals.Rows.Select(r=>r.Id).SequenceEqual(single.Rows.Select(r=>r.Id)),"Group sorting does not change individual finding order");
    // Verify complete SQL pages in both directions, including null text, duplicate values and Japanese categories.
    var unsortedFindings = (await service.GetPageAsync(new(filter,false))).Rows;
    var categoryOrder = await db.ExternalReviewPhaseCategories.OrderBy(c=>c.NameJa).Select(c=>c.Id).ToListAsync();
    foreach (var column in Enum.GetValues<ExternalReviewFindingSort>())
    foreach (var descending in new[] { false, true })
    {
        Func<ExternalReviewRow,IComparable?> key = column switch
        {
            ExternalReviewFindingSort.ReviewNo => row => row.ReviewNo,
            ExternalReviewFindingSort.ReviewDate => row => row.ReviewDate,
            ExternalReviewFindingSort.TaskName => row => row.TaskName,
            ExternalReviewFindingSort.ChildPhaseName => row => row.ChildPhaseName,
            ExternalReviewFindingSort.CategoryJa => row => categoryOrder.IndexOf(row.ReviewPhaseCategoryId),
            ExternalReviewFindingSort.ReviewPoint => row => row.ReviewPoint,
            _ => row => row.Remark
        };
        var expected = (descending ? unsortedFindings.OrderByDescending(key) : unsortedFindings.OrderBy(key))
            .ThenByDescending(row=>row.ReviewDate).ThenBy(row=>row.Id).Select(row=>row.Id).ToArray();
        var actual = new List<int>();
        for (var skip = 0; skip < expected.Length; skip+=2)
        {
            var sortedPage = await service.GetPageAsync(new(filter,false,skip,2) { FindingSort=column,FindingSortDescending=descending });
            Check(sortedPage.Count==5 && sortedPage.Rows.Count==Math.Min(2,expected.Length-skip),
                $"Individual {column} page {skip/2+1} preserves counts (descending={descending})");
            actual.AddRange(sortedPage.Rows.Select(row=>row.Id));
        }
        Check(actual.SequenceEqual(expected),$"Individual {column} sorts across pages with stable ties (descending={descending})");
    }
    var sortedFindingSelection = await service.GetPageAsync(new(filter with { Search="228",Drill=new(new(2026,7,27),new(2026,7,27),mother.Id,plan.Id) },false)
        { FindingSort=ExternalReviewFindingSort.ReviewNo,FindingSortDescending=false });
    Check(sortedFindingSelection.Count==1 && sortedFindingSelection.Rows.Single().Id==first.Id,"Individual sorting preserves search and category/period drill filters");
    var unchangedGroups = await service.GetPageAsync(new(filter) { FindingSort=ExternalReviewFindingSort.Remark,FindingSortDescending=false });
    Check(unchangedGroups.Groups.Select(GroupIdentity).SequenceEqual(unsortedGroups.Select(GroupIdentity)),"Individual sorting does not change grouped ordering");
    // An empty reporting window must not imply the selected project has never had reviews.
    foreach (var groupedView in new[] { true, false })
    {
        var unmatched = await service.GetPageAsync(new(filter with { Search="NO_MATCH_EMPTY_STATE" }, groupedView));
        Check(unmatched.Count==0 && unmatched.HasProjectReviews,$"Search misses retain project review existence (grouped={groupedView})");
        var outsideDates = await service.GetPageAsync(new(filter with { Start=new(2025,1,1), End=new(2025,1,31) }, groupedView));
        Check(outsideDates.Count==0 && outsideDates.HasProjectReviews,$"Reviews outside the date range are not a new project (grouped={groupedView})");
    }
    var monthly=await service.GetSummaryAsync(filter,ExternalReviewInterval.Monthly);
    Check(monthly.Total==5 && monthly.Periods.Select(p=>p.Total).SequenceEqual([4,1]),"Monthly SQL aggregates count findings across the month boundary");
    Check(monthly.TaskCount==2 && monthly.MemberCount==1,"Summary task/member counts are distinct business dimensions");
    var weekly=await service.GetSummaryAsync(filter,ExternalReviewInterval.Weekly);
    Check(weekly.Periods.Single(p=>p.Start==new DateOnly(2026,7,27)).Total==5,"Monday–Sunday summary combines both months in a full week");
    Check(weekly.Periods.First().IsPartial && weekly.Periods.Last().IsPartial,"Boundary reporting weeks are marked partial");
    Check(weekly.Periods.All(p=>p.Total==p.CategoryCounts.Values.Sum() && p.Total==p.MotherCounts.Values.Sum()),"Category and mother totals reconcile for every week");
    var searched=filter with {Search="228"};
    Check((await service.GetSummaryAsync(searched,ExternalReviewInterval.Monthly)).Total==1 && (await service.GetPageAsync(new(searched))).Groups.Single().Total==1,
        "Search uses the same scope in register and summary");
    Check((await service.GetPageAsync(new(filter with {Search="missing"}))).Count==3,"Case-insensitive finding search translates to SQL");
    Check((await service.GetPageAsync(new(filter with {Drill=new(new(2026,7,27),new(2026,8,2),mother.Id,plan.Id)}))).Groups.Single().Total==3,
        "Category/period drill-down returns only matching findings");
    await FieldDenied(()=>service.SaveAsync(New("233",foreignDetail.Id)),ExternalReviewField.TaskDetailId,"Cross-project task writes are rejected beside the task field");
    await FieldDenied(()=>service.SaveAsync(New("233",categoryId:logic.Id)),ExternalReviewField.CategoryId,"Wrong-mother category writes are rejected beside the category field");
    await FieldDenied(()=>service.SaveAsync(New("233") with {MemberId=other.Id}),ExternalReviewField.MemberId,"Assignee mismatches are rejected beside the responsible member field");
    await Denied(()=>service.SaveAsync(New("228",date:new(2026,8,3))),"Review numbers remain unique across dates");
    await Denied(()=>service.SaveAsync(New("233,234")),"Comma-separated reference lists cannot become a single finding");
    foreach (var number in new[] { "", new string('1',51), "233,234" })
        await FieldDenied(()=>service.SaveAsync(New(number)),ExternalReviewField.ReviewNo,"Review No format and length errors identify the Review No field");
    await FieldDenied(()=>service.SaveAsync(New("233") with {ReviewPoint=new string('x',2001)}),ExternalReviewField.ReviewPoint,"Finding length failures identify the Finding field");
    await FieldDenied(()=>service.SaveAsync(New("233") with {Remark=new string('x',2001)}),ExternalReviewField.Remark,"Remark length failures identify the Remark field");
    ExternalReviewSave Edit(ExternalReviewRow row,string remark) => new(row.ProjectId,row.Id,row.TaskDetailId,row.ReviewPhaseCategoryId,row.MemberId,row.ReviewNo,row.ReviewDate,row.ReviewPoint,remark,row.RowVersion);
    // Both editor save modes need a field-specific error for duplicate numbers.
    foreach (var duplicateRequest in new[] { New("228"), Edit(first,"Duplicate number") with {ReviewNo="229"} })
    {
        try { await service.SaveAsync(duplicateRequest); throw new Exception("Expected duplicate Review No rejection"); }
        catch (DuplicateExternalReviewNumberException ex)
        {
            Check(ex.Message=="This Review No already exists in the selected project.","Duplicate Review No exposes the field-specific validation error");
        }
    }
    // Only the task assignee may own a finding, even when another member has a valid project assignment.
    Check(first.MemberId==detail.StaffId,"New findings use the selected task's assignee");
    await Denied(()=>service.SaveAsync(New("ASSIGNEE-CHECK") with {MemberId=former.Id}),"Adding cannot override the task assignee with another assigned member");
    await Denied(()=>service.SaveAsync(Edit(first,"Override member") with {MemberId=former.Id}),"Editing cannot override the task assignee with another assigned member");
    // Administrator coverage isolates the existing assignee/business validation from task ownership.
    user.Id=admin.Id;
    detail.StaffId=null; await db.SaveChangesAsync();
    await FieldDenied(()=>service.SaveAsync(New("ASSIGNEE-CHECK")),ExternalReviewField.MemberId,"Adding rejects tasks with no assignee beside the member field");
    await FieldDenied(()=>service.SaveAsync(Edit(first,"Unassigned task")),ExternalReviewField.MemberId,"Editing rejects tasks with no assignee beside the member field");
    detail.StaffId=former.Id; await db.SaveChangesAsync();
    Check((await service.GetLookupsAsync(project.Id)).Tasks.Single(t=>t.Id==detail.Id).StaffId==former.Id,"Editor lookups reflect the current task assignee");
    await Denied(()=>service.SaveAsync(New("ASSIGNEE-CHECK")),"Adding rejects a stale assignee after task reassignment");
    await Denied(()=>service.SaveAsync(Edit(first,"Stale assignee")),"Editing rejects a stale assignee after task reassignment");
    var assigneeFinding=await service.SaveAsync(New("ASSIGNEE-CHECK") with {MemberId=former.Id});
    Check(assigneeFinding.MemberId==former.Id,"Adding accepts the current assignee with a valid review-date assignment");
    assigneeFinding=await service.SaveAsync(Edit(assigneeFinding,"Changed task") with {TaskDetailId=executionDetail.Id,CategoryId=result.Id,MemberId=member.Id});
    Check(assigneeFinding.TaskDetailId==executionDetail.Id && assigneeFinding.MemberId==member.Id,"Editing a finding's task uses that task's assignee");
    await service.DeleteAsync(project.Id,assigneeFinding.Id,assigneeFinding.RowVersion);
    detail.StaffId=other.Id; await db.SaveChangesAsync();
    Check((await service.GetLookupsAsync(project.Id)).Members.Any(m=>m.Id==other.Id),"Editor lookups display task assignees even when their project assignment is missing");
    await FieldDenied(()=>service.SaveAsync(New("ASSIGNEE-CHECK") with {MemberId=other.Id}),ExternalReviewField.MemberId,"Invalid review-date project assignments identify the responsible member field");
    detail.StaffId=member.Id; await db.SaveChangesAsync();
    user.Id=member.Id;
    var edited=await service.SaveAsync(Edit(first,"Reviewed correction"));
    Check(edited.ReviewDate==first.ReviewDate && !edited.RowVersion.SequenceEqual(first.RowVersion),"Edits preserve ReviewDate and rotate the concurrency token");
    await Denied(()=>service.SaveAsync(Edit(first,"Stale write")),"Stale finding updates are rejected");
    await Denied(()=>service.DeleteAsync(project.Id,first.Id,first.RowVersion),"Stale finding deletions are rejected");
    foreach(var key in new[]{ExternalReviewRules.View,ExternalReviewRules.Add,ExternalReviewRules.Edit,ExternalReviewRules.Delete})
    {
        var grant=await db.RoleTeamPermissions.Include(g=>g.Permission).SingleAsync(g=>g.Permission.Key==key);
        var permissionId=grant.PermissionId;db.Remove(grant);await db.SaveChangesAsync();
        Func<Task> attempt=key switch {
            ExternalReviewRules.View => async()=>{await service.GetSummaryAsync(filter,ExternalReviewInterval.Monthly);},
            ExternalReviewRules.Add => ()=>service.SaveAsync(New("DENIED")),
            ExternalReviewRules.Edit => ()=>service.SaveAsync(Edit(edited,"Denied change")),
            _ => ()=>service.DeleteAsync(project.Id,edited.Id,edited.RowVersion)
        };
        await Denied(attempt,key+" is independently enforced");
        db.Add(new RoleTeamPermission {TeamId=team.Id,RoleId=role.Id,PermissionId=permissionId});await db.SaveChangesAsync();
    }
    user.Id=former.Id;
    Check((await service.GetAccessAsync()).Projects.Count==0,"Team membership does not preserve review access after assignment expiry");
    await Unauthorized(()=>service.GetPageAsync(new(filter)),"Expired project assignments also revoke historical register access");
    var formerGrants=await service.GetPermissionsAsync(project.Id);
    Check(!formerGrants.View && !formerGrants.Add && !formerGrants.Edit && !formerGrants.Delete && !formerGrants.Setup,
        "Expired individual assignments do not retain finding write permissions");
    user.Id=admin.Id;
    Check((await service.GetAccessAsync()).Projects.Count==3,"Administrators can access all projects");
    foreach (var groupedView in new[] { true, false })
    {
        var emptyProject = await service.GetPageAsync(new(filter with { ProjectId=unrelated.Id }, groupedView));
        Check(emptyProject.Count==0 && !emptyProject.HasProjectReviews,$"A genuinely empty project is identified independently of other projects (grouped={groupedView})");
    }
    Check((await service.GetPageAsync(new(filter with {ProjectId=0}))).Count==3,"Administrator all-project grouping executes successfully");
    await Denied(()=>service.SaveMappingAsync(project.Id,child.Id,dev.Id,(lookups.Children.Single(c=>c.Id==child.Id)).RowVersion),"Mappings with findings cannot change mother");
    var freeMaster = new PhaseMaster {Name="Batch free phase"}; db.Add(freeMaster); await db.SaveChangesAsync();
    var freeChild = new ProjectPhase {ProjectId=project.Id,PhaseMasterId=freeMaster.Id}; db.Add(freeChild); await db.SaveChangesAsync();
    var lockedLookups = await service.GetLookupsAsync(project.Id);
    Check(lockedLookups.Children.Single(c=>c.Id==child.Id).FindingCount==4 && lockedLookups.Children.Single(c=>c.Id==execution.Id).FindingCount==1,"Mapping locks include findings outside the current register period");
    await Denied(()=>service.SaveMappingsAsync(project.Id,[new(freeChild.Id,dev.Id,[]),new(child.Id,dev.Id,lockedLookups.Children.Single(c=>c.Id==child.Id).RowVersion)]),"A newly locked phase prevents the entire batch from saving");
    Check(!await db.ExternalReviewPhaseMappings.AnyAsync(m=>m.ProjectPhaseId==freeChild.Id),"An unlocked row is not partially saved alongside a locked mapping");
    await service.SaveCategoryAsync(project.Id,new(plan.Id,mother.Id,plan.Code,plan.PrimaryName,plan.SecondaryName,plan.SortOrder,false,plan.RowVersion));
    var inactive=await service.GetSummaryAsync(filter,ExternalReviewInterval.Monthly);
    Check(inactive.Total==5 && inactive.Categories.Any(c=>c.Id==plan.Id),"Inactive categories remain included in historical summaries");
    user.Id=member.Id;
    await Denied(()=>service.SaveAsync(New("INACTIVE")),"New findings cannot select an inactive category");
    edited=await service.SaveAsync(Edit(edited,"Retain historical category"));
    Check(edited.ReviewPhaseCategoryId==plan.Id,"Existing findings may retain inactive categories");
    user.Id=admin.Id;
    lookups=await service.GetLookupsAsync(project.Id);plan=lookups.Categories.Single(c=>c.Id==plan.Id);
    await service.SaveCategoryAsync(project.Id,new(plan.Id,mother.Id,plan.Code,plan.PrimaryName,plan.SecondaryName,plan.SortOrder,true,plan.RowVersion));
    user.Id=member.Id;
    var removable=await service.SaveAsync(New("DELETE-ME"));await service.DeleteAsync(project.Id,removable.Id,removable.RowVersion);
    Check(!await db.ExternalReviews.AnyAsync(r=>r.ReviewNo=="DELETE-ME"),"Authorized deletion removes only its individual finding");
    Check(await db.AuditLogs.AnyAsync(a=>a.EntityName==nameof(ExternalReview)&&a.ProjectId==project.Id&&a.Action=="Delete"),"Finding deletions reuse the existing audit pipeline");
    await service.SaveAsync(New("251",date:new(2026,9,28)));await service.SaveAsync(New("252",executionDetail.Id,result.Id,new(2026,10,12)));
    user.Id=admin.Id;
    var phaseBaseline = await service.GetLookupsAsync(project.Id);
    var originalPhase = phaseBaseline.Phases.First();
    await Denied(()=>service.SavePhaseAsync(project.Id,new(null,originalPhase.Code.ToLowerInvariant(),"Duplicate",null,0,true,null,[])),"Mother phase codes are unique regardless of case");
    await Denied(()=>service.SavePhaseAsync(project.Id,new(null,"BAD_COLOR","Bad color",null,0,true,"red",[])),"Invalid custom colors are rejected by the server");
    await Denied(()=>service.SavePhaseAsync(project.Id,new(null,"BAD_ORDER","Bad order",null,-1,true,null,[])),"Negative mother phase sort orders are rejected");
    await Denied(()=>service.SavePhaseAsync(project.Id,new(null,"BAD_LABEL","Bad label",new string('x',51),0,true,null,[])),"Report label length is enforced by the server");
    await Denied(()=>service.SavePhaseAsync(project.Id,new(null,"USED_COLOR","Used color",null,0,true,ExternalReviewPhaseColors.Resolve(originalPhase),[])),"Custom colors cannot duplicate another phase's effective color");
    for(var i=0;i<11;i++) await service.SavePhaseAsync(project.Id,new(null,$"AUTO_{i}",$"Additional phase {i}",null,100+i,false,null,[]));
    var configured=(await service.GetLookupsAsync(project.Id)).Phases;
    Check(configured.Count==15 && configured.Select(ExternalReviewPhaseColors.Resolve).Distinct().Count()==15,"Automatic colors remain distinct beyond the twelve-color palette, including inactive phases");
    var fifth=configured.Single(p=>p.Code=="AUTO_0");var fifthColor=ExternalReviewPhaseColors.Resolve(fifth);
    Check(fifth.AutomaticColor!=null && fifth.Color==null,"Automatic assignments are persisted independently of custom overrides");
    await service.SavePhaseAsync(project.Id,new(fifth.Id,fifth.Code,"Renamed phase","Short label",1,true,"#123abc",fifth.RowVersion!));
    var recolored=(await service.GetLookupsAsync(project.Id)).Phases.Single(p=>p.Id==fifth.Id);
    Check(recolored.Color=="#123ABC" && recolored.AutomaticColor==fifth.AutomaticColor && recolored.ReportLabel=="Short label","Custom colors, report labels and phase edits round-trip without losing the automatic assignment");
    var colorSummary=await service.GetSummaryAsync(filter with { ReviewPhaseId=null },ExternalReviewInterval.Monthly);
    Check(new ExternalReviewChartData(colorSummary).Series.Single(s=>s.PhaseId==fifth.Id).Color=="#123ABC" &&
        ExternalReviewChartData.ColorForPhase(fifth.Id,colorSummary)=="#123ABC","Chart and breakdown dots use the same saved custom color");
    await Denied(()=>service.SavePhaseAsync(project.Id,new(fifth.Id,fifth.Code,"Stale edit",null,0,true,null,fifth.RowVersion!)),"Stale mother phase edits cannot overwrite a newer save");
    await service.SavePhaseAsync(project.Id,new(recolored.Id,recolored.Code,recolored.Name,recolored.ReportLabel,999,false,null,recolored.RowVersion!));
    var restored=(await service.GetLookupsAsync(project.Id)).Phases.Single(p=>p.Id==fifth.Id);
    Check(restored.Color==null && ExternalReviewPhaseColors.Resolve(restored)==fifthColor,"Switching back to automatic restores the stable color after reorder and deactivation");
    var mapped=(await service.GetLookupsAsync(project.Id)).Phases.Single(p=>p.Id==mother.Id);
    var findingCountBefore=await db.ExternalReviews.CountAsync();
    await service.SavePhaseAsync(project.Id,new(mapped.Id,mapped.Code,mapped.Name,mapped.ReportLabel,mapped.SortOrder,false,mapped.Color,mapped.RowVersion!));
    Check(await db.ExternalReviews.CountAsync()==findingCountBefore && (await service.GetSummaryAsync(filter,ExternalReviewInterval.Monthly)).Phases.Any(p=>p.Id==mother.Id),"Deactivating a mother phase preserves findings and historical report rows");
    mapped=(await service.GetLookupsAsync(project.Id)).Phases.Single(p=>p.Id==mother.Id);
    await service.SavePhaseAsync(project.Id,new(mapped.Id,mapped.Code,mapped.Name,mapped.ReportLabel,mapped.SortOrder,true,mapped.Color,mapped.RowVersion!));
    Check(await db.AuditLogs.AnyAsync(a=>a.EntityName==nameof(ExternalReviewPhase)&&a.Action=="Update"),"Mother phase edits reuse the existing audit pipeline");

    // Ordering updates only SortOrder, atomically, against a complete versioned snapshot.
    var orderBefore=(await service.GetLookupsAsync(project.Id)).Phases;
    var childOrderBefore=(await service.GetLookupsAsync(project.Id)).Children;
    var reviewCountBeforeOrder=await db.ExternalReviews.CountAsync();
    var reversedOrder=orderBefore.Reverse().Select(p=>new ExternalReviewPhaseOrderSave(p.Id,p.RowVersion!)).ToArray();
    user.Id=member.Id;
    await Unauthorized(()=>service.SavePhaseOrderAsync(project.Id,reversedOrder),"Delegated mapping setup cannot reorder shared standard review phases");
    user.Id=admin.Id;
    var orderedPhases=await service.SavePhaseOrderAsync(project.Id,reversedOrder);
    Check(orderedPhases.Select(p=>p.Id).SequenceEqual(orderBefore.Reverse().Select(p=>p.Id)) && orderedPhases.Select(p=>p.SortOrder).SequenceEqual(Enumerable.Range(1,orderedPhases.Count).Select(n=>n*10)),
        "Administrator order save atomically persists sequential positions for active and inactive phases");
    Check(orderedPhases.All(p=>(p with { SortOrder=0,RowVersion=null })==(orderBefore.Single(old=>old.Id==p.Id) with { SortOrder=0,RowVersion=null })),
        "Order save preserves codes, names, labels, activity, custom colors and automatic colors");
    var childrenAfterOrder=(await service.GetLookupsAsync(project.Id)).Children;
    Check(childrenAfterOrder.Select(p=>(p.Id,p.ReviewPhaseId)).SequenceEqual(childOrderBefore.Select(p=>(p.Id,p.ReviewPhaseId))) && await db.ExternalReviews.CountAsync()==reviewCountBeforeOrder,
        "Reordering preserves project mappings and existing reviews");
    var freshOrder=orderedPhases.Select(p=>new ExternalReviewPhaseOrderSave(p.Id,p.RowVersion!)).ToArray();
    await Denied(()=>service.SavePhaseOrderAsync(project.Id,freshOrder.Append(freshOrder[0]).ToArray()),"Duplicate phase IDs are rejected");
    await Denied(()=>service.SavePhaseOrderAsync(project.Id,freshOrder.Skip(1).ToArray()),"Partial order snapshots cannot omit an inactive or active phase");
    await Denied(()=>service.SavePhaseOrderAsync(project.Id,freshOrder.Select((p,i)=>i==0?p with {Id=int.MaxValue}:p).ToArray()),"Forged phase IDs are rejected");
    await Denied(()=>service.SavePhaseOrderAsync(project.Id,reversedOrder),"A stale order cannot overwrite a newer committed order");
    Check((await service.GetLookupsAsync(project.Id)).Phases.Select(p=>(p.Id,p.SortOrder)).SequenceEqual(orderedPhases.Select(p=>(p.Id,p.SortOrder))),
        "Rejected order saves leave every persisted position unchanged");
    var retainedDraft=orderedPhases[0];
    await service.SavePhaseAsync(project.Id,new(retainedDraft.Id,retainedDraft.Code,retainedDraft.Name,"Order edit",retainedDraft.SortOrder,retainedDraft.IsActive,retainedDraft.Color,retainedDraft.RowVersion!));
    Check((await service.GetLookupsAsync(project.Id)).Phases.Select(p=>p.Id).SequenceEqual(orderedPhases.Select(p=>p.Id)),
        "Returned versions support a subsequent phase save without reverting the new order");
    await Denied(()=>service.SavePhaseOrderAsync(project.Id,freshOrder),"An intervening phase detail edit invalidates an order snapshot without overwriting the edit");
    var detailAfterOrder=(await service.GetLookupsAsync(project.Id)).Phases.Single(p=>p.Id==retainedDraft.Id);
    Check(detailAfterOrder.ReportLabel=="Order edit","Rejected stale reorder preserves the newer phase detail edit");
    await service.SavePhaseAsync(project.Id,new(detailAfterOrder.Id,detailAfterOrder.Code,detailAfterOrder.Name,retainedDraft.ReportLabel,detailAfterOrder.SortOrder,detailAfterOrder.IsActive,detailAfterOrder.Color,detailAfterOrder.RowVersion!));
    var currentOrder=(await service.GetLookupsAsync(project.Id)).Phases;
    var restoreOrder=orderBefore.Select(p=>{var current=currentOrder.Single(v=>v.Id==p.Id);return new ExternalReviewPhaseOrderSave(current.Id,current.RowVersion!);}).ToArray();
    await service.SavePhaseOrderAsync(project.Id,restoreOrder);
    var catsBefore=(await service.GetLookupsAsync(project.Id)).Categories;
    var categoryScope=catsBefore.GroupBy(c=>c.ReviewPhaseId).First(g=>g.Count()>1).Key;
    var scopeBefore=catsBefore.Where(c=>c.ReviewPhaseId==categoryScope).ToArray();
    var catRequests=scopeBefore.Reverse().Select(c=>new ExternalReviewCategoryOrderSave(c.Id,c.RowVersion)).ToArray();
    user.Id=member.Id;
    await Unauthorized(()=>service.SaveCategoryOrderAsync(project.Id,categoryScope,catRequests),"A member cannot reorder shared review categories");
    user.Id=admin.Id;
    var catsSaved=await service.SaveCategoryOrderAsync(project.Id,categoryScope,catRequests);
    Check(catsSaved.Select(c=>c.Id).SequenceEqual(scopeBefore.Reverse().Select(c=>c.Id)),"Category order save persists the requested order within one standard review phase");
    Check(catsSaved.All(c=>(c with {SortOrder=0,RowVersion=[]}).Code==scopeBefore.Single(v=>v.Id==c.Id).Code && c.PrimaryName==scopeBefore.Single(v=>v.Id==c.Id).PrimaryName && c.SecondaryName==scopeBefore.Single(v=>v.Id==c.Id).SecondaryName && c.IsActive==scopeBefore.Single(v=>v.Id==c.Id).IsActive),"Category reorder retains codes, bilingual names and activity");
    var allCatsAfter=(await service.GetLookupsAsync(project.Id)).Categories;
    Check(allCatsAfter.Where(c=>c.ReviewPhaseId!=categoryScope).All(c=>c.SortOrder==catsBefore.Single(v=>v.Id==c.Id).SortOrder && c.RowVersion.SequenceEqual(catsBefore.Single(v=>v.Id==c.Id).RowVersion)),"Category reorder does not modify another standard review phase's categories");
    var freshCats=catsSaved.Select(c=>new ExternalReviewCategoryOrderSave(c.Id,c.RowVersion)).ToArray();
    await Denied(()=>service.SaveCategoryOrderAsync(project.Id,categoryScope,catRequests),"Stale category order snapshots are rejected");
    await Denied(()=>service.SaveCategoryOrderAsync(project.Id,categoryScope,freshCats.Skip(1).ToArray()),"Category order cannot omit a category");
    await Denied(()=>service.SaveCategoryOrderAsync(project.Id,categoryScope,freshCats.Append(freshCats[0]).ToArray()),"Duplicate category IDs are rejected");
    var foreignCat=catsBefore.First(c=>c.ReviewPhaseId!=categoryScope);
    await Denied(()=>service.SaveCategoryOrderAsync(project.Id,categoryScope,freshCats.Select((c,i)=>i==0?new ExternalReviewCategoryOrderSave(foreignCat.Id,foreignCat.RowVersion):c).ToArray()),"A category cannot be reordered into another standard review phase");
    Check((await service.GetLookupsAsync(project.Id)).Categories.Where(c=>c.ReviewPhaseId==categoryScope).Select(c=>c.Id).SequenceEqual(catsSaved.Select(c=>c.Id)),"Rejected category order saves leave the whole saved order intact");
    await service.SaveCategoryOrderAsync(project.Id,categoryScope,scopeBefore.Select(c=>{var v=catsSaved.Single(s=>s.Id==c.Id);return new ExternalReviewCategoryOrderSave(v.Id,v.RowVersion);}).ToArray());

    // All-project reads enforce current team/role grants before paging, aggregation and drill-down.
    var inactiveProject=new Project {Name="Archived review project",TeamId=team.Id,IsActive=false};
    var emptyTeam=new Team {Name="Empty review team",Department=department};
    var emptyViewer=new Staff {Name="Empty team viewer",StaffId="EXT005"};
    db.AddRange(inactiveProject,emptyTeam,emptyViewer);await db.SaveChangesAsync();
    var emptyProjectForTeam=new Project {Name="Empty team project",TeamId=emptyTeam.Id,IsActive=true};
    var emptyMembership=new TeamMember {StaffId=emptyViewer.Id,TeamId=emptyTeam.Id,RoleId=role.Id,IsCurrent=true};
    db.AddRange(emptyProjectForTeam,emptyMembership);await db.SaveChangesAsync();
    await SetLegacyGrants(admin.Id,role.Id,[emptyTeam.Id],new Dictionary<int,bool?>{{viewDefinitionId,true}});
    var scopeChildren=new Dictionary<int,int>();
    async Task SeedScopedFinding(Project owner,string number)
    {
        var phase=owner.Id==unrelated.Id ? foreignChild : new ProjectPhase {ProjectId=owner.Id,PhaseMasterId=caseMaster.Id};
        if(phase.Id==0){db.Add(phase);await db.SaveChangesAsync();}
        var taskDetail=new TaskDetail {TaskId=task.Id,ProjectPhaseId=phase.Id,StaffId=member.Id};
        db.AddRange(taskDetail,new ExternalReviewPhaseMapping {ProjectPhaseId=phase.Id,ReviewPhaseId=mother.Id,CreatedById=admin.Id});
        await db.SaveChangesAsync();
        db.Add(new ExternalReview {ProjectId=owner.Id,ProjectPhaseId=phase.Id,TaskDetailId=taskDetail.Id,ReviewPhaseId=mother.Id,
            ReviewPhaseCategoryId=plan.Id,MemberId=member.Id,ReviewNo=number,ReviewDate=new(2026,10,15),CreatedById=admin.Id});
        await db.SaveChangesAsync();scopeChildren[owner.Id]=phase.Id;
    }
    await SeedScopedFinding(unrelated,"SCOPE-TEAM");
    await SeedScopedFinding(inactiveProject,"SCOPE-HISTORY");
    await SeedScopedFinding(foreignProject,"SCOPE-OTHER");
    // Explicit legacy role/project scope can retain read-only history during migration.
    // It must not be inferred just from a shared team or create ordinary write assignments.
    var projectAccessDefinition=await db.Permissions.SingleOrDefaultAsync(p=>p.Key=="projects.access") ?? new Permission{Key="projects.access",Name="Internal project scope",Module="Projects"};
    if(projectAccessDefinition.Id==0){db.Add(projectAccessDefinition);await db.SaveChangesAsync();}
    foreach(var owner in new[]{unrelated,inactiveProject})db.Add(new RoleTeamPermission{RoleId=role.Id,TeamId=team.Id,ProjectId=owner.Id,PermissionId=projectAccessDefinition.Id});
    db.Add(new MemberAssignedProject{StaffId=emptyViewer.Id,ProjectId=emptyProjectForTeam.Id,AssignedById=admin.Id,StartDate=new(2026,1,1)});
    await db.SaveChangesAsync();
    var allFilter=filter with {ProjectId=0,Start=new(2026,7,1),End=new(2026,10,31),ReviewPhaseId=null,ProjectPhaseId=null,Search="",Drill=null};
    user.Id=member.Id;
    var teamProjectIds=(await service.GetAccessAsync()).Projects.Select(p=>p.Id).ToHashSet();
    Check(teamProjectIds.SetEquals([project.Id,unrelated.Id,inactiveProject.Id]),"All related team projects include inactive projects and exclude foreign teams");
    var teamExpected=await db.ExternalReviews.CountAsync(r=>r.Project.TeamId==team.Id && r.ReviewDate>=allFilter.Start && r.ReviewDate<=allFilter.End);
    var teamExport=await service.GetExportAsync(allFilter);
    Check(teamExport.Rows.Count==teamExpected && teamExport.Rows.All(r=>teamProjectIds.Contains(r.ProjectId)) &&
        teamExport.Rows.Any(r=>r.ProjectId==inactiveProject.Id),"Ordinary All-project export includes inactive team history and excludes foreign teams");
    Check(teamExport.Rows.Any(r=>r.ProjectId==unrelated.Id),"Export uses View access without requiring task ownership or project write assignment");
    await Unauthorized(async()=>{await service.GetExportAsync(allFilter with {ProjectId=foreignProject.Id});},"Forged single-project export cannot read a foreign team");
    await Denied(async()=>{await service.GetExportAsync(allFilter with {ProjectPhaseId=scopeChildren[foreignProject.Id]});},"Forged project-phase filter cannot escape authorized export scope");
    foreach(var groupView in new[]{true,false})
    {
        var scopedPage=await service.GetPageAsync(new(allFilter,groupView,0,100));
        var scopedRows=groupView?scopedPage.Groups.SelectMany(g=>g.Findings).ToArray():scopedPage.Rows.ToArray();
        Check(scopedRows.Length==teamExpected && scopedRows.All(r=>teamProjectIds.Contains(r.ProjectId)),$"All-project findings remain team-scoped (grouped={groupView})");
        Check(scopedPage.ProjectPermissions[project.Id].Edit && !scopedPage.ProjectPermissions[unrelated.Id].Edit &&
            !scopedPage.ProjectPermissions[inactiveProject.Id].Delete,$"Mixed-project actions retain per-project assignment checks (grouped={groupView})");
        var paged=await service.GetPageAsync(new(allFilter,groupView,1,1));
        Check(paged.Count==scopedPage.Count && (groupView?paged.Groups.Count:paged.Rows.Count)==1,
            $"Team scope applies before server paging (grouped={groupView})");
    }
    foreach(var reportInterval in new[]{ExternalReviewInterval.Monthly,ExternalReviewInterval.Weekly})
        Check((await service.GetSummaryAsync(allFilter,reportInterval)).Total==teamExpected,$"All-project {reportInterval} totals exclude other teams and include inactive history");
    var scopedLookups=await service.GetLookupsAsync(0);
    Check(scopedLookups.Children.Any(c=>c.Id==scopeChildren[inactiveProject.Id]) && !scopedLookups.Children.Any(c=>c.Id==scopeChildren[foreignProject.Id]),
        "All-project child options include inactive history without disclosing foreign projects");
    Check((await service.GetPageAsync(new(allFilter with {Search="SCOPE-OTHER"}))).Count==0,"Searching All projects cannot retrieve a foreign team's finding");
    Check((await service.GetPageAsync(new(allFilter with {ProjectPhaseId=scopeChildren[foreignProject.Id]}))).Count==0,"Forged child-phase filters cannot escape the team scope");
    var scopedDrill=await service.GetPageAsync(new(allFilter with {Drill=new(new(2026,10,1),new(2026,10,31),mother.Id,plan.Id)},false,0,100));
    Check(scopedDrill.Rows.Any(r=>r.ReviewNo=="SCOPE-HISTORY") && scopedDrill.Rows.All(r=>teamProjectIds.Contains(r.ProjectId)),"Category/period drill-down retains the complete team scope");
    var aggregateGrants=await service.GetPermissionsAsync(0);
    Check(aggregateGrants.View && aggregateGrants.Edit && !aggregateGrants.Add && !aggregateGrants.Setup && !aggregateGrants.ManageCategories,
        "All-project access does not grant project creation or administrator configuration actions");
    await Unauthorized(()=>service.SaveAsync(New("SCOPE-WRITE") with {ProjectId=unrelated.Id}),"Team-wide viewing cannot bypass assignment checks when saving");
    await Unauthorized(()=>service.DeleteAsync(unrelated.Id,0,[]),"Team-wide viewing cannot bypass assignment checks when deleting");
    var secondMembership=new TeamMember {StaffId=member.Id,TeamId=otherTeam.Id,RoleId=unheldRole.Id,IsCurrent=true};
    db.Add(secondMembership);await db.SaveChangesAsync();
    await SetLegacyGrants(admin.Id,role.Id,[otherTeam.Id],new Dictionary<int,bool?>{{viewDefinitionId,true}});
    Check(!(await service.GetAccessAsync()).Projects.Any(p=>p.Id==foreignProject.Id),"All projects cannot combine a team membership with another role's View grant");
    await SetLegacyGrants(admin.Id,unheldRole.Id,[otherTeam.Id],new Dictionary<int,bool?>{{viewDefinitionId,true}});
    db.Add(new RoleTeamPermission{RoleId=unheldRole.Id,TeamId=otherTeam.Id,ProjectId=foreignProject.Id,PermissionId=projectAccessDefinition.Id});await db.SaveChangesAsync();
    Check((await service.GetAccessAsync()).Projects.Any(p=>p.Id==foreignProject.Id) &&
        (await service.GetSummaryAsync(allFilter,ExternalReviewInterval.Monthly)).Total==teamExpected+1,
        "Multiple current role/team memberships include exactly their permitted teams");
    Check(!(await service.GetPermissionsAsync(foreignProject.Id)).Edit,"An additional team's View grant does not create project write access");
    secondMembership.IsCurrent=false;await db.SaveChangesAsync();
    await SetLegacyGrants(admin.Id,role.Id,[team.Id],new Dictionary<int,bool?>{{viewDefinitionId,false}});
    Check(!(await service.GetPermissionsAsync(0)).View && (await service.GetAccessAsync()).Projects.Count==0,"Revoking View immediately removes All projects and its project list");
    await Unauthorized(async()=>{await service.GetSummaryAsync(allFilter,ExternalReviewInterval.Monthly);},"A previously selected All projects report cannot survive View revocation");
    await Unauthorized(async()=>{await service.GetExportAsync(allFilter);},"A stale export request is rejected after View permission revocation");
    await SetLegacyGrants(admin.Id,role.Id,[team.Id],new Dictionary<int,bool?>{{viewDefinitionId,true}});
    currentMembership.IsCurrent=false;await db.SaveChangesAsync();
    await Unauthorized(async()=>{await service.GetPageAsync(new(allFilter));},"Revoking current team membership removes all-project report access");
    currentMembership.IsCurrent=true;await db.SaveChangesAsync();
    user.Id=emptyViewer.Id;
    foreach(var groupView in new[]{true,false})
    {
        var emptyScope=await service.GetPageAsync(new(allFilter,groupView));
        Check(emptyScope.Count==0 && !emptyScope.HasProjectReviews,$"All-project empty states do not reveal findings in other teams (grouped={groupView})");
    }
    user.Id=admin.Id;
    Check((await service.GetAccessAsync()).Projects.Count==5,"Administrator project access includes every team and inactive project");
    Check((await service.GetSummaryAsync(allFilter,ExternalReviewInterval.Monthly)).Total==teamExpected+1,"Administrator All projects includes all teams and inactive history");

    // Project Manager authority follows Administrator grants and remains team-bound.
    var managerRole=new Role {Name="Project Manager"};
    var manager=new Staff {StaffId="PM-REVIEW",Name="Team project manager",Password=StaffPasswordHasher.Hash("test")};
    db.AddRange(managerRole,manager);await db.SaveChangesAsync();
    var managerMembership=new TeamMember {StaffId=manager.Id,TeamId=team.Id,RoleId=managerRole.Id,IsCurrent=true};
    db.Add(managerMembership);
    // The finding's responsible member still needs a valid assignment; the acting PM does not.
    db.Add(new MemberAssignedProject {ProjectId=unrelated.Id,StaffId=member.Id,AssignedById=admin.Id,StartDate=new(2026,1,1)});
    var managerPhaseMaster=new PhaseMaster {Name="PM draft phase"};db.Add(managerPhaseMaster);await db.SaveChangesAsync();
    var managerChild=new ProjectPhase {ProjectId=unrelated.Id,PhaseMasterId=managerPhaseMaster.Id};db.Add(managerChild);await db.SaveChangesAsync();
    user.Id=manager.Id;
    Check(!await db.RoleTeamPermissions.AnyAsync(p=>p.RoleId==managerRole.Id) && !await db.MemberAssignedProjects.AnyAsync(p=>p.StaffId==manager.Id),
        "Project Manager checks start without explicit grants or personal project assignments");
    Check(!(await service.GetPermissionsAsync(0)).View,"Project Manager has no intrinsic review privileges before Administrator grants");
    await SetLegacyGrants(admin.Id,managerRole.Id,[team.Id],new Dictionary<int,bool?>{
        [viewDefinitionId]=true,[setupDefinition.Id]=true,
        [await db.Permissions.Where(p=>p.Key==ExternalReviewRules.Add).Select(p=>p.Id).SingleAsync()]=true,
        [await db.Permissions.Where(p=>p.Key==ExternalReviewRules.Edit).Select(p=>p.Id).SingleAsync()]=true,
        [await db.Permissions.Where(p=>p.Key==ExternalReviewRules.Delete).Select(p=>p.Id).SingleAsync()]=true});
    foreach(var action in new[]{ExternalReviewRules.View,ExternalReviewRules.Add,ExternalReviewRules.Edit,ExternalReviewRules.Delete,ExternalReviewRules.Setup})
        Check(await permissionService.HasPermissionAsync(manager.Id,action,team.Id) && !await permissionService.HasPermissionAsync(manager.Id,action,otherTeam.Id),
            $"Project Manager {action} follows Administrator grants only in their current team");
    Check(await permissionService.HasPermissionAsync(manager.Id,ExternalReviewRules.View) &&
        !await permissionService.IsAdministratorAsync(manager.Id) && !await permissionService.HasPermissionAsync(manager.Id,"permissions.manage") &&
        !await permissionService.HasPermissionAsync(manager.Id,"staff.view"),"Project Manager review access does not grant global administration or unrelated modules");
    Check((await service.GetAccessAsync()).Projects.Select(p=>p.Id).ToHashSet().SetEquals([project.Id,unrelated.Id,inactiveProject.Id]),
        "Project Managers see every project in their team, including inactive history");
    foreach(var owner in new[]{project,unrelated,inactiveProject})
    {
        var managerGrants=await service.GetPermissionsAsync(owner.Id);
        Check(managerGrants.View && managerGrants.Add == owner.IsActive && managerGrants.Edit == owner.IsActive && managerGrants.Delete == owner.IsActive && managerGrants.Setup == owner.IsActive && !managerGrants.ManageCategories,
            $"Project Manager actions are available without assignment for {owner.Name}");
    }
    var managerAll=await service.GetPermissionsAsync(0);
    Check(managerAll.View && managerAll.Edit && managerAll.Delete && !managerAll.Add && !managerAll.Setup && !managerAll.ManageCategories,
        "Project Manager All projects retains row actions while add/setup require a specific project");
    var managerPage=await service.GetPageAsync(new(allFilter,false,0,100));
    Check((await service.GetExportAsync(allFilter)).Rows.All(r=>teamProjectIds.Contains(r.ProjectId)),"Project Manager export remains within the current team");
    await Unauthorized(async()=>{await service.GetExportAsync(allFilter with {ProjectId=foreignProject.Id});},"Project Manager export cannot read another team's project");
    Check(managerPage.ProjectPermissions.All(p=>p.Value.Edit == (p.Key != inactiveProject.Id) && p.Value.Delete == (p.Key != inactiveProject.Id) && !p.Value.ManageCategories) && managerPage.Rows.All(r=>teamProjectIds.Contains(r.ProjectId)),
        "Project Manager mixed-project row actions cover only their team's findings");
    var managerTask=(await service.GetLookupsAsync(unrelated.Id)).Tasks.Single(t=>t.StaffId==member.Id);
    ExternalReviewSave ManagerSave(string number)=>new(unrelated.Id,null,managerTask.Id,plan.Id,member.Id,number,new(2026,10,15),"PM service check",null,[]);
    var managerFinding=await service.SaveAsync(ManagerSave("PM-ADD"));
    Check(managerFinding.ProjectId==unrelated.Id,"Project Managers can add findings to unassigned team projects");
    managerFinding=await service.SaveAsync(ManagerSave("PM-ADD") with {Id=managerFinding.Id,Remark="PM edited",RowVersion=managerFinding.RowVersion});
    Check(managerFinding.Remark=="PM edited","Project Managers can edit findings in unassigned team projects");
    await service.DeleteAsync(unrelated.Id,managerFinding.Id,managerFinding.RowVersion);
    Check(!await db.ExternalReviews.AnyAsync(r=>r.Id==managerFinding.Id),"Project Managers can delete findings in unassigned team projects");
    await service.SaveMappingAsync(unrelated.Id,managerChild.Id,mother.Id,[]);
    var managerMapping=(await service.GetLookupsAsync(unrelated.Id)).Children.Single(c=>c.Id==managerChild.Id);
    Check(managerMapping.ReviewPhaseId==mother.Id,"Project Managers can configure child mappings in unassigned team projects");
    await service.SaveMappingsAsync(unrelated.Id,[new(managerChild.Id,null,managerMapping.RowVersion)]);
    Check((await service.GetLookupsAsync(unrelated.Id)).Children.Single(c=>c.Id==managerChild.Id).ReviewPhaseId==null,
        "Project Manager mapping batches preserve move and unlink functionality");
    await Denied(()=>service.SaveMappingAsync(unrelated.Id,scopeChildren[unrelated.Id],dev.Id,
        (scopedLookups.Children.Single(c=>c.Id==scopeChildren[unrelated.Id])).RowVersion),"Project Manager access does not bypass finding-backed mapping locks");
    var managerHistory=managerPage.Rows.Single(r=>r.ReviewNo=="SCOPE-HISTORY");
    await Denied(()=>service.SaveAsync(new(managerHistory.ProjectId,managerHistory.Id,managerHistory.TaskDetailId,managerHistory.ReviewPhaseCategoryId,
        managerHistory.MemberId,managerHistory.ReviewNo,managerHistory.ReviewDate,managerHistory.ReviewPoint,"PM history check",managerHistory.RowVersion)),"Project Manager cannot mutate inactive history");
    await Unauthorized(()=>service.SaveCategoryAsync(unrelated.Id,SetupCategory()),"Project Managers cannot maintain shared Review categories");
    await Unauthorized(()=>service.SavePhaseAsync(unrelated.Id,new(null,"PM-MASTER","Blocked shared phase",null,0,true,null,[])),"Project Managers cannot maintain shared Mother phases");
    await Unauthorized(()=>service.SavePhaseOrderAsync(unrelated.Id,[]),"Project Manager mapping permission does not authorize shared phase ordering");
    await Unauthorized(async()=>{await service.GetLookupsAsync(foreignProject.Id);},"Project Manager authority cannot read another team's project");
    await Unauthorized(()=>service.SaveAsync(ManagerSave("PM-OTHER") with {ProjectId=foreignProject.Id}),"Project Manager authority cannot add findings in another team");
    await Unauthorized(()=>service.DeleteAsync(foreignProject.Id,0,[]),"Project Manager authority cannot delete findings in another team");
    await Unauthorized(()=>service.SaveMappingsAsync(foreignProject.Id,[]),"Project Manager authority cannot configure mappings in another team");
    var ordinaryOtherMembership=new TeamMember {StaffId=manager.Id,TeamId=otherTeam.Id,RoleId=role.Id,IsCurrent=true};
    db.Add(ordinaryOtherMembership);await db.SaveChangesAsync();
    var ordinaryOtherGrants=await service.GetPermissionsAsync(foreignProject.Id);
    Check(!ordinaryOtherGrants.View && !ordinaryOtherGrants.Add && !ordinaryOtherGrants.Edit && !ordinaryOtherGrants.Delete && !ordinaryOtherGrants.Setup,
        "A Project Manager role in one team cannot elevate an ordinary membership in another team");
    ordinaryOtherMembership.IsCurrent=false;managerMembership.IsCurrent=false;await db.SaveChangesAsync();
    user.RoleClaim="Project Manager";
    Check(!(await service.GetPermissionsAsync(unrelated.Id)).View && (await service.GetAccessAsync()).Projects.Count==0,
        "Revoking Project Manager membership removes team authority despite a stale role claim");
    await Unauthorized(()=>service.SaveAsync(ManagerSave("PM-REVOKED")),"A previously opened Project Manager finding form cannot save after membership revocation");
    await Unauthorized(()=>service.SaveMappingsAsync(unrelated.Id,[]),"A previously opened Project Manager mapping form cannot save after membership revocation");
    managerMembership.IsCurrent=true;managerMembership.RoleId=role.Id;await db.SaveChangesAsync();
    var demotedManagerGrants=await service.GetPermissionsAsync(unrelated.Id);
    Check(demotedManagerGrants.View && !demotedManagerGrants.Add && !demotedManagerGrants.Edit && !demotedManagerGrants.Delete && !demotedManagerGrants.Setup,
        "Demotion restores ordinary assignment requirements despite a stale Project Manager claim");
    await Unauthorized(()=>service.SaveAsync(ManagerSave("PM-DEMOTED")),"A demoted Project Manager cannot save without a project assignment");
    managerMembership.RoleId=managerRole.Id;await db.SaveChangesAsync();user.RoleClaim=null;user.Id=admin.Id;

    // Ordinary-role ownership applies to specific TaskDetails, independently of program names,
    // historical responsible members, the review creator, and the selected register view.
    var ownershipProject=new Project {Name="Task ownership verification",TeamId=team.Id,IsActive=true};
    var ownershipMasters=new[]{new PhaseMaster {Name="Ownership phase A"},new PhaseMaster {Name="Ownership phase B"},new PhaseMaster {Name="Ownership empty phase"}};
    var extraOwnProgram=new Tasks {Name="Ownership second task"};
    var unassignedProgram=new Tasks {Name="Ownership unassigned task"};
    db.Add(ownershipProject);db.AddRange(ownershipMasters);db.AddRange(extraOwnProgram,unassignedProgram);await db.SaveChangesAsync();
    var ownershipPhases=ownershipMasters.Select(m=>new ProjectPhase {ProjectId=ownershipProject.Id,PhaseMasterId=m.Id}).ToArray();
    db.AddRange(ownershipPhases);await db.SaveChangesAsync();
    foreach(var phase in ownershipPhases) db.Add(new ExternalReviewPhaseMapping {ProjectPhaseId=phase.Id,ReviewPhaseId=mother.Id,CreatedById=admin.Id});
    db.AddRange(new MemberAssignedProject {ProjectId=ownershipProject.Id,StaffId=member.Id,AssignedById=admin.Id,StartDate=new(2026,1,1)},
        new MemberAssignedProject {ProjectId=ownershipProject.Id,StaffId=former.Id,AssignedById=admin.Id,StartDate=new(2026,1,1)});
    var ownA=new TaskDetail {ProjectPhaseId=ownershipPhases[0].Id,TaskId=task.Id,StaffId=member.Id};
    var ownB=new TaskDetail {ProjectPhaseId=ownershipPhases[1].Id,TaskId=task.Id,StaffId=member.Id};
    var ownSecond=new TaskDetail {ProjectPhaseId=ownershipPhases[0].Id,TaskId=extraOwnProgram.Id,StaffId=member.Id};
    var otherA=new TaskDetail {ProjectPhaseId=ownershipPhases[0].Id,TaskId=task2.Id,StaffId=former.Id};
    var otherEmpty=new TaskDetail {ProjectPhaseId=ownershipPhases[2].Id,TaskId=task.Id,StaffId=former.Id};
    var nobody=new TaskDetail {ProjectPhaseId=ownershipPhases[0].Id,TaskId=unassignedProgram.Id,StaffId=member.Id};
    db.AddRange(ownA,ownB,ownSecond,otherA,otherEmpty,nobody);await db.SaveChangesAsync();
    ExternalReviewSave OwnershipRequest(string number,TaskDetail assignedTask)=>new(ownershipProject.Id,null,assignedTask.Id,plan.Id,
        assignedTask.StaffId??member.Id,number,new(2026,10,15),"Ownership verification",null,[]);
    var ownFinding=await service.SaveAsync(OwnershipRequest("OWN-A",ownA));
    var ownBFinding=await service.SaveAsync(OwnershipRequest("OWN-B",ownB));
    var othersFinding=await service.SaveAsync(OwnershipRequest("OTHER-A",otherA));
    await service.SaveAsync(OwnershipRequest("OTHER-EMPTY",otherEmpty));
    var unassignedFinding=await service.SaveAsync(OwnershipRequest("UNASSIGNED",nobody));
    nobody.StaffId=null;await db.SaveChangesAsync();
    var ownershipFilter=allFilter with {ProjectId=ownershipProject.Id};
    var ownTaskIds=new[]{ownA.Id,ownB.Id,ownSecond.Id}.ToHashSet();
    user.Id=member.Id;
    var ownChoices=await service.GetEditorLookupsAsync(ownershipProject.Id);
    Check(ownChoices.TasksRestrictedToAssignee && ownChoices.Tasks.Select(t=>t.Id).ToHashSet().SetEquals(ownTaskIds),
        "Ordinary Add task choices include only current task assignments");
    var ownEditChoices=await service.GetEditorLookupsAsync(ownershipProject.Id,ownFinding.Id);
    Check(ownEditChoices.Tasks.Select(t=>t.Id).ToHashSet().SetEquals(ownTaskIds),"Ordinary Edit task choices retain the same ownership restriction");
    Check(ownChoices.Tasks.Count(t=>t.Name==task.Name)==2 && ownChoices.Tasks.Where(t=>t.Name==task.Name).Select(t=>t.ProjectPhaseId).Distinct().Count()==2,
        "Identical program names retain separate owned task/phase identities");
    Check(ownChoices.Children.Any(c=>c.Id==ownershipPhases[2].Id) && !ownChoices.Tasks.Any(t=>t.ProjectPhaseId==ownershipPhases[2].Id),
        "A mapped phase with no owned tasks remains available for the editor empty state");
    Check((await service.GetLookupsAsync(ownershipProject.Id)).Tasks.Count==6,"Report and setup lookups are not reduced by editor task filtering");
    await Unauthorized(async()=>{await service.GetEditorLookupsAsync(ownershipProject.Id,othersFinding.Id);},"An ordinary user cannot open another assignee's finding editor");
    await Unauthorized(async()=>{await service.GetEditorLookupsAsync(ownershipProject.Id,unassignedFinding.Id);},"An ordinary user cannot open a finding whose task is unassigned");
    foreach(var groupedView in new[]{true,false})
    foreach(var ownerScope in new[]{ownershipProject.Id,0})
    {
        var visible=await service.GetPageAsync(new(ownershipFilter with {ProjectId=ownerScope,Search="Ownership verification"},groupedView,0,100));
        var visibleRows=(groupedView?visible.Groups.SelectMany(g=>g.Findings):visible.Rows).ToArray();
        Check(visibleRows.Length==5 && visibleRows.All(r=>r.Actions.Edit==ownTaskIds.Contains(r.TaskDetailId) && r.Actions.Delete==ownTaskIds.Contains(r.TaskDetailId)),
            $"Finding actions follow current ownership without hiding team findings (grouped={groupedView}, all={ownerScope==0})");
    }
    Check((await service.GetSummaryAsync(ownershipFilter,ExternalReviewInterval.Monthly)).Total==5,
        "Task ownership restrictions leave team report totals unchanged");
    Check(!(await service.GetFindingActionsAsync(ownershipProject.Id,othersFinding.Id)).Delete,
        "Delete confirmation preflight denies another assignee's finding");
    var beforeRejectedOwnership=await db.ExternalReviews.CountAsync();
    var beforeRejectedAudit=await db.AuditLogs.CountAsync();
    await FieldDenied(()=>service.SaveAsync(OwnershipRequest("BLOCKED-ADD",otherA)),ExternalReviewField.TaskDetailId,"Forged Add task choices are rejected on the server");
    await Unauthorized(()=>service.SaveAsync(Edit(othersFinding,"Steal finding") with {TaskDetailId=ownA.Id,MemberId=member.Id}),
        "Changing a foreign finding to an owned task cannot bypass original-task authorization");
    await FieldDenied(()=>service.SaveAsync(Edit(ownFinding,"Move to other") with {TaskDetailId=otherA.Id,MemberId=former.Id}),ExternalReviewField.TaskDetailId,
        "Changing an owned finding to somebody else's task is rejected");
    await Unauthorized(()=>service.DeleteAsync(ownershipProject.Id,othersFinding.Id,othersFinding.RowVersion),"Ordinary Delete rejects somebody else's task");
    await Unauthorized(()=>service.DeleteAsync(ownershipProject.Id,unassignedFinding.Id,unassignedFinding.RowVersion),"Ordinary Delete rejects unassigned tasks despite historical member ownership");
    Check(await db.ExternalReviews.CountAsync()==beforeRejectedOwnership && await db.AuditLogs.CountAsync()==beforeRejectedAudit,
        "Rejected task ownership requests leave findings, references and audits unchanged");
    var addedOwned=await service.SaveAsync(OwnershipRequest("OWN-ADD",ownA));
    addedOwned=await service.SaveAsync(Edit(addedOwned,"Own edit"));
    Check(addedOwned.Remark=="Own edit","Ordinary users can add and edit their own assigned tasks with existing grants");
    addedOwned=await service.SaveAsync(Edit(addedOwned,"Own task move") with {TaskDetailId=ownB.Id});
    Check(addedOwned.TaskDetailId==ownB.Id,"An ordinary user can change between two tasks they currently own");
    await service.DeleteAsync(ownershipProject.Id,addedOwned.Id,addedOwned.RowVersion);
    Check(!await db.ExternalReviews.AnyAsync(r=>r.Id==addedOwned.Id),"Ordinary users can delete their own findings with Delete permission");
    ownA.StaffId=former.Id;await db.SaveChangesAsync();
    var reassignedActions=await service.GetFindingActionsAsync(ownershipProject.Id,ownFinding.Id);
    Check(!reassignedActions.Edit && !reassignedActions.Delete,"Reassignment removes old-assignee actions even when the finding's historical member still matches");
    await Unauthorized(()=>service.SaveAsync(Edit(ownFinding,"Stale original")),"A stale editor cannot save after the original task is reassigned");
    await Unauthorized(()=>service.DeleteAsync(ownershipProject.Id,ownFinding.Id,ownFinding.RowVersion),"A stale delete request cannot remove a reassigned task's finding");
    await FieldDenied(()=>service.SaveAsync(OwnershipRequest("STALE-ADD",ownA)),ExternalReviewField.TaskDetailId,"Repeated-entry saves recheck task ownership after reassignment");
    user.Id=former.Id;
    Check((await service.GetFindingActionsAsync(ownershipProject.Id,ownFinding.Id)).Edit,"The new assignee receives actions despite a different creator and historical responsible member");
    await service.GetEditorLookupsAsync(ownershipProject.Id,ownFinding.Id);
    ownA.StaffId=member.Id;await db.SaveChangesAsync();user.Id=member.Id;
    ownSecond.StaffId=former.Id;await db.SaveChangesAsync();
    await FieldDenied(()=>service.SaveAsync(Edit(ownBFinding,"Stale destination") with {TaskDetailId=ownSecond.Id,MemberId=former.Id}),ExternalReviewField.TaskDetailId,
        "Saving rechecks destination ownership after the task changes while a form is open");
    ownSecond.StaffId=member.Id;await db.SaveChangesAsync();
    foreach(var restrictedAction in new[]{ExternalReviewRules.Add,ExternalReviewRules.Edit,ExternalReviewRules.Delete})
    {
        var permissionId=await db.Permissions.Where(p=>p.Key==restrictedAction).Select(p=>p.Id).SingleAsync();
        await SetLegacyGrants(admin.Id,role.Id,[team.Id],new Dictionary<int,bool?>{{permissionId,false}});
        Func<Task> blocked=restrictedAction switch
        {
            ExternalReviewRules.Add=>()=>service.SaveAsync(OwnershipRequest("OWN-NO-GRANT",ownA)),
            ExternalReviewRules.Edit=>()=>service.SaveAsync(Edit(ownFinding,"No grant")),
            _=>()=>service.DeleteAsync(ownershipProject.Id,ownFinding.Id,ownFinding.RowVersion)
        };
        await Unauthorized(blocked,$"Task ownership never grants missing {restrictedAction} permission");
        var actions=await service.GetFindingActionsAsync(ownershipProject.Id,ownFinding.Id);
        if(restrictedAction!=ExternalReviewRules.Add)
            Check(restrictedAction==ExternalReviewRules.Edit?!actions.Edit:!actions.Delete,
                $"Finding action flags respect revoked {restrictedAction} permission");
        await SetLegacyGrants(admin.Id,role.Id,[team.Id],new Dictionary<int,bool?>{{permissionId,true}});
    }
    var ownershipAssignment=await db.MemberAssignedProjects.SingleAsync(m=>m.ProjectId==ownershipProject.Id && m.StaffId==member.Id);
    ownershipAssignment.EndDate=today.AddDays(-1);await db.SaveChangesAsync();
    await Unauthorized(()=>service.SaveAsync(OwnershipRequest("OWN-NO-PROJECT",ownA)),"Task ownership cannot bypass an expired project assignment");
    await Unauthorized(async()=>{await service.GetEditorLookupsAsync(ownershipProject.Id,ownFinding.Id);},"Editor opening rechecks the current project assignment");
    ownershipAssignment.EndDate=null;await db.SaveChangesAsync();
    var ownershipRace=new TaskReassignmentProbe(plain,ownSecond.Id,former.Id);
    var raceOptions=new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlServer(connection)
        .AddInterceptors(new AuditSaveChangesInterceptor(user),ownershipRace).Options;
    var raceService=new ExternalReviewService(new CheckFactory(raceOptions),user,permissionService,new CheckClock());
    var raceFinding=await raceService.SaveAsync(OwnershipRequest("OWN-RACE",ownSecond));
    Check(ownershipRace.BlockedAttempts==1,"A concurrent reassignment is blocked between task authorization and finding insert");
    await db.TaskDetails.Where(t=>t.Id==ownSecond.Id).ExecuteUpdateAsync(setters=>setters.SetProperty(t=>t.StaffId,(int?)former.Id));
    Check(!(await service.GetFindingActionsAsync(ownershipProject.Id,raceFinding.Id)).Delete,"Task reassignment succeeds after commit and immediately changes finding actions");
    await db.TaskDetails.Where(t=>t.Id==ownSecond.Id).ExecuteUpdateAsync(setters=>setters.SetProperty(t=>t.StaffId,(int?)member.Id));
    await raceService.DeleteAsync(ownershipProject.Id,raceFinding.Id,raceFinding.RowVersion);
    Check(ownershipRace.BlockedAttempts==2,"A concurrent reassignment is blocked between task authorization and finding deletion");
    foreach(var privilegedActor in new[]{admin.Id,manager.Id})
    {
        user.Id=privilegedActor;
        var unrestrictedChoices=await service.GetEditorLookupsAsync(ownershipProject.Id);
        Check(!unrestrictedChoices.TasksRestrictedToAssignee && unrestrictedChoices.Tasks.Count==6,
            $"Admin/team PM retain every task choice (actor={privilegedActor})");
        var privilegedRows=(await service.GetPageAsync(new(ownershipFilter,false,0,100))).Rows;
        Check(privilegedRows.All(r=>r.Actions.Edit && r.Actions.Delete),$"Admin/team PM retain actions for other and unassigned tasks (actor={privilegedActor})");
        await service.GetEditorLookupsAsync(ownershipProject.Id,othersFinding.Id);
    }
    user.Id=admin.Id;
    // Export checks use only this disposable database and never alter live project data.
    Check((await service.GetExportAsync(allFilter)).Rows.Any(r=>r.ProjectId==foreignProject.Id),"Administrator All-project export includes other teams");
    var exportFixtures=Enumerable.Range(1,125).Select(i=>new ExternalReview
    {
        ProjectId=ownershipProject.Id,ProjectPhaseId=ownA.ProjectPhaseId,TaskDetailId=ownA.Id,ReviewPhaseId=mother.Id,
        ReviewPhaseCategoryId=plan.Id,MemberId=member.Id,ReviewNo=$"EXPORT-{i:000}",ReviewDate=new(2026,10,15),
        ReviewPoint="Export verification 日本語",CreatedById=admin.Id
    }).ToArray();
    db.AddRange(exportFixtures);await db.SaveChangesAsync();
    var exportFilter=allFilter with {ProjectId=ownershipProject.Id,Search="EXPORT-"};
    var fullExport=await service.GetExportAsync(exportFilter);
    Check(fullExport.Rows.Count==125 && (await service.GetPageAsync(new(exportFilter,false,0,100))).Rows.Count==100,
        "Export fetches every matching review beyond the register's 100-row page cap");
    Check(fullExport.Rows.Select(r=>r.Id).Distinct().Count()==125 && fullExport.Rows.All(r=>r.Team==team.Name),
        "Export projection includes each review once with its owning team");
    var savedReportLabel=await db.ExternalReviewPhases.AsNoTracking().Where(p=>p.Id==mother.Id).Select(p=>p.ReportLabel).SingleAsync();
    await db.ExternalReviewPhases.Where(p=>p.Id==mother.Id).ExecuteUpdateAsync(s=>s.SetProperty(p=>p.ReportLabel,"Configured report phase"));
    Check((await service.GetExportAsync(exportFilter)).Rows.All(r=>r.StandardReviewPhase=="Configured report phase"),
        "Export honors configured standard-phase report labels");
    await db.ExternalReviewPhases.Where(p=>p.Id==mother.Id).ExecuteUpdateAsync(s=>s.SetProperty(p=>p.ReportLabel,savedReportLabel));
    foreach(var exportSelection in new[]
    {
        exportFilter with {Search="EXPORT-00"},
        exportFilter with {ReviewPhaseId=mother.Id},
        exportFilter with {ProjectPhaseId=ownA.ProjectPhaseId},
        exportFilter with {Start=new(2026,10,15),End=new(2026,10,15)},
        exportFilter with {Drill=new(new(2026,10,15),new(2026,10,15),mother.Id,plan.Id)}
    })
    {
        var exported=await service.GetExportAsync(exportSelection);
        var register=await service.GetPageAsync(new(exportSelection,true,0,100));
        Check(exported.Rows.Select(r=>r.Id).Order().SequenceEqual(register.Groups.SelectMany(g=>g.Findings).Select(r=>r.Id).Order()),
            "Search, phase, date and drill export predicates match the grouped register exactly");
    }
    var selectedExport=await service.GetExportAsync(exportFilter with {Drill=new(new(2026,10,15),new(2026,10,15),mother.Id,plan.Id)});
    Check(selectedExport.AppliedFilters.Contains("EXPORT-") && selectedExport.AppliedFilters.Contains("Selected period") &&
        selectedExport.AppliedFilters.Contains(plan.PrimaryName),"Export metadata includes search and chart/category drill selections");
    ownA.StaffId=former.Id;await db.SaveChangesAsync();
    var historicalExport=await service.GetExportAsync(exportFilter with {Search="EXPORT-001"});
    Check(historicalExport.Rows.Single().ResponsibleMember==member.Name,"Export retains the saved review member after task reassignment");
    ownA.StaffId=member.Id;await db.SaveChangesAsync();
    await Denied(async()=>{await service.GetExportAsync(exportFilter with {Search="NO-MATCH-EXPORT"});},"No matching reviews produce an explicit empty-export message");
    await Denied(async()=>{await service.GetExportAsync(exportFilter with {Start=exportFilter.End.AddDays(1)});},"Export validates date ranges on the server");
    using(var cancelledExport=new CancellationTokenSource())
    {
        cancelledExport.Cancel();
        try{await service.GetExportAsync(exportFilter,cancelledExport.Token);throw new Exception("Cancelled query accepted");}
        catch(OperationCanceledException){Check(true,"Export query honors cancellation");}
    }
    ExternalReviewExcelChecks.Run(Check);

    // Lifecycle matrix uses only this disposable database and restores the fixture.
    user.Id = admin.Id; user.Team = team.Id;
    foreach (var state in Enum.GetValues<ProjectLens.Domain.Enums.ProjectStatus>())
    foreach (var archived in new[] { false, true })
    {
        project.Status = state; project.IsActive = state != ProjectLens.Domain.Enums.ProjectStatus.Inactive;
        project.ArchivedAtUtc = archived ? DateTime.UtcNow : null;
        await db.SaveChangesAsync();
        var writable = !archived && state is ProjectLens.Domain.Enums.ProjectStatus.Active or ProjectLens.Domain.Enums.ProjectStatus.OnHold;
        var effective = await service.GetPermissionsAsync(project.Id);
        Check(effective.Add == writable && effective.Edit == writable && effective.Delete == writable && effective.ManageMappings == writable, $"Lifecycle effective admin actions {state}/{archived}");
        Check(effective.Setup && effective.ManageCategories, $"Shared admin configuration independent {state}/{archived}");
        foreach (var view in Enum.GetValues<ExternalReviewScope>())
        {
            var expected = !archived && (view == ExternalReviewScope.Working ? writable : view == ExternalReviewScope.History ? state is ProjectLens.Domain.Enums.ProjectStatus.Completed or ProjectLens.Domain.Enums.ProjectStatus.Cancelled : state == ProjectLens.Domain.Enums.ProjectStatus.Inactive);
            var scoped = await service.GetAccessAsync(reviewScope: view);
            Check(scoped.Projects.Any(p => p.Id == project.Id) == expected, $"Lifecycle selector {view}/{state}/{archived}");
            if (expected)
            {
                var lifecycleFilter = exportFilter with { ProjectId = project.Id, Search = "", Scope = view, Lifecycle = null };
                var lifecyclePage = await service.GetPageAsync(new(lifecycleFilter, false, 0, 100));
                var totals = await service.GetSummaryAsync(lifecycleFilter, ExternalReviewInterval.Monthly);
                Check(lifecyclePage.Count == totals.Total, $"Lifecycle summary finding parity {view}/{state}/{archived}");
                if(lifecyclePage.Count > 0) Check((await service.GetExportAsync(lifecycleFilter)).Rows.Count == lifecyclePage.Count, $"Lifecycle export finding parity {view}/{state}/{archived}");
            }
        }
        Check((await service.GetAccessAsync(lifecycle: ProjectLifecycleView.Archived)).Projects.Any(p => p.Id == project.Id) == archived, $"Archive precedence {state}/{archived}");
        if (!writable)
        {
            await Denied(() => service.SaveAsync(new(project.Id,null,detail.Id,plan.Id,member.Id,"LOCKED",today,null,null,[])), $"Direct admin add locked {state}/{archived}");
            await Denied(() => service.DeleteAsync(project.Id, int.MaxValue, []), $"Direct admin delete locked {state}/{archived}");
            await Denied(() => service.SaveMappingsAsync(project.Id, []), $"Direct admin mapping locked {state}/{archived}");
        }
    }
    project.Status = ProjectLens.Domain.Enums.ProjectStatus.Active; project.IsActive = false; project.ArchivedAtUtc = null; await db.SaveChangesAsync();
    Check(!(await service.GetPermissionsAsync(project.Id)).Add && (await service.GetAccessAsync(reviewScope: ExternalReviewScope.Preparation)).Projects.Any(p=>p.Id==project.Id), "Legacy inactive is read-only preparation");
    project.IsActive = true; await db.SaveChangesAsync();
    var raceRow = (await service.GetPageAsync(new(new ExternalReviewFilter(project.Id,new(2026,1,1),new(2026,12,31)),false,0,100))).Rows.First();
    var lifecycleProbe = new ProjectTransitionProbe(plain,project.Id);
    var lifecycleOptions = new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlServer(connection).AddInterceptors(lifecycleProbe).Options;
    var lifecycleService = new ExternalReviewService(new CheckFactory(lifecycleOptions),user,permissionService,new CheckClock());
    await lifecycleService.DeleteAsync(project.Id,raceRow.Id,raceRow.RowVersion);
    Check(lifecycleProbe.BlockedAttempts == 1,"Concurrent project transition blocks until review delete commits");
    user.Team = 0;
    Check((await service.GetPermissionsAsync(0)).ManageCategories,"No-team Admin retains shared configuration entry");
    var sharedOrder = (await service.GetLookupsAsync(0)).Phases.Select(p=>new ExternalReviewPhaseOrderSave(p.Id,p.RowVersion!)).ToArray();
    await service.SavePhaseOrderAsync(0,sharedOrder);
    Check(true,"Shared phase ordering supports Admin without selected project");
    if (hasLocalMigrations)
        Check(!db.Database.HasPendingModelChanges(), "The migration matches the complete External Review model");
    Console.WriteLine($"{passed} external review feature checks passed.");

    if(args.Contains("--serve-ui"))
    {
        // UI inspection is isolated on this same disposable database.
        if(args.Contains("--lifecycle-role-ui"))
        {
            member.Password=StaffPasswordHasher.Hash("fixture-test"); manager.Password=StaffPasswordHasher.Hash("fixture-test");
            managerMembership.IsCurrent=true; managerMembership.RoleId=managerRole.Id;
            project.Status=ProjectLens.Domain.Enums.ProjectStatus.OnHold;project.IsActive=true;
            project.Name="UI On hold";
            assignment.EndDate=null;
            var keys=await db.Permissions.Where(p=>new[]{ExternalReviewRules.View,ExternalReviewRules.Add,ExternalReviewRules.Edit,ExternalReviewRules.Delete,ExternalReviewRules.Setup}.Contains(p.Key)).Select(p=>p.Id).ToListAsync();
            await db.SaveChangesAsync();
            await SetLegacyGrants(admin.Id,role.Id,[team.Id],keys.ToDictionary(k=>k,k=>(bool?)true));
            await SetLegacyGrants(admin.Id,managerRole.Id,[team.Id],keys.ToDictionary(k=>k,k=>(bool?)true));
            foreach(var label in new[]{"Completed","Cancelled","Archived"})
            {
                var owner=new Project{Name="UI "+label,TeamId=team.Id,IsActive=true,Status=label=="Cancelled"?ProjectLens.Domain.Enums.ProjectStatus.Cancelled:label=="Completed"?ProjectLens.Domain.Enums.ProjectStatus.Completed:ProjectLens.Domain.Enums.ProjectStatus.OnHold,ArchivedAtUtc=label=="Archived"?DateTime.UtcNow:null};
                db.Add(owner);await db.SaveChangesAsync();
                db.Add(new MemberAssignedProject{ProjectId=owner.Id,StaffId=member.Id,AssignedById=admin.Id,StartDate=new(2026,1,1)});
                await db.SaveChangesAsync();await SeedScopedFinding(owner,"UI-"+label);
            }
            Console.WriteLine($"UI role accounts: member={member.StaffId}; PM={manager.StaffId}; password=fixture-test");
        }
        assignment.EndDate=null; await db.SaveChangesAsync();
        await SetLegacyGrants(admin.Id,role.Id,[team.Id],new Dictionary<int,bool?>{{setupDefinition.Id,true}});
        foreach(var phaseName in new[]{"UI Draft Design","UI Draft Planning"})
        {
            var phaseMaster=new PhaseMaster {Name=phaseName}; db.Add(phaseMaster); await db.SaveChangesAsync();
            db.Add(new ProjectPhase {ProjectId=project.Id,PhaseMasterId=phaseMaster.Id}); await db.SaveChangesAsync();
        }
        var start = new System.Diagnostics.ProcessStartInfo("dotnet") {WorkingDirectory=Path.GetFullPath("ProjectLens"),UseShellExecute=false,CreateNoWindow=true};
        start.ArgumentList.Add(Path.GetFullPath(args.FirstOrDefault(a=>a.StartsWith("--web-dll="))?.Substring("--web-dll=".Length) ?? "ProjectLens/bin/Debug/net10.0/ProjectLens.dll"));
        start.Environment["ASPNETCORE_ENVIRONMENT"]="Development";start.Environment["ASPNETCORE_URLS"]="http://127.0.0.1:5751";
        start.Environment["Logging__LogLevel__Default"]="Warning";
        start.Environment["ConnectionStrings__DefaultConnection"]=connection;
        using var childProcess=System.Diagnostics.Process.Start(start)!;
        try
        {
            Console.WriteLine("Isolated External Review UI: http://127.0.0.1:5751/external-review");
            var stop=Path.GetFullPath(".codex-artifacts/external-review-lifecycle/stop-ui");
            if(File.Exists(stop)) File.Delete(stop);
            while(!File.Exists(stop)&&!childProcess.HasExited) await Task.Delay(500);
        }
        finally {if(!childProcess.HasExited){childProcess.Kill(entireProcessTree:true);await childProcess.WaitForExitAsync();}}
    }
}
finally
{
    SqlConnection.ClearAllPools();
    await using var cleanup=new ApplicationDbContext(plain);await cleanup.Database.EnsureDeletedAsync();
}

sealed class CheckFactory(DbContextOptions<ApplicationDbContext> options) : IDbContextFactory<ApplicationDbContext>
{
    public ApplicationDbContext CreateDbContext()=>new(options);
    public Task<ApplicationDbContext> CreateDbContextAsync(CancellationToken cancellationToken=default)=>Task.FromResult(CreateDbContext());
}
sealed class CheckClock : TimeProvider { public override DateTimeOffset GetUtcNow()=>new(2026,10,19,6,0,0,TimeSpan.Zero); }
sealed class TaskReassignmentProbe(DbContextOptions<ApplicationDbContext> options,int taskId,int replacementAssignee)
    : Microsoft.EntityFrameworkCore.Diagnostics.SaveChangesInterceptor
{
    public int BlockedAttempts {get;private set;}
    public override async ValueTask<Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<int>> SavingChangesAsync(
        Microsoft.EntityFrameworkCore.Diagnostics.DbContextEventData eventData,
        Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<int> result,CancellationToken cancellationToken=default)
    {
        if(eventData.Context?.ChangeTracker.Entries<ExternalReview>().Any(e=>e.Entity.TaskDetailId==taskId &&
            e.State is EntityState.Added or EntityState.Modified or EntityState.Deleted)!=true) return result;
        await using var competing=new ApplicationDbContext(options);
        await competing.Database.OpenConnectionAsync(cancellationToken);
        await competing.Database.ExecuteSqlRawAsync("SET LOCK_TIMEOUT 150",cancellationToken);
        try
        {
            await competing.TaskDetails.Where(t=>t.Id==taskId).ExecuteUpdateAsync(
                setters=>setters.SetProperty(t=>t.StaffId,(int?)replacementAssignee),cancellationToken);
        }
        catch(Exception ex) when(ex is SqlException {Number:1222} || ex.InnerException is SqlException {Number:1222}) {BlockedAttempts++;}
        return result;
    }
}
sealed class CheckUser : ICurrentUserService
{
    public int Id {get;set;} public int Team {get;set;}
    public string? RoleClaim {get;set;}
    public Task<int?> GetUserIdAsync()=>Task.FromResult<int?>(Id);
    public Task<int?> GetTeamIdAsync()=>Task.FromResult<int?>(Team);
    public Task<string?> GetNameAsync()=>Task.FromResult<string?>("Check user");
    public Task<string?> GetStaffIdAsync()=>Task.FromResult<string?>(null);
    public Task<string?> GetRoleAsync()=>Task.FromResult(RoleClaim);
    public Task<bool> IsAuthenticatedAsync()=>Task.FromResult(Id>0);
}

sealed class ProjectTransitionProbe(DbContextOptions<ApplicationDbContext> options,int projectId)
    : Microsoft.EntityFrameworkCore.Diagnostics.SaveChangesInterceptor
{
    public int BlockedAttempts { get; private set; }
    public override async ValueTask<Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<int>> SavingChangesAsync(
        Microsoft.EntityFrameworkCore.Diagnostics.DbContextEventData data,
        Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<int> result,CancellationToken ct=default)
    {
        if(data.Context?.ChangeTracker.Entries<ExternalReview>().Any(e=>e.State==EntityState.Deleted)!=true)return result;
        await using var competing = new ApplicationDbContext(options);
        await competing.Database.OpenConnectionAsync(ct);
        await using var transaction = await competing.Database.BeginTransactionAsync(ct);
        try { await competing.Database.ExecuteSqlInterpolatedAsync($"SET LOCK_TIMEOUT 250; UPDATE Projects SET ArchivedAtUtc=SYSUTCDATETIME() WHERE Id={projectId}",ct); }
        catch(SqlException ex) when(ex.Number==1222) { BlockedAttempts++; }
        finally { await transaction.RollbackAsync(ct); }
        return result;
    }
}
