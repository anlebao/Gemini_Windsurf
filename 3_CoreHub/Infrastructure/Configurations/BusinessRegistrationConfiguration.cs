using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using VanAn.Shared.Domain.Aggregates.BusinessRegistrationAggregate;

namespace VanAn.CoreHub.Infrastructure.Configurations
{
    /// <summary>
    /// Business Registration Automation (BR-1): EF Core configuration cho
    /// BusinessRegistrationAggregate — PG-only (Gateway source of truth per Option C),
    /// Ignore trong ShopERPDbContext (precedent TenantClaimRequest).
    ///
    /// TenantId KHÔNG FK Tenants — case pre-tenant dùng platform pseudo-tenant
    /// PlatformIds.PlatformTenant (…c1e1) không có Tenant row (precedent concierge).
    /// LinkedTenantId = Guid plain column + index (logical link, nullable).
    ///
    /// Auto-discovered via ApplyConfigurationsFromAssembly in VanAnDbContext.OnModelCreating.
    /// </summary>
    public class BusinessRegistrationCaseConfiguration : IEntityTypeConfiguration<BusinessRegistrationCase>
    {
        public void Configure(EntityTypeBuilder<BusinessRegistrationCase> builder)
        {
            builder.ToTable("BusinessRegistrationCases");

            _ = builder.HasKey(e => e.Id);
            _ = builder.Property(e => e.TenantId).IsRequired();
            _ = builder.Property(e => e.Kind).HasConversion<int>().IsRequired();
            _ = builder.Property(e => e.Form).HasConversion<int>().IsRequired();
            _ = builder.Property(e => e.Status).HasConversion<int>().IsRequired();
            _ = builder.Property(e => e.SubMode).HasConversion<int>().IsRequired();
            _ = builder.Property(e => e.CaseMailAlias).HasMaxLength(200);
            _ = builder.Property(e => e.PortalDossierRef).HasMaxLength(100);
            _ = builder.Property(e => e.LinkedTenantId);
            _ = builder.Property(e => e.ProfileJson).IsRequired();
            _ = builder.Property(e => e.DossierVersionNote).HasMaxLength(1000);
            _ = builder.Property(e => e.IssuedTaxCode).HasMaxLength(20);
            _ = builder.Property(e => e.IssuedGcnUrl).HasMaxLength(1000);
            _ = builder.Property(e => e.CloseReason).HasMaxLength(1000);
            _ = builder.Property(e => e.ChecklistDoneJson).IsRequired();
            _ = builder.Ignore(e => e.ChecklistDone); // computed từ ChecklistDoneJson
            _ = builder.Property(e => e.CreatedAt);
            _ = builder.Property(e => e.UpdatedAt);

            _ = builder.HasIndex(e => new { e.TenantId, e.Status })
                .HasDatabaseName("IX_BusinessRegistrationCases_Tenant_Status");
            _ = builder.HasIndex(e => e.CaseMailAlias)
                .HasDatabaseName("IX_BusinessRegistrationCases_MailAlias");
            _ = builder.HasIndex(e => e.LinkedTenantId)
                .HasDatabaseName("IX_BusinessRegistrationCases_LinkedTenant");
        }
    }

    public class CaseMemberConfiguration : IEntityTypeConfiguration<CaseMember>
    {
        public void Configure(EntityTypeBuilder<CaseMember> builder)
        {
            builder.ToTable("BusinessRegistrationCaseMembers");

            _ = builder.HasKey(e => e.Id);
            _ = builder.Property(e => e.TenantId).IsRequired();
            _ = builder.Property(e => e.CaseId).IsRequired();
            _ = builder.Property(e => e.FullName).IsRequired().HasMaxLength(200);
            _ = builder.Property(e => e.CccdNumber).HasMaxLength(20);
            _ = builder.Property(e => e.Address).HasMaxLength(500);
            _ = builder.Property(e => e.CapitalShare).HasPrecision(18, 0);
            _ = builder.Property(e => e.SharePercent).HasPrecision(5, 2);
            _ = builder.Property(e => e.CccdFrontDocKey).HasMaxLength(500);
            _ = builder.Property(e => e.CccdBackDocKey).HasMaxLength(500);
            _ = builder.Property(e => e.DateOfBirth);
            _ = builder.Property(e => e.Gender).HasMaxLength(10);
            _ = builder.Property(e => e.Phone).HasMaxLength(30);
            _ = builder.Property(e => e.Email).HasMaxLength(200);
            _ = builder.Property(e => e.Ward).HasMaxLength(100);
            _ = builder.Property(e => e.City).HasMaxLength(100);
            _ = builder.Property(e => e.CreatedAt);
            _ = builder.Property(e => e.UpdatedAt);

            _ = builder.HasIndex(e => e.CaseId)
                .HasDatabaseName("IX_BizRegCaseMembers_CaseId");
        }
    }

    public class CaseDocumentConfiguration : IEntityTypeConfiguration<CaseDocument>
    {
        public void Configure(EntityTypeBuilder<CaseDocument> builder)
        {
            builder.ToTable("BusinessRegistrationCaseDocuments");

            _ = builder.HasKey(e => e.Id);
            _ = builder.Property(e => e.TenantId).IsRequired();
            _ = builder.Property(e => e.CaseId).IsRequired();
            _ = builder.Property(e => e.DocKind).IsRequired().HasMaxLength(40);
            _ = builder.Property(e => e.R2Key).IsRequired().HasMaxLength(500);
            _ = builder.Property(e => e.ExtractedJson);
            _ = builder.Property(e => e.VerifiedByAdmin).IsRequired();
            _ = builder.Property(e => e.CreatedAt);
            _ = builder.Property(e => e.UpdatedAt);

            _ = builder.HasIndex(e => e.CaseId)
                .HasDatabaseName("IX_BizRegCaseDocuments_CaseId");
        }
    }

    public class CaseStatusHistoryConfiguration : IEntityTypeConfiguration<CaseStatusHistory>
    {
        public void Configure(EntityTypeBuilder<CaseStatusHistory> builder)
        {
            builder.ToTable("BusinessRegistrationCaseStatusHistories");

            _ = builder.HasKey(e => e.Id);
            _ = builder.Property(e => e.TenantId).IsRequired();
            _ = builder.Property(e => e.CaseId).IsRequired();
            _ = builder.Property(e => e.FromStatus).HasConversion<int>().IsRequired();
            _ = builder.Property(e => e.ToStatus).HasConversion<int>().IsRequired();
            _ = builder.Property(e => e.At).IsRequired();
            _ = builder.Property(e => e.Note).HasMaxLength(1000);
            _ = builder.Property(e => e.Source).IsRequired().HasMaxLength(100);
            _ = builder.Property(e => e.CreatedAt);
            _ = builder.Property(e => e.UpdatedAt);

            _ = builder.HasIndex(e => new { e.CaseId, e.At })
                .HasDatabaseName("IX_BizRegCaseStatusHistories_Case_At");
        }
    }
}

namespace VanAn.CoreHub.Infrastructure.Configurations
{
    /// <summary>BR-5: RegistrationMail — dedup unique MessageId (toàn cục, cross-provider).</summary>
    public class RegistrationMailConfiguration : IEntityTypeConfiguration<RegistrationMail>
    {
        public void Configure(EntityTypeBuilder<RegistrationMail> builder)
        {
            builder.ToTable("BusinessRegistrationMails");

            _ = builder.HasKey(e => e.Id);
            _ = builder.Property(e => e.TenantId).IsRequired();
            _ = builder.Property(e => e.MessageId).IsRequired().HasMaxLength(300);
            _ = builder.Property(e => e.CaseId);
            _ = builder.Property(e => e.ToAlias).HasMaxLength(300);
            _ = builder.Property(e => e.FromAddress).HasMaxLength(300);
            _ = builder.Property(e => e.Subject).HasMaxLength(500);
            _ = builder.Property(e => e.Classification).IsRequired().HasMaxLength(20);
            _ = builder.Property(e => e.SuggestedStatus).HasMaxLength(30);
            _ = builder.Property(e => e.Confidence).IsRequired();
            _ = builder.Property(e => e.ParsedFieldsJson).IsRequired();
            _ = builder.Property(e => e.EmlR2Key).HasMaxLength(500);
            _ = builder.Property(e => e.MailDocId);
            _ = builder.Property(e => e.AttachmentPending).IsRequired();
            _ = builder.Property(e => e.Source).IsRequired().HasMaxLength(20);
            _ = builder.Property(e => e.ReceivedAt).IsRequired();
            _ = builder.Property(e => e.Suggestion).HasConversion<int>().IsRequired();
            _ = builder.Property(e => e.CreatedAt);
            _ = builder.Property(e => e.UpdatedAt);

            _ = builder.HasIndex(e => e.MessageId).IsUnique()
                .HasDatabaseName("UX_BusinessRegistrationMails_MessageId");
            _ = builder.HasIndex(e => e.CaseId)
                .HasDatabaseName("IX_BusinessRegistrationMails_CaseId");
        }
    }
}
