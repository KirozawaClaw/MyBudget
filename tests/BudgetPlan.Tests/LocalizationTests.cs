using System.Text.RegularExpressions;
using System.Xml.Linq;
using BudgetPlan.Web.Models;

namespace BudgetPlan.Tests;

public class LocalizationTests
{
    [Fact]
    public void EveryTextHasASpanishTranslation()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(root.FullName, "BudgetPlan.sln"))) root = root.Parent!;
        var web = Path.Combine(root.FullName, "src", "BudgetPlan.Web");

        var literal = new Regex("""(?:\bL\[|\bError\(|\bName\s*=\s*|ErrorMessage\s*=\s*)"((?:[^"\\]|\\.)*)" """.TrimEnd());
        var keys = Directory.EnumerateFiles(web, "*.cs*", SearchOption.AllDirectories)
            .Where(f => (f.EndsWith(".cs") || f.EndsWith(".cshtml"))
                && !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")
                && !f.Contains("Migrations"))
            .SelectMany(f => literal.Matches(File.ReadAllText(f)).Select(m => m.Groups[1].Value))
            .Concat(new[] { typeof(AccountType), typeof(SavingsActivityType), typeof(PaymentMethod), typeof(IncomeType), typeof(Compounding), typeof(PriceSource) }
                .SelectMany(Enum.GetNames))
            .ToHashSet();

        var spanish = XDocument.Load(Path.Combine(web, "Resources", "SharedResource.es.resx"))
            .Root!.Elements("data").Select(e => (string)e.Attribute("name")!).ToList();

        Assert.Empty(keys.Except(spanish));
        Assert.Equal(spanish.Count, spanish.Distinct(StringComparer.OrdinalIgnoreCase).Count());
    }
}
