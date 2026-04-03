namespace TransactionPortal.Models;

public class DashboardViewModel
{
    public string SelectedCategory { get; set; } = "Incoming Transactions";
    public string? SearchText { get; set; }
    public string? StartDate { get; set; }
    public string? EndDate { get; set; }
    public string? Plant { get; set; }
    public string? PartNumber { get; set; }
    public string? ErrorMessage { get; set; }
    public List<string> Categories { get; set; } = new();
    public List<Dictionary<string, object?>> QueryResults { get; set; } = new();
    public List<TrackedLocation> TrackedLocations { get; set; } = new();
    public List<BalanceSummary> Balances { get; set; } = new();
    public HealthSummary Health { get; set; } = new();
    public PortalStats Stats { get; set; } = new();
    public List<string> Plants { get; set; } = new();
}
