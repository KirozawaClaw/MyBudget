using System.Net;
using System.Text.RegularExpressions;
using BudgetPlan.Web.Data;
using BudgetPlan.Web.Models;
using BudgetPlan.Web.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BudgetPlan.Tests;

public sealed class App : WebApplicationFactory<Program>
{
    private readonly string _data = Path.Combine(Path.GetTempPath(), "budgetplan-" + Guid.NewGuid().ToString("N"));

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting("DataDirectory", _data);
        builder.UseSetting("Admin:Email", "admin@example.com");
        builder.UseSetting("Admin:Password", "AdminSecret123");
    }

    public async Task<T> Query<T>(Func<AppDbContext, Task<T>> query)
    {
        using var scope = Services.CreateScope();
        return await query(scope.ServiceProvider.GetRequiredService<AppDbContext>());
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(_data)) Directory.Delete(_data, true);
    }
}

public class AppTests
{
    private static readonly string Today = DateTime.Today.ToString("yyyy-MM-dd");
    private static readonly string Month = DateTime.Today.ToString("yyyy-MM");

    private static async Task<HttpResponseMessage> Post(HttpClient client, string formPage, string url,
        params (string Name, object Value)[] fields)
    {
        var html = await client.GetStringAsync(formPage);
        var token = Regex.Match(html, "name=\"__RequestVerificationToken\" type=\"hidden\" value=\"([^\"]+)\"").Groups[1].Value;
        var values = fields.Select(f => new KeyValuePair<string, string>(f.Name, f.Value.ToString()!))
            .Append(new("__RequestVerificationToken", token));
        return await client.PostAsync(url, new FormUrlEncodedContent(values));
    }

    /// <summary>A successful form post redirects; a rejected one shows the form again with status 200.</summary>
    private static async Task Save(HttpClient client, string url, params (string Name, object Value)[] fields)
    {
        var response = await Post(client, url.Split('?')[0], url, fields);
        Assert.True(response.StatusCode == HttpStatusCode.Redirect,
            $"{url}: {response.StatusCode} {Regex.Match(await response.Content.ReadAsStringAsync(), "(?s)validation-summary.*?</div>").Value}");
    }

    private static async Task<HttpClient> Register(App app, string email)
    {
        var client = app.CreateClient(new() { AllowAutoRedirect = false });
        await Save(client, "/Account/Register", ("Input.Email", email), ("Input.Password", "Secret123"),
            ("Input.ConfirmPassword", "Secret123"), ("Input.BaseCurrency", "USD"));
        return client;
    }

    private static Task<HttpResponseMessage> Login(HttpClient client, string email, string password) =>
        Post(client, "/Account/Login", "/Account/Login",
            ("Input.Email", email), ("Input.Password", password), ("Input.RememberMe", "false"));

    [Fact]
    public async Task MoneyMovementsBalancesAndPagesWorkEndToEnd()
    {
        using var app = new App();
        var client = await Register(app, "ana@example.com");

        await Save(client, "/Banks/Edit", ("Input.Name", "My Bank"));
        var bank = await app.Query(db => db.Banks.IgnoreQueryFilters().Select(x => x.Id).SingleAsync());
        await Save(client, "/Accounts/Edit", ("Input.Name", "Main"), ("Input.BankId", bank), ("Input.Type", "Savings"),
            ("Input.Currency", "USD"), ("Input.Balance", "1000"), ("Input.IncludeInAvailable", "true"));
        var account = await app.Query(db => db.BankAccounts.IgnoreQueryFilters().Select(x => x.Id).SingleAsync());
        await Save(client, "/Cards/Edit", ("Input.Name", "Visa"), ("Input.BankId", bank), ("Input.Currency", "USD"),
            ("Input.PeriodStartDay", 15), ("Input.PaymentDay", 1));
        var card = await app.Query(db => db.CreditCards.IgnoreQueryFilters().Select(x => x.Id).SingleAsync());
        var category = await app.Query(db => db.Categories.IgnoreQueryFilters()
            .Where(c => c.Name == "Groceries").Select(c => c.Id).SingleAsync());

        async Task<decimal> Balance() =>
            (await app.Query(db => db.BankAccounts.IgnoreQueryFilters().SingleAsync())).Balance;

        // A card purchase split with a friend.
        await Save(client, "/Expenses/Edit", ("Input.Date", Today), ("Input.Amount", "100.50"), ("Input.Currency", "USD"),
            ("Input.Description", "Dinner </script><script>alert(1)</script>"), ("Input.CategoryId", category), ("Input.Method", "CreditCard"),
            ("Input.CreditCardId", card), ("Input.Shares[0].Id", 0), ("Input.Shares[0].Person", "Luis"),
            ("Input.Shares[0].Amount", "40"));
        var dinner = await app.Query(db => db.Expenses.IgnoreQueryFilters().Include(e => e.Shares).SingleAsync());
        Assert.Equal(Billing.DueDate(DateOnly.FromDateTime(DateTime.Today), 15, 1), dinner.DueDate);
        Assert.Equal(60.50m, dinner.OwnAmount);
        var expenseHtml = await client.GetStringAsync("/Expenses");
        Assert.Contains("Dinner &lt;/script&gt;&lt;script&gt;alert(1)&lt;/script&gt;", expenseHtml);
        Assert.DoesNotContain("<script>alert(1)", expenseHtml);

        await Save(client, "/Expenses/Edit", ("Input.Date", Today), ("Input.Amount", "50"), ("Input.Currency", "USD"),
            ("Input.Description", "Food"), ("Input.CategoryId", category), ("Input.Method", "DebitCard"),
            ("Input.BankAccountId", account));
        Assert.Equal(950m, await Balance());

        var lending = $"/Lending/Details/{dinner.Id}";
        await Post(client, lending, lending + "?handler=Repay", ("shareId", dinner.Shares[0].Id), ("date", Today),
            ("amount", "40"), ("bankAccountId", account));
        Assert.Equal(990m, await Balance());

        var details = $"/Cards/Details/{card}";
        await Post(client, details, details + "?handler=Pay", ("date", Today), ("amount", "100.50"),
            ("bankAccountId", account));
        Assert.Equal(889.50m, await Balance());

        await Save(client, "/Incomes/Edit", ("Input.Date", Today), ("Input.Amount", "200"), ("Input.Currency", "USD"),
            ("Input.Description", "Bike sale"), ("Input.Type", "Sale"), ("Input.Received", "false"),
            ("Input.BankAccountId", account));
        Assert.Equal(889.50m, await Balance());
        var income = await app.Query(db => db.Incomes.IgnoreQueryFilters().Select(x => x.Id).SingleAsync());
        await Post(client, "/Incomes", $"/Incomes?handler=Received&id={income}");
        Assert.Equal(1089.50m, await Balance());

        await Save(client, "/Planned/Edit", ("Input.Month", Month), ("Input.Name", "Food"),
            ("Input.CategoryId", category), ("Input.Amount", "300"), ("Input.Currency", "USD"));
        await Post(client, "/Account/Settings", "/Account/Settings?handler=Rate", ("code", "EUR"), ("rate", "1.10"));

        await Save(client, "/Investments/Institution", ("Input.Name", "Broker"), ("Input.Currency", "EUR"),
            ("Input.Balance", "100"));
        var institution = await app.Query(db => db.Institutions.IgnoreQueryFilters().Select(x => x.Id).SingleAsync());
        await Save(client, "/Investments/Plan", ("Input.InstitutionId", institution), ("Input.Name", "1 year"),
            ("Input.Principal", "1000"), ("Input.StartDate", Today), ("Input.TermMonths", 12),
            ("Input.AnnualRate", "5"), ("Input.Compounding", "Monthly"));
        await Save(client, "/Investments/Stock", ("Input.InstitutionId", institution), ("Input.Symbol", "abc"),
            ("Input.Quantity", "2"), ("Input.AverageCost", "10"), ("Input.Currency", "USD"),
            ("Input.PriceSource", "Manual"), ("Input.CurrentPrice", "15"));

        string[] pages =
        [
            "/", "/Banks", $"/Banks/Edit/{bank}", "/Accounts", $"/Accounts/Edit/{account}", "/Cards",
            $"/Cards/Edit/{card}", details, "/Categories", "/Expenses", "/Expenses/Edit", $"/Expenses/Edit/{dinner.Id}",
            "/Incomes", $"/Incomes/Edit/{income}", "/Planned", "/Planned/Edit", $"/Reports?CategoryId={category}",
            "/Lending", lending, "/Investments", "/Investments/Institution", "/Investments/Plan", "/Investments/Stock",
            "/Account/Settings"
        ];
        foreach (var page in pages)
        {
            var response = await client.GetAsync(page);
            Assert.True(response.StatusCode == HttpStatusCode.OK, $"{page}: {response.StatusCode}");
        }

        // 100 EUR balance + 1000 EUR just invested at 1.10, plus 30 USD of stock.
        Assert.Contains("1,240.00 USD", await client.GetStringAsync("/Investments"));

        client.DefaultRequestHeaders.AcceptLanguage.ParseAdd("es");
        var spanish = WebUtility.HtmlDecode(await client.GetStringAsync("/"));
        Assert.Contains("Dinero que puede gastar", spanish);

        // Another user sees none of it and cannot attach records to it.
        var other = await Register(app, "eve@example.com");
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync($"/Accounts/Edit/{account}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync(lending)).StatusCode);
        Assert.DoesNotContain("Bike sale", await other.GetStringAsync("/Incomes"));
        var rejected = await Post(other, "/Incomes/Edit", "/Incomes/Edit", ("Input.Date", Today), ("Input.Amount", "1"),
            ("Input.Currency", "USD"), ("Input.Description", "x"), ("Input.Type", "Other"), ("Input.Received", "true"),
            ("Input.BankAccountId", account));
        Assert.Equal(HttpStatusCode.OK, rejected.StatusCode);
        Assert.Equal(1089.50m, await Balance());

        // Deleting the split expense also reverses the repayment deposit.
        await Post(client, "/Expenses", $"/Expenses?handler=Delete&id={dinner.Id}");
        Assert.Equal(1049.50m, await Balance());
    }

    [Fact]
    public async Task LanguageSelectionPersistsAcrossPages()
    {
        using var app = new App();
        var client = await Register(app, "language@example.com");
        var response = await Post(client, "/", "/Language?returnUrl=%2FExpenses%2FEdit", ("culture", "es"));
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        var html = WebUtility.HtmlDecode(await client.GetStringAsync("/Expenses/Edit"));
        Assert.Contains("<html lang=\"es\">", html);
        Assert.Contains(">Gasto</h1>", html);
        Assert.Contains(">Fecha</label>", html);
        Assert.Contains(">Monto</label>", html);
        Assert.Contains("Supermercado", html);
        await Post(client, "/Expenses/Edit", "/Language?returnUrl=%2F", ("culture", "en"));
        Assert.Contains(">Dashboard</h1>", WebUtility.HtmlDecode(await client.GetStringAsync("/")));
    }

    [Fact]
    public async Task DatesUseDatePickersAndRetainIsoValues()
    {
        using var app = new App();
        var client = await Register(app, "dates@example.com");
        foreach (var (page, field) in new[]
        {
            ("/Expenses/Edit", "Input.Date"),
            ("/Incomes/Edit", "Input.Date"),
            ("/Investments/Plan", "Input.StartDate")
        })
        {
            var html = await client.GetStringAsync(page);
            var input = Regex.Match(html, $"""<input(?=[^>]*name="{Regex.Escape(field)}")[^>]*>""").Value;
            Assert.Contains("type=\"date\"", input);
            Assert.Contains($"value=\"{Today}\"", input);
        }
    }

    [Fact]
    public async Task SpanishRegistrationCategoriesSwitchToEnglishWithoutChangingCustomNames()
    {
        using var app = new App();
        var client = app.CreateClient(new() { AllowAutoRedirect = false });
        await Post(client, "/Account/Register", "/Language?returnUrl=%2FAccount%2FRegister", ("culture", "es"));
        await Save(client, "/Account/Register", ("Input.Email", "spanish@example.com"), ("Input.Password", "Secret123"),
            ("Input.ConfirmPassword", "Secret123"), ("Input.BaseCurrency", "USD"));
        await Post(client, "/Categories", "/Categories?handler=Save", ("name", "My custom category"));
        var spanish = WebUtility.HtmlDecode(await client.GetStringAsync("/Expenses/Edit"));
        Assert.Contains("Supermercado", spanish);
        Assert.Contains("My custom category", spanish);
        await Post(client, "/Expenses/Edit", "/Language?returnUrl=%2FExpenses%2FEdit", ("culture", "en"));
        var english = WebUtility.HtmlDecode(await client.GetStringAsync("/Expenses/Edit"));
        Assert.Contains("Groceries", english);
        Assert.Contains("My custom category", english);
    }

    [Fact]
    public async Task SignUpExplainsWhatIsWrong()
    {
        using var app = new App();
        await Register(app, "ana@example.com");
        var client = app.CreateClient();

        var response = await Post(client, "/Account/Register", "/Account/Register", ("Input.Email", "ana@example.com"),
            ("Input.Password", "Secret123"), ("Input.ConfirmPassword", "Secret123"), ("Input.BaseCurrency", "USD"));

        Assert.Contains("That e-mail is already registered.", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task ConfiguredAdministratorCanManageOtherUsersSafely()
    {
        using var app = new App();
        var regular = await Register(app, "person@example.com");
        var regularId = await app.Query(db => db.Users.Where(u => u.Email == "person@example.com")
            .Select(u => u.Id).SingleAsync());

        Assert.Equal(HttpStatusCode.Redirect, (await regular.GetAsync("/Admin/Users")).StatusCode);

        var admin = app.CreateClient(new() { AllowAutoRedirect = false });
        var login = await Login(admin, "admin@example.com", "AdminSecret123");
        Assert.Equal(HttpStatusCode.Redirect, login.StatusCode);
        var listing = await admin.GetStringAsync("/Admin/Users");
        Assert.Contains("person@example.com", listing);
        Assert.Contains("Make administrator", listing);

        await Post(admin, "/Admin/Users", $"/Admin/Users?handler=ToggleAdmin&id={regularId}");
        Assert.Contains("Administrator", await admin.GetStringAsync("/Admin/Users"));
        var promotedResponse = await regular.GetAsync("/Admin/Users");
        Assert.Equal(HttpStatusCode.Redirect, promotedResponse.StatusCode);
        Assert.Equal(HttpStatusCode.Redirect, (await Login(regular, "person@example.com", "Secret123")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await regular.GetAsync("/Admin/Users")).StatusCode);

        await Post(admin, "/Admin/Users", $"/Admin/Users?handler=ToggleAdmin&id={regularId}");
        Assert.Equal(HttpStatusCode.Redirect, (await regular.GetAsync("/Admin/Users")).StatusCode);
        Assert.Equal(HttpStatusCode.Redirect, (await Login(regular, "person@example.com", "Secret123")).StatusCode);
        Assert.Equal(HttpStatusCode.Redirect, (await regular.GetAsync("/Admin/Users")).StatusCode);
        await Post(admin, "/Admin/Users", $"/Admin/Users?handler=ToggleAdmin&id={regularId}");
        Assert.Equal(HttpStatusCode.Redirect, (await regular.GetAsync("/")).StatusCode);
        Assert.Equal(HttpStatusCode.Redirect, (await Login(regular, "person@example.com", "Secret123")).StatusCode);
        await Post(admin, "/Admin/Users", $"/Admin/Users?handler=ToggleLockout&id={regularId}");
        Assert.Contains("Locked", await admin.GetStringAsync("/Admin/Users"));
        Assert.Equal(HttpStatusCode.Redirect, (await regular.GetAsync("/")).StatusCode);

        var blockedLogin = app.CreateClient(new() { AllowAutoRedirect = false });
        var blocked = await Login(blockedLogin, "person@example.com", "Secret123");
        Assert.Equal(HttpStatusCode.OK, blocked.StatusCode);
        Assert.Contains("Account locked.", await blocked.Content.ReadAsStringAsync());

        var adminId = await app.Query(db => db.Users.Where(u => u.Email == "admin@example.com")
            .Select(u => u.Id).SingleAsync());
        await Post(admin, "/Admin/Users", $"/Admin/Users?handler=ToggleAdmin&id={adminId}");
        Assert.Contains("You cannot change your own administrator access.",
            await (await admin.GetAsync("/Admin/Users")).Content.ReadAsStringAsync());
        await Post(admin, "/Admin/Users", $"/Admin/Users?handler=Delete&id={adminId}");
        Assert.Contains("You cannot delete your own account.", await (await admin.GetAsync("/Admin/Users")).Content.ReadAsStringAsync());

        await Post(admin, "/Admin/Users", $"/Admin/Users?handler=ToggleLockout&id={regularId}");
        Assert.Contains("Active", await admin.GetStringAsync("/Admin/Users"));
        await Post(admin, "/Admin/Users", $"/Admin/Users?handler=Delete&id={regularId}");
        Assert.False(await app.Query(db => db.Users.AnyAsync(u => u.Id == regularId)));
        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync("/Admin/Users")).StatusCode);
    }
}
