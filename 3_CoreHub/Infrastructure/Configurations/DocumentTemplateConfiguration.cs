using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using VanAn.Shared.Domain.Aggregates.DocumentAggregate;

namespace VanAn.CoreHub.Infrastructure.Configurations
{
    /// <summary>
    /// B4: DocumentTemplate (versioned, platform-default + tenant clone; unique (Code,Version,TenantId))
    /// + GeneratedDocument (append-only snapshot — no update path in domain).
    /// </summary>
    public class DocumentTemplateConfiguration : IEntityTypeConfiguration<DocumentTemplate>
    {
        public void Configure(EntityTypeBuilder<DocumentTemplate> builder)
        {
            _ = builder.HasKey(e => e.Id);
            _ = builder.Property(e => e.TenantId).IsRequired();
            _ = builder.Property(e => e.Code).IsRequired().HasMaxLength(64);
            _ = builder.Property(e => e.Name).IsRequired().HasMaxLength(300);
            _ = builder.Property(e => e.Kind).HasConversion<int>().IsRequired();
            _ = builder.Property(e => e.Version).IsRequired();
            _ = builder.Property(e => e.EffectiveFrom).IsRequired();
            _ = builder.Property(e => e.Sector).HasConversion<int>().IsRequired();
            _ = builder.Property(e => e.ParentCode).HasMaxLength(64);
            _ = builder.Property(e => e.BodyMarkdown).IsRequired();
            _ = builder.Property(e => e.ParamSchemaJson).IsRequired();
            _ = builder.Property(e => e.Scope).HasConversion<int>().IsRequired();
            _ = builder.HasIndex(e => new { e.Code, e.Version, e.TenantId }).IsUnique();
        }
    }

    public class GeneratedDocumentConfiguration : IEntityTypeConfiguration<GeneratedDocument>
    {
        public void Configure(EntityTypeBuilder<GeneratedDocument> builder)
        {
            _ = builder.HasKey(e => e.Id);
            _ = builder.Property(e => e.TenantId).IsRequired();
            _ = builder.Property(e => e.TemplateId).IsRequired();
            _ = builder.Property(e => e.Title).IsRequired().HasMaxLength(300);
            _ = builder.Property(e => e.ParamsJson).IsRequired();
            _ = builder.Property(e => e.SourceRef).HasMaxLength(100);
            _ = builder.Property(e => e.RenderedMarkdown).IsRequired();
            _ = builder.Property(e => e.RenderedHash).IsRequired().HasMaxLength(64);
            _ = builder.HasIndex(e => new { e.TenantId, e.GeneratedAt });
        }
    }
}
