using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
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

    private static async Task<HttpResponseMessage> PostFile(HttpClient client, string kind, string csv)
    {
        var html = await client.GetStringAsync($"/Import?kind={kind}");
        var token = Regex.Match(html, "name=\"__RequestVerificationToken\" type=\"hidden\" value=\"([^\"]+)\"").Groups[1].Value;
        using var form = new MultipartFormDataContent();
        form.Add(new StringContent(token), "__RequestVerificationToken");
        form.Add(new StringContent(kind), "Kind");
        form.Add(new ByteArrayContent(Encoding.UTF8.GetBytes(csv)), "CsvFile", "transactions.csv");
        return await client.PostAsync("/Import", form);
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
        var portfolioHtml = await client.GetStringAsync("/Investments");
        Assert.Contains("1,240.00 USD", portfolioHtml);
        Assert.Contains("How your total value is calculated", portfolioHtml);
        Assert.Contains("110.00 USD", portfolioHtml);
        Assert.Contains("1,100.00 USD", portfolioHtml);
        Assert.Contains("30.00 USD", portfolioHtml);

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
    public async Task ImportsAreAtomicAndWarnBeforeDuplicates()
    {
        using var app = new App();
        var client = await Register(app, "import@example.com");
        await Save(client, "/Banks/Edit", ("Input.Name", "Bank"));
        var bank = await app.Query(db => db.Banks.IgnoreQueryFilters().Select(b => b.Id).SingleAsync());
        await Save(client, "/Accounts/Edit", ("Input.Name", "Checking"), ("Input.BankId", bank), ("Input.Type", "Checking"),
            ("Input.Currency", "USD"), ("Input.Balance", "1000"), ("Input.IncludeInAvailable", "true"));
        await Save(client, "/Cards/Edit", ("Input.Name", "Visa"), ("Input.BankId", bank), ("Input.Currency", "USD"),
            ("Input.PeriodStartDay", 15), ("Input.PaymentDay", 1));

        const string expenseCsv = "Date,Amount,Currency,Description,Category,PaymentMethod,BankAccount,CreditCard\n"
            + "2026-02-14,30.50,USD,\"Lunch, with friends\",Groceries,DebitCard,Checking,\n"
            + "2026-02-15,75.00,USD,Fuel,Gasoline,CreditCard,,Visa\n";
        var imported = await Post(client, "/Import?kind=expenses", "/Import",
            ("Kind", "expenses"), ("CsvText", expenseCsv));
        Assert.Equal(HttpStatusCode.Redirect, imported.StatusCode);
        var expenses = await app.Query(db => db.Expenses.IgnoreQueryFilters().OrderBy(e => e.Date).ToListAsync());
        Assert.Equal(2, expenses.Count);
        Assert.Equal("Lunch, with friends", expenses[0].Description);
        Assert.Equal(new DateOnly(2026, 4, 1), expenses[1].DueDate);
        Assert.Equal(969.50m, await app.Query(db => db.BankAccounts.IgnoreQueryFilters().Select(a => a.Balance).SingleAsync()));

        var duplicate = await Post(client, "/Import?kind=expenses", "/Import",
            ("Kind", "expenses"), ("CsvText", expenseCsv));
        Assert.Equal(HttpStatusCode.OK, duplicate.StatusCode);
        Assert.Contains("2 possible duplicate transaction(s)", WebUtility.HtmlDecode(await duplicate.Content.ReadAsStringAsync()));
        Assert.Equal(2, await app.Query(db => db.Expenses.IgnoreQueryFilters().CountAsync()));
        var confirmed = await Post(client, "/Import?kind=expenses", "/Import",
            ("Kind", "expenses"), ("CsvText", expenseCsv), ("ConfirmDuplicates", "true"));
        Assert.Equal(HttpStatusCode.Redirect, confirmed.StatusCode);
        Assert.Equal(4, await app.Query(db => db.Expenses.IgnoreQueryFilters().CountAsync()));
        Assert.Equal(939m, await app.Query(db => db.BankAccounts.IgnoreQueryFilters().Select(a => a.Balance).SingleAsync()));

        const string incomeTsv = "Date\tAmount\tCurrency\tDescription\tType\tReceived\tBankAccount\n"
            + "2026-02-14\t200.00\tUSD\tSalary\tSalary\ttrue\tChecking\n"
            + "2026-02-15\t50.00\tUSD\tExpected\tSale\tfalse\tChecking";
        Assert.Equal(HttpStatusCode.Redirect, (await PostFile(client, "incomes", incomeTsv)).StatusCode);
        Assert.Equal(1139m, await app.Query(db => db.BankAccounts.IgnoreQueryFilters().Select(a => a.Balance).SingleAsync()));
        var fileDuplicate = await PostFile(client, "incomes", incomeTsv);
        var duplicateHtml = WebUtility.HtmlDecode(await fileDuplicate.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.OK, fileDuplicate.StatusCode);
        Assert.Contains("2 possible duplicate transaction(s)", duplicateHtml);
        Assert.Contains("Salary\tSalary\ttrue\tChecking", duplicateHtml);
        Assert.Contains("name=\"ConfirmDuplicates\"", duplicateHtml);
        Assert.Equal(2, await app.Query(db => db.Incomes.IgnoreQueryFilters().CountAsync()));

        const string invalidCsv = "Date,Amount,Currency,Description,Type,Received,BankAccount\n"
            + "2026-02-16,10.00,USD,Valid,Salary,true,Checking\n"
            + "2026-02-17,20.00,USD,Invalid,Salary,true,Missing";
        var invalid = await Post(client, "/Import?kind=incomes", "/Import", ("Kind", "incomes"), ("CsvText", invalidCsv));
        Assert.Equal(HttpStatusCode.OK, invalid.StatusCode);
        Assert.Contains("Row 3:", WebUtility.HtmlDecode(await invalid.Content.ReadAsStringAsync()));
        Assert.Equal(2, await app.Query(db => db.Incomes.IgnoreQueryFilters().CountAsync()));
        Assert.Equal(1139m, await app.Query(db => db.BankAccounts.IgnoreQueryFilters().Select(a => a.Balance).SingleAsync()));

        await Post(client, "/Account/Settings", "/Account/Settings?handler=Rate", ("code", "EUR"), ("rate", "1.10"));
        var wrongCurrency = await Post(client, "/Import?kind=incomes", "/Import", ("Kind", "incomes"),
            ("CsvText", "Date,Amount,Currency,Description,Type,Received,BankAccount\n2026-02-16,10,EUR,Pay,Salary,true,Checking"));
        Assert.Equal(HttpStatusCode.OK, wrongCurrency.StatusCode);
        Assert.Contains("bank account must be unique", WebUtility.HtmlDecode(await wrongCurrency.Content.ReadAsStringAsync()));
        Assert.Equal(2, await app.Query(db => db.Incomes.IgnoreQueryFilters().CountAsync()));
    }

    [Fact]
    public async Task ImportRejectsForeignAccountsAndInvalidAmountsAndDetectsRepeatedRows()
    {
        using var app = new App();
        var owner = await Register(app, "owner@example.com");
        await Save(owner, "/Banks/Edit", ("Input.Name", "Private bank"));
        var bank = await app.Query(db => db.Banks.IgnoreQueryFilters().Select(b => b.Id).SingleAsync());
        await Save(owner, "/Accounts/Edit", ("Input.Name", "Private account"), ("Input.BankId", bank),
            ("Input.Type", "Checking"), ("Input.Currency", "USD"), ("Input.Balance", "100"));
        var other = await Register(app, "other@example.com");
        const string header = "Date,Amount,Currency,Description,Type,Received,BankAccount\n";
        var foreign = await Post(other, "/Import?kind=incomes", "/Import", ("Kind", "incomes"),
            ("CsvText", header + "2026-02-14,10,USD,Pay,Salary,true,Private account"));
        Assert.Equal(HttpStatusCode.OK, foreign.StatusCode);
        Assert.Contains("bank account must be unique", WebUtility.HtmlDecode(await foreign.Content.ReadAsStringAsync()));
        Assert.Empty(await app.Query(db => db.Incomes.IgnoreQueryFilters().ToListAsync()));
        Assert.Equal(100m, await app.Query(db => db.BankAccounts.IgnoreQueryFilters().Select(a => a.Balance).SingleAsync()));

        var precision = await Post(other, "/Import?kind=incomes", "/Import", ("Kind", "incomes"),
            ("CsvText", header + "2026-02-14,10.000,USD,Pay,Salary,true,"));
        Assert.Equal(HttpStatusCode.OK, precision.StatusCode);
        Assert.Contains("at most two decimal places", WebUtility.HtmlDecode(await precision.Content.ReadAsStringAsync()));

        var oversized = await Post(other, "/Import?kind=incomes", "/Import", ("Kind", "incomes"),
            ("CsvText", new string('x', TransactionCsv.MaxBytes + 1)));
        Assert.Equal(HttpStatusCode.OK, oversized.StatusCode);
        Assert.Contains("no larger than 1 MB", WebUtility.HtmlDecode(await oversized.Content.ReadAsStringAsync()));

        const string row = "2026-02-14,10,USD,Pay,Salary,true,\n";
        var repeated = await Post(other, "/Import?kind=incomes", "/Import", ("Kind", "incomes"),
            ("CsvText", header + row + row));
        Assert.Equal(HttpStatusCode.OK, repeated.StatusCode);
        Assert.Contains("1 possible duplicate transaction(s)", WebUtility.HtmlDecode(await repeated.Content.ReadAsStringAsync()));
        Assert.Empty(await app.Query(db => db.Incomes.IgnoreQueryFilters().ToListAsync()));
    }

    [Fact]
    public void CsvParserRejectsMalformedHeadersQuotesAndExcessRows()
    {
        const string header = "Date,Amount,Currency,Description,Type,Received\n";
        Assert.NotNull(TransactionCsv.Read("Date,Date\n2026-01-01,2026-01-01", false).Error);
        Assert.NotNull(TransactionCsv.Read(header + "2026-01-01,1,USD,\"Unclosed,Salary,true", false).Error);
        var row = "2026-01-01,1,USD,Pay,Salary,true\n";
        Assert.Null(TransactionCsv.Read(header + string.Concat(Enumerable.Repeat(row, 1000)), false).Error);
        Assert.NotNull(TransactionCsv.Read(header + string.Concat(Enumerable.Repeat(row, 1001)), false).Error);
    }

    [Fact]
    public async Task SavingsTransfersDividendsAndMonthlyReportStaySeparateFromIncome()
    {
        using var app = new App();
        var client = await Register(app, "savings@example.com");
        await Save(client, "/Banks/Edit", ("Input.Name", "Bank"));
        var bank = await app.Query(db => db.Banks.IgnoreQueryFilters().Select(b => b.Id).SingleAsync());
        await Save(client, "/Accounts/Edit", ("Input.Name", "Checking"), ("Input.BankId", bank), ("Input.Type", "Checking"),
            ("Input.Currency", "USD"), ("Input.Balance", "1000"));
        await Save(client, "/Accounts/Edit", ("Input.Name", "Savings"), ("Input.BankId", bank), ("Input.Type", "Savings"),
            ("Input.Currency", "USD"), ("Input.Balance", "100"), ("Input.IncludeInAvailable", "false"));
        var accounts = await app.Query(db => db.BankAccounts.IgnoreQueryFilters().ToDictionaryAsync(a => a.Name, a => a.Id));
        var checking = accounts["Checking"];
        var savings = accounts["Savings"];
        var previousDate = Billing.FirstOfMonth(DateOnly.FromDateTime(DateTime.Today)).AddMonths(-1);
        await Save(client, "/Savings/Edit", ("Input.SavingsAccountId", savings), ("Input.TransferAccountId", checking),
            ("Input.Type", "Deposit"), ("Input.Amount", "40"), ("Input.Date", previousDate.ToString("yyyy-MM-dd")),
            ("Input.Description", "Previous month"));
        foreach (var (type, amount, transfer) in new[]
        {
            ("Deposit", "200", checking.ToString()),
            ("Deposit", "50", ""),
            ("Withdrawal", "25", checking.ToString()),
            ("Dividend", "10", "")
        })
        {
            await Save(client, "/Savings/Edit", ("Input.SavingsAccountId", savings), ("Input.TransferAccountId", transfer),
                ("Input.Type", type), ("Input.Amount", amount), ("Input.Date", Today), ("Input.Description", type));
        }
        var balances = await app.Query(db => db.BankAccounts.IgnoreQueryFilters().ToDictionaryAsync(a => a.Id, a => a.Balance));
        Assert.Equal(375m, balances[savings]);
        Assert.Equal(785m, balances[checking]);
        Assert.Empty(await app.Query(db => db.Incomes.IgnoreQueryFilters().ToListAsync()));
        Assert.Empty(await app.Query(db => db.Expenses.IgnoreQueryFilters().ToListAsync()));
        var html = await client.GetStringAsync("/Savings");
        using var chart = JsonDocument.Parse(Regex.Match(html, """<script type="application/json">(.*?)</script>""", RegexOptions.Singleline).Groups[1].Value);
        var series = chart.RootElement.GetProperty("series");
        Assert.Equal(250m, series[0].GetProperty("data")[5].GetDecimal());
        Assert.Equal(40m, series[0].GetProperty("data")[4].GetDecimal());
        Assert.Equal(25m, series[1].GetProperty("data")[5].GetDecimal());
        Assert.Equal(10m, series[2].GetProperty("data")[5].GetDecimal());
        Assert.Contains("235.00 USD", html);
        Assert.Contains("375.00 USD", html);
        var dashboard = await client.GetStringAsync("/");
        Assert.Contains("Savings by month", dashboard);
        Assert.Contains("375.00 USD", dashboard);

        var dividend = await app.Query(db => db.SavingsActivities.IgnoreQueryFilters().SingleAsync(a => a.Type == SavingsActivityType.Dividend));
        await Save(client, $"/Savings/Edit/{dividend.Id}", ("Input.SavingsAccountId", savings), ("Input.Type", "Dividend"),
            ("Input.Amount", "15"), ("Input.Date", Today), ("Input.Description", "Interest"));
        var deposit = await app.Query(db => db.SavingsActivities.IgnoreQueryFilters().SingleAsync(a => a.Amount == 200m));
        var deleted = await Post(client, "/Savings", $"/Savings?handler=Delete&id={deposit.Id}", ("Month", Month));
        Assert.Equal(HttpStatusCode.Redirect, deleted.StatusCode);
        balances = await app.Query(db => db.BankAccounts.IgnoreQueryFilters().ToDictionaryAsync(a => a.Id, a => a.Balance));
        Assert.Equal(180m, balances[savings]);
        Assert.Equal(985m, balances[checking]);

        var other = await Register(app, "other-savings@example.com");
        Assert.DoesNotContain("180.00 USD", await other.GetStringAsync("/Savings"));
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync($"/Savings/Edit/{dividend.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await Post(other, "/Savings", $"/Savings?handler=Delete&id={dividend.Id}")).StatusCode);

        var admin = app.CreateClient(new() { AllowAutoRedirect = false });
        Assert.Equal(HttpStatusCode.Redirect, (await Login(admin, "admin@example.com", "AdminSecret123")).StatusCode);
        var userId = await app.Query(db => db.Users.Where(u => u.Email == "savings@example.com").Select(u => u.Id).SingleAsync());
        Assert.Equal(HttpStatusCode.Redirect,
            (await Post(admin, "/Admin/Users", "/Admin/Users?handler=Delete", ("id", userId))).StatusCode);
        Assert.Empty(await app.Query(db => db.SavingsActivities.IgnoreQueryFilters().ToListAsync()));
        Assert.Empty(await app.Query(db => db.BankAccounts.IgnoreQueryFilters().ToListAsync()));
    }

    [Fact]
    public async Task SavingsRejectInvalidAccountsAndProtectRecordedAccountDetails()
    {
        using var app = new App();
        var client = await Register(app, "validation-savings@example.com");
        await Save(client, "/Banks/Edit", ("Input.Name", "Bank"));
        var bank = await app.Query(db => db.Banks.IgnoreQueryFilters().Select(b => b.Id).SingleAsync());
        await Post(client, "/Account/Settings", "/Account/Settings?handler=Rate", ("code", "EUR"), ("rate", "1.10"));
        foreach (var (name, type, currency) in new[]
        {
            ("Savings", "Savings", "USD"), ("Checking", "Checking", "USD"), ("Euros", "Checking", "EUR")
        })
            await Save(client, "/Accounts/Edit", ("Input.Name", name), ("Input.BankId", bank), ("Input.Type", type),
                ("Input.Currency", currency), ("Input.Balance", "100"));
        var accounts = await app.Query(db => db.BankAccounts.IgnoreQueryFilters().ToDictionaryAsync(a => a.Name, a => a.Id));

        async Task Reject(int savings, string type, int? transfer, string date, string amount, string error)
        {
            var response = await Post(client, "/Savings/Edit", "/Savings/Edit",
                ("Input.SavingsAccountId", savings), ("Input.Type", type), ("Input.TransferAccountId", transfer?.ToString() ?? ""),
                ("Input.Date", date), ("Input.Amount", amount), ("Input.Description", "Invalid"));
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var html = WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());
            Assert.True(html.Contains(error), Regex.Match(html, "(?s)validation-summary.*?</div>").Value);
        }
        await Reject(accounts["Checking"], "Deposit", null, Today, "10", "Select a valid savings account.");
        await Reject(accounts["Savings"], "Deposit", accounts["Euros"], Today, "10", "same currency");
        await Reject(accounts["Savings"], "Dividend", accounts["Checking"], Today, "10", "cannot have a transfer account");
        await Reject(accounts["Savings"], "Deposit", null, DateTime.Today.AddDays(1).ToString("yyyy-MM-dd"), "10", "between 1900 and today");
        await Reject(accounts["Savings"], "Deposit", null, Today, "10.001", "two decimal places");
        await Reject(accounts["Savings"], "999", null, Today, "10", "The value '999' is invalid.");
        Assert.Empty(await app.Query(db => db.SavingsActivities.IgnoreQueryFilters().ToListAsync()));
        Assert.All(await app.Query(db => db.BankAccounts.IgnoreQueryFilters().ToListAsync()), a => Assert.Equal(100m, a.Balance));

        var other = await Register(app, "foreign-savings@example.com");
        var foreign = await Post(other, "/Savings/Edit", "/Savings/Edit",
            ("Input.SavingsAccountId", accounts["Savings"]), ("Input.Type", "Deposit"), ("Input.Amount", "10"),
            ("Input.Date", Today), ("Input.Description", "Foreign"));
        Assert.Equal(HttpStatusCode.OK, foreign.StatusCode);
        Assert.Contains("Select a valid savings account.", WebUtility.HtmlDecode(await foreign.Content.ReadAsStringAsync()));

        await Save(client, "/Savings/Edit", ("Input.SavingsAccountId", accounts["Savings"]), ("Input.TransferAccountId", accounts["Checking"]),
            ("Input.Type", "Deposit"), ("Input.Amount", "10"), ("Input.Date", Today), ("Input.Description", "Deposit"));
        foreach (var name in new[] { "Savings", "Checking" })
        {
            var id = accounts[name];
            Assert.Equal(HttpStatusCode.Redirect, (await Post(client, "/Accounts", $"/Accounts?handler=Delete&id={id}")).StatusCode);
            Assert.Contains("Delete the related savings activity", WebUtility.HtmlDecode(await client.GetStringAsync("/Accounts")));
            var changed = await Post(client, "/Accounts/Edit", $"/Accounts/Edit/{id}", ("Input.Name", name), ("Input.BankId", bank),
                ("Input.Type", name == "Savings" ? "Checking" : "Savings"), ("Input.Currency", "EUR"), ("Input.Balance", "100"));
            var errors = WebUtility.HtmlDecode(await changed.Content.ReadAsStringAsync());
            Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
            Assert.Contains("The currency cannot be changed", errors);
            Assert.Contains("The account type cannot be changed", errors);
        }
        Assert.Equal(3, await app.Query(db => db.BankAccounts.IgnoreQueryFilters().CountAsync()));
    }

    [Fact]
    public async Task LendingChartsShowRepaymentsByPersonInTheUsersCurrency()
    {
        using var app = new App();
        var client = await Register(app, "lending-charts@example.com");
        Assert.Contains("Split a payment to see your lending report.", await client.GetStringAsync("/Lending"));
        var category = await app.Query(db => db.Categories.IgnoreQueryFilters().Where(c => c.Name == "Groceries").Select(c => c.Id).SingleAsync());
        await Post(client, "/Account/Settings", "/Account/Settings?handler=Rate", ("code", "EUR"), ("rate", "1.10"));
        await Save(client, "/Expenses/Edit", ("Input.Date", Today), ("Input.Amount", "100"), ("Input.Currency", "USD"),
            ("Input.Description", "Shared dinner"), ("Input.CategoryId", category), ("Input.Method", "Cash"),
            ("Input.Shares[0].Person", "Luis"), ("Input.Shares[0].Amount", "60"),
            ("Input.Shares[1].Person", "Ana"), ("Input.Shares[1].Amount", "20"));
        await Save(client, "/Expenses/Edit", ("Input.Date", Today), ("Input.Amount", "100"), ("Input.Currency", "EUR"),
            ("Input.Description", "Shared trip"), ("Input.CategoryId", category), ("Input.Method", "Cash"),
            ("Input.Shares[0].Person", "luis"), ("Input.Shares[0].Amount", "40"));
        var share = await app.Query(db => db.LoanShares.IgnoreQueryFilters().SingleAsync(s => s.Amount == 60m));
        var details = $"/Lending/Details/{share.ExpenseId}";
        Assert.Equal(HttpStatusCode.Redirect,
            (await Post(client, details, details + "?handler=Repay", ("shareId", share.Id), ("date", Today), ("amount", "10"))).StatusCode);
        foreach (var (owed, paid) in new[] { (20m, "5"), (40m, "10") })
        {
            var paymentShare = await app.Query(db => db.LoanShares.IgnoreQueryFilters().SingleAsync(s => s.Amount == owed));
            var paymentDetails = $"/Lending/Details/{paymentShare.ExpenseId}";
            Assert.Equal(HttpStatusCode.Redirect,
                (await Post(client, paymentDetails, paymentDetails + "?handler=Repay",
                    ("shareId", paymentShare.Id), ("date", Today), ("amount", paid))).StatusCode);
        }

        var html = await client.GetStringAsync("/Lending");
        var charts = Regex.Matches(html, """<script type="application/json">(.*?)</script>""", RegexOptions.Singleline);
        Assert.Equal(2, charts.Count);
        using var people = JsonDocument.Parse(charts[0].Groups[1].Value);
        Assert.Equal("bar", people.RootElement.GetProperty("type").GetString());
        Assert.True(people.RootElement.GetProperty("stacked").GetBoolean());
        var labels = people.RootElement.GetProperty("labels");
        Assert.Equal(2, labels.GetArrayLength());
        Assert.Equal("Luis", labels[0].GetString());
        Assert.Equal("Ana", labels[1].GetString());
        var series = people.RootElement.GetProperty("series");
        Assert.Equal(21m, series[0].GetProperty("data")[0].GetDecimal());
        Assert.Equal(5m, series[0].GetProperty("data")[1].GetDecimal());
        Assert.Equal(83m, series[1].GetProperty("data")[0].GetDecimal());
        Assert.Equal(15m, series[1].GetProperty("data")[1].GetDecimal());
        using var progress = JsonDocument.Parse(charts[1].Groups[1].Value);
        Assert.Equal("bar", progress.RootElement.GetProperty("type").GetString());
        Assert.Equal("Total lent", progress.RootElement.GetProperty("labels")[0].GetString());
        Assert.Equal("Payments received", progress.RootElement.GetProperty("labels")[1].GetString());
        Assert.Equal(124m, progress.RootElement.GetProperty("series")[0].GetProperty("data")[0].GetDecimal());
        Assert.Equal(26m, progress.RootElement.GetProperty("series")[0].GetProperty("data")[1].GetDecimal());
        Assert.Contains("Total lent: <strong>124.00 USD</strong>", html);
        Assert.Contains("Payments received: <strong>26.00 USD</strong>", html);

        var other = await Register(app, "other-lending-charts@example.com");
        var otherHtml = await other.GetStringAsync("/Lending");
        Assert.DoesNotContain("application/json", otherHtml);
        Assert.DoesNotContain("Shared dinner", otherHtml);
        await Post(client, "/Lending", "/Language?returnUrl=%2FLending", ("culture", "es"));
        html = WebUtility.HtmlDecode(await client.GetStringAsync("/Lending"));
        Assert.Contains("Préstamos por persona (USD)", html);
        Assert.Contains("Total prestado vs. pagos recibidos (USD)", html);
    }

    [Fact]
    public async Task FiltersPersistAcrossBrowsersAndReportTotalsMatchTheSelectedExpenses()
    {
        using var app = new App();
        var client = await Register(app, "filters@example.com");
        var category = await app.Query(db => db.Categories.IgnoreQueryFilters().Where(c => c.Name == "Groceries").Select(c => c.Id).SingleAsync());
        await Save(client, "/Expenses/Edit", ("Input.Date", "2015-04-12"), ("Input.Amount", "75"), ("Input.Currency", "USD"),
            ("Input.Description", "Filtered food"), ("Input.CategoryId", category), ("Input.Method", "Cash"),
            ("Input.Shares[0].Person", "Friend"), ("Input.Shares[0].Amount", "25"));
        await client.GetStringAsync($"/Expenses?Month=2015-04&CategoryId={category}");
        await client.GetStringAsync("/Incomes?Month=2016-06");
        var report = await client.GetStringAsync($"/Reports?Month=2015-04&Months=6&CategoryId={category}");
        Assert.Contains("50.00 USD", report);
        using var chart = JsonDocument.Parse(Regex.Match(report, """<script type="application/json">(.*?)</script>""", RegexOptions.Singleline).Groups[1].Value);
        var total = chart.RootElement.GetProperty("series").EnumerateArray().Single(s => s.GetProperty("label").GetString() == "Total spent");
        Assert.Equal("line", total.GetProperty("type").GetString());
        Assert.Equal("total", total.GetProperty("stack").GetString());
        Assert.Equal(50m, total.GetProperty("data")[5].GetDecimal());
        var browser = app.CreateClient(new() { AllowAutoRedirect = false });
        Assert.Equal(HttpStatusCode.Redirect, (await Login(browser, "filters@example.com", "Secret123")).StatusCode);
        var expenses = await browser.GetStringAsync("/Expenses");
        Assert.Contains("value=\"2015-04\"", expenses);
        Assert.Contains("Filtered food", expenses);
        Assert.Contains("data-auto-month", expenses);
        Assert.Contains("data-select-all=\"bulk-select\"", expenses);
        Assert.Contains("value=\"2016-06\"", await browser.GetStringAsync("/Incomes"));
        Assert.Contains("value=\"2015-04\"", await browser.GetStringAsync("/Reports"));
        await browser.GetStringAsync("/Expenses?Month=2015-04&CategoryId=");
        var saved = await app.Query(db => db.SavedFilters.IgnoreQueryFilters().SingleAsync(f => f.Page == "expenses"));
        Assert.Null(saved.CategoryId);
        var other = await Register(app, "other-filters@example.com");
        Assert.Contains($"value=\"{Month}\"", await other.GetStringAsync("/Expenses"));
        Assert.DoesNotContain("Filtered food", await other.GetStringAsync("/Expenses"));
    }

    [Fact]
    public async Task BulkExpenseChangesPreserveSharesAndReverseBalancesAtomically()
    {
        using var app = new App();
        var client = await Register(app, "bulk-expenses@example.com");
        await Save(client, "/Banks/Edit", ("Input.Name", "Bank"));
        var bank = await app.Query(db => db.Banks.IgnoreQueryFilters().Select(b => b.Id).SingleAsync());
        await Save(client, "/Accounts/Edit", ("Input.Name", "Checking"), ("Input.BankId", bank), ("Input.Type", "Checking"),
            ("Input.Currency", "USD"), ("Input.Balance", "1000"));
        var account = await app.Query(db => db.BankAccounts.IgnoreQueryFilters().Select(a => a.Id).SingleAsync());
        await Save(client, "/Cards/Edit", ("Input.Name", "Visa"), ("Input.BankId", bank), ("Input.Currency", "USD"),
            ("Input.PeriodStartDay", 15), ("Input.PaymentDay", 1));
        var card = await app.Query(db => db.CreditCards.IgnoreQueryFilters().Select(c => c.Id).SingleAsync());
        var categories = await app.Query(db => db.Categories.IgnoreQueryFilters().ToDictionaryAsync(c => c.Name, c => c.Id));
        foreach (var amount in new[] { "100", "50" })
            await Save(client, "/Expenses/Edit", ("Input.Date", Today), ("Input.Amount", amount), ("Input.Currency", "USD"),
                ("Input.Description", amount), ("Input.CategoryId", categories["Groceries"]), ("Input.Method", "DebitCard"),
                ("Input.BankAccountId", account), ("Input.Shares[0].Person", "Friend"), ("Input.Shares[0].Amount", "20"));
        var items = await app.Query(db => db.Expenses.IgnoreQueryFilters().Include(e => e.Shares).OrderBy(e => e.Id).ToListAsync());
        var details = $"/Lending/Details/{items[0].Id}";
        await Post(client, details, details + "?handler=Repay", ("shareId", items[0].Shares[0].Id),
            ("date", Today), ("amount", "10"), ("bankAccountId", account));
        var form = $"/Expenses/Bulk?Ids={items[0].Id}&Ids={items[1].Id}";
        var other = await Register(app, "other-bulk@example.com");
        var otherCategory = await app.Query(db => db.Categories.IgnoreQueryFilters()
            .Where(c => c.Name == "Groceries" && c.Id != categories["Groceries"]).Select(c => c.Id).SingleAsync());
        await Save(other, "/Expenses/Edit", ("Input.Date", Today), ("Input.Amount", "5"), ("Input.Currency", "USD"),
            ("Input.Description", "Foreign"), ("Input.CategoryId", otherCategory), ("Input.Method", "Cash"));
        var foreign = await app.Query(db => db.Expenses.IgnoreQueryFilters().Where(e => e.Description == "Foreign").Select(e => e.Id).SingleAsync());
        Assert.Equal(HttpStatusCode.NotFound, (await Post(client, form, "/Expenses/Bulk",
            ("Ids", items[0].Id), ("Ids", foreign), ("CategoryId", categories["Rent"]))).StatusCode);
        Assert.Equal(categories["Groceries"], await app.Query(db => db.Expenses.IgnoreQueryFilters().Where(e => e.Id == items[0].Id).Select(e => e.CategoryId).SingleAsync()));
        var date = DateOnly.FromDateTime(DateTime.Today).AddMonths(1);
        Assert.Equal(HttpStatusCode.Redirect, (await Post(client, form, "/Expenses/Bulk",
            ("Ids", items[0].Id), ("Ids", items[1].Id), ("CategoryId", categories["Rent"]),
            ("Date", date.ToString("yyyy-MM-dd")), ("ChangePayment", "true"), ("Method", "CreditCard"), ("CreditCardId", card))).StatusCode);
        Assert.Equal(1010m, await app.Query(db => db.BankAccounts.IgnoreQueryFilters().Select(a => a.Balance).SingleAsync()));
        var changed = await app.Query(db => db.Expenses.IgnoreQueryFilters().Include(e => e.Shares).Where(e => e.Id != foreign).ToListAsync());
        Assert.All(changed, e => {
            Assert.Equal(categories["Rent"], e.CategoryId);
            Assert.Equal(Billing.DueDate(date, 15, 1), e.DueDate);
            Assert.Null(e.BankAccountId);
            Assert.Single(e.Shares);
        });
        var invalid = await Post(client, form, "/Expenses/Bulk", ("Ids", items[0].Id), ("Ids", items[1].Id),
            ("ChangePayment", "true"), ("Method", "CreditCard"), ("CreditCardId", "999999"), ("CategoryId", categories["Dining"]));
        Assert.Equal(HttpStatusCode.OK, invalid.StatusCode);
        Assert.All(await app.Query(db => db.Expenses.IgnoreQueryFilters().Where(e => e.Id != foreign).ToListAsync()),
            e => Assert.Equal(categories["Rent"], e.CategoryId));
        Assert.Equal(HttpStatusCode.Redirect, (await Post(client, form, "/Expenses/Bulk?handler=Delete",
            ("Ids", items[0].Id), ("Ids", items[1].Id))).StatusCode);
        Assert.Equal(1000m, await app.Query(db => db.BankAccounts.IgnoreQueryFilters().Select(a => a.Balance).SingleAsync()));
        Assert.Empty(await app.Query(db => db.Repayments.IgnoreQueryFilters().ToListAsync()));
        Assert.Equal(1, await app.Query(db => db.Expenses.IgnoreQueryFilters().CountAsync()));
    }

    [Fact]
    public async Task BulkIncomeReceiptDoesNotDoubleCreditAndDeleteReversesIt()
    {
        using var app = new App();
        var client = await Register(app, "bulk-incomes@example.com");
        await Save(client, "/Banks/Edit", ("Input.Name", "Bank"));
        var bank = await app.Query(db => db.Banks.IgnoreQueryFilters().Select(b => b.Id).SingleAsync());
        await Save(client, "/Accounts/Edit", ("Input.Name", "Account"), ("Input.BankId", bank), ("Input.Type", "Checking"),
            ("Input.Currency", "USD"), ("Input.Balance", "1000"));
        var account = await app.Query(db => db.BankAccounts.IgnoreQueryFilters().Select(a => a.Id).SingleAsync());
        foreach (var amount in new[] { "20", "30" })
            await Save(client, "/Incomes/Edit", ("Input.Date", Today), ("Input.Amount", amount), ("Input.Currency", "USD"),
                ("Input.Description", amount), ("Input.Type", "Salary"), ("Input.Received", "false"), ("Input.BankAccountId", account));
        var ids = await app.Query(db => db.Incomes.IgnoreQueryFilters().OrderBy(i => i.Id).Select(i => i.Id).ToArrayAsync());
        var form = $"/Incomes/Bulk?Ids={ids[0]}&Ids={ids[1]}";
        for (var pass = 0; pass < 2; pass++)
            Assert.Equal(HttpStatusCode.Redirect, (await Post(client, form, "/Incomes/Bulk",
                ("Ids", ids[0]), ("Ids", ids[1]), ("Received", "true"), ("Type", "Sale"), ("Date", "2015-04-12"))).StatusCode);
        Assert.Equal(1050m, await app.Query(db => db.BankAccounts.IgnoreQueryFilters().Select(a => a.Balance).SingleAsync()));
        Assert.All(await app.Query(db => db.Incomes.IgnoreQueryFilters().ToListAsync()), i => {
            Assert.True(i.Received); Assert.Equal(IncomeType.Sale, i.Type); Assert.Equal(new DateOnly(2015, 4, 12), i.Date);
        });
        var other = await Register(app, "foreign-incomes@example.com");
        Assert.Equal(HttpStatusCode.NotFound, (await Post(other, "/Incomes", "/Incomes/Bulk",
            ("Ids", ids[0]), ("Received", "false"))).StatusCode);
        Assert.Equal(HttpStatusCode.Redirect, (await Post(client, form, "/Incomes/Bulk?handler=Delete", ("Ids", ids[0]), ("Ids", ids[1]))).StatusCode);
        Assert.Equal(1000m, await app.Query(db => db.BankAccounts.IgnoreQueryFilters().Select(a => a.Balance).SingleAsync()));
        Assert.Empty(await app.Query(db => db.Incomes.IgnoreQueryFilters().ToListAsync()));
    }

    [Fact]
    public async Task IncomePlansCompareOnlyReceivedIncomeWithoutChangingTheLedger()
    {
        using var app = new App();
        var client = await Register(app, "income-plans@example.com");
        await Save(client, "/PlannedIncomes/Edit", ("Input.Month", Month), ("Input.Name", "Salary target"),
            ("Input.Type", "Salary"), ("Input.Amount", "500"), ("Input.Currency", "USD"));
        Assert.Empty(await app.Query(db => db.Incomes.IgnoreQueryFilters().ToListAsync()));
        foreach (var received in new[] { "true", "false" })
            await Save(client, "/Incomes/Edit", ("Input.Date", Today), ("Input.Description", received), ("Input.Type", "Salary"),
                ("Input.Amount", "100"), ("Input.Currency", "USD"), ("Input.Received", received));
        var html = await client.GetStringAsync("/PlannedIncomes");
        using var chart = JsonDocument.Parse(Regex.Match(html, """<script type="application/json">(.*?)</script>""", RegexOptions.Singleline).Groups[1].Value);
        Assert.Equal(500m, chart.RootElement.GetProperty("series")[0].GetProperty("data")[0].GetDecimal());
        Assert.Equal(100m, chart.RootElement.GetProperty("series")[1].GetProperty("data")[0].GetDecimal());
        var plan = await app.Query(db => db.PlannedIncomes.IgnoreQueryFilters().SingleAsync());
        var other = await Register(app, "other-income-plans@example.com");
        Assert.DoesNotContain("Salary target", await other.GetStringAsync("/PlannedIncomes"));
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync($"/PlannedIncomes/Edit/{plan.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Post(client, "/PlannedIncomes/Edit", "/PlannedIncomes/Edit",
            ("Input.Month", "nonsense"), ("Input.Name", "Invalid"), ("Input.Type", "Salary"), ("Input.Amount", "100"), ("Input.Currency", "USD"))).StatusCode);
        Assert.Equal(1, await app.Query(db => db.PlannedIncomes.IgnoreQueryFilters().CountAsync()));
        Assert.Equal(HttpStatusCode.Redirect, (await Post(client, "/PlannedIncomes", $"/PlannedIncomes?handler=Delete&id={plan.Id}")).StatusCode);
        Assert.Empty(await app.Query(db => db.PlannedIncomes.IgnoreQueryFilters().ToListAsync()));
        Assert.Equal(2, await app.Query(db => db.Incomes.IgnoreQueryFilters().CountAsync()));
    }

    [Fact]
    public async Task DashboardIncludesFutureCardStatementsAndTotalPlannedVersusActual()
    {
        using var app = new App();
        var client = await Register(app, "future-cards@example.com");
        await Save(client, "/Banks/Edit", ("Input.Name", "Bank"));
        var bank = await app.Query(db => db.Banks.IgnoreQueryFilters().Select(b => b.Id).SingleAsync());
        await Save(client, "/Cards/Edit", ("Input.Name", "Visa"), ("Input.BankId", bank), ("Input.Currency", "USD"),
            ("Input.PeriodStartDay", 1), ("Input.PaymentDay", 1));
        var card = await app.Query(db => db.CreditCards.IgnoreQueryFilters().Select(c => c.Id).SingleAsync());
        var category = await app.Query(db => db.Categories.IgnoreQueryFilters().Where(c => c.Name == "Groceries").Select(c => c.Id).SingleAsync());
        var next = Billing.NextPaymentDate(DateOnly.FromDateTime(DateTime.Today), 1);
        foreach (var (offset, amount) in new[] { (-2, "40"), (-1, "60"), (0, "100"), (1, "200") })
            await Save(client, "/Expenses/Edit", ("Input.Date", next.AddMonths(offset).AddDays(9).ToString("yyyy-MM-dd")),
                ("Input.Amount", amount), ("Input.Currency", "USD"), ("Input.Description", "Charge"),
                ("Input.CategoryId", category), ("Input.Method", "CreditCard"), ("Input.CreditCardId", card));
        await Post(client, $"/Cards/Details/{card}", $"/Cards/Details/{card}?handler=Pay", ("date", Today), ("amount", "20"));
        await Save(client, "/Planned/Edit", ("Input.Month", Month), ("Input.Name", "Food"),
            ("Input.CategoryId", category), ("Input.Amount", "300"), ("Input.Currency", "USD"));
        var html = WebUtility.HtmlDecode(await client.GetStringAsync("/"));
        foreach (var (date, amount) in new[] { (next, "80.00"), (next.AddMonths(1), "100.00"), (next.AddMonths(2), "200.00") })
            Assert.Matches($"""<td>{Regex.Escape(Fmt.Date(date))}</td>\s*<td class="amount">{Regex.Escape(amount)} USD</td>""", html);
        var charts = Regex.Matches(html, """<script type="application/json">(.*?)</script>""", RegexOptions.Singleline);
        using var comparison = JsonDocument.Parse(charts[charts.Count - 1].Groups[1].Value);
        var root = comparison.RootElement;
        var last = root.GetProperty("labels").GetArrayLength() - 1;
        Assert.Equal("Total", root.GetProperty("labels")[last].GetString());
        Assert.Equal(300m, root.GetProperty("series")[0].GetProperty("data")[last].GetDecimal());
        var first = Billing.FirstOfMonth(DateOnly.FromDateTime(DateTime.Today));
        var end = first.AddMonths(1);
        var currentExpense = await app.Query(db => db.Expenses.IgnoreQueryFilters().Where(e => e.Date >= first && e.Date < end).ToListAsync());
        Assert.Equal(currentExpense.Sum(e => e.Amount), root.GetProperty("series")[1].GetProperty("data")[last].GetDecimal());
        var planned = await client.GetStringAsync("/Planned");
        Assert.True(planned.IndexOf("chart-box", StringComparison.Ordinal) < planned.IndexOf("Planned expense list", StringComparison.Ordinal));
    }

    [Fact]
    public async Task DashboardPlansSpendingAndSavingsFromSalary()
    {
        using var app = new App();
        var client = await Register(app, "dashboard@example.com");
        var category = await app.Query(db => db.Categories.IgnoreQueryFilters().Where(c => c.Name == "Groceries").Select(c => c.Id).SingleAsync());
        await Save(client, "/PlannedIncomes/Edit", ("Input.Month", Month), ("Input.Name", "Pay"),
            ("Input.Type", "Salary"), ("Input.Amount", "1000"), ("Input.Currency", "USD"));
        await Save(client, "/Incomes/Edit", ("Input.Date", Today), ("Input.Amount", "500"), ("Input.Currency", "USD"),
            ("Input.Description", "First half"), ("Input.Type", "Salary"), ("Input.Received", "true"));
        await Save(client, "/Incomes/Edit", ("Input.Date", Today), ("Input.Amount", "90"), ("Input.Currency", "USD"),
            ("Input.Description", "Bike"), ("Input.Type", "Sale"), ("Input.Received", "true"));
        await Save(client, "/Expenses/Edit", ("Input.Date", Today), ("Input.Amount", "300"), ("Input.Currency", "USD"),
            ("Input.Description", "Food"), ("Input.CategoryId", category), ("Input.Method", "Cash"));
        await Save(client, "/Planned/Edit", ("Input.Month", Month), ("Input.Name", "Food"),
            ("Input.Amount", "400"), ("Input.Currency", "USD"), ("Input.CategoryId", category));

        async Task AssertRows(params (string Label, string Value)[] rows)
        {
            var page = WebUtility.HtmlDecode(await client.GetStringAsync("/"));
            foreach (var (label, value) in rows)
                Assert.Matches($""">{Regex.Escape(label)}</td><td[^>]*>(− )?{Regex.Escape(value)} USD</td>""", page);
        }

        await AssertRows(("Salary", "1,000.00"), ("Savings goal (20%)", "200.00"), ("Monthly spending limit", "800.00"),
            ("Still free to spend", "400.00"), ("Projected savings", "600.00"));

        var html = WebUtility.HtmlDecode(await client.GetStringAsync("/"));
        var charts = Regex.Matches(html, """<script type="application/json">(.*?)</script>""", RegexOptions.Singleline);
        using var expenses = JsonDocument.Parse(charts[0].Groups[1].Value);
        var series = expenses.RootElement.GetProperty("series");
        Assert.Equal(1, series.GetArrayLength());
        Assert.Equal(300m, series[0].GetProperty("data")[5].GetDecimal());
        Assert.DoesNotContain("Groceries", html);

        await Save(client, "/?handler=Goal", ("percent", "50"));
        await AssertRows(("Monthly spending limit", "500.00"), ("Still free to spend", "100.00"));

        // Card purchases from earlier months count when they are due this month or later.
        var month = DateOnly.ParseExact(Month + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture);
        foreach (var (amount, dueMonths) in new[] { (11m, -1), (20m, 0), (30m, 1), (40m, 2) })
        {
            var description = $"Card {amount}";
            await Save(client, "/Expenses/Edit", ("Input.Date", Today), ("Input.Amount", amount.ToString(CultureInfo.InvariantCulture)),
                ("Input.Currency", "USD"), ("Input.Description", description), ("Input.CategoryId", category), ("Input.Method", "Cash"));
            var bought = month.AddDays(-40);
            var due = month.AddMonths(dueMonths);
            await app.Query(db => db.Expenses.IgnoreQueryFilters().Where(e => e.Description == description)
                .ExecuteUpdateAsync(e => e.SetProperty(x => x.Date, bought).SetProperty(x => x.DueDate, due)));
        }
        await AssertRows(("Paid this month without credit card", "300.00"), ("Card charges due this month", "20.00"),
            ("Card charges due in upcoming billing", "70.00"), ("Still free to spend", "10.00"));
        await Post(client, "/", "/?handler=Goal", ("percent", "101"));
        Assert.Equal(50, await app.Query(db => db.Users.Where(u => u.Email == "dashboard@example.com")
            .Select(u => u.SavingsGoalPercent).SingleAsync()));

        await Post(client, "/", "/Language?returnUrl=%2F", ("culture", "es"));
        html = WebUtility.HtmlDecode(await client.GetStringAsync("/"));
        Assert.Contains("Cuánto puede ahorrar", html);
        Assert.Contains("Ahorros por mes", html);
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
