namespace BudgetPlan.Web.Pages;

public record ChartSeries(string Label, decimal[] Data, string? Type = null, string? Stack = null);

/// <param name="Type">Chart.js chart type: bar, line or doughnut.</param>
public record ChartData(string Title, string Type, string[] Labels, ChartSeries[] Series, bool Stacked = false);
