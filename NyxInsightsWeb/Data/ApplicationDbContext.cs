using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using NyxInsightsWeb.Models;

namespace NyxInsightsWeb.Data
{
    public class ApplicationDbContext : IdentityDbContext
    {
        public ApplicationDbContext(
            DbContextOptions<ApplicationDbContext> options)
            : base(options)
        {
        }

        public DbSet<HealthPrediction> HealthPredictions { get; set; }

        public DbSet<ConnectedHealthAccount> ConnectedHealthAccounts { get; set; }

        public DbSet<StressSurveyEntry> StressSurveyEntries { get; set; }

        protected override void OnModelCreating(ModelBuilder builder)
        {
            base.OnModelCreating(builder);

            builder.Entity<HealthPrediction>()
                .HasIndex(x => new { x.UserId, x.CreatedAt });

            builder.Entity<ConnectedHealthAccount>()
                .HasOne<IdentityUser>()
                .WithMany()
                .HasForeignKey(account => account.UserId)
                .OnDelete(DeleteBehavior.Cascade);

            builder.Entity<ConnectedHealthAccount>()
                .HasIndex(account => account.UserId)
                .IsUnique();

            builder.Entity<StressSurveyEntry>()
                .HasOne<IdentityUser>()
                .WithMany()
                .HasForeignKey(entry => entry.UserId)
                .OnDelete(DeleteBehavior.Cascade);

            builder.Entity<StressSurveyEntry>()
                .HasIndex(entry => new { entry.UserId, entry.Date })
                .IsUnique();
        }
    }
}