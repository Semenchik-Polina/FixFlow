using FixFlow.Domain.Organizations;
using FixFlow.Domain.Properties;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace FixFlow.Infrastructure.Persistence.Configurations;

internal sealed class TenantUnitConfiguration : IEntityTypeConfiguration<TenantUnit>
{
    public void Configure(EntityTypeBuilder<TenantUnit> builder)
    {
        builder.ToTable("tenant_units", Schemas.Properties);

        builder.HasIndex(link => new { link.OrganizationId, link.MembershipId, link.UnitId })
            .IsUnique()
            .HasFilter("deleted_at IS NULL");

        builder.HasOne<Organization>().WithMany().HasForeignKey(link => link.OrganizationId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<OrganizationMembership>().WithMany().HasForeignKey(link => link.MembershipId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Unit>().WithMany().HasForeignKey(link => link.UnitId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
