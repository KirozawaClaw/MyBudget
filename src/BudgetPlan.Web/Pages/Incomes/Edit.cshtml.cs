using System.ComponentModel.DataAnnotations;
using BudgetPlan.Web.Data;
using BudgetPlan.Web.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace BudgetPlan.Web.Pages.Incomes;

public class EditModel(AppDbContext db) : AppPageModel(db)
{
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

        [Display(Name = "Type")]
        public IncomeType Type { get; set; }

        [Display(Name = "Already received")]
        public bool Received { get; set; } = true;

        [Display(Name = "Deposit into account")]
        public int? BankAccountId { get; set; }
    }

    [BindProperty]
    public InputModel Input { get; set; } = new();

    public async Task<IActionResult> OnGetAsync(int? id)
    {
        if (id is null)
        {
            Input.Date = Today;
            Input.Currency = (await Queries.Rates()).Base;
            return Page();
        }
        var i = await Db.Incomes.SingleOrDefaultAsync(x => x.Id == id);
        if (i is null) return NotFound();
        Input = new InputModel
        {
            Date = i.Date, Amount = i.Amount, Currency = i.Currency, Description = i.Description,
            Type = i.Type, Received = i.Received, BankAccountId = i.BankAccountId
        };
        return Page();
    }

    public async Task<IActionResult> OnPostAsync(int? id)
    {
        var income = id is null ? new Income() : await Db.Incomes.SingleOrDefaultAsync(x => x.Id == id);
        if (income is null) return NotFound();

        await ValidateCurrency(Input.Currency);
        await ValidateAccount(Input.BankAccountId, Input.Currency);
        if (!ModelState.IsValid) return Page();

        if (id is not null) await Ledger.Post(income, -1);
        income.Date = Input.Date!.Value;
        income.Amount = Input.Amount!.Value;
        income.Currency = Input.Currency;
        income.Description = Input.Description.Trim();
        income.Type = Input.Type;
        income.Received = Input.Received;
        income.BankAccountId = Input.BankAccountId;
        if (id is null) Db.Incomes.Add(income);
        await Ledger.Post(income, 1);
        await Db.SaveChangesAsync();
        return RedirectToPage("Index", new { Month = income.Date.ToString("yyyy-MM") });
    }
}
