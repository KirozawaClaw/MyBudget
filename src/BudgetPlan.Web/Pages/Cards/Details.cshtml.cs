using BudgetPlan.Web.Data;
using BudgetPlan.Web.Models;
using BudgetPlan.Web.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace BudgetPlan.Web.Pages.Cards;

public class DetailsModel(AppDbContext db) : AppPageModel(db)
{
    public CreditCard Card { get; private set; } = null!;
    public List<Statement> Statements { get; private set; } = [];
    public List<Expense> Charges { get; private set; } = [];
    public List<CardPayment> Payments { get; private set; } = [];
    public decimal DueNext { get; private set; }

    public async Task<IActionResult> OnGetAsync(int id)
    {
        var card = await Db.CreditCards.Include(c => c.Bank).SingleOrDefaultAsync(c => c.Id == id);
        if (card is null) return NotFound();
        Card = card;
        Statements = await Queries.Statements(id);
        DueNext = CardStatements.DueBy(Statements, Billing.NextPaymentDate(Today, card.PaymentDay));
        Charges = await Db.Expenses.Where(e => e.CreditCardId == id)
            .OrderByDescending(e => e.Date).Take(100).ToListAsync();
        Payments = await Db.CardPayments.Include(p => p.BankAccount).Where(p => p.CreditCardId == id)
            .OrderByDescending(p => p.Date).ToListAsync();
        return Page();
    }

    public async Task<IActionResult> OnPostPayAsync(int id, DateOnly? date, decimal amount, int? bankAccountId)
    {
        var card = await Db.CreditCards.SingleOrDefaultAsync(c => c.Id == id);
        if (card is null) return NotFound();

        await ValidateAccount(bankAccountId, card.Currency);
        var owed = (await Queries.Statements(id)).Sum(s => s.Outstanding);
        if (date is null || amount <= 0 || amount > owed) Error("Enter a date and an amount no larger than what is owed.");
        if (!ModelState.IsValid)
        {
            ErrorMessage = string.Join(" ", ModelState.Values.SelectMany(v => v.Errors).Select(e => e.ErrorMessage));
            return RedirectToPage(new { id });
        }

        var payment = new CardPayment { CreditCardId = id, Date = date!.Value, Amount = amount, BankAccountId = bankAccountId };
        Db.CardPayments.Add(payment);
        await Ledger.Post(payment, 1);
        await Db.SaveChangesAsync();
        return RedirectToPage(new { id });
    }

    public async Task<IActionResult> OnPostDeleteAsync(int id)
    {
        var payment = await Db.CardPayments.SingleOrDefaultAsync(p => p.Id == id);
        if (payment is null) return NotFound();
        await Ledger.Post(payment, -1);
        Db.CardPayments.Remove(payment);
        await Db.SaveChangesAsync();
        return RedirectToPage(new { id = payment.CreditCardId });
    }
}
