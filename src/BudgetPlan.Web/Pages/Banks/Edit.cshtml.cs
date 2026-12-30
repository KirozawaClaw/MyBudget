using System.ComponentModel.DataAnnotations;
using BudgetPlan.Web.Data;
using BudgetPlan.Web.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace BudgetPlan.Web.Pages.Banks;

public class EditModel(AppDbContext db) : AppPageModel(db)
{
    public class InputModel
    {
        [Required, StringLength(100), Display(Name = "Name")]
        public string Name { get; set; } = "";
    }

    [BindProperty]
    public InputModel Input { get; set; } = new();

    public async Task<IActionResult> OnGetAsync(int? id)
    {
        if (id is null) return Page();
        var bank = await Db.Banks.SingleOrDefaultAsync(b => b.Id == id);
        if (bank is null) return NotFound();
        Input.Name = bank.Name;
        return Page();
    }

    public async Task<IActionResult> OnPostAsync(int? id)
    {
        var bank = id is null ? new Bank() : await Db.Banks.SingleOrDefaultAsync(b => b.Id == id);
        if (bank is null) return NotFound();
        if (!ModelState.IsValid) return Page();

        bank.Name = Input.Name.Trim();
        if (id is null) Db.Banks.Add(bank);
        await Db.SaveChangesAsync();
        return RedirectToPage("Index");
    }
}
