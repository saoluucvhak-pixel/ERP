namespace Hak.Integration.Tests;

/// <summary>L12 (rà soát 30/12/2026): lô, số sê-ri và sổ lô (Phase76) chỉ thêm, không sửa, không xóa ở cả hai provider.</summary>
public partial class ImmutabilityParityTests
{
    [Fact]
    public void LotLedger_IsAppendOnly_OnBothProviders()
    {
        var sqlite = Coverage(Sqlite);
        var postgres = Coverage(Postgres);
        foreach (var t in new[] { "stock_lots", "stock_lot_entries" })
            foreach (var op in new[] { "UPDATE", "DELETE" })
            {
                Assert.Contains($"{t}:{op}", sqlite);
                Assert.Contains($"{t}:{op}", postgres);
            }
    }
}
