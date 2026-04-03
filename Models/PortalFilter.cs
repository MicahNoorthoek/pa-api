namespace TransactionPortal.Models;

public class PortalFilter
{
    public string Category { get; set; } = "Incoming Transactions";
    public string? SearchText { get; set; }
    public string? StartDate { get; set; }
    public string? EndDate { get; set; }
    public string? Plant { get; set; }
    public string? PartNumber { get; set; }
}
