using System.ComponentModel.DataAnnotations;
using BudgetPlan.Web.Data;
using BudgetPlan.Web.Models;
using BudgetPlan.Web.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace BudgetPlan.Web.Pages.Cards;

public class EditModel(AppDbContext db) : AppPageModel(db)
{
    public class InputModel
    {
        [Required, StringLength(100), Display(Name = "Name")]
        public string Name { get; set; } = "";

        [Required, Display(Name = "Bank")]
        public int? BankId { get; set; }

        [Required, Display(Name = "Currency")]
        public string Currency { get; set; } = "";

        [Range(1, 31), Display(Name = "Billing period starts on day")]
        public int PeriodStartDay { get; set; } = 1;

        [Range(1, 31), Display(Name = "Payment due day")]
        public int PaymentDay { get; set; } = 1;

        [Range(0d, 999_999_999_999d), Display(Name = "Credit limit")]
        public decimal? CreditLimit { get; set; }
    }

    [BindProperty]
    public InputModel Input { get; set; } = new();

    public async Task<IActionResult> OnGetAsync(int? id)
    {
        if (id is null)
        {
            Input.Currency = (await Queries.Rates()).Base;
            return Page();
        }
        var c = await Db.CreditCards.SingleOrDefaultAsync(x => x.Id == id);
        if (c is null) return NotFound();
        Input = new InputModel
        {
            Name = c.Name, BankId = c.BankId, Currency = c.Currency, PeriodStartDay = c.PeriodStartDay,
            PaymentDay = c.PaymentDay, CreditLimit = c.CreditLimit
        };
        return Page();
    }

    public async Task<IActionResult> OnPostAsync(int? id)
    {
        var card = id is null ? new CreditCard() : await Db.CreditCards.SingleOrDefaultAsync(x => x.Id == id);
        if (card is null) return NotFound();

        await ValidateCurrency(Input.Currency);
        if (!await Db.Banks.AnyAsync(b => b.Id == Input.BankId)) Error("Select a bank.");
        if (id is not null && card.Currency != Input.Currency
            && (await Db.Expenses.AnyAsync(x => x.CreditCardId == id)
                || await Db.CardPayments.AnyAsync(x => x.CreditCardId == id)))
            Error("The currency cannot be changed because there are transactions.");
        if (!ModelState.IsValid) return Page();

        var cycleChanged = id is not null
            && (card.PeriodStartDay != Input.PeriodStartDay || card.PaymentDay != Input.PaymentDay);

        card.Name = Input.Name.Trim();
        card.BankId = Input.BankId!.Value;
        card.Currency = Input.Currency;
        card.PeriodStartDay = Input.PeriodStartDay;
        card.PaymentDay = Input.PaymentDay;
        card.CreditLimit = Input.CreditLimit;
        if (id is null) Db.CreditCards.Add(card);

        if (cycleChanged)
        {
            // Past statements keep their dates; only charges not yet due move to the new cycle.
            var today = Today;
            foreach (var e in await Db.Expenses.Where(e => e.CreditCardId == id && e.DueDate >= today).ToListAsync())
                e.DueDate = Billing.DueDate(e.Date, card.PeriodStartDay, card.PaymentDay);
        }

        await Db.SaveChangesAsync();
        return RedirectToPage("Index");
    }
}
