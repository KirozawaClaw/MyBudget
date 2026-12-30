using System.ComponentModel.DataAnnotations;
using BudgetPlan.Web.Data;
using BudgetPlan.Web.Models;
using BudgetPlan.Web.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace BudgetPlan.Web.Pages.Expenses;

public class EditModel(AppDbContext db) : AppPageModel(db)
{
    public class ShareInput
    {
        public int Id { get; set; }

        [StringLength(100), Display(Name = "Person")]
        public string? Person { get; set; }

        [Display(Name = "Owes")]
        public decimal? Amount { get; set; }
    }

    public class InputModel
    {
        [Required, Display(Name = "Date")]
        public DateOnly? Date { get; set; }

        [Required, Range(0.01, 999_999_999_999d), Display(Name = "Amount")]
        public decimal? Amount { get; set; }

        [Required, Display(Name = "Currency")]
        public string Currency { get; set; } = "";

        [Required, StringLength(200), Display(Name = "Description")]
        public string Description { get; set; } = "";

        [Required, Display(Name = "Category")]
        public int? CategoryId { get; set; }

        [Display(Name = "How it was paid")]
        public PaymentMethod Method { get; set; }

        [Display(Name = "Bank account")]
        public int? BankAccountId { get; set; }

        [Display(Name = "Credit card")]
        public int? CreditCardId { get; set; }

        public List<ShareInput> Shares { get; set; } = [];
    }

    [BindProperty]
    public InputModel Input { get; set; } = new();

    public bool IsSplit { get; private set; }

    public async Task<IActionResult> OnGetAsync(int? id, bool split)
    {
        if (id is null)
        {
            Input.Date = Today;
            Input.Currency = (await Queries.Rates()).Base;
            IsSplit = split;
            if (split) Input.Shares.Add(new ShareInput());
            return Page();
        }

        var e = await Load(id.Value);
        if (e is null) return NotFound();
        Input = new InputModel
        {
            Date = e.Date, Amount = e.Amount, Currency = e.Currency, Description = e.Description,
            CategoryId = e.CategoryId, Method = e.Method, BankAccountId = e.BankAccountId, CreditCardId = e.CreditCardId,
            Shares = e.Shares.OrderBy(s => s.Id)
                .Select(s => new ShareInput { Id = s.Id, Person = s.Person, Amount = s.Amount }).ToList()
        };
        IsSplit = e.Shares.Count > 0;
        return Page();
    }

    private Task<Expense?> Load(int id) =>
        Db.Expenses.Include(e => e.Shares).ThenInclude(s => s.Repayments).SingleOrDefaultAsync(e => e.Id == id);

    public async Task<IActionResult> OnPostAsync(int? id)
    {
        var expense = id is null ? new Expense() : await Load(id.Value);
        if (expense is null) return NotFound();

        var byCard = Input.Method == PaymentMethod.CreditCard;
        var cardId = byCard ? Input.CreditCardId : null;
        var accountId = Input.Method is PaymentMethod.DebitCard or PaymentMethod.BankTransfer ? Input.BankAccountId : null;

        await ValidateCurrency(Input.Currency);
        if (!await Db.Categories.AnyAsync(c => c.Id == Input.CategoryId)) Error("Select a category.");
        await ValidateAccount(accountId, Input.Currency);

        CreditCard? card = null;
        if (byCard)
        {
            card = await Db.CreditCards.SingleOrDefaultAsync(c => c.Id == cardId);
            if (card is null) Error("Select a credit card.");
            else if (card.Currency != Input.Currency)
                Error("The credit card uses {0}; the currency must match.", card.Currency);
        }

        var shares = Input.Shares.Where(s => !string.IsNullOrWhiteSpace(s.Person) || s.Amount is not null).ToList();
        ValidateShares(expense, shares);

        IsSplit = Input.Shares.Count > 0;
        if (!ModelState.IsValid) return Page();

        var reschedule = expense.DueDate is null || expense.Date != Input.Date || expense.CreditCardId != cardId;
        if (id is not null) await Ledger.Post(expense, -1);

        expense.Date = Input.Date!.Value;
        expense.Amount = Input.Amount!.Value;
        expense.Currency = Input.Currency;
        expense.Description = Input.Description.Trim();
        expense.CategoryId = Input.CategoryId!.Value;
        expense.Method = Input.Method;
        expense.BankAccountId = accountId;
        expense.CreditCardId = cardId;
        if (card is null) expense.DueDate = null;
        else if (reschedule) expense.DueDate = Billing.DueDate(expense.Date, card.PeriodStartDay, card.PaymentDay);

        foreach (var removed in expense.Shares.Where(s => shares.All(i => i.Id != s.Id)).ToList())
        {
            expense.Shares.Remove(removed);
            Db.LoanShares.Remove(removed);
        }
        foreach (var input in shares)
        {
            var share = input.Id == 0 ? null : expense.Shares.SingleOrDefault(s => s.Id == input.Id);
            if (share is null) expense.Shares.Add(share = new LoanShare());
            share.Person = input.Person!.Trim();
            share.Amount = input.Amount!.Value;
        }

        if (id is null) Db.Expenses.Add(expense);
        await Ledger.Post(expense, 1);
        await Db.SaveChangesAsync();
        return RedirectToPage("Index", new { Month = expense.Date.ToString("yyyy-MM") });
    }

    private void ValidateShares(Expense expense, List<ShareInput> shares)
    {
        if (shares.Any(s => string.IsNullOrWhiteSpace(s.Person) || s.Amount is null or <= 0))
            Error("Every person needs a name and an amount greater than zero.");
        if (shares.Sum(s => s.Amount ?? 0) > (Input.Amount ?? 0))
            Error("What others owe cannot exceed the total amount.");
        if (shares.Where(s => s.Id != 0).GroupBy(s => s.Id).Any(g => g.Count() > 1))
            Error("Every person needs a name and an amount greater than zero.");

        foreach (var existing in expense.Shares.Where(s => s.Repayments.Count > 0))
        {
            var input = shares.FirstOrDefault(s => s.Id == existing.Id);
            if (input is null || input.Amount < existing.Repaid)
                Error("{0} has already paid {1}; delete those payments before removing or reducing the share.",
                    existing.Person, existing.Repaid);
        }
        if (expense.Currency != Input.Currency && expense.Shares.Any(s => s.Repayments.Count > 0))
            Error("The currency cannot be changed because there are transactions.");
    }
}
