using BudgetPlan.Web.Data;
using BudgetPlan.Web.Models;
using BudgetPlan.Web.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace BudgetPlan.Web.Pages.Cards;

public record CardRow(CreditCard Card, DateOnly NextPayment, decimal Due, decimal Outstanding);

public class IndexModel(AppDbContext db) : AppPageModel(db)
{
    public List<CardRow> Items { get; } = [];

    public async Task OnGetAsync()
    {
        foreach (var card in await Db.CreditCards.Include(c => c.Bank).OrderBy(c => c.Name).ToListAsync())
        {
            var next = Billing.NextPaymentDate(Today, card.PaymentDay);
            var statements = await Queries.Statements(card.Id);
            Items.Add(new CardRow(card, next, CardStatements.DueBy(statements, next), statements.Sum(s => s.Outstanding)));
        }
    }

    public async Task<IActionResult> OnPostDeleteAsync(int id)
    {
        var card = await Db.CreditCards.SingleOrDefaultAsync(c => c.Id == id);
        if (card is null) return NotFound();
        // Its expenses stay in the history without a card; its payment records are removed with it.
        foreach (var expense in await Db.Expenses.Where(e => e.CreditCardId == id).ToListAsync())
        {
            expense.CreditCardId = null;
            expense.DueDate = null;
        }
        Db.CreditCards.Remove(card);
        await Db.SaveChangesAsync();
        return RedirectToPage();
    }
}
