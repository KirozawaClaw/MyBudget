using System.ComponentModel.DataAnnotations;
using BudgetPlan.Web.Data;
using BudgetPlan.Web.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace BudgetPlan.Web.Pages.Investments;

public class PlanModel(AppDbContext db) : AppPageModel(db)
{
    public class InputModel
    {
        [Required, Display(Name = "Institution")]
        public int? InstitutionId { get; set; }

        [Required, StringLength(100), Display(Name = "Name")]
        public string Name { get; set; } = "";

        [Required, Range(0.01, 999_999_999_999d), Display(Name = "Invested amount")]
        public decimal? Principal { get; set; }

        [Required, Display(Name = "Start date")]
        public DateOnly? StartDate { get; set; }

        [Required, Range(1, 600), Display(Name = "Investment period (months)")]
        public int? TermMonths { get; set; }

        [Required, Range(-100d, 1000d), Display(Name = "Annual rate (%)")]
        public decimal? AnnualRate { get; set; }

        [Display(Name = "Interest")]
        public Compounding Compounding { get; set; }
    }

    [BindProperty]
    public InputModel Input { get; set; } = new();

    public async Task<IActionResult> OnGetAsync(int? id)
    {
        if (id is null)
        {
            Input.StartDate = Today;
            return Page();
        }
        var p = await Db.InvestmentPlans.SingleOrDefaultAsync(x => x.Id == id);
        if (p is null) return NotFound();
        Input = new InputModel
        {
            InstitutionId = p.InstitutionId, Name = p.Name, Principal = p.Principal, StartDate = p.StartDate,
            TermMonths = p.TermMonths, AnnualRate = p.AnnualRate, Compounding = p.Compounding
        };
        return Page();
    }

    public async Task<IActionResult> OnPostAsync(int? id)
    {
        var item = id is null ? new InvestmentPlan() : await Db.InvestmentPlans.SingleOrDefaultAsync(x => x.Id == id);
        if (item is null) return NotFound();

        if (!await Db.Institutions.AnyAsync(i => i.Id == Input.InstitutionId)) Error("Select an institution.");
        if (Input.StartDate?.Year is < 1900 or > 2200) Error("Enter a valid start date.");
        if (!ModelState.IsValid) return Page();

        item.InstitutionId = Input.InstitutionId!.Value;
        item.Name = Input.Name.Trim();
        item.Principal = Input.Principal!.Value;
        item.StartDate = Input.StartDate!.Value;
        item.TermMonths = Input.TermMonths!.Value;
        item.AnnualRate = Input.AnnualRate!.Value;
        item.Compounding = Input.Compounding;
        if (id is null) Db.InvestmentPlans.Add(item);
        await Db.SaveChangesAsync();
        return RedirectToPage("Index");
    }
}
