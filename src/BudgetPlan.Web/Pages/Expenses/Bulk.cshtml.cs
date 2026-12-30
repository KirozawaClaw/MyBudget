using BudgetPlan.Web.Data;
using BudgetPlan.Web.Models;
using BudgetPlan.Web.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace BudgetPlan.Web.Pages.Expenses;

public class BulkModel(AppDbContext db) : AppPageModel(db)
{
    [BindProperty(SupportsGet = true)]
    public int[] Ids { get; set; } = [];
    [BindProperty]
    public DateOnly? Date { get; set; }
    [BindProperty]
    public int? CategoryId { get; set; }
    [BindProperty]
    public bool ChangePayment { get; set; }
    [BindProperty]
    public PaymentMethod Method { get; set; }
    [BindProperty]
    public int? BankAccountId { get; set; }
    [BindProperty]
    public int? CreditCardId { get; set; }

    public List<Expense> Items { get; private set; } = [];

    private async Task<IActionResult?> Load()
    {
        Ids = Ids.Distinct().ToArray();
        if (Ids.Length is < 1 or > 1000)
        {
            ErrorMessage = L["Select between 1 and 1,000 transactions."];
            return RedirectToPage("Index");
        }
        Items = await Db.Expenses.Include(e => e.Shares).ThenInclude(s => s.Repayments)
            .Where(e => Ids.Contains(e.Id)).ToListAsync();
        return Items.Count == Ids.Length ? null : NotFound();
    }

    public async Task<IActionResult> OnGetAsync() => await Load() ?? Page();

    public async Task<IActionResult> OnPostAsync()
    {
        if (await Load() is { } result) return result;
        if (Date is null && CategoryId is null && !ChangePayment) Error("Choose at least one change.");
        if (Date is { Year: < 1900 or > 2199 }) Error("Enter a date between 1900 and 2199.");
        if (CategoryId is not null && !await Db.Categories.AnyAsync(c => c.Id == CategoryId)) Error("Select a category.");
        var cards = await Db.CreditCards.ToDictionaryAsync(c => c.Id);
        foreach (var expense in Items)
        {
            var method = ChangePayment ? Method : expense.Method;
            var accountId = ChangePayment ? (method is PaymentMethod.DebitCard or PaymentMethod.BankTransfer ? BankAccountId : null) : expense.BankAccountId;
            var cardId = ChangePayment ? (method == PaymentMethod.CreditCard ? CreditCardId : null) : expense.CreditCardId;
            await ValidateAccount(accountId, expense.Currency);
            if (method == PaymentMethod.CreditCard && (ChangePayment || Date is not null))
            {
                if (cardId is null || !cards.TryGetValue(cardId.Value, out var card)) Error("Select a credit card.");
                else if (card.Currency != expense.Currency)
                    Error("The credit card uses {0}; the currency must match.", card.Currency);
            }
        }
        if (!ModelState.IsValid) return Page();

        foreach (var expense in Items)
        {
            if (ChangePayment) await Ledger.Post(expense, -1);
            if (CategoryId is int category) expense.CategoryId = category;
            if (Date is DateOnly date) expense.Date = date;
            if (ChangePayment)
            {
                expense.Method = Method;
                expense.BankAccountId = Method is PaymentMethod.DebitCard or PaymentMethod.BankTransfer ? BankAccountId : null;
                expense.CreditCardId = Method == PaymentMethod.CreditCard ? CreditCardId : null;
                await Ledger.Post(expense, 1);
            }
            if (ChangePayment || Date is not null)
                expense.DueDate = expense.CreditCardId is int cardId
                    ? Billing.DueDate(expense.Date, cards[cardId].PeriodStartDay, cards[cardId].PaymentDay) : null;
        }
        await Db.SaveChangesAsync();
        Message = L["Updated {0} transactions.", Items.Count];
        return RedirectToPage("Index");
    }

    public async Task<IActionResult> OnPostDeleteAsync()
    {
        if (await Load() is { } result) return result;
        if (!ModelState.IsValid) return Page();
        foreach (var expense in Items)
        {
            await Ledger.Post(expense, -1);
            foreach (var repayment in expense.Shares.SelectMany(s => s.Repayments)) await Ledger.Post(repayment, -1);
        }
        Db.Expenses.RemoveRange(Items);
        await Db.SaveChangesAsync();
        Message = L["Deleted {0} transactions.", Items.Count];
        return RedirectToPage("Index");
    }
}
