using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using BudgetPlan.Web.Data;
using BudgetPlan.Web.Models;
using BudgetPlan.Web.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;

namespace BudgetPlan.Web.Pages.Account;

public class RegisterModel(AppDbContext db, UserManager<AppUser> users, SignInManager<AppUser> signIn) : AppPageModel(db)
{
    private static readonly string[] DefaultCategories =
        ["Rent", "Insurance", "Groceries", "Gasoline", "Utilities", "Dining", "Health", "Entertainment", "Education", "Other"];

    public class InputModel
    {
        [Required, EmailAddress, Display(Name = "E-mail")]
        public string Email { get; set; } = "";

        [Required, DataType(DataType.Password), Display(Name = "Password")]
        public string Password { get; set; } = "";

        [DataType(DataType.Password), Compare(nameof(Password)), Display(Name = "Confirm password")]
        public string ConfirmPassword { get; set; } = "";

        [Required, Display(Name = "Main currency")]
        public string BaseCurrency { get; set; } = "USD";
    }

    [BindProperty]
    public InputModel Input { get; set; } = new();

    public void OnGet() { }

    private static string Describe(IdentityError error) => error.Code switch
    {
        "DuplicateEmail" or "DuplicateUserName" => "That e-mail is already registered.",
        "InvalidEmail" or "InvalidUserName" => "Enter a valid e-mail address.",
        "PasswordTooShort" => "The password must have at least 8 characters.",
        "PasswordRequiresDigit" => "The password needs a number.",
        "PasswordRequiresLower" => "The password needs a lower case letter.",
        "PasswordRequiresUpper" => "The password needs an upper case letter.",
        "PasswordRequiresUniqueChars" => "The password needs more different characters.",
        _ => "The account could not be created."
    };

    public async Task<IActionResult> OnPostAsync()
    {
        if (!Currencies.Common.Contains(Input.BaseCurrency)) Error("Select a valid currency.");
        if (!ModelState.IsValid) return Page();

        var user = new AppUser { UserName = Input.Email, Email = Input.Email, BaseCurrency = Input.BaseCurrency };
        await using var transaction = await Db.Database.BeginTransactionAsync();
        var result = await users.CreateAsync(user, Input.Password);
        if (!result.Succeeded)
        {
            // Identity reports duplicate user names and e-mails separately; Distinct shows them once.
            foreach (var message in result.Errors.Select(Describe).Distinct())
                Error(message);
            return Page();
        }

        foreach (var name in DefaultCategories)
            Db.Categories.Add(new Category { UserId = user.Id, Name = L[name] });

        // The new user is not on the request yet, so sign in first: saving requires the owner.
        await signIn.SignInAsync(user, isPersistent: false);
        HttpContext.User = new ClaimsPrincipal(await signIn.CreateUserPrincipalAsync(user));
        await Db.SaveChangesAsync();
        await transaction.CommitAsync();
        return RedirectToPage("/Index");
    }
}
