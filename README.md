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

### Docker Compose

Compose uses a prebuilt image from **GitHub Container Registry**:
`ghcr.io/kirozawaclaw/mybudget:main`. The image supports Linux AMD64 and ARM64, including Debian.
Your server does not download source code or build the application.

#### First publication (repository owner)

1. Push the application, Dockerfile and `.github/workflows/publish-image.yml` to `main`.
2. Enable GitHub Actions and allow this workflow to publish packages. It uses GitHub's automatic
   `GITHUB_TOKEN`; no manually configured token or repository secret is needed.
3. Wait for **Publish container image** to succeed in the repository's Actions tab. You can also run it manually
   on `main`.
4. In your GitHub account's **Packages**, open **mybudget → Package settings → Change visibility → Public**.
   New packages may be private initially. Making the image public exposes its application binaries to anyone.

**The image must be published and public before token-free deployment will work.** Merely adding the workflow
does not publish it. If you keep the package private, the server still needs registry authentication.

#### Launch on Debian

Install Docker Engine and the Compose plugin. Copy only `docker-composer.yml` to your deployment directory:

```bash
export Admin__Email='admin@example.com'
export Admin__Password='use-a-long-unique-secret'
docker compose -f docker-composer.yml up -d --pull always
```

No GitHub token is required to pull a public image. Open http://localhost:5000 on the host.
The port is bound to the host's loopback interface by default; use an HTTPS reverse proxy for remote access.
After the first successful startup, remove the bootstrap variables and recreate the container:

```bash
unset Admin__Email Admin__Password
docker compose -f docker-composer.yml up -d
```

For PowerShell, use `$env:Admin__Email` and `$env:Admin__Password` instead of `export`,
and `Remove-Item Env:\Admin__Email, Env:\Admin__Password` instead of `unset`.

#### Main updates and releases

Pushes to `main` publish the `main` image. Pushing a Git tag publishes an image tag with the same name
(Docker-invalid characters are sanitized by the workflow). For example, after publishing a `v1.0.0` Git tag:

```bash
export BUDGETPLAN_TAG=v1.0.0
docker compose -f docker-composer.yml up -d --pull always
```

Use `BUDGETPLAN_TAG=main` to return to main. Prefer a fixed release tag for stable deployments; a nonexistent
or unpublished image tag fails the pull. Unpushed local changes are not included in published images.

The named `budgetplan-data` volume contains the SQLite database **and** sign-in keys. It survives container
recreation. Stop the application and back up the entire volume using your Docker host's volume backup procedure;
keep the backup private. Do not remove the volume if you want to keep your data.

For local development without GHCR, run these commands from the repository root:

```bash
docker build -t ghcr.io/kirozawaclaw/mybudget:local .
export BUDGETPLAN_TAG=local
docker compose -f docker-composer.yml up -d --pull never
```

Neither this local build nor public-image deployment needs a GitHub token.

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

### Filters and bulk editing

Month filters (expenses, incomes, planned expenses/incomes and savings), and the report month/range/category
filters are saved to your account and restored across browsers and devices. Expense category filters are saved
too; select **All categories** and press **Filter category** to clear one. A deleted category is cleared with a warning.
Changing the month on any of these pages loads that month automatically. On Expenses and Reports, the filter
button applies the other changes; changing the month retains the last applied category rather than an
unsubmitted selection.

Select transaction checkboxes, then **Edit selected** to change expense categories, dates or payment details,
or income types, dates or received status. Empty fields keep existing values. Check **Change payment details**
to replace the payment method and linked account/card on all selected expenses; currencies must match.
You can also delete the selected transactions after confirmation. Updates and deletes are all-or-nothing and
update account balances; bulk expense deletion also reverses repayments for any shared expenses.
Selection applies only to the transactions shown, with a maximum of 1,000 per batch.

**Reports** includes a separate total-spent line (not added into the category stacks) and the total for the
selected period. Amounts use your own share of expenses and current exchange rates.

### Planned incomes

Open **Planned incomes** to add monthly income targets by type and currency, and compare them with income
actually received that month. These plans do not create transactions, change account balances, or add to the
dashboard's expected-income projection. Record expected payments separately in Incomes, and mark them
received when paid. Planned income and expense charts appear above their editable lists.

### Import transactions

Choose **Import** on the expenses or incomes page. Upload a UTF-8 CSV file or paste CSV text or tab-separated
spreadsheet cells, including the header row. Choose one source, not both. A batch can contain up to 1,000
transactions and 1 MB; all rows must pass validation before anything is saved. Standard CSV quoted fields are
supported, including commas and newlines in descriptions.

Expenses (the last two columns may be omitted):

```csv
Date,Amount,Currency,Description,Category,PaymentMethod,BankAccount,CreditCard
2026-02-14,35.50,USD,Groceries,Groceries,Cash,,
2026-02-15,75.00,USD,Fuel,Gasoline,CreditCard,,Visa
```

Incomes (`BankAccount` may be omitted):

```csv
Date,Amount,Currency,Description,Type,Received,BankAccount
2026-02-14,1500.00,USD,Salary,Salary,true,Checking
2026-02-20,80.00,USD,Sale,Sale,false,
```

Headers are case-insensitive and may be reordered; unknown or repeated headers are rejected. Dates use
`YYYY-MM-DD` (1900–2199), and amounts must be positive, no greater than 999999999999, with at most two
decimal places and a dot as the decimal separator. Use a configured currency code. Descriptions must have
1–200 characters. Category, bank account and card names must match a unique item belonging to your user;
names are case-insensitive, and English and Spanish default category names are interchangeable. Linked
accounts and cards must use the transaction currency.

- `PaymentMethod`: `Cash`, `DebitCard`, `CreditCard`, `BankTransfer`, or `Other`. A credit-card expense
  requires its `CreditCard` name. A `BankAccount` is optional and only allowed for debit card or bank transfer.
- `Type`: `Salary`, `Freelance`, `Sale`, `InvestmentReturn`, `Gift`, or `Other`. `Received` must be `true`
  or `false`. A linked account's balance is updated only for received income.

Before saving, the importer warns about matching transactions already in your data or repeated within the
batch. Confirm explicitly to import the whole batch anyway; no rows are silently skipped. Matching compares
date, amount, currency, description and all other template fields. Expense shares are not compared, so an
ordinary import may be flagged as a possible match for a shared expense.

## How the figures work

**Card billing.** A card has a billing start day and a payment day. A charge is due on the first payment day after
its billing period closes. With a period from the 15th to the 14th, paid on the 1st, a purchase up to 14 February is
due 1 March and one from 15 February is due 1 April. Card payments settle the oldest statement first.
The dashboard lists the next payment and later outstanding statements from already recorded charges.
Overdue balances are included in the next payment; unknown future purchases are not estimated.

**Money you can spend until the next card payment** (the earliest next payment date among your cards, or the end
of the month without cards):

1. Balances of the accounts marked as available, minus what each card requires on its next payment date.
2. The same, minus this month's unpaid planned expenses (per category, planned minus spent, never below zero).
   A card purchase counts as spent, even if the card is paid later.
3. The same, plus income marked as expected and dated up to that payment date.

**Balances.** Expenses paid from an account, received income, card payments and repayments update the account
balance automatically.

**Savings.** Open **Savings** to record deposits, withdrawals and actual dividends/interest against a bank account
whose type is Savings. A deposit can transfer money from a checking account, and a withdrawal can transfer it
back; both accounts must use the same currency. Leave the transfer account empty for an external deposit or
withdrawal. Dividends are credited directly to savings and must not have a transfer account. These movements
update balances but do not create ordinary income or expenses. Do not also record the same dividend as income.
Editing or deleting an activity reverses its old balance changes.

The dashboard shows your current savings balance and six months of deposits, withdrawals and dividends.
The Savings page lets you select a month and review or edit its activities. Net added is deposits minus
withdrawals plus dividends. Monthly figures include only explicitly recorded savings activity, not starting
balances, manual balance adjustments or transactions entered in other sections; historical balances are not
inferred. Exclude a savings account from **Count towards available money** if it should not be spendable.
Accounts with savings activity cannot be deleted or have their currency/type changed until that activity is removed.

**Dashboard and monthly plan.** The top cards show your total savings (all savings accounts), this month's
spending limit, what is still free to spend (with a per-day figure) and your projected savings:

- Spending limit = salary − savings goal. The goal is a percentage of salary (20% by default) that you can
  change on the dashboard.
- Still free to spend = spending limit − payments this month without a credit card − credit card charges due
  this month − card charges due in upcoming billing − remaining planned expenses (only the unspent part of each
  category's plan).
- Projected savings = salary − those same payments, card charges and planned expenses.

Salary is the higher of your planned Salary income and the Salary incomes recorded (received or expected) that
month. Other income types are shown separately and not counted. Card purchases count by their payment date, not
their purchase date, even if already paid. Upcoming billing is reserved now and counted again in the month it is
due. Unpaid card charges from earlier months are not included; they appear in the next card payment. The
dashboard also charts total expenses per month by purchase date; the category breakdown is in **Reports**.

**Shared payments.** Only your own part counts as your expense. The full amount is charged to the card or account,
and repayments are added back to the account you choose.
The **Lending** section charts paid and outstanding amounts by person, and compares the total lent
(the sum of everyone else's shares) with the sum of their payments received.
Both charts use your main currency at current exchange rates and exclude your own portion of shared payments.

**Investments.** An institution's balance is the money *not* placed in plans or stocks. Plans earn simple or monthly
compound interest until the end of their term. The history chart gets one point on each day you open the page.
The page breaks total value into uninvested institution cash + active plans (principal and accrued returns) +
stocks (quantity times last entered/refreshed price), all converted at current exchange rates. Future plans
are excluded, and plans stop earning at maturity. Prices are not a live feed.

**Currencies.** Totals, including past months, are converted with the current exchange rates.
Money fields show grouped values and the selected currency when not being edited; enter decimals with a dot.
Default category names are displayed in the selected language. Custom names remain as entered, except names
that match a default category name ignoring case.

## Development

```powershell
dotnet test
dotnet tool restore
dotnet ef migrations add <Name> --project src\BudgetPlan.Web -o Data\Migrations
```

User interface texts use the English text as key; add the Spanish translation to
`src\BudgetPlan.Web\Resources\SharedResource.es.resx`. A test fails when one is missing.
