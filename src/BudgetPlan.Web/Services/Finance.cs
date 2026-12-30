using BudgetPlan.Web.Models;

namespace BudgetPlan.Web.Services;

public static class Billing
{
    public static DateOnly DayOfMonth(DateOnly month, int day) =>
        new(month.Year, month.Month, Math.Min(day, DateTime.DaysInMonth(month.Year, month.Month)));

    public static DateOnly FirstOfMonth(DateOnly date) => new(date.Year, date.Month, 1);

    /// <summary>Last day of the billing period that contains <paramref name="date"/>.</summary>
    public static DateOnly ClosingDate(DateOnly date, int periodStartDay)
    {
        var month = FirstOfMonth(date);
        var nextStart = DayOfMonth(month, periodStartDay);
        if (date >= nextStart) nextStart = DayOfMonth(month.AddMonths(1), periodStartDay);
        return nextStart.AddDays(-1);
    }

    /// <summary>First payment date on or after <paramref name="from"/>.</summary>
    public static DateOnly NextPaymentDate(DateOnly from, int paymentDay)
    {
        var date = DayOfMonth(from, paymentDay);
        return date >= from ? date : DayOfMonth(FirstOfMonth(from).AddMonths(1), paymentDay);
    }

    /// <summary>A charge is due on the first payment date after its billing period closes.</summary>
    public static DateOnly DueDate(DateOnly expenseDate, int periodStartDay, int paymentDay) =>
        NextPaymentDate(ClosingDate(expenseDate, periodStartDay).AddDays(1), paymentDay);
}

public record Statement(DateOnly DueDate, decimal Charged, decimal Paid)
{
    public decimal Outstanding => Charged - Paid;
}

public static class CardStatements
{
    /// <summary>Groups charges by due date and applies the payments to the oldest statements first.</summary>
    public static List<Statement> Build(IEnumerable<(DateOnly DueDate, decimal Amount)> charges, decimal totalPaid)
    {
        var result = new List<Statement>();
        foreach (var group in charges.GroupBy(c => c.DueDate).OrderBy(g => g.Key))
        {
            var charged = group.Sum(c => c.Amount);
            var paid = Math.Min(charged, totalPaid);
            totalPaid -= paid;
            result.Add(new Statement(group.Key, charged, paid));
        }
        return result;
    }

    public static decimal DueBy(IEnumerable<Statement> statements, DateOnly date) =>
        statements.Where(s => s.DueDate <= date).Sum(s => s.Outstanding);
}

public class RateTable(string baseCurrency, IReadOnlyDictionary<string, decimal> rates)
{
    public string Base { get; } = baseCurrency;

    public IEnumerable<string> Currencies => new[] { Base }.Concat(rates.Keys.Order());

    public decimal Rate(string code) =>
        code == Base ? 1m
        : rates.TryGetValue(code, out var rate) ? rate
        : throw new InvalidOperationException($"Missing exchange rate for {code}.");

    public decimal ToBase(decimal amount, string code) => Math.Round(amount * Rate(code), 2);
}

public static class Planning
{
    /// <summary>Per category, what is still to be spent; overspending in one category does not offset another.</summary>
    public static decimal Unpaid(IReadOnlyDictionary<int, decimal> planned, IReadOnlyDictionary<int, decimal> actual) =>
        planned.Sum(p => Math.Max(0, p.Value - actual.GetValueOrDefault(p.Key)));
}

public static class Investments
{
    public static DateOnly Maturity(InvestmentPlan plan) => plan.StartDate.AddMonths(plan.TermMonths);

    public static decimal ValueAt(InvestmentPlan plan, DateOnly date)
    {
        var end = Maturity(plan);
        if (date > end) date = end;
        if (date <= plan.StartDate) return plan.Principal;

        var rate = plan.AnnualRate / 100m;
        if (plan.Compounding == Compounding.Simple)
        {
            // A completed term earns exactly TermMonths/12 of the annual rate.
            var years = date == end ? plan.TermMonths / 12m : (date.DayNumber - plan.StartDate.DayNumber) / 365m;
            return Math.Round(plan.Principal * (1 + rate * years), 2);
        }

        var value = plan.Principal;
        for (var month = 1; month <= plan.TermMonths && plan.StartDate.AddMonths(month) <= date; month++)
            value *= 1 + rate / 12m;
        return Math.Round(value, 2);
    }
}
