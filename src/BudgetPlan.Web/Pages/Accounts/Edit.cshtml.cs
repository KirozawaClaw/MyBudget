using System.ComponentModel.DataAnnotations;
using BudgetPlan.Web.Data;
using BudgetPlan.Web.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace BudgetPlan.Web.Pages.Accounts;

public class EditModel(AppDbContext db) : AppPageModel(db)
{
    public class InputModel
    {
        [Required, StringLength(100), Display(Name = "Name")]
        public string Name { get; set; } = "";

        [Required, Display(Name = "Bank")]
        public int? BankId { get; set; }

        [Display(Name = "Type")]
        public AccountType Type { get; set; }

        [Required, Display(Name = "Currency")]
        public string Currency { get; set; } = "";

        [Range(-999_999_999_999d, 999_999_999_999d), Display(Name = "Current balance")]
        public decimal Balance { get; set; }

        [Display(Name = "Count towards available money")]
        public bool IncludeInAvailable { get; set; } = true;
    }

    [BindProperty]
    public InputModel Input { get; set; } = new();

    public async Task<IActionResult> OnGetAsync(int? id, AccountType type = AccountType.Checking)
    {
        if (id is null)
        {
            Input.Type = type;
            Input.Currency = (await Queries.Rates()).Base;
            return Page();
        }
        var a = await Db.BankAccounts.SingleOrDefaultAsync(x => x.Id == id);
        if (a is null) return NotFound();
        Input = new InputModel
        {
            Name = a.Name, BankId = a.BankId, Type = a.Type, Currency = a.Currency,
            Balance = a.Balance, IncludeInAvailable = a.IncludeInAvailable
        };
        return Page();
    }

    public async Task<IActionResult> OnPostAsync(int? id)
    {
        var account = id is null ? new BankAccount() : await Db.BankAccounts.SingleOrDefaultAsync(x => x.Id == id);
        if (account is null) return NotFound();

        await ValidateCurrency(Input.Currency);
        if (!await Db.Banks.AnyAsync(b => b.Id == Input.BankId)) Error("Select a bank.");
        if (id is not null && account.Currency != Input.Currency
            && (await Db.Expenses.AnyAsync(x => x.BankAccountId == id)
                || await Db.Incomes.AnyAsync(x => x.BankAccountId == id)
                || await Db.CardPayments.AnyAsync(x => x.BankAccountId == id)
                || await Db.Repayments.AnyAsync(x => x.BankAccountId == id)
                || await Db.SavingsActivities.AnyAsync(x => x.SavingsAccountId == id || x.TransferAccountId == id)))
            Error("The currency cannot be changed because there are transactions.");
        if (id is not null && account.Type != Input.Type
            && await Db.SavingsActivities.AnyAsync(x => x.SavingsAccountId == id || x.TransferAccountId == id))
            Error("The account type cannot be changed while it has savings activity.");
        if (!ModelState.IsValid) return Page();

        account.Name = Input.Name.Trim();
        account.BankId = Input.BankId!.Value;
        account.Type = Input.Type;
        account.Currency = Input.Currency;
        account.Balance = Input.Balance;
        account.IncludeInAvailable = Input.IncludeInAvailable;
        if (id is null) Db.BankAccounts.Add(account);
        await Db.SaveChangesAsync();
        return RedirectToPage("Index");
    }
}
