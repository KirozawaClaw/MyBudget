using System.ComponentModel.DataAnnotations;
using System.Globalization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding.Metadata;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Options;

namespace BudgetPlan.Web.Services;

public static class Fmt
{
    public static string Money(decimal amount, string currency) => $"{amount:N2} {currency}";

    public static string Date(DateOnly date) => date.ToString("d MMM yyyy", CultureInfo.CurrentUICulture);

    public static string Month(DateOnly date) => date.ToString("MMM yyyy", CultureInfo.CurrentUICulture);

    /// <summary>Parses the value of an &lt;input type="month"&gt;, falling back to the current month.</summary>
    public static DateOnly ParseMonth(string? value) =>
        DateOnly.TryParseExact(value, "yyyy-MM", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)
        && d.Year is > 1900 and < 2200
            ? d
            : Billing.FirstOfMonth(DateOnly.FromDateTime(DateTime.Today));
}

public static class CategoryNames
{
    private static readonly Dictionary<string, string> Defaults = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Rent"] = "Rent", ["Alquiler"] = "Rent",
        ["Insurance"] = "Insurance", ["Seguros"] = "Insurance",
        ["Groceries"] = "Groceries", ["Supermercado"] = "Groceries",
        ["Gasoline"] = "Gasoline", ["Gasolina"] = "Gasoline",
        ["Utilities"] = "Utilities", ["Servicios"] = "Utilities",
        ["Dining"] = "Dining", ["Restaurantes"] = "Dining",
        ["Health"] = "Health", ["Salud"] = "Health",
        ["Entertainment"] = "Entertainment", ["Entretenimiento"] = "Entertainment",
        ["Education"] = "Education", ["Educación"] = "Education",
        ["Other"] = "Other", ["Otros"] = "Other"
    };

    public static string Display(string name, IStringLocalizer localizer) =>
        Defaults.TryGetValue(name, out var key) ? localizer[key].Value : name;

    public static string Canonical(string name) => Defaults.GetValueOrDefault(name, name);
}

/// <summary>Gives validation attributes without a message a localizable one.</summary>
public class ValidationMessages : IValidationMetadataProvider
{
    public void CreateValidationMetadata(ValidationMetadataProviderContext context)
    {
        foreach (var attribute in context.ValidationMetadata.ValidatorMetadata.OfType<ValidationAttribute>())
        {
            if (attribute.ErrorMessage is not null || attribute.ErrorMessageResourceName is not null) continue;
            var message = attribute switch
            {
                RequiredAttribute => "The {0} field is required.",
                RangeAttribute => "The {0} field must be between {1} and {2}.",
                StringLengthAttribute => "The {0} field must be at most {1} characters.",
                EmailAddressAttribute => "The {0} field is not a valid e-mail address.",
                CompareAttribute => "The passwords do not match.",
                RegularExpressionAttribute => "The {0} field has an invalid format.",
                _ => null
            };
            if (message is not null) attribute.ErrorMessage = message;
        }
    }
}

public class BindingMessages(IStringLocalizerFactory factory) : IConfigureOptions<MvcOptions>
{
    public void Configure(MvcOptions options)
    {
        var l = factory.Create(typeof(SharedResource));
        var messages = options.ModelBindingMessageProvider;
        messages.SetValueMustNotBeNullAccessor(_ => l["A value is required."]);
        messages.SetValueMustBeANumberAccessor(field => l["The {0} field must be a number.", field]);
        messages.SetAttemptedValueIsInvalidAccessor((value, _) => l["The value '{0}' is not valid.", value]);
    }
}
