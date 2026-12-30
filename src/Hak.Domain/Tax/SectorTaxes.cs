namespace Hak.Domain.Tax;

/// <summary>Sản lượng dùng để tính thuế tài nguyên của một nguồn.</summary>
public enum ResourceTaxBasis { Extracted = 1, Commercial = 2 }

/// <summary>Nguồn tài nguyên khai thác: nước mặt, nước dưới đất, khoáng sản… Loại tài nguyên và mã do người dùng khai theo bảng giá của địa phương.</summary>
public sealed class ResourceSource
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public string Kind { get; set; } = "";
    /// <summary>Mã loại tài nguyên trên tờ khai; người dùng khai.</summary>
    public string? TaxCode { get; set; }
    public string Unit { get; set; } = "m3";
    public string? LicenseNo { get; set; }
    public ResourceTaxBasis Basis { get; set; } = ResourceTaxBasis.Extracted;
    public Guid ExpenseAccountId { get; set; }
    public Guid? CostCenterId { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAt { get; set; }
    public Guid CreatedBy { get; set; }
    public long RowVersion { get; set; }
}

/// <summary>Giá tính thuế và thuế suất theo quyết định của địa phương, áp dụng từ một ngày. Không sửa: quyết định mới thì khai dòng mới, khai sai thì hủy có lý do.</summary>
public sealed class ResourceTaxRate
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public Guid SourceId { get; set; }
    public DateOnly EffectiveFrom { get; set; }
    public decimal UnitPrice { get; set; }
    public decimal TaxPercent { get; set; }
    public string LegalBasis { get; set; } = "";
    public DateTime CreatedAt { get; set; }
    public Guid CreatedBy { get; set; }
    public DateTime? VoidedAt { get; set; }
    public Guid? VoidedBy { get; set; }
    public string? VoidReason { get; set; }
}

/// <summary>Sổ theo dõi sản lượng khai thác của một nguồn trong một kỳ, chụp lại giá và thuế suất lúc ghi.</summary>
public sealed class ResourceTaxEntry
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public Guid SourceId { get; set; }
    public Guid PeriodId { get; set; }
    public DateOnly PeriodStart { get; set; }
    public DateOnly PeriodEnd { get; set; }
    public decimal ExtractedQuantity { get; set; }
    public decimal CommercialQuantity { get; set; }
    public decimal TaxableQuantity { get; set; }
    public decimal UnitPrice { get; set; }
    public decimal TaxPercent { get; set; }
    /// <summary>Thuế phát sinh trước miễn giảm.</summary>
    public decimal GrossTax { get; set; }
    public decimal Relief { get; set; }
    public decimal Tax { get; set; }
    public string? Note { get; set; }
    public DateTime CreatedAt { get; set; }
    public Guid CreatedBy { get; set; }
    public DateTime? VoidedAt { get; set; }
    public Guid? VoidedBy { get; set; }
    public string? VoidReason { get; set; }
}

public enum WithholdingMethod
{
    /// <summary>Giá hợp đồng chưa gồm thuế nhà thầu: doanh nghiệp nộp thay, thuế là chi phí của doanh nghiệp.</summary>
    Net = 1,
    /// <summary>Giá hợp đồng đã gồm thuế nhà thầu: khấu trừ từ tiền trả nhà thầu.</summary>
    Gross = 2,
}

/// <summary>Điều khoản thuế nhà thầu của một hợp đồng. Tỷ lệ do kế toán nhập theo hợp đồng và quy định đang áp dụng.</summary>
public sealed class WithholdingTaxTerm
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public Guid PartnerId { get; set; }
    public string ContractNo { get; set; } = "";
    public DateOnly? ContractDate { get; set; }
    public string Description { get; set; } = "";
    public WithholdingMethod Method { get; set; }
    public decimal VatPercent { get; set; }
    public decimal CitPercent { get; set; }
    /// <summary>Phần thuế GTGT nộp thay có được khấu trừ đầu vào không.</summary>
    public bool VatDeductible { get; set; } = true;
    public Guid ExpenseAccountId { get; set; }
    public Guid? CostCenterId { get; set; }
    public string LegalBasis { get; set; } = "";
    public DateTime CreatedAt { get; set; }
    public Guid CreatedBy { get; set; }
    public DateTime? VoidedAt { get; set; }
    public Guid? VoidedBy { get; set; }
    public string? VoidReason { get; set; }
}

/// <summary>Một lần tính thuế nhà thầu (theo hóa đơn hoặc lần thanh toán). Bất biến; chỉ có hiệu lực khi chứng từ của nó còn hiệu lực.</summary>
public sealed class WithholdingTaxEntry
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public Guid TermId { get; set; }
    public Guid PartnerId { get; set; }
    public Guid? InvoiceId { get; set; }
    public DateOnly TaxDate { get; set; }
    public WithholdingMethod Method { get; set; }
    public decimal VatPercent { get; set; }
    public decimal CitPercent { get; set; }
    public string Currency { get; set; } = "";
    public decimal? ForeignAmount { get; set; }
    public decimal? ExchangeRate { get; set; }
    /// <summary>Số tiền theo hợp đồng của lần tính này, bằng tiền hạch toán.</summary>
    public decimal ContractAmount { get; set; }
    public decimal VatRevenue { get; set; }
    public decimal CitRevenue { get; set; }
    public decimal VatTax { get; set; }
    public decimal CitTax { get; set; }
    public Guid VoucherId { get; set; }
    public DateTime CreatedAt { get; set; }
    public Guid CreatedBy { get; set; }
}

public sealed record WithholdingAmounts(decimal VatRevenue, decimal CitRevenue, decimal VatTax, decimal CitTax);

/// <summary>
/// Thuế nhà thầu theo tỷ lệ trên doanh thu. Doanh thu tính thuế TNDN không gồm thuế GTGT; doanh thu tính thuế GTGT gồm thuế TNDN và chính thuế GTGT.
/// Giá chưa gồm thuế (NET): doanh thu TNDN = giá ÷ (1 − tỷ lệ TNDN); doanh thu GTGT = doanh thu TNDN ÷ (1 − tỷ lệ GTGT).
/// Giá đã gồm thuế (GROSS): doanh thu GTGT = giá; doanh thu TNDN = giá − thuế GTGT.
/// </summary>
public static class WithholdingCalculator
{
    public static WithholdingAmounts Compute(WithholdingMethod method, decimal amount, decimal vatPercent, decimal citPercent, int decimals)
    {
        decimal R(decimal v) => Hak.Domain.Common.MoneyMath.Round(v, decimals);
        if (method == WithholdingMethod.Gross)
        {
            var vat = R(amount * vatPercent / 100);
            var citRevenue = amount - vat;
            return new(amount, citRevenue, vat, R(citRevenue * citPercent / 100));
        }
        // Nhân trước chia sau trên một lần làm tròn: doanh thu GTGT suy từ doanh thu TNDN chưa làm tròn để không cộng dồn sai số.
        var exactCit = amount * 100 / (100 - citPercent);
        var exactVat = exactCit * 100 / (100 - vatPercent);
        // Thuế là phần chênh giữa hai doanh thu đã làm tròn, nên giá + thuế TNDN + thuế GTGT luôn đúng bằng doanh thu tính thuế GTGT.
        var (cr, vr) = (R(exactCit), R(exactVat));
        return new(vr, cr, vr - cr, cr - amount);
    }
}

/// <summary>Ngưỡng thanh toán không dùng tiền mặt để được trừ chi phí, áp dụng từ một ngày. Người dùng khai theo quy định của từng thời kỳ.</summary>
public sealed class CashPaymentThreshold
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public DateOnly EffectiveFrom { get; set; }
    public decimal Amount { get; set; }
    public string LegalBasis { get; set; } = "";
    public DateTime CreatedAt { get; set; }
    public Guid CreatedBy { get; set; }
    public DateTime? VoidedAt { get; set; }
    public Guid? VoidedBy { get; set; }
    public string? VoidReason { get; set; }
}

/// <summary>
/// Trần chi phí lãi vay được trừ khi tính thuế TNDN của doanh nghiệp có giao dịch liên kết, theo thời kỳ: tỷ lệ % trên lợi nhuận trước lãi vay, thuế, khấu hao (EBITDA)
/// và số năm được chuyển phần vượt trần sang. Người dùng khai kèm căn cứ pháp lý, phần mềm không đặt sẵn số nào. Hủy rồi khai lại khi đổi.
/// </summary>
public sealed class InterestCapRule
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public DateOnly EffectiveFrom { get; set; }
    public decimal CapPercent { get; set; }
    public int CarryForwardYears { get; set; }
    public string LegalBasis { get; set; } = "";
    public DateTime CreatedAt { get; set; }
    public Guid CreatedBy { get; set; }
    public DateTime? VoidedAt { get; set; }
    public Guid? VoidedBy { get; set; }
    public string? VoidReason { get; set; }
}

/// <summary>
/// Người dùng khai năm tính thuế của công ty có giao dịch liên kết hay không (kể cả mua bán, vay mượn trong nhóm công ty). Có thì trần chi phí lãi vay áp cho toàn bộ
/// chi phí lãi vay thuần của năm, kể cả vay ngân hàng. Mỗi năm một dòng còn hiệu lực; chỉ thêm, hủy một lần kèm lý do rồi khai lại.
/// </summary>
public sealed class CitRelatedPartyYear
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public int Year { get; set; }
    public bool HasRelatedParty { get; set; }
    /// <summary>Căn cứ của lời khai: các bên liên kết, loại giao dịch, phụ lục giao dịch liên kết đã lập.</summary>
    public string Basis { get; set; } = "";
    public DateTime CreatedAt { get; set; }
    public Guid CreatedBy { get; set; }
    public DateTime? VoidedAt { get; set; }
    public Guid? VoidedBy { get; set; }
    public string? VoidReason { get; set; }
}

public enum TaxLineMarkKind
{
    /// <summary>Thuế GTGT đầu vào dùng chung cho hoạt động chịu thuế và không chịu thuế: khấu trừ theo tỷ lệ doanh thu.</summary>
    SharedInputVat = 1,
    /// <summary>Thuế GTGT đầu vào chỉ dùng cho hoạt động không chịu thuế: không được khấu trừ.</summary>
    ExemptInputVat = 2,
    /// <summary>Khoản chi không có hóa đơn hợp lệ: gợi ý loại khỏi chi phí được trừ.</summary>
    NoInvoice = 3,
}

/// <summary>Đánh dấu thuế trên một dòng sổ cái đã ghi. Dòng sổ cái không đổi; đánh dấu sai thì gỡ (giữ dấu vết) rồi đánh dấu lại.</summary>
public sealed class TaxLineMark
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public Guid JournalLineId { get; set; }
    public TaxLineMarkKind Kind { get; set; }
    public string? Note { get; set; }
    public DateTime CreatedAt { get; set; }
    public Guid CreatedBy { get; set; }
    public DateTime? VoidedAt { get; set; }
    public Guid? VoidedBy { get; set; }
    public string? VoidReason { get; set; }
}

/// <summary>Kết quả phân bổ thuế GTGT đầu vào dùng chung của một chứng từ khấu trừ. Bất biến; hết hiệu lực khi chứng từ bị hủy hoặc đảo.</summary>
public sealed class VatApportionment
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public Guid VoucherId { get; set; }
    public DateOnly PeriodFrom { get; set; }
    public DateOnly PeriodTo { get; set; }
    /// <summary>Phân bổ lại cả năm: <see cref="NonDeductible"/> là phần chênh so với số đã ghi trong năm.</summary>
    public bool Annual { get; set; }
    public decimal TaxableRevenue { get; set; }
    public decimal TotalRevenue { get; set; }
    public decimal SharedVat { get; set; }
    public decimal ExemptVat { get; set; }
    public decimal NonDeductible { get; set; }
    public DateTime CreatedAt { get; set; }
    public Guid CreatedBy { get; set; }
}
