using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using NEvo.Iam.Guards;
using OpenIddict.EntityFrameworkCore.Models;

namespace NEvo.Iam.Identity.Persistence;

/// <summary>
/// The Identity entities (users, claims, logins, user tokens; no roles) and the OpenIddict entities of <see cref="IamDbContext"/>.
/// No navigation leads into the IAM management entities. OpenIddict tokens and authorizations are protocol state.
/// </summary>
internal sealed class IamIdentityModelContributor : IIamModelContributor
{
    private const int KeyLength = 128;

    public void Configure(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<IamUser>(user =>
        {
            user.ToTable("IamUsers");
            user.HasKey(u => u.Id);
            user.Property(u => u.Id).HasMaxLength(KeyLength);
            user.Property(u => u.ConcurrencyStamp).IsConcurrencyToken();
            user.Property(u => u.UserName).HasMaxLength(256);
            user.Property(u => u.NormalizedUserName).HasMaxLength(256);
            user.Property(u => u.Email).HasMaxLength(256);
            user.Property(u => u.NormalizedEmail).HasMaxLength(256);
            user.HasIndex(u => u.NormalizedUserName).IsUnique();
            user.HasIndex(u => u.NormalizedEmail);
        });

        modelBuilder.Entity<IdentityUserClaim<string>>(claim =>
        {
            claim.ToTable("IamUserClaims");
            claim.HasKey(c => c.Id);
            claim.Property(c => c.UserId).HasMaxLength(KeyLength).IsRequired();
            claim.HasOne<IamUser>().WithMany().HasForeignKey(c => c.UserId).IsRequired();
        });

        modelBuilder.Entity<IdentityUserLogin<string>>(login =>
        {
            login.ToTable("IamUserLogins");
            login.HasKey(l => new { l.LoginProvider, l.ProviderKey });
            login.Property(l => l.LoginProvider).HasMaxLength(KeyLength);
            login.Property(l => l.ProviderKey).HasMaxLength(KeyLength);
            login.Property(l => l.UserId).HasMaxLength(KeyLength).IsRequired();
            login.HasOne<IamUser>().WithMany().HasForeignKey(l => l.UserId).IsRequired();
        });

        modelBuilder.Entity<IdentityUserToken<string>>(token =>
        {
            token.ToTable("IamUserTokens");
            token.HasKey(t => new { t.UserId, t.LoginProvider, t.Name });
            token.Property(t => t.UserId).HasMaxLength(KeyLength);
            token.Property(t => t.LoginProvider).HasMaxLength(KeyLength);
            token.Property(t => t.Name).HasMaxLength(KeyLength);
            token.HasOne<IamUser>().WithMany().HasForeignKey(t => t.UserId).IsRequired();
        });

        modelBuilder.UseOpenIddict();
        modelBuilder.Entity<OpenIddictEntityFrameworkCoreAuthorization>().HasAnnotation(IamModelAnnotations.ProtocolState, true);
        modelBuilder.Entity<OpenIddictEntityFrameworkCoreToken>().HasAnnotation(IamModelAnnotations.ProtocolState, true);
    }
}
