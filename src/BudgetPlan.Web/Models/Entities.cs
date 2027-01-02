using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Identity;

namespace BudgetPlan.Web.Models;

public class AppUser : IdentityUser
{
    public string BaseCurrency { get; set; } = "USD";
    /// <summary>Percentage of the monthly salary the user wants to save.</summary>
    public int SavingsGoalPercent { get; set; } = 20;
}

public static class AppRoles
{
    public const string Administrator = "Administrator";
}

public interface IOwned
{
    string UserId { get; set; }
}

public abstract class Entity : IOwned
{
    public int Id { get; set; }
    public string UserId { get; set; } = "";
}

public class SavedFilter : Entity
{
    public string Page { get; set; } = "";
    public DateOnly Month { get; set; }
    public int Months { get; set; } = 12;
    public int? CategoryId { get; set; }
}

public enum AccountType { Checking, Savings }
public enum SavingsActivityType { Deposit, Withdrawal, Dividend }
public enum PaymentMethod { Cash, DebitCard, CreditCard, BankTransfer, Other }
public enum IncomeType { Salary, Freelance, Sale, InvestmentReturn, Gift, Other }
public enum Compounding { Simple, Monthly }
public enum PriceSource { Manual, Online }

public class Bank : Entity
{
    public string Name { get; set; } = "";
}

public class BankAccount : Entity
{
    public string Name { get; set; } = "";
    public int BankId { get; set; }
    public Bank? Bank { get; set; }
    public AccountType Type { get; set; }
    public string Currency { get; set; } = "";
    [ConcurrencyCheck]
    public decimal Balance { get; set; }
    public bool IncludeInAvailable { get; set; } = true;
}

public class SavingsActivity : Entity
{
    public int SavingsAccountId { get; set; }
    public BankAccount? SavingsAccount { get; set; }
    public int? TransferAccountId { get; set; }
    public BankAccount? TransferAccount { get; set; }
    public DateOnly Date { get; set; }
    public decimal Amount { get; set; }
    public string Currency { get; set; } = "";
    public string Description { get; set; } = "";
    public SavingsActivityType Type { get; set; }
}

public class CreditCard : Entity
{
    public string Name { get; set; } = "";
    public int BankId { get; set; }
    public Bank? Bank { get; set; }
    public string Currency { get; set; } = "";
    /// <summary>First day of the billing period; the period closes the day before it, one month later.</summary>
    public int PeriodStartDay { get; set; } = 1;
    public int PaymentDay { get; set; } = 1;
    public decimal? CreditLimit { get; set; }
}

public class CardPayment : Entity
{
    public int CreditCardId { get; set; }
    public CreditCard? CreditCard { get; set; }
    public DateOnly Date { get; set; }
    public decimal Amount { get; set; }
    public int? BankAccountId { get; set; }
    public BankAccount? BankAccount { get; set; }
}

public class Category : Entity
{
    public string Name { get; set; } = "";
}

public class Expense : Entity
{
    public DateOnly Date { get; set; }
    public decimal Amount { get; set; }
    public string Currency { get; set; } = "";
    public string Description { get; set; } = "";
    public int CategoryId { get; set; }
    public Category? Category { get; set; }
    public PaymentMethod Method { get; set; }
    public int? BankAccountId { get; set; }
    public BankAccount? BankAccount { get; set; }
    public int? CreditCardId { get; set; }
    public CreditCard? CreditCard { get; set; }
    /// <summary>Card payment date on which this charge is due.</summary>
    public DateOnly? DueDate { get; set; }
    public List<LoanShare> Shares { get; set; } = [];

    /// <summary>The user's own spending: money lent to others is not an expense. Requires Shares to be loaded.</summary>
    public decimal OwnAmount => Amount - Shares.Sum(s => s.Amount);
}

public class LoanShare : Entity
{
    public int ExpenseId { get; set; }
    public Expense? Expense { get; set; }
    public string Person { get; set; } = "";
    public decimal Amount { get; set; }
    public List<Repayment> Repayments { get; set; } = [];

    public decimal Repaid => Repayments.Sum(r => r.Amount);
    public decimal Outstanding => Amount - Repaid;
}

public class Repayment : Entity
{
    public int LoanShareId { get; set; }
    public LoanShare? LoanShare { get; set; }
    public DateOnly Date { get; set; }
    public decimal Amount { get; set; }
    public int? BankAccountId { get; set; }
    public BankAccount? BankAccount { get; set; }
}

public class Income : Entity
{
    public DateOnly Date { get; set; }
    public decimal Amount { get; set; }
    public string Currency { get; set; } = "";
    public string Description { get; set; } = "";
    public IncomeType Type { get; set; }
    /// <summary>False while the income is only expected.</summary>
    public bool Received { get; set; } = true;
    public int? BankAccountId { get; set; }
    public BankAccount? BankAccount { get; set; }
}

public class PlannedExpense : Entity
{
    /// <summary>Always the first day of the month.</summary>
    public DateOnly Month { get; set; }
    public string Name { get; set; } = "";
    public int CategoryId { get; set; }
    public Category? Category { get; set; }
    public decimal Amount { get; set; }
    public string Currency { get; set; } = "";
}

public class PlannedIncome : Entity
{
    public DateOnly Month { get; set; }
    public string Name { get; set; } = "";
    public IncomeType Type { get; set; }
    public decimal Amount { get; set; }
    public string Currency { get; set; } = "";
}

public class ExchangeRate : Entity
{
    public string Code { get; set; } = "";
    /// <summary>Value of one unit of this currency in the user's base currency.</summary>
    public decimal Rate { get; set; }
}

public class Institution : Entity
{
    public string Name { get; set; } = "";
    public string Currency { get; set; } = "";
    /// <summary>Available money at the institution, not counting plans or stocks.</summary>
    public decimal Balance { get; set; }
    public List<InvestmentPlan> Plans { get; set; } = [];
    public List<StockHolding> Stocks { get; set; } = [];
}

public class InvestmentPlan : Entity
{
    public int InstitutionId { get; set; }
    public Institution? Institution { get; set; }
    public string Name { get; set; } = "";
    public decimal Principal { get; set; }
    public DateOnly StartDate { get; set; }
    public int TermMonths { get; set; }
    /// <summary>Annual rate in percent.</summary>
    public decimal AnnualRate { get; set; }
    public Compounding Compounding { get; set; }
}

public class StockHolding : Entity
{
    public int InstitutionId { get; set; }
    public Institution? Institution { get; set; }
    public string Symbol { get; set; } = "";
    public string Name { get; set; } = "";
    public decimal Quantity { get; set; }
    public decimal AverageCost { get; set; }
    public string Currency { get; set; } = "";
    public PriceSource PriceSource { get; set; }
    public decimal CurrentPrice { get; set; }
    public DateTime? PriceUpdatedAt { get; set; }
}

public class InvestmentSnapshot : Entity
{
    public DateOnly Date { get; set; }
    public decimal Value { get; set; }
    public string Currency { get; set; } = "";
}
