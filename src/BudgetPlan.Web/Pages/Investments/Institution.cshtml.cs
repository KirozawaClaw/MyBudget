using System.ComponentModel.DataAnnotations;
using BudgetPlan.Web.Data;
using BudgetPlan.Web.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace BudgetPlan.Web.Pages.Investments;

public class InstitutionModel(AppDbContext db) : AppPageModel(db)
{
    public class InputModel
    {
        [Required, StringLength(100), Display(Name = "Name")]
        public string Name { get; set; } = "";

        [Required, Display(Name = "Currency")]
        public string Currency { get; set; } = "";

        [Range(0d, 999_999_999_999d), Display(Name = "Available balance")]
        public decimal Balance { get; set; }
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
        var i = await Db.Institutions.SingleOrDefaultAsync(x => x.Id == id);
        if (i is null) return NotFound();
        Input = new InputModel { Name = i.Name, Currency = i.Currency, Balance = i.Balance };
        return Page();
    }

    public async Task<IActionResult> OnPostAsync(int? id)
    {
        var item = id is null ? new Institution() : await Db.Institutions.SingleOrDefaultAsync(x => x.Id == id);
        if (item is null) return NotFound();

        await ValidateCurrency(Input.Currency);
        if (id is not null && item.Currency != Input.Currency && await Db.InvestmentPlans.AnyAsync(p => p.InstitutionId == id))
            Error("The currency cannot be changed because there are transactions.");
        if (!ModelState.IsValid) return Page();

        item.Name = Input.Name.Trim();
        item.Currency = Input.Currency;
        item.Balance = Input.Balance;
        if (id is null) Db.Institutions.Add(item);
        await Db.SaveChangesAsync();
        return RedirectToPage("Index");
    }
}
