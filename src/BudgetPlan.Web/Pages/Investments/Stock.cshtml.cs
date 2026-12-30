using System.ComponentModel.DataAnnotations;
using BudgetPlan.Web.Data;
using BudgetPlan.Web.Models;
using BudgetPlan.Web.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace BudgetPlan.Web.Pages.Investments;

public class StockModel(AppDbContext db, IStockPriceProvider prices) : AppPageModel(db)
{
    public class InputModel
    {
        [Required, Display(Name = "Institution")]
        public int? InstitutionId { get; set; }

        [Required, StringLength(20), RegularExpression(@"[A-Za-z0-9.\-:^]+"), Display(Name = "Symbol")]
        public string Symbol { get; set; } = "";

        [StringLength(100), Display(Name = "Name")]
        public string? Name { get; set; }

        [Required, Range(0.00000001, 999_999_999_999d), Display(Name = "Quantity")]
        public decimal? Quantity { get; set; }

        [Required, Range(0d, 999_999_999_999d), Display(Name = "Average cost")]
        public decimal? AverageCost { get; set; }

        [Required, Display(Name = "Currency")]
        public string Currency { get; set; } = "";

        [Display(Name = "Price source")]
        public PriceSource PriceSource { get; set; }

        [Range(0d, 999_999_999_999d), Display(Name = "Current price")]
        public decimal? CurrentPrice { get; set; }
    }

    [BindProperty]
    public InputModel Input { get; set; } = new();

    public bool OnlinePricesAvailable => prices.IsConfigured;

    public async Task<IActionResult> OnGetAsync(int? id)
    {
        if (id is null)
        {
            Input.Currency = (await Queries.Rates()).Base;
            return Page();
        }
        var s = await Db.StockHoldings.SingleOrDefaultAsync(x => x.Id == id);
        if (s is null) return NotFound();
        Input = new InputModel
        {
            InstitutionId = s.InstitutionId, Symbol = s.Symbol, Name = s.Name, Quantity = s.Quantity,
            AverageCost = s.AverageCost, Currency = s.Currency, PriceSource = s.PriceSource, CurrentPrice = s.CurrentPrice
        };
        return Page();
    }

    public async Task<IActionResult> OnPostAsync(int? id, CancellationToken ct)
    {
        var item = id is null ? new StockHolding() : await Db.StockHoldings.SingleOrDefaultAsync(x => x.Id == id, ct);
        if (item is null) return NotFound();

        await ValidateCurrency(Input.Currency);
        if (!await Db.Institutions.AnyAsync(i => i.Id == Input.InstitutionId, ct)) Error("Select an institution.");
        if (!ModelState.IsValid) return Page();

        var symbol = Input.Symbol.ToUpperInvariant();
        var price = Input.CurrentPrice;
        var priceChanged = price is not null && price != item.CurrentPrice;
        if (Input.PriceSource == PriceSource.Online && await prices.GetPrice(symbol, ct) is decimal online)
        {
            price = online;
            priceChanged = true;
        }
        // Without any known price, start from the cost so the holding is not valued at zero.
        price ??= item.Symbol == symbol && item.CurrentPrice > 0 ? item.CurrentPrice : Input.AverageCost!.Value;

        item.InstitutionId = Input.InstitutionId!.Value;
        item.Symbol = symbol;
        item.Name = Input.Name?.Trim() ?? "";
        item.Quantity = Input.Quantity!.Value;
        item.AverageCost = Input.AverageCost!.Value;
        item.Currency = Input.Currency;
        item.PriceSource = Input.PriceSource;
        item.CurrentPrice = price.Value;
        if (priceChanged) item.PriceUpdatedAt = DateTime.UtcNow;
        if (id is null) Db.StockHoldings.Add(item);
        await Db.SaveChangesAsync(ct);
        return RedirectToPage("Index");
    }
}
