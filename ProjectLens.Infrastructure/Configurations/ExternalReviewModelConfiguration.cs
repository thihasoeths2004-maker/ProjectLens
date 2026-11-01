using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using ProjectLens.Domain.Entities;

namespace ProjectLens.Infrastructure.Configurations;

internal static class ExternalReviewModelConfiguration
{
    // Make business-reference uniqueness independent of the database's default collation.
    private const string ReferenceCollation = "Latin1_General_100_CI_AS";

    public static void ConfigureExternalReviews(this ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<ProjectPhase>().HasAlternateKey(x => new { x.Id, x.ProjectId });
        modelBuilder.Entity<TaskDetail>().HasAlternateKey(x => new { x.Id, x.ProjectPhaseId });

        var phase = modelBuilder.Entity<ExternalReviewPhase>();
        phase.Property(x => x.Code).HasMaxLength(50).IsUnicode(false).UseCollation(ReferenceCollation);
        phase.Property(x => x.Name).HasMaxLength(200);
        phase.Property(x => x.ReportLabel).HasMaxLength(50);
        phase.Property(x => x.Color).HasMaxLength(7).IsUnicode(false);
        phase.Property(x => x.AutomaticColor).HasMaxLength(7).IsUnicode(false);
        phase.Property(x => x.IsActive).HasDefaultValue(true);
        phase.HasIndex(x => x.Code).IsUnique();
        phase.ToTable(table =>
        {
            table.HasCheckConstraint("CK_ExternalReviewPhases_Code", TrimmedRequired("Code"));
            table.HasCheckConstraint("CK_ExternalReviewPhases_Name", TrimmedRequired("Name"));
        });
        ConfigureAudit(phase);

        var category = modelBuilder.Entity<ExternalReviewPhaseCategory>();
        category.Property(x => x.Code).HasMaxLength(50).IsUnicode(false).UseCollation(ReferenceCollation);
        category.Property(x => x.NameJa).HasMaxLength(200).UseCollation(ReferenceCollation);
        category.Property(x => x.NameEn).HasMaxLength(300);
        category.Property(x => x.SortOrder).HasDefaultValue(0);
        category.Property(x => x.IsActive).HasDefaultValue(true);
        category.HasIndex(x => new { x.ReviewPhaseId, x.Code }).IsUnique();
        category.HasIndex(x => new { x.ReviewPhaseId, x.NameJa }).IsUnique();
        category.HasAlternateKey(x => new { x.Id, x.ReviewPhaseId });
        category.HasOne(x => x.ReviewPhase).WithMany(x => x.Categories)
            .HasForeignKey(x => x.ReviewPhaseId).OnDelete(DeleteBehavior.Restrict);
        category.ToTable(table =>
        {
            table.HasCheckConstraint("CK_ExternalReviewPhaseCategories_Code", TrimmedRequired("Code"));
            table.HasCheckConstraint("CK_ExternalReviewPhaseCategories_NameJa", TrimmedRequired("NameJa"));
        });
        ConfigureAudit(category);

        var mapping = modelBuilder.Entity<ExternalReviewPhaseMapping>();
        mapping.HasIndex(x => x.ProjectPhaseId).IsUnique();
        mapping.HasAlternateKey(x => new { x.ProjectPhaseId, x.ReviewPhaseId });
        mapping.HasOne(x => x.ProjectPhase).WithOne()
            .HasForeignKey<ExternalReviewPhaseMapping>(x => x.ProjectPhaseId).OnDelete(DeleteBehavior.Restrict);
        mapping.HasOne(x => x.ReviewPhase).WithMany(x => x.PhaseMappings)
            .HasForeignKey(x => x.ReviewPhaseId).OnDelete(DeleteBehavior.Restrict);
        ConfigureAudit(mapping);

        var review = modelBuilder.Entity<ExternalReview>();
        review.Property(x => x.ReviewNo).HasMaxLength(50).UseCollation(ReferenceCollation);
        review.Property(x => x.ReviewDate).HasColumnType("date");
        review.Property(x => x.ReviewPoint).HasMaxLength(2000);
        review.Property(x => x.Remark).HasMaxLength(2000);
        review.HasIndex(x => new { x.ProjectId, x.ReviewNo }).IsUnique();
        review.HasIndex(x => new { x.ProjectId, x.ReviewDate });
        review.HasOne(x => x.Project).WithMany()
            .HasForeignKey(x => x.ProjectId).OnDelete(DeleteBehavior.Restrict);
        review.HasOne(x => x.Member).WithMany()
            .HasForeignKey(x => x.MemberId).OnDelete(DeleteBehavior.Restrict);
        review.HasOne(x => x.ProjectPhase).WithMany()
            .HasForeignKey(x => new { x.ProjectPhaseId, x.ProjectId })
            .HasPrincipalKey(x => new { x.Id, x.ProjectId }).OnDelete(DeleteBehavior.Restrict);
        review.HasOne(x => x.PhaseMapping).WithMany(x => x.Reviews)
            .HasForeignKey(x => new { x.ProjectPhaseId, x.ReviewPhaseId })
            .HasPrincipalKey(x => new { x.ProjectPhaseId, x.ReviewPhaseId }).OnDelete(DeleteBehavior.Restrict);
        review.HasOne(x => x.ReviewPhaseCategory).WithMany(x => x.Reviews)
            .HasForeignKey(x => new { x.ReviewPhaseCategoryId, x.ReviewPhaseId })
            .HasPrincipalKey(x => new { x.Id, x.ReviewPhaseId }).OnDelete(DeleteBehavior.Restrict);
        review.HasOne(x => x.TaskDetail).WithMany()
            .HasForeignKey(x => new { x.TaskDetailId, x.ProjectPhaseId })
            .HasPrincipalKey(x => new { x.Id, x.ProjectPhaseId }).OnDelete(DeleteBehavior.Restrict);
        review.ToTable(table => table.HasCheckConstraint("CK_ExternalReviews_ReviewNo", TrimmedRequired("ReviewNo")));
        ConfigureAudit(review);
    }

    private static void ConfigureAudit<TEntity>(EntityTypeBuilder<TEntity> builder) where TEntity : class
    {
        builder.Property<DateTime>(nameof(ExternalReview.CreatedAt)).HasDefaultValueSql("SYSUTCDATETIME()");
        builder.Property<byte[]>(nameof(ExternalReview.RowVersion)).IsRowVersion();
        builder.HasOne<Staff>().WithMany().HasForeignKey(nameof(ExternalReview.CreatedById))
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Staff>().WithMany().HasForeignKey(nameof(ExternalReview.UpdatedById))
            .OnDelete(DeleteBehavior.Restrict);
    }

    // SQL equality ignores trailing spaces; DATALENGTH is needed to reject them.
    private static string TrimmedRequired(string column) =>
        $"[{column}] <> N'' AND DATALENGTH([{column}]) = DATALENGTH(LTRIM(RTRIM([{column}])))";
}
