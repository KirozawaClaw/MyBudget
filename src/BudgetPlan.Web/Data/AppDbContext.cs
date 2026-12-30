using System.Security.Claims;
using BudgetPlan.Web.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace BudgetPlan.Web.Data;

public interface ICurrentUser
{
    string? Id { get; }
}

public class HttpCurrentUser(IHttpContextAccessor accessor) : ICurrentUser
{
    public string? Id => accessor.HttpContext?.User.FindFirstValue(ClaimTypes.NameIdentifier);
}

public class AppDbContext(DbContextOptions<AppDbContext> options, ICurrentUser currentUser)
    : IdentityDbContext<AppUser, IdentityRole, string>(options)
{
    private string CurrentUserId => currentUser.Id ?? "";

    public DbSet<Bank> Banks => Set<Bank>();
    public DbSet<BankAccount> BankAccounts => Set<BankAccount>();
    public DbSet<SavingsActivity> SavingsActivities => Set<SavingsActivity>();
    public DbSet<CreditCard> CreditCards => Set<CreditCard>();
    public DbSet<CardPayment> CardPayments => Set<CardPayment>();
    public DbSet<Category> Categories => Set<Category>();
    public DbSet<Expense> Expenses => Set<Expense>();
    public DbSet<LoanShare> LoanShares => Set<LoanShare>();
    public DbSet<Repayment> Repayments => Set<Repayment>();
    public DbSet<Income> Incomes => Set<Income>();
    public DbSet<PlannedExpense> PlannedExpenses => Set<PlannedExpense>();
    public DbSet<PlannedIncome> PlannedIncomes => Set<PlannedIncome>();
    public DbSet<SavedFilter> SavedFilters => Set<SavedFilter>();
    public DbSet<ExchangeRate> ExchangeRates => Set<ExchangeRate>();
    public DbSet<Institution> Institutions => Set<Institution>();
    public DbSet<InvestmentPlan> InvestmentPlans => Set<InvestmentPlan>();
    public DbSet<StockHolding> StockHoldings => Set<StockHolding>();
    public DbSet<InvestmentSnapshot> InvestmentSnapshots => Set<InvestmentSnapshot>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        base.OnModelCreating(b);

        Owned<Bank>(b);
        Owned<BankAccount>(b);
        Owned<SavingsActivity>(b);
        Owned<CreditCard>(b);
        Owned<CardPayment>(b);
        Owned<Category>(b);
        Owned<Expense>(b);
        Owned<LoanShare>(b);
        Owned<Repayment>(b);
        Owned<Income>(b);
        Owned<PlannedExpense>(b);
        Owned<PlannedIncome>(b);
        Owned<SavedFilter>(b);
        Owned<ExchangeRate>(b);
        Owned<Institution>(b);
        Owned<InvestmentPlan>(b);
        Owned<StockHolding>(b);
        Owned<InvestmentSnapshot>(b);

        b.Entity<BankAccount>().HasOne(x => x.Bank).WithMany().OnDelete(DeleteBehavior.Restrict);
        b.Entity<SavingsActivity>().HasOne(x => x.SavingsAccount).WithMany().OnDelete(DeleteBehavior.Restrict);
        b.Entity<SavingsActivity>().HasOne(x => x.TransferAccount).WithMany().OnDelete(DeleteBehavior.Restrict);
        b.Entity<CreditCard>().HasOne(x => x.Bank).WithMany().OnDelete(DeleteBehavior.Restrict);
        b.Entity<Expense>().HasOne(x => x.Category).WithMany().OnDelete(DeleteBehavior.Restrict);
        b.Entity<PlannedExpense>().HasOne(x => x.Category).WithMany().OnDelete(DeleteBehavior.Restrict);
        b.Entity<InvestmentPlan>().HasOne(x => x.Institution).WithMany(x => x.Plans).OnDelete(DeleteBehavior.Restrict);
        b.Entity<StockHolding>().HasOne(x => x.Institution).WithMany(x => x.Stocks).OnDelete(DeleteBehavior.Restrict);

        b.Entity<Expense>().HasOne(x => x.BankAccount).WithMany().OnDelete(DeleteBehavior.SetNull);
        b.Entity<Expense>().HasOne(x => x.CreditCard).WithMany().OnDelete(DeleteBehavior.SetNull);
        b.Entity<Income>().HasOne(x => x.BankAccount).WithMany().OnDelete(DeleteBehavior.SetNull);
        b.Entity<CardPayment>().HasOne(x => x.BankAccount).WithMany().OnDelete(DeleteBehavior.SetNull);
        b.Entity<Repayment>().HasOne(x => x.BankAccount).WithMany().OnDelete(DeleteBehavior.SetNull);

        b.Entity<ExchangeRate>().HasIndex(x => new { x.UserId, x.Code }).IsUnique();
        b.Entity<SavedFilter>().HasIndex(x => new { x.UserId, x.Page }).IsUnique();
        b.Entity<InvestmentSnapshot>().HasIndex(x => new { x.UserId, x.Date }).IsUnique();
    }

    private void Owned<T>(ModelBuilder b) where T : class, IOwned
    {
        b.Entity<T>().HasQueryFilter(e => e.UserId == CurrentUserId);
        b.Entity<T>().HasIndex(e => e.UserId);
        b.Entity<T>().HasOne<AppUser>().WithMany().HasForeignKey(e => e.UserId).OnDelete(DeleteBehavior.Cascade);
    }

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        StampOwner();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        StampOwner();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    private void StampOwner()
    {
        foreach (var entry in ChangeTracker.Entries<IOwned>())
        {
            if (entry.State is EntityState.Unchanged or EntityState.Detached) continue;
            if (currentUser.Id is null) throw new InvalidOperationException("No signed-in user.");
            if (entry.State == EntityState.Added && entry.Entity.UserId == "") entry.Entity.UserId = currentUser.Id;
            if (entry.Entity.UserId != currentUser.Id) throw new InvalidOperationException("Record belongs to another user.");
        }
    }
}
