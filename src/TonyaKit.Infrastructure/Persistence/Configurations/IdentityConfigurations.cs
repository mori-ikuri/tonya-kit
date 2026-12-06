using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using TonyaKit.Domain.MasterData;
using TonyaKit.Infrastructure.Auth;

namespace TonyaKit.Infrastructure.Persistence.Configurations;

internal static class IdentityConfigurations
{
    /// <summary>
    /// ASP.NET Core Identity のテーブルと索引を、ほかと同じ snake_case の名前にそろえる。
    /// 親(users・roles)を先に名付ける。子を先に名付けると、外部キーの名前に、元のテーブルの名前(AspNet…)が残るため、
    /// 順番が決まるように、ここに1つにまとめている。
    /// </summary>
    public static void ConfigureIdentityTables(this ModelBuilder builder)
    {
        builder.Entity<AppUser>(user =>
        {
            user.ToTable("users");
            user.Property(u => u.Id).ValueGeneratedNever();
            user.Property(u => u.DisplayName).HasMaxLength(100);
            user.HasIndex(u => u.NormalizedUserName).HasDatabaseName("ix_users_normalized_user_name").IsUnique();
            user.HasIndex(u => u.NormalizedEmail).HasDatabaseName("ix_users_normalized_email");

            // 取引先の利用者は、得意先に結びつける
            user.HasOne<Customer>()
                .WithMany()
                .HasForeignKey(u => u.CustomerId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<IdentityRole<Guid>>(role =>
        {
            role.ToTable("roles");
            role.Property(r => r.Id).ValueGeneratedNever();
            role.HasIndex(r => r.NormalizedName).HasDatabaseName("ix_roles_normalized_name").IsUnique();
        });

        builder.Entity<IdentityUserRole<Guid>>().ToTable("user_roles");
        builder.Entity<IdentityUserClaim<Guid>>().ToTable("user_claims");
        builder.Entity<IdentityUserLogin<Guid>>().ToTable("user_logins");
        builder.Entity<IdentityUserToken<Guid>>().ToTable("user_tokens");
        builder.Entity<IdentityRoleClaim<Guid>>().ToTable("role_claims");
    }
}
