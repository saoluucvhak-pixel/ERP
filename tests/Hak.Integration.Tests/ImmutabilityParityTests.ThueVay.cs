namespace Hak.Integration.Tests;

/// <summary>Phase79: lời khai có giao dịch liên kết theo năm (cit_related_party_years) được bảo vệ như trần lãi vay ở cả SQLite và PostgreSQL: không xóa, chỉ hủy một lần, không sửa nội dung.</summary>
public partial class ImmutabilityParityTests
{
    [Fact]
    public void RelatedPartyYears_AreProtectedTheSameWayOnBothProviders()
    {
        foreach (var op in new[] { "cit_related_party_years:UPDATE", "cit_related_party_years:DELETE" })
        {
            Assert.Contains(op, Coverage(Sqlite));
            Assert.Contains(op, Coverage(Postgres));
        }
        var sqlite = FrozenColumns(Sqlite, "cit_related_party_years");
        Assert.Equal(new[] { "basis", "company_id", "has_related_party", "year" }, sqlite.ToArray());
        Assert.True(sqlite.SetEquals(FrozenColumns(Postgres, "cit_related_party_years")));
    }
}
