using BudgetPlan.Web.Data;
using BudgetPlan.Web.Models;
using Microsoft.EntityFrameworkCore;

namespace BudgetPlan.Web.Services;

public record CardDue(CreditCard Card, DateOnly PaymentDate, decimal Amount, decimal AmountInBase);

public record Summary(
    string Currency,
    DateOnly NextPaymentDate,
    decimal Cash,
    IReadOnlyList<CardDue> Cards,
    decimal UnpaidPlanned,
    decimal ExpectedBeforePayment,
    decimal IncomeThisMonth,
    decimal LentOutstanding)
{
    public IReadOnlyList<CardDue> FutureCards { get; init; } = [];
    public decimal CardsDue => Cards.Sum(c => c.AmountInBase);
    public decimal AvailableAfterCards => Cash - CardsDue;
    public decimal AvailableAfterPlanned => AvailableAfterCards - UnpaidPlanned;
    public decimal AvailableWithIncome => AvailableAfterPlanned + ExpectedBeforePayment;
}

/// <summary>How much of this month's salary can be spent and saved.</summary>
public record MonthPlan(
    int GoalPercent,
    decimal PlannedSalary,
    decimal RecordedSalary,
    decimal ReceivedSalary,
    decimal OtherIncome,
    decimal PaidDirectly,
    decimal CardDueThisMonth,
    decimal CardDueLater,
    decimal UnpaidPlanned,
    int DaysLeft)
{
    public decimal Spent => PaidDirectly + CardDueThisMonth + CardDueLater;
    /// <summary>Partial pay checks must not shrink the month, and a higher actual salary counts.</summary>
    public decimal Salary => Math.Max(PlannedSalary, RecordedSalary);
    public decimal PendingSalary => RecordedSalary - ReceivedSalary;
    public decimal SavingsGoal => Math.Round(Salary * GoalPercent / 100, 2);
    public decimal SpendingLimit => Salary - SavingsGoal;
    public decimal FreeToSpend => SpendingLimit - Spent - UnpaidPlanned;
    public decimal PerDay => Math.Floor(Math.Max(FreeToSpend, 0) / DaysLeft * 100) / 100;
    public decimal ProjectedSavings => Salary - Spent - UnpaidPlanned;
}

public record SavingsMonth(DateOnly Month, decimal Deposits, decimal Withdrawals, decimal Dividends)
{
    public decimal NetAdded => Deposits - Withdrawals + Dividends;
}

public record SavingsReport(string Currency, decimal Balance, List<SavingsMonth> Months);

public record CategoryComparison(int CategoryId, string Category, decimal Planned, decimal Actual)
{
    public decimal Difference => Planned - Actual;
}

public record MonthlySeries(string Category, decimal[] Amounts);
public record IncomeComparison(IncomeType Type, decimal Planned, decimal Received);

public class BudgetQueries(AppDbContext db, ICurrentUser currentUser)
{
    public async Task<List<IncomeComparison>> CompareIncome(DateOnly month)
    {
        month = Billing.FirstOfMonth(month);
        var to = month.AddMonths(1);
        var rates = await Rates();
        var plans = await db.PlannedIncomes.AsNoTracking().Where(p => p.Month == month).ToListAsync();
        var incomes = await db.Incomes.AsNoTracking().Where(i => i.Received && i.Date >= month && i.Date < to).ToListAsync();
        return plans.Select(p => p.Type).Union(incomes.Select(i => i.Type)).OrderBy(t => t)
            .Select(type => new IncomeComparison(type,
                plans.Where(p => p.Type == type).Sum(p => rates.ToBase(p.Amount, p.Currency)),
                incomes.Where(i => i.Type == type).Sum(i => rates.ToBase(i.Amount, i.Currency)))).ToList();
    }

    public async Task<MonthPlan> PlanMonth(DateOnly today, Summary summary)
    {
        var month = Billing.FirstOfMonth(today);
        var to = month.AddMonths(1);
        var rates = await Rates();
        var goal = await db.Users.AsNoTracking().Where(u => u.Id == currentUser.Id).Select(u => u.SavingsGoalPercent).SingleAsync();
        var planned = (await db.PlannedIncomes.AsNoTracking().Where(p => p.Month == month && p.Type == IncomeType.Salary).ToListAsync())
            .Sum(p => rates.ToBase(p.Amount, p.Currency));
        var salaries = await db.Incomes.AsNoTracking()
            .Where(i => i.Type == IncomeType.Salary && i.Date >= month && i.Date < to).ToListAsync();
        var recorded = salaries.Sum(i => rates.ToBase(i.Amount, i.Currency));
        var received = salaries.Where(i => i.Received).Sum(i => rates.ToBase(i.Amount, i.Currency));

        // Card purchases count from the payment date: this month's statement and every upcoming one,
        // no matter when they were bought.
        var expenses = await db.Expenses.AsNoTracking().Include(e => e.Shares)
            .Where(e => e.Date < to && (e.DueDate == null ? e.Date >= month : e.DueDate >= month)).ToListAsync();
        decimal Own(Func<Expense, bool> filter) => expenses.Where(filter).Sum(e => rates.ToBase(e.OwnAmount, e.Currency));

        return new MonthPlan(goal, planned, recorded, received, summary.IncomeThisMonth - recorded,
            Own(e => e.DueDate == null), Own(e => e.DueDate < to), Own(e => e.DueDate >= to),
            summary.UnpaidPlanned, DateTime.DaysInMonth(today.Year, today.Month) - today.Day + 1);
    }

    public async Task<SavingsReport> Savings(DateOnly lastMonth, int months)
    {
        var rates = await Rates();
        lastMonth = Billing.FirstOfMonth(lastMonth);
        var first = lastMonth.AddMonths(1 - months);
        var to = lastMonth.AddMonths(1);
        var accounts = await db.BankAccounts.AsNoTracking().Where(a => a.Type == AccountType.Savings).ToListAsync();
        var activities = await db.SavingsActivities.AsNoTracking().Where(a => a.Date >= first && a.Date < to).ToListAsync();
        var monthly = Enumerable.Range(0, months).Select(index =>
        {
            var month = first.AddMonths(index);
            var rows = activities.Where(a => Billing.FirstOfMonth(a.Date) == month).ToList();
            decimal Total(SavingsActivityType type) =>
                rows.Where(a => a.Type == type).Sum(a => rates.ToBase(a.Amount, a.Currency));
            return new SavingsMonth(month, Total(SavingsActivityType.Deposit),
                Total(SavingsActivityType.Withdrawal), Total(SavingsActivityType.Dividend));
        }).ToList();
        return new SavingsReport(rates.Base, accounts.Sum(a => rates.ToBase(a.Balance, a.Currency)), monthly);
    }

    public async Task<RateTable> Rates()
    {
        var user = await db.Users.AsNoTracking().SingleAsync(u => u.Id == currentUser.Id);
        var rates = await db.ExchangeRates.AsNoTracking().ToDictionaryAsync(r => r.Code, r => r.Rate);
        return new RateTable(user.BaseCurrency, rates);
    }

    public async Task<List<Statement>> Statements(int cardId)
    {
        var charges = await db.Expenses.AsNoTracking()
            .Where(e => e.CreditCardId == cardId && e.DueDate != null)
            .Select(e => new { e.DueDate, e.Amount }).ToListAsync();
        var paid = await db.CardPayments.AsNoTracking()
            .Where(p => p.CreditCardId == cardId).Select(p => p.Amount).ToListAsync();
        return CardStatements.Build(charges.Select(c => (c.DueDate!.Value, c.Amount)), paid.Sum());
    }

    /// <summary>The user's own spending in [from, to), converted to the base currency.</summary>
    private async Task<List<(DateOnly Date, int CategoryId, decimal Amount)>> Spending(DateOnly from, DateOnly to, RateTable rates)
    {
        var expenses = await db.Expenses.AsNoTracking().Include(e => e.Shares)
            .Where(e => e.Date >= from && e.Date < to).ToListAsync();
        return expenses.Select(e => (e.Date, e.CategoryId, rates.ToBase(e.OwnAmount, e.Currency))).ToList();
    }

    public async Task<List<CategoryComparison>> Compare(DateOnly month)
    {
        var rates = await Rates();
        month = Billing.FirstOfMonth(month);
        var planned = (await db.PlannedExpenses.AsNoTracking().Where(p => p.Month == month).ToListAsync())
            .GroupBy(p => p.CategoryId).ToDictionary(g => g.Key, g => g.Sum(p => rates.ToBase(p.Amount, p.Currency)));
        var actual = (await Spending(month, month.AddMonths(1), rates))
            .GroupBy(s => s.CategoryId).ToDictionary(g => g.Key, g => g.Sum(s => s.Amount));
        var names = await db.Categories.AsNoTracking().ToDictionaryAsync(c => c.Id, c => c.Name);
        return planned.Keys.Union(actual.Keys)
            .Select(id => new CategoryComparison(id, names[id], planned.GetValueOrDefault(id), actual.GetValueOrDefault(id)))
            .Where(c => c.Planned != 0 || c.Actual != 0)
            .OrderBy(c => c.Category).ToList();
    }

    /// <summary>Spending per category for the <paramref name="months"/> months ending at <paramref name="lastMonth"/>.</summary>
    public async Task<List<MonthlySeries>> Monthly(DateOnly lastMonth, int months, int? categoryId)
    {
        var rates = await Rates();
        var first = Billing.FirstOfMonth(lastMonth).AddMonths(1 - months);
        var spending = await Spending(first, first.AddMonths(months), rates);
        var names = await db.Categories.AsNoTracking().ToDictionaryAsync(c => c.Id, c => c.Name);
        return spending
            .Where(s => (categoryId == null || s.CategoryId == categoryId) && s.Amount != 0)
            .GroupBy(s => s.CategoryId)
            .Select(g => new MonthlySeries(names[g.Key], Enumerable.Range(0, months)
                .Select(i => g.Where(s => Billing.FirstOfMonth(s.Date) == first.AddMonths(i)).Sum(s => s.Amount))
                .ToArray()))
            .OrderBy(s => s.Category).ToList();
    }

    public async Task<Summary> Summarize(DateOnly today)
    {
        var rates = await Rates();
        var month = Billing.FirstOfMonth(today);

        var cash = (await db.BankAccounts.AsNoTracking().Where(a => a.IncludeInAvailable).ToListAsync())
            .Sum(a => rates.ToBase(a.Balance, a.Currency));

        var cards = new List<CardDue>();
        var futureCards = new List<CardDue>();
        foreach (var card in await db.CreditCards.AsNoTracking().OrderBy(c => c.Name).ToListAsync())
        {
            var paymentDate = Billing.NextPaymentDate(today, card.PaymentDay);
            var statements = await Statements(card.Id);
            var due = CardStatements.DueBy(statements, paymentDate);
            var next = new CardDue(card, paymentDate, due, rates.ToBase(due, card.Currency));
            cards.Add(next);
            futureCards.Add(next);
            futureCards.AddRange(statements.Where(s => s.DueDate > paymentDate && s.Outstanding > 0)
                .Select(s => new CardDue(card, s.DueDate, s.Outstanding, rates.ToBase(s.Outstanding, card.Currency))));
        }
        var nextPayment = cards.Count > 0 ? cards.Min(c => c.PaymentDate) : month.AddMonths(1).AddDays(-1);

        var comparison = await Compare(month);
        var unpaid = Planning.Unpaid(
            comparison.ToDictionary(c => c.CategoryId, c => c.Planned),
            comparison.ToDictionary(c => c.CategoryId, c => c.Actual));

        var expected = (await db.Incomes.AsNoTracking().Where(i => !i.Received && i.Date <= nextPayment).ToListAsync())
            .Sum(i => rates.ToBase(i.Amount, i.Currency));

        var monthEnd = month.AddMonths(1);
        var incomes = await db.Incomes.AsNoTracking().Where(i => i.Date >= month && i.Date < monthEnd).ToListAsync();

        var shares = await db.LoanShares.AsNoTracking().Include(s => s.Repayments).Include(s => s.Expense).ToListAsync();

        return new Summary(
            rates.Base,
            nextPayment,
            cash,
            cards,
            unpaid,
            expected,
            incomes.Sum(i => rates.ToBase(i.Amount, i.Currency)),
            shares.Sum(s => rates.ToBase(s.Outstanding, s.Expense!.Currency)))
        {
            FutureCards = futureCards.OrderBy(c => c.PaymentDate).ThenBy(c => c.Card.Name).ToList()
        };
    }

    public async Task<(List<Institution> Institutions, RateTable Rates, decimal Total)> Portfolio(DateOnly today)
    {
        var rates = await Rates();
        var institutions = await db.Institutions.AsNoTracking()
            .Include(i => i.Plans).Include(i => i.Stocks).OrderBy(i => i.Name).ToListAsync();
        var total = institutions.Sum(i => Value(i, today, rates));
        return (institutions, rates, total);
    }

    public static decimal Value(Institution i, DateOnly today, RateTable rates) =>
        rates.ToBase(i.Balance, i.Currency)
        + i.Plans.Where(p => p.StartDate <= today).Sum(p => rates.ToBase(Investments.ValueAt(p, today), i.Currency))
        + i.Stocks.Sum(s => rates.ToBase(s.Quantity * s.CurrentPrice, s.Currency));

    /// <summary>Records today's portfolio value so its evolution can be charted.</summary>
    public async Task Snapshot(DateOnly today)
    {
        var (institutions, rates, total) = await Portfolio(today);
        var snapshot = await db.InvestmentSnapshots.SingleOrDefaultAsync(s => s.Date == today);
        if (snapshot is null)
        {
            if (institutions.Count == 0) return;
            db.InvestmentSnapshots.Add(snapshot = new InvestmentSnapshot { Date = today });
        }
        snapshot.Value = total;
        snapshot.Currency = rates.Base;
        await db.SaveChangesAsync();
    }
}
