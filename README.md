# BudgetPlan

A self-hosted, multi-user budget web site (ASP.NET Core 8 Razor Pages, SQLite). Available in English and Spanish.

## Run

Requires the [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0).

```powershell
$env:Admin__Email = "admin@example.com"
$env:Admin__Password = "use-a-long-unique-secret"
dotnet run --project src\BudgetPlan.Web --urls http://localhost:5000
```

Open the address and sign up. The database is created and upgraded automatically at start.

To deploy, publish and run **from the publish folder**:

```powershell
dotnet publish src\BudgetPlan.Web -c Release -o publish
cd publish
dotnet BudgetPlan.Web.dll --urls http://0.0.0.0:5000
```

## Configuration

Set in `appsettings.json` or as environment variables.

| Setting | Environment variable | Purpose |
|---|---|---|
| `DataDirectory` | `DataDirectory` | Folder for the database and sign-in keys. Default `App_Data`. |
| `StockPrices:ApiKey` | `StockPrices__ApiKey` | [Alpha Vantage](https://www.alphavantage.co/support/#api-key) key for online stock prices. Without it, prices are entered by hand. |
| `Admin:Email` | `Admin__Email` | Bootstrap an administrator on startup. If that e-mail already has an account, it is granted the administrator role. |
| `Admin:Password` | `Admin__Password` | Required only when the configured administrator e-mail does not yet have an account. |

### Administrator setup

There is no built-in/default administrator password. Configure `Admin__Email` and, for a new account,
`Admin__Password` before starting the app. For example, in PowerShell:

```powershell
$env:Admin__Email = "admin@example.com"
$env:Admin__Password = "use-a-long-unique-secret"
dotnet run --project src\BudgetPlan.Web --urls http://localhost:5000
```

The configured account is created if needed and granted the Administrator role. An existing account with that
e-mail is promoted without changing its password. Remove the bootstrap variables after the first successful
startup. Administrators can open **Manage users** to grant or remove admin access, lock or unlock accounts,
and delete users. An administrator cannot lock, delete, or remove their own admin access; the last administrator
cannot be removed. Deleting a user permanently deletes all of that user's budget data.

## Security and backups

- The site serves plain HTTP. If it is reachable beyond your own machine, put it behind a reverse proxy with HTTPS
  and set `ASPNETCORE_FORWARDEDHEADERS_ENABLED=true`.
- Anyone who can reach the site can create an account. Each user sees only their own data; administrator pages
  require the Administrator role.
- Back up the whole data folder (stop the app first). It is not encrypted, so restrict who can read it.
- There is no password recovery by e-mail.

## Getting started

1. **Settings and currencies:** add exchange rates if you use more than your main currency.
2. **Setup:** add banks, then bank accounts and credit cards.
3. **Planned:** enter the month's expected expenses (they can be copied from the previous month).
4. Record expenses and incomes.

## How the figures work

**Card billing.** A card has a billing start day and a payment day. A charge is due on the first payment day after
its billing period closes. With a period from the 15th to the 14th, paid on the 1st, a purchase up to 14 February is
due 1 March and one from 15 February is due 1 April. Card payments settle the oldest statement first.

**Money you can spend until the next card payment** (the earliest next payment date among your cards, or the end
of the month without cards):

1. Balances of the accounts marked as available, minus what each card requires on its next payment date.
2. The same, minus this month's unpaid planned expenses (per category, planned minus spent, never below zero).
   A card purchase counts as spent, even if the card is paid later.
3. The same, plus income marked as expected and dated up to that payment date.

**Balances.** Expenses paid from an account, received income, card payments and repayments update the account
balance automatically.

**Shared payments.** Only your own part counts as your expense. The full amount is charged to the card or account,
and repayments are added back to the account you choose.

**Investments.** An institution's balance is the money *not* placed in plans or stocks. Plans earn simple or monthly
compound interest until the end of their term. The history chart gets one point on each day you open the page.

**Currencies.** Totals, including past months, are converted with the current exchange rates.
Money fields show grouped values and the selected currency when not being edited; enter decimals with a dot.
Default category names are displayed in the selected language. Custom names remain as entered, except names
that exactly match a default category name.

## Development

```powershell
dotnet test
dotnet tool restore
dotnet ef migrations add <Name> --project src\BudgetPlan.Web -o Data\Migrations
```

User interface texts use the English text as key; add the Spanish translation to
`src\BudgetPlan.Web\Resources\SharedResource.es.resx`. A test fails when one is missing.
