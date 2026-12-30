using System.ComponentModel.DataAnnotations;
using BudgetPlan.Web.Data;
using BudgetPlan.Web.Models;
using BudgetPlan.Web.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace BudgetPlan.Web.Pages.PlannedIncomes;

public class EditModel(AppDbContext db) : AppPageModel(db)
{
    public class InputModel
    {
        [Required, Display(Name = "Month")]
        public string Month { get; set; } = "";
        [Required, StringLength(100), Display(Name = "Name")]
        public string Name { get; set; } = "";
        [Display(Name = "Type")]
        public IncomeType Type { get; set; }
        [Required, Range(0.01, 999_999_999_999d), Display(Name = "Amount")]
        public decimal? Amount { get; set; }
        [Required, Display(Name = "Currency")]
        public string Currency { get; set; } = "";
    }

    [BindProperty]
    public InputModel Input { get; set; } = new();

    public async Task<IActionResult> OnGetAsync(int? id, string? month)
    {
        if (id is null)
        {
            Input.Month = Fmt.ParseMonth(month).ToString("yyyy-MM");
            Input.Currency = (await Queries.Rates()).Base;
            return Page();
        }
        var plan = await Db.PlannedIncomes.SingleOrDefaultAsync(p => p.Id == id);
        if (plan is null) return NotFound();
        Input = new InputModel { Month = plan.Month.ToString("yyyy-MM"), Name = plan.Name,
            Type = plan.Type, Amount = plan.Amount, Currency = plan.Currency };
        return Page();
    }

    public async Task<IActionResult> OnPostAsync(int? id)
    {
        var plan = id is null ? new PlannedIncome() : await Db.PlannedIncomes.SingleOrDefaultAsync(p => p.Id == id);
        if (plan is null) return NotFound();
        var validMonth = DateOnly.TryParseExact(Input.Month + "-01", "yyyy-MM-dd",
            System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var month)
            && month.Year is >= 1900 and <= 2199;
        if (!validMonth) Error("Enter a month between 1900 and 2199.");
        await ValidateCurrency(Input.Currency);
        if (!ModelState.IsValid) return Page();
        plan.Month = month;
        plan.Name = Input.Name.Trim();
        plan.Type = Input.Type;
        plan.Amount = Input.Amount!.Value;
        plan.Currency = Input.Currency;
        if (id is null) Db.PlannedIncomes.Add(plan);
        await Db.SaveChangesAsync();
        return RedirectToPage("Index", new { Month = Input.Month });
    }
}
