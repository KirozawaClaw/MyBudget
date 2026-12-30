using System.ComponentModel.DataAnnotations;
using BudgetPlan.Web.Data;
using BudgetPlan.Web.Models;
using BudgetPlan.Web.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace BudgetPlan.Web.Pages.Planned;

public class EditModel(AppDbContext db) : AppPageModel(db)
{
    public class InputModel
    {
        [Required, RegularExpression(@"\d{4}-\d{2}"), Display(Name = "Month")]
        public string Month { get; set; } = "";

        [Required, StringLength(100), Display(Name = "Name")]
        public string Name { get; set; } = "";

        [Required, Display(Name = "Category")]
        public int? CategoryId { get; set; }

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
        var p = await Db.PlannedExpenses.SingleOrDefaultAsync(x => x.Id == id);
        if (p is null) return NotFound();
        Input = new InputModel
        {
            Month = p.Month.ToString("yyyy-MM"), Name = p.Name, CategoryId = p.CategoryId,
            Amount = p.Amount, Currency = p.Currency
        };
        return Page();
    }

    public async Task<IActionResult> OnPostAsync(int? id)
    {
        var item = id is null ? new PlannedExpense() : await Db.PlannedExpenses.SingleOrDefaultAsync(x => x.Id == id);
        if (item is null) return NotFound();

        await ValidateCurrency(Input.Currency);
        if (!await Db.Categories.AnyAsync(c => c.Id == Input.CategoryId)) Error("Select a category.");
        if (!ModelState.IsValid) return Page();

        item.Month = Fmt.ParseMonth(Input.Month);
        item.Name = Input.Name.Trim();
        item.CategoryId = Input.CategoryId!.Value;
        item.Amount = Input.Amount!.Value;
        item.Currency = Input.Currency;
        if (id is null) Db.PlannedExpenses.Add(item);
        await Db.SaveChangesAsync();
        return RedirectToPage("Index", new { Month = item.Month.ToString("yyyy-MM") });
    }
}
