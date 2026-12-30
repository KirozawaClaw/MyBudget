using BudgetPlan.Web.Models;
using BudgetPlan.Web.Services;

namespace BudgetPlan.Tests;

public class FinanceTests
{
    private static DateOnly D(string value) => DateOnly.Parse(value, System.Globalization.CultureInfo.InvariantCulture);

    [Theory]
    // Period 15th..14th, paid on the 1st.
    [InlineData("2025-01-15", 15, 1, "2025-03-01")]
    [InlineData("2025-02-14", 15, 1, "2025-03-01")]
    [InlineData("2025-02-15", 15, 1, "2025-04-01")]
    // Payment day later in the month the period closes.
    [InlineData("2025-03-03", 6, 25, "2025-03-25")]
    // Days past the end of a month are clamped.
    [InlineData("2025-02-27", 31, 31, "2025-02-28")]
    [InlineData("2025-02-28", 31, 31, "2025-03-31")]
    [InlineData("2025-12-20", 15, 1, "2026-02-01")]
    public void DueDate(string expense, int startDay, int paymentDay, string due) =>
        Assert.Equal(D(due), Billing.DueDate(D(expense), startDay, paymentDay));

    [Fact]
    public void PaymentsSettleOldestStatementsFirst()
    {
        var statements = CardStatements.Build(
            [(D("2025-04-01"), 50m), (D("2025-03-01"), 100m), (D("2025-03-01"), 20m)], 130m);

        Assert.Equal([0m, 40m], statements.Select(s => s.Outstanding));
        Assert.Equal(0m, CardStatements.DueBy(statements, D("2025-03-01")));
        Assert.Equal(40m, CardStatements.DueBy(statements, D("2025-04-01")));
    }

    [Fact]
    public void OverspendingDoesNotOffsetOtherPlannedCategories() =>
        Assert.Equal(70m, Planning.Unpaid(
            new Dictionary<int, decimal> { [1] = 100, [2] = 50 },
            new Dictionary<int, decimal> { [1] = 30, [2] = 80, [3] = 10 }));

    [Theory]
    [InlineData(Compounding.Simple, "2026-01-01", 1120)]
    [InlineData(Compounding.Simple, "2030-01-01", 1120)]
    [InlineData(Compounding.Monthly, "2026-01-01", 1126.83)]
    [InlineData(Compounding.Monthly, "2025-02-01", 1010)]
    [InlineData(Compounding.Monthly, "2024-12-01", 1000)]
    public void PlanValue(Compounding compounding, string date, double expected)
    {
        var plan = new InvestmentPlan
        {
            Principal = 1000, AnnualRate = 12, TermMonths = 12, StartDate = D("2025-01-01"), Compounding = compounding
        };
        Assert.Equal((decimal)expected, Investments.ValueAt(plan, D(date)));
    }
}
