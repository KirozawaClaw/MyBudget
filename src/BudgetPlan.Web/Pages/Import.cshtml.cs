using System.Globalization;
using System.Text;
using BudgetPlan.Web.Data;
using BudgetPlan.Web.Models;
using BudgetPlan.Web.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace BudgetPlan.Web.Pages;

public class ImportModel(AppDbContext db) : AppPageModel(db)
{
    [BindProperty(SupportsGet = true)]
    public string Kind { get; set; } = "expenses";

    [BindProperty]
    public string? CsvText { get; set; }

    [BindProperty]
    public IFormFile? CsvFile { get; set; }

    [BindProperty]
    public bool ConfirmDuplicates { get; set; }

    public int DuplicateCount { get; private set; }
    public bool IsExpense => Kind == "expenses";

    public IActionResult OnGet() => ValidKind() ? Page() : NotFound();

    public async Task<IActionResult> OnPostAsync()
    {
        if (!ValidKind()) return NotFound();
        if (!ModelState.IsValid) return Page();

        var hasText = !string.IsNullOrWhiteSpace(CsvText);
        var hasFile = CsvFile is { Length: > 0 };
        if (hasText == hasFile)
        {
            Error("Choose a CSV file or paste data, but not both.");
            return Page();
        }
        if ((hasFile && CsvFile!.Length > TransactionCsv.MaxBytes)
            || (hasText && Encoding.UTF8.GetByteCount(CsvText!) > TransactionCsv.MaxBytes))
        {
            Error("The import must be no larger than 1 MB.");
            return Page();
        }

        if (hasFile)
        {
            try
            {
                using var reader = new StreamReader(CsvFile!.OpenReadStream(), new UTF8Encoding(false, true),
                    detectEncodingFromByteOrderMarks: false);
                CsvText = await reader.ReadToEndAsync();
                ModelState.Remove(nameof(CsvText));
            }
            catch (DecoderFallbackException)
            {
                Error("The CSV file must be UTF-8 encoded.");
                return Page();
            }
        }

        var parsed = TransactionCsv.Read(CsvText!, IsExpense);
        if (parsed.Error is not null)
        {
            Error(parsed.Error, parsed.ErrorLine);
            return Page();
        }

        var rates = await Queries.Rates();
        var categories = await Db.Categories.AsNoTracking().ToListAsync();
        var accounts = await Db.BankAccounts.AsNoTracking().ToListAsync();
        var cards = await Db.CreditCards.AsNoTracking().ToListAsync();
        var expenses = new List<Expense>();
        var incomes = new List<Income>();

        foreach (var row in parsed.Rows)
        {
            var fields = row.Fields;
            string Get(string name) => fields.GetValueOrDefault(name, "");
            if (!DateOnly.TryParseExact(Get("Date"), "yyyy-MM-dd", CultureInfo.InvariantCulture,
                    DateTimeStyles.None, out var date) || date.Year is < 1900 or > 2199)
            {
                Error("Row {0}: enter a date in YYYY-MM-DD format between 1900 and 2199.", row.Line);
                continue;
            }
            var amountText = Get("Amount");
            var decimalPoint = amountText.IndexOf('.');
            if (!decimal.TryParse(amountText, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var amount)
                || amount is < 0.01m or > 999_999_999_999m
                || (decimalPoint >= 0 && amountText.Length - decimalPoint - 1 > 2))
            {
                Error("Row {0}: amount must be positive, with at most two decimal places.", row.Line);
                continue;
            }
            var currency = Get("Currency").ToUpperInvariant();
            if (!rates.Currencies.Contains(currency))
            {
                Error("Row {0}: select a configured currency.", row.Line);
                continue;
            }
            var description = Get("Description");
            if (string.IsNullOrWhiteSpace(description) || description.Length > 200)
            {
                Error("Row {0}: description must contain 1 to 200 characters.", row.Line);
                continue;
            }
            var accountName = Get("BankAccount");
            var matchingAccounts = accountName.Length == 0 ? [] :
                accounts.Where(a => string.Equals(a.Name, accountName, StringComparison.OrdinalIgnoreCase)).ToList();
            if (accountName.Length > 0 && (matchingAccounts.Count != 1 || matchingAccounts[0].Currency != currency))
            {
                Error("Row {0}: bank account must be unique and use the transaction currency.", row.Line);
                continue;
            }
            var account = matchingAccounts.SingleOrDefault();

            if (IsExpense)
            {
                var categoryName = Get("Category");
                var matches = categories.Where(c =>
                    string.Equals(CategoryNames.Canonical(c.Name), CategoryNames.Canonical(categoryName),
                        StringComparison.OrdinalIgnoreCase)).ToList();
                if (matches.Count != 1)
                {
                    Error("Row {0}: category must match one of your unique categories.", row.Line);
                    continue;
                }
                if (!TryEnum(Get("PaymentMethod"), out PaymentMethod method))
                {
                    Error("Row {0}: select a valid payment method from the template.", row.Line);
                    continue;
                }
                var cardName = Get("CreditCard");
                var matchingCards = cardName.Length == 0 ? [] :
                    cards.Where(c => string.Equals(c.Name, cardName, StringComparison.OrdinalIgnoreCase)).ToList();
                if ((method == PaymentMethod.CreditCard && (matchingCards.Count != 1 || matchingCards[0].Currency != currency))
                    || (method != PaymentMethod.CreditCard && cardName.Length > 0))
                {
                    Error("Row {0}: credit card must be unique, match the currency, and be used only for credit-card expenses.", row.Line);
                    continue;
                }
                if (accountName.Length > 0 && method is not (PaymentMethod.DebitCard or PaymentMethod.BankTransfer))
                {
                    Error("Row {0}: a bank account is only allowed for debit-card or bank-transfer expenses.", row.Line);
                    continue;
                }
                var card = matchingCards.SingleOrDefault();
                expenses.Add(new Expense
                {
                    Date = date, Amount = amount, Currency = currency, Description = description,
                    CategoryId = matches[0].Id, Method = method, BankAccountId = account?.Id,
                    CreditCardId = card?.Id,
                    DueDate = card is null ? null : Billing.DueDate(date, card.PeriodStartDay, card.PaymentDay)
                });
            }
            else
            {
                if (!TryEnum(Get("Type"), out IncomeType type))
                {
                    Error("Row {0}: select a valid income type from the template.", row.Line);
                    continue;
                }
                if (!bool.TryParse(Get("Received"), out var received))
                {
                    Error("Row {0}: Received must be true or false.", row.Line);
                    continue;
                }
                incomes.Add(new Income
                {
                    Date = date, Amount = amount, Currency = currency, Description = description,
                    Type = type, Received = received, BankAccountId = account?.Id
                });
            }
        }
        if (!ModelState.IsValid) return Page();

        if (IsExpense)
        {
            var first = expenses.Min(e => e.Date);
            var last = expenses.Max(e => e.Date);
            var existing = await Db.Expenses.AsNoTracking().Where(e => e.Date >= first && e.Date <= last).ToListAsync();
            var seen = existing.Select(ExpenseKey).ToHashSet();
            DuplicateCount = expenses.Count(e => !seen.Add(ExpenseKey(e)));
        }
        else
        {
            var first = incomes.Min(i => i.Date);
            var last = incomes.Max(i => i.Date);
            var existing = await Db.Incomes.AsNoTracking().Where(i => i.Date >= first && i.Date <= last).ToListAsync();
            var seen = existing.Select(IncomeKey).ToHashSet();
            DuplicateCount = incomes.Count(i => !seen.Add(IncomeKey(i)));
        }

        if (DuplicateCount > 0 && !ConfirmDuplicates)
        {
            Error("{0} possible duplicate transaction(s) found. Confirm below to import them anyway.", DuplicateCount);
            return Page();
        }

        foreach (var expense in expenses)
        {
            Db.Expenses.Add(expense);
            await Ledger.Post(expense, 1);
        }
        foreach (var income in incomes)
        {
            Db.Incomes.Add(income);
            await Ledger.Post(income, 1);
        }
        await Db.SaveChangesAsync();
        Message = L["Imported {0} transaction(s).", expenses.Count + incomes.Count];
        return RedirectToPage(IsExpense ? "/Expenses/Index" : "/Incomes/Index");
    }

    private bool ValidKind() => Kind is "expenses" or "incomes";

    private static bool TryEnum<T>(string value, out T result) where T : struct, Enum
    {
        result = default;
        return Enum.GetNames<T>().Contains(value, StringComparer.OrdinalIgnoreCase)
            && Enum.TryParse(value, ignoreCase: true, out result);
    }

    private static (DateOnly, decimal, string, string, int, PaymentMethod, int?, int?) ExpenseKey(Expense e) =>
        (e.Date, e.Amount, e.Currency, e.Description, e.CategoryId, e.Method, e.BankAccountId, e.CreditCardId);

    private static (DateOnly, decimal, string, string, IncomeType, bool, int?) IncomeKey(Income i) =>
        (i.Date, i.Amount, i.Currency, i.Description, i.Type, i.Received, i.BankAccountId);
}
