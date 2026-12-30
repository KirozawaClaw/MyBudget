using BudgetPlan.Web.Data;
using BudgetPlan.Web.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace BudgetPlan.Web.Pages.Categories;

public class IndexModel(AppDbContext db) : AppPageModel(db)
{
    public List<Category> Items { get; private set; } = [];

    public async Task OnGetAsync() => Items = await Db.Categories.OrderBy(c => c.Name).ToListAsync();

    /// <summary>Adds a category, or renames it when an id is given.</summary>
    public async Task<IActionResult> OnPostSaveAsync(int? id, string? name)
    {
        name = name?.Trim();
        if (string.IsNullOrEmpty(name) || name.Length > 100)
        {
            ErrorMessage = L["Enter a name of up to 100 characters."];
            return RedirectToPage();
        }

        var category = id is null ? new Category() : await Db.Categories.SingleOrDefaultAsync(c => c.Id == id);
        if (category is null) return NotFound();
        category.Name = name;
        if (id is null) Db.Categories.Add(category);
        await Db.SaveChangesAsync();
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostDeleteAsync(int id)
    {
        var category = await Db.Categories.SingleOrDefaultAsync(c => c.Id == id);
        if (category is null) return NotFound();
        if (await Db.Expenses.AnyAsync(e => e.CategoryId == id) || await Db.PlannedExpenses.AnyAsync(p => p.CategoryId == id))
        {
            ErrorMessage = L["This category is in use and cannot be removed."];
        }
        else
        {
            Db.Categories.Remove(category);
            await Db.SaveChangesAsync();
        }
        return RedirectToPage();
    }
}
