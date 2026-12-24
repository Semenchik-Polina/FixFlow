using FixFlow.Application.Identity;
using FixFlow.Application.Organizations;
using FixFlow.Domain.Organizations;
using FixFlow.Domain.Properties;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace FixFlow.Infrastructure.Persistence.Configurations;

internal sealed class InviteConfiguration : IEntityTypeConfiguration<Invite>
{
    public void Configure(EntityTypeBuilder<Invite> builder)
    {
        builder.ToTable("invites", Schemas.Organizations);
        builder.Ignore(invite => invite.Roles);

        builder.Property(invite => invite.Email).HasMaxLength(User.EmailMaxLength);
        builder.Property(invite => invite.TokenHash).HasMaxLength(InviteToken.HashLength).IsConcurrencyToken();
        builder.Property(invite => invite.Status).IsConcurrencyToken();
        builder.HasIndex(invite => invite.TokenHash).IsUnique();

        builder.HasOne<Organization>().WithMany().HasForeignKey(invite => invite.OrganizationId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Unit>().WithMany().HasForeignKey(invite => invite.UnitId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
