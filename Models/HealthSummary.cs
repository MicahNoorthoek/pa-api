namespace TransactionPortal.Models;

public class HealthSummary
{
    public string DailyImportStatus { get; set; } = "Unknown";
    public string DailyExportStatus { get; set; } = "Unknown";
    public DateTime? LastImportAt { get; set; }
    public DateTime? LastExportAt { get; set; }
    public DateTime? LatestMsegDate { get; set; }
    public int TotalFeedErrors { get; set; }
    public int PendingRawRows { get; set; }
}
