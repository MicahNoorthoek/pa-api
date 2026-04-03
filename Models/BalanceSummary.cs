namespace TransactionPortal.Models;

public class BalanceSummary
{
    public string PartNumber { get; set; } = string.Empty;
    public decimal BalanceQuantity { get; set; }
    public DateTime? BalanceDay { get; set; }
}
