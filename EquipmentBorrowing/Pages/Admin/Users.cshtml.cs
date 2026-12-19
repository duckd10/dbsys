using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace EquipmentBorrowing.Pages.Admin;

[Authorize(Roles = "Administrator")]
public class UsersModel(UserManager<IdentityUser> userManager, RoleManager<IdentityRole> roleManager) : PageModel
{
    private static readonly string[] ManagedRoles = ["Staff", "Borrower"];

    public List<UserRow> Users { get; private set; } = [];

    [BindProperty]
    public string UserId { get; set; } = "";

    [BindProperty]
    public string RoleName { get; set; } = "";

    public async Task OnGetAsync() => await LoadUsersAsync();

    public async Task<IActionResult> OnPostAssignRoleAsync()
    {
        if (!await IsManagedRoleAsync(RoleName))
            return RedirectWithMessage("That role cannot be assigned from this page.", true);

        var user = await userManager.FindByIdAsync(UserId);
        if (user is null)
            return RedirectWithMessage("The selected user was not found.", true);

        if (!await userManager.IsInRoleAsync(user, RoleName))
        {
            var result = await userManager.AddToRoleAsync(user, RoleName);
            if (!result.Succeeded)
                return RedirectWithMessage(string.Join(" ", result.Errors.Select(x => x.Description)), true);
        }

        return RedirectWithMessage($"{user.Email} now has the {RoleName} role.", false);
    }

    public async Task<IActionResult> OnPostRemoveRoleAsync()
    {
        if (!await IsManagedRoleAsync(RoleName))
            return RedirectWithMessage("That role cannot be removed from this page.", true);

        var user = await userManager.FindByIdAsync(UserId);
        if (user is null)
            return RedirectWithMessage("The selected user was not found.", true);

        if (await userManager.IsInRoleAsync(user, RoleName))
        {
            var result = await userManager.RemoveFromRoleAsync(user, RoleName);
            if (!result.Succeeded)
                return RedirectWithMessage(string.Join(" ", result.Errors.Select(x => x.Description)), true);
        }

        return RedirectWithMessage($"The {RoleName} role was removed from {user.Email}.", false);
    }

    private async Task<bool> IsManagedRoleAsync(string roleName)
    {
        return ManagedRoles.Contains(roleName, StringComparer.Ordinal)
            && await roleManager.RoleExistsAsync(roleName);
    }

    private IActionResult RedirectWithMessage(string message, bool isError)
    {
        TempData[isError ? "Error" : "Message"] = message;
        return RedirectToPage();
    }

    private async Task LoadUsersAsync()
    {
        var users = await userManager.Users.OrderBy(x => x.Email).ToListAsync();
        foreach (var user in users)
        {
            var roles = await userManager.GetRolesAsync(user);
            Users.Add(new UserRow(user.Id, user.Email ?? user.UserName ?? "Unknown user", roles));
        }
    }

    public sealed record UserRow(string Id, string Email, IList<string> Roles);
}
