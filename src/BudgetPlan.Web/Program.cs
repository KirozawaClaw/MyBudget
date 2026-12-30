using BudgetPlan.Web;
using BudgetPlan.Web.Data;
using BudgetPlan.Web.Models;
using BudgetPlan.Web.Services;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Localization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

var builder = WebApplication.CreateBuilder(args);

var dataDirectory = Path.GetFullPath(
    builder.Configuration["DataDirectory"] ?? "App_Data", builder.Environment.ContentRootPath);
Directory.CreateDirectory(dataDirectory);

builder.Services.AddDbContext<AppDbContext>(o =>
    o.UseSqlite($"Data Source={Path.Combine(dataDirectory, "budget.db")}"));
builder.Services.AddDataProtection()
    .PersistKeysToFileSystem(new DirectoryInfo(Path.Combine(dataDirectory, "keys")));

builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<ICurrentUser, HttpCurrentUser>();
builder.Services.AddScoped<BudgetQueries>();
builder.Services.AddScoped<Ledger>();
builder.Services.AddHttpClient<IStockPriceProvider, AlphaVantagePriceProvider>(c => c.Timeout = TimeSpan.FromSeconds(10));
// The default HttpClient logging writes request URLs, which carry the API key.
builder.Logging.AddFilter($"System.Net.Http.HttpClient.{nameof(IStockPriceProvider)}", LogLevel.Warning);

builder.Services.AddAuthentication(IdentityConstants.ApplicationScheme).AddIdentityCookies();
builder.Services.AddIdentityCore<AppUser>(o =>
    {
        o.User.RequireUniqueEmail = true;
        o.Password.RequiredLength = 8;
        o.Password.RequireNonAlphanumeric = false;
        o.Lockout.MaxFailedAccessAttempts = 5;
    })
    .AddRoles<IdentityRole>()
    .AddEntityFrameworkStores<AppDbContext>()
    .AddSignInManager();
builder.Services.ConfigureApplicationCookie(o =>
{
    o.LoginPath = "/Account/Login";
    o.AccessDeniedPath = "/Account/Login";
});
builder.Services.Configure<SecurityStampValidatorOptions>(o => o.ValidationInterval = TimeSpan.Zero);
builder.Services.AddAuthorization();

builder.Services.AddLocalization(o => o.ResourcesPath = "Resources");
builder.Services.AddSingleton<IConfigureOptions<MvcOptions>, BindingMessages>();
builder.Services.AddRazorPages(o =>
    {
        o.Conventions.AuthorizeFolder("/");
        o.Conventions.AllowAnonymousToPage("/Account/Login");
        o.Conventions.AllowAnonymousToPage("/Account/Register");
        o.Conventions.AllowAnonymousToPage("/Language");
        o.Conventions.AllowAnonymousToPage("/Error");
    })
    .AddViewLocalization()
    .AddDataAnnotationsLocalization(o =>
        o.DataAnnotationLocalizerProvider = (_, factory) => factory.Create(typeof(SharedResource)))
    .AddMvcOptions(o => o.ModelMetadataDetailsProviders.Add(new ValidationMessages()));

var app = builder.Build();

using (var scope = app.Services.CreateScope())
{
    var services = scope.ServiceProvider;
    var db = services.GetRequiredService<AppDbContext>();
    await db.Database.MigrateAsync();

    var roleManager = services.GetRequiredService<RoleManager<IdentityRole>>();
    if (!await roleManager.RoleExistsAsync(AppRoles.Administrator))
    {
        var roleResult = await roleManager.CreateAsync(new IdentityRole(AppRoles.Administrator));
        if (!roleResult.Succeeded)
            throw new InvalidOperationException($"Could not create administrator role: {string.Join("; ", roleResult.Errors.Select(e => e.Description))}");
    }

    var adminEmail = builder.Configuration["Admin:Email"]?.Trim();
    if (!string.IsNullOrEmpty(adminEmail))
    {
        var users = services.GetRequiredService<UserManager<AppUser>>();
        var admin = await users.FindByEmailAsync(adminEmail);
        if (admin is null)
        {
            var password = builder.Configuration["Admin:Password"];
            if (string.IsNullOrEmpty(password))
                throw new InvalidOperationException("Admin:Password is required to create the configured administrator account.");

            admin = new AppUser { UserName = adminEmail, Email = adminEmail, EmailConfirmed = true };
            var createResult = await users.CreateAsync(admin, password);
            if (!createResult.Succeeded)
                throw new InvalidOperationException($"Could not create administrator account: {string.Join("; ", createResult.Errors.Select(e => e.Description))}");
        }

        if (!await users.IsInRoleAsync(admin, AppRoles.Administrator))
        {
            var roleResult = await users.AddToRoleAsync(admin, AppRoles.Administrator);
            if (!roleResult.Succeeded)
                throw new InvalidOperationException($"Could not grant administrator role: {string.Join("; ", roleResult.Errors.Select(e => e.Description))}");

            var stampResult = await users.UpdateSecurityStampAsync(admin);
            if (!stampResult.Succeeded)
                throw new InvalidOperationException($"Could not invalidate existing administrator sessions: {string.Join("; ", stampResult.Errors.Select(e => e.Description))}");
        }
    }
    else if (!string.IsNullOrEmpty(builder.Configuration["Admin:Password"]))
    {
        throw new InvalidOperationException("Admin:Email is required when Admin:Password is configured.");
    }
    else
    {
        app.Logger.LogWarning("No administrator is configured. Set Admin:Email (and Admin:Password for a new account) to provision one.");
    }
}

if (!app.Environment.IsDevelopment())
    app.UseExceptionHandler("/Error");

// Only the UI language is switchable. Numbers always use "." so that form values parse the same way.
var localization = new RequestLocalizationOptions()
    .SetDefaultCulture("en-US")
    .AddSupportedCultures("en-US")
    .AddSupportedUICultures("en", "es");
localization.RequestCultureProviders =
[
    new CustomRequestCultureProvider(context =>
    {
        var cookie = context.Request.Cookies[CookieRequestCultureProvider.DefaultCookieName];
        var ui = cookie is null ? null : CookieRequestCultureProvider.ParseCookieValue(cookie)?.UICultures.FirstOrDefault().Value;
        ui ??= context.Request.GetTypedHeaders().AcceptLanguage.FirstOrDefault()?.Value.Value?.Split('-')[0];
        return Task.FromResult<ProviderCultureResult?>(new ProviderCultureResult("en-US", ui == "es" ? "es" : "en"));
    })
];
app.UseRequestLocalization(localization);

app.UseStaticFiles();
app.UseRouting();
app.UseAuthentication();
app.UseAuthorization();
app.MapRazorPages();

app.Run();

// Lets the tests host the application.
public partial class Program;
