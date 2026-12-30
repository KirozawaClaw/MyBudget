using System.ComponentModel.DataAnnotations;
using BudgetPlan.Web.Data;
using BudgetPlan.Web.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace BudgetPlan.Web.Pages.Savings;

public class EditModel(AppDbContext db) : AppPageModel(db)
{
    public class InputModel
    {
        [Required, Display(Name = "Savings account")]
        public int? SavingsAccountId { get; set; }

        [Display(Name = "Transfer account")]
        public int? TransferAccountId { get; set; }

        [Required, Display(Name = "Date")]
        public DateOnly? Date { get; set; }

        [Required, Range(0.01, 999_999_999_999d), Display(Name = "Amount")]
        public decimal? Amount { get; set; }

        [Required, StringLength(200), Display(Name = "Description")]
        public string Description { get; set; } = "";

        [EnumDataType(typeof(SavingsActivityType), ErrorMessage = "Select a valid savings activity type."), Display(Name = "Type")]
        public SavingsActivityType Type { get; set; }
    }

    [BindProperty]
    public InputModel Input { get; set; } = new();

    public async Task<IActionResult> OnGetAsync(int? id)
    {
        Input.Date = Today;
        if (id is null) return Page();
        var activity = await Db.SavingsActivities.SingleOrDefaultAsync(a => a.Id == id);
        if (activity is null) return NotFound();
        Input = new InputModel
        {
            SavingsAccountId = activity.SavingsAccountId, TransferAccountId = activity.TransferAccountId,
            Date = activity.Date, Amount = activity.Amount, Description = activity.Description, Type = activity.Type
        };
        return Page();
    }

    public async Task<IActionResult> OnPostAsync(int? id)
    {
        var activity = id is null ? new SavingsActivity()
            : await Db.SavingsActivities.SingleOrDefaultAsync(a => a.Id == id);
        if (activity is null) return NotFound();

        var savings = await Db.BankAccounts.SingleOrDefaultAsync(a => a.Id == Input.SavingsAccountId);
        if (savings is null || savings.Type != AccountType.Savings)
            Error("Select a valid savings account.");
        if (Input.Date is { } date && (date.Year < 1900 || date > Today))
            Error("Savings activity must be dated between 1900 and today.");
        if (Input.Amount is { } amount && decimal.Round(amount, 2) != amount)
            Error("Enter an amount with at most two decimal places.");
        if (Input.TransferAccountId is int transferId)
        {
            var transfer = await Db.BankAccounts.SingleOrDefaultAsync(a => a.Id == transferId);
            if (transfer is null || transfer.Type != AccountType.Checking || transfer.Currency != savings?.Currency)
                Error("Select a checking account in the same currency as the savings account.");
            if (Input.Type == SavingsActivityType.Dividend)
                Error("Dividends are credited directly to savings and cannot have a transfer account.");
        }
        if (!ModelState.IsValid) return Page();

        if (id is not null) await Ledger.Post(activity, -1);
        activity.SavingsAccountId = savings!.Id;
        activity.TransferAccountId = Input.TransferAccountId;
        activity.Date = Input.Date!.Value;
        activity.Amount = Input.Amount!.Value;
        activity.Currency = savings.Currency;
        activity.Description = Input.Description.Trim();
        activity.Type = Input.Type;
        if (id is null) Db.SavingsActivities.Add(activity);
        await Ledger.Post(activity, 1);
        await Db.SaveChangesAsync();
        return RedirectToPage("Index", new { Month = activity.Date.ToString("yyyy-MM") });
    }
}
