using Infin8.Coapp.Models;
using Microsoft.EntityFrameworkCore;

namespace Infin8.Coapp.Repository;

public partial class CSISContext
{
    public DbSet<EcsInterestCoverage> EcsInterestCoverage => Set<EcsInterestCoverage>();
    public DbSet<EcsInterestEvent> EcsInterestEvent => Set<EcsInterestEvent>();
    public DbSet<EcsInterestAllocation> EcsInterestAllocation => Set<EcsInterestAllocation>();
    public DbSet<EcsDayEndSummary> EcsDayEndSummary => Set<EcsDayEndSummary>();
    public DbSet<Ecs41Correction> Ecs41Correction => Set<Ecs41Correction>();
    public DbSet<Ecs41SundryLink> Ecs41SundryLink => Set<Ecs41SundryLink>();
    public DbSet<Ecs41Projection> Ecs41Projection => Set<Ecs41Projection>();
    public DbSet<Ecs41ProjectionResult> Ecs41ProjectionResult => Set<Ecs41ProjectionResult>();
    public DbSet<Ecs41OfficeSnapshot> Ecs41OfficeSnapshot => Set<Ecs41OfficeSnapshot>();
    public DbSet<Ecs41Dispatch> Ecs41Dispatch => Set<Ecs41Dispatch>();
    public DbSet<Ecs41Cutover> Ecs41Cutover => Set<Ecs41Cutover>();
    public DbSet<Ecs41Install> Ecs41Install => Set<Ecs41Install>();
    public DbSet<Ecs41LegacyResidue> Ecs41LegacyResidue => Set<Ecs41LegacyResidue>();
    public DbSet<Ecs41Ledger> Ecs41Ledger => Set<Ecs41Ledger>();
    public DbSet<Ecs41PrecisionReview> Ecs41PrecisionReview => Set<Ecs41PrecisionReview>();
    public DbSet<Ecs41Review> Ecs41Review => Set<Ecs41Review>();
    public DbSet<Ecs41Catalog> Ecs41Catalog => Set<Ecs41Catalog>();

    private static void ConfigureEcsDayEnd(ModelBuilder builder)
    {
        // The database owns the 41a.2 constraints, triggers and identity sequences.
        builder.Entity<Mem_Trn>().Property(x => x.Demand_Amt)
            .HasPrecision(18, 2)
            .HasConversion(value => ExactMemberDemand(value), value => value);

        builder.Entity<EcsInterestCoverage>().HasKey(x => new { x.BrCode, x.Stream_Id });
        builder.Entity<EcsInterestEvent>().HasKey(x => new { x.BrCode, x.Event_Id });
        builder.Entity<EcsInterestAllocation>().HasKey(x => new { x.BrCode, x.Allocation_Id });
        builder.Entity<EcsDayEndSummary>().HasKey(x => new { x.BrCode, x.BusinessDate });
        builder.Entity<Ecs41Correction>().HasKey(x => new { x.BrCode, x.Correction_Id });
        builder.Entity<Ecs41SundryLink>().HasKey(x => new { x.BrCode, x.Due_Date, x.Mem_Id, x.Led_Id });
        builder.Entity<Ecs41Projection>().HasKey(x => new { x.BrCode, x.Detail_Id, x.Stream_Id });
        builder.Entity<Ecs41ProjectionResult>().HasKey(x => new { x.BrCode, x.Detail_Id, x.Stream_Id, x.Revision });
        builder.Entity<Ecs41OfficeSnapshot>().HasKey(x => new { x.BrCode, x.Demand_Id, x.Office_Id, x.Version });
        builder.Entity<Ecs41Dispatch>().HasKey(x => new { x.BrCode, x.Demand_Id, x.Office_Id, x.Version, x.Dispatched_At });
        builder.Entity<Ecs41LegacyResidue>().HasKey(x => new { x.BrCode, x.Detail_Id, x.Field_Name });

        builder.Entity<EcsInterestCoverage>().Property(x => x.Stream_Id).UseIdentityAlwaysColumn();
        builder.Entity<EcsInterestEvent>().Property(x => x.Event_Id).UseIdentityAlwaysColumn();
        builder.Entity<EcsInterestAllocation>().Property(x => x.Allocation_Id).UseIdentityAlwaysColumn();
        builder.Entity<Ecs41Correction>().Property(x => x.Correction_Id).UseIdentityAlwaysColumn();
        builder.Entity<EcsInterestCoverage>().Property(x => x.Version).IsConcurrencyToken();

        builder.Entity<Ecs41Ledger>().HasNoKey().ToView("ecs41_ledger");
        builder.Entity<Ecs41PrecisionReview>().HasNoKey().ToView("ecs41_precision_review");
        builder.Entity<Ecs41Review>().HasNoKey().ToView("ecs41_review");
        builder.Entity<Ecs41Catalog>().HasNoKey().ToView("ecs41_catalog");
    }

    // PostgreSQL numeric(18,2) would silently round fractions of a paise.
    private static decimal ExactMemberDemand(decimal value) =>
        value == decimal.Round(value, 2) && value is > -10_000_000_000_000_000m and < 10_000_000_000_000_000m
            ? value
            : throw new ArgumentOutOfRangeException(nameof(value), "Member demand must fit numeric(18,2) exactly.");
}
