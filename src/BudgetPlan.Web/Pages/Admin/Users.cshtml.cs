using System.Security.Claims;
using BudgetPlan.Web.Data;
using BudgetPlan.Web.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace BudgetPlan.Web.Pages.Admin;

[Authorize(Roles = AppRoles.Administrator)]
public class UsersModel(AppDbContext db, UserManager<AppUser> users) : AppPageModel(db)
{
    public List<UserRow> Items { get; private set; } = [];

    public async Task OnGetAsync()
    {
        foreach (var user in await users.Users.OrderBy(u => u.Email).ToListAsync())
        {
            Items.Add(new UserRow(
                user.Id,
                user.Email ?? "",
                await users.IsInRoleAsync(user, AppRoles.Administrator),
                user.LockoutEnd > DateTimeOffset.UtcNow));
        }
    }

    public async Task<IActionResult> OnPostToggleAdminAsync(string id)
    {
        var user = await users.FindByIdAsync(id);
        if (user is null) return NotFound();
        if (user.Id == User.FindFirstValue(ClaimTypes.NameIdentifier))
        {
            ErrorMessage = L["You cannot change your own administrator access."];
            return RedirectToPage();
        }

        if (await users.IsInRoleAsync(user, AppRoles.Administrator))
        {
            if ((await users.GetUsersInRoleAsync(AppRoles.Administrator)).Count <= 1)
            {
                ErrorMessage = L["The last administrator cannot be removed."];
                return RedirectToPage();
            }
            var result = await users.RemoveFromRoleAsync(user, AppRoles.Administrator);
            if (!result.Succeeded)
            {
                ReportFailure(result);
                return RedirectToPage();
            }
            var stampResult = await users.UpdateSecurityStampAsync(user);
            if (!stampResult.Succeeded)
            {
                ReportFailure(stampResult);
                return RedirectToPage();
            }
            Message = L["Administrator access removed."];
        }
        else
        {
            var result = await users.AddToRoleAsync(user, AppRoles.Administrator);
            if (!result.Succeeded)
            {
                ReportFailure(result);
                return RedirectToPage();
            }
            var stampResult = await users.UpdateSecurityStampAsync(user);
            if (!stampResult.Succeeded)
            {
                ReportFailure(stampResult);
                return RedirectToPage();
            }
            Message = L["Administrator access granted."];
        }
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostToggleLockoutAsync(string id)
    {
        var user = await users.FindByIdAsync(id);
        if (user is null) return NotFound();
        if (user.Id == User.FindFirstValue(ClaimTypes.NameIdentifier))
        {
            ErrorMessage = L["You cannot lock your own account."];
            return RedirectToPage();
        }

        var enabled = await users.SetLockoutEnabledAsync(user, true);
        if (!enabled.Succeeded)
        {
            ReportFailure(enabled);
            return RedirectToPage();
        }
        var isLocked = user.LockoutEnd > DateTimeOffset.UtcNow;
        var endDate = await users.SetLockoutEndDateAsync(user,
            isLocked ? DateTimeOffset.UtcNow : DateTimeOffset.MaxValue);
        if (!endDate.Succeeded)
        {
            ReportFailure(endDate);
            return RedirectToPage();
        }
        var stampResult = await users.UpdateSecurityStampAsync(user);
        if (!stampResult.Succeeded)
        {
            ReportFailure(stampResult);
            return RedirectToPage();
        }
        Message = isLocked ? L["Account unlocked."] : L["Account locked."];
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostDeleteAsync(string id)
    {
        var user = await users.FindByIdAsync(id);
        if (user is null) return NotFound();
        if (user.Id == User.FindFirstValue(ClaimTypes.NameIdentifier))
        {
            ErrorMessage = L["You cannot delete your own account."];
            return RedirectToPage();
        }

        if (await users.IsInRoleAsync(user, AppRoles.Administrator)
            && (await users.GetUsersInRoleAsync(AppRoles.Administrator)).Count <= 1)
        {
            ErrorMessage = L["The last administrator cannot be removed."];
            return RedirectToPage();
        }

        var result = await users.DeleteAsync(user);
        if (!result.Succeeded)
            ReportFailure(result);
        else
            Message = L["User account deleted."];
        return RedirectToPage();
    }

    private void ReportFailure(IdentityResult result) =>
        ErrorMessage = L["The user account could not be changed: {0}", string.Join(" ", result.Errors.Select(e => e.Description))];
}

public record UserRow(string Id, string Email, bool IsAdministrator, bool IsLocked);
