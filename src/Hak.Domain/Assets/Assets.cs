using Hak.Domain.Common;

namespace Hak.Domain.Assets;

/// <summary>TSCĐ (depreciated, with an accumulated-depreciation account) or CCDC / prepaid cost (allocated straight off its own account).</summary>
public enum AssetClass { FixedAsset = 1, Tool = 2 }

/// <summary>Bản chất nghiệp vụ của thẻ thuộc lớp <see cref="AssetClass.Tool"/>: công cụ dụng cụ (có số lượng, đơn vị, kho xuất) hoặc chi phí trả trước (có hợp đồng, nhà cung cấp).
/// Hai loại dùng chung bộ máy phân bổ. Null = thẻ cũ chưa phân loại, cần người dùng xác nhận.</summary>
public enum AllocationKind { Tool = 1, Prepaid = 2 }

/// <summary>
/// Phương pháp khấu hao / phân bổ chọn theo từng thẻ. Căn cứ và điều kiện áp dụng từng phương pháp: legal/KHAU-HAO/CAN-CU-KHAU-HAO.md (Thông tư 45/2013/TT-BTC Điều 9, Điều 13, đã sửa đổi).
/// StraightLine: đường thẳng theo tháng, tháng đầu / cuối theo <see cref="ProrationPolicy"/>.
/// TimeBased: theo số ngày thực tế từ ngày bắt đầu đến ngày kết thúc phân bổ (ví dụ bảo hiểm 15/03 đến 14/03 năm sau).
/// UnitsOfProduction: theo sản lượng — số phân bổ lũy kế = nguyên giá × sản lượng thực tế lũy kế ÷ tổng sản lượng dự kiến; sản lượng nhập theo từng kỳ.
/// DecliningBalance: số dư giảm dần có điều chỉnh — mỗi năm = giá trị còn lại đầu năm × tỷ lệ đường thẳng × hệ số; khi mức này nhỏ hơn mức đường thẳng của phần còn lại thì chuyển sang đường thẳng.
/// </summary>
public enum DepreciationMethod { StraightLine = 1, TimeBased = 2, UnitsOfProduction = 3, DecliningBalance = 4 }

/// <summary>
/// How the first and last month are counted. Thông tư 45/2013 Điều 9 khoản 9: trích / thôi trích khấu hao TSCĐ từ ngày (theo số ngày của tháng) TSCĐ tăng / giảm → Daily; FullMonth là chính sách kế toán nội bộ (chênh lệch phải điều chỉnh khi tính thuế).
/// FullMonth: the in-service month counts fully, the disposal month does not count.
/// Daily: by days used (start day and the day before disposal inclusive) over the days in the month.
/// </summary>
public enum ProrationPolicy { FullMonth = 1, Daily = 2 }

/// <summary>
/// Kỳ ghi sổ khấu hao / phân bổ của một thẻ: hàng tháng (mặc định), hàng quý hoặc hàng năm (theo năm tài chính của công ty).
/// Số phải ghi mỗi kỳ vẫn là lũy kế theo kế hoạch trừ số đã ghi, nên ghi theo quý hoặc năm thì dồn đủ số các tháng trước đó; thẻ kết thúc giữa quý / năm thì ghi nốt phần còn lại ở tháng kết thúc.
/// </summary>
public enum AllocationFrequency { Monthly = 1, Quarterly = 2, Yearly = 3 }

public enum AssetStatus { Draft = 1, Active = 2, Disposed = 3, Cancelled = 9 }

/// <summary>
/// Asset card. Its cost is never booked by this module: it is the sum of already-posted journal lines on the asset account
/// (<see cref="AssetCostSource"/>), so the register and the ledger cannot count the same cost twice.
/// Parameters are frozen once Active; corrections go through disposal reversal or (later) a change document.
/// </summary>
public sealed class LongTermAsset
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public AssetClass Class { get; set; }
    public AssetStatus Status { get; set; } = AssetStatus.Draft;
    /// <summary>Cost account (TSCĐ) or prepaid/tool account (CCDC). Taken from the catalog, never hard-coded.</summary>
    public Guid AssetAccountId { get; set; }
    /// <summary>Accumulated depreciation account; required for fixed assets, null for tools (credited straight to the asset account).</summary>
    public Guid? AccumulatedAccountId { get; set; }
    public Guid ExpenseAccountId { get; set; }
    public DepreciationMethod Method { get; set; } = DepreciationMethod.StraightLine;
    public ProrationPolicy Proration { get; set; } = ProrationPolicy.FullMonth;
    /// <summary>Ghi sổ hàng tháng, hàng quý hoặc hàng năm. Đóng băng khi thẻ đã ghi tăng.</summary>
    public AllocationFrequency AllocationFrequency { get; set; } = AllocationFrequency.Monthly;
    /// <summary>Frozen at activation: Σ cost sources.</summary>
    public decimal OriginalCost { get; set; }
    public decimal ResidualValue { get; set; }
    public int UsefulLifeMonths { get; set; }
    /// <summary>Ngày đưa vào sử dụng / bắt đầu phân bổ.</summary>
    public DateOnly InServiceDate { get; set; }
    /// <summary>
    /// Assets taken over from another system: depreciation already accumulated before <see cref="ScheduleStartDate"/>
    /// (it sits in the opening-balance voucher) and the life still remaining from that date.
    /// </summary>
    public decimal OpeningAccumulated { get; set; }
    public int? RemainingLifeMonths { get; set; }
    public DateOnly ScheduleStartDate { get; set; }
    /// <summary>Ngày cuối cùng của thời gian phân bổ — phương pháp theo thời gian.</summary>
    public DateOnly? ScheduleEndDate { get; set; }
    /// <summary>Hệ số điều chỉnh của phương pháp số dư giảm dần (để trống = tự chọn theo thời gian sử dụng: ≤ 4 năm 1,5; trên 4 đến 6 năm 2,0; trên 6 năm 2,5).</summary>
    public decimal? DecliningFactor { get; set; }
    /// <summary>Tổng sản lượng dự kiến (phương pháp theo sản lượng) và đơn vị sản lượng.</summary>
    public decimal? TotalUnits { get; set; }
    public string? UnitName { get; set; }
    public DateOnly? DisposalDate { get; set; }
    public Guid? DisposalVoucherId { get; set; }
    public string? Note { get; set; }
    /// <summary>Thông tin quản lý, không ảnh hưởng số phân bổ nên bổ sung được cả khi thẻ đang dùng (<see cref="AllocationKind"/>).</summary>
    public AllocationKind? AllocationKind { get; set; }
    public decimal? Quantity { get; set; }
    public string? QuantityUnit { get; set; }
    /// <summary>Số hợp đồng / đơn bảo hiểm / thỏa thuận thuê của chi phí trả trước.</summary>
    public string? ContractRef { get; set; }
    public Guid? SupplierId { get; set; }
    /// <summary>Thông tin ghi trên sổ và thẻ TSCĐ (mẫu S21, S22, S23). Chỉ để nhận dạng, không ảnh hưởng số khấu hao nên sửa được cả khi thẻ đang dùng.</summary>
    public string? Specs { get; set; }
    public string? Origin { get; set; }
    public int? MadeYear { get; set; }
    /// <summary>Công suất hoặc diện tích thiết kế.</summary>
    public string? Capacity { get; set; }
    /// <summary>Biên bản giao nhận TSCĐ làm căn cứ lập thẻ.</summary>
    public string? HandoverNo { get; set; }
    public DateOnly? HandoverDate { get; set; }
    public DateOnly? SuspendedOn { get; set; }
    public string? SuspendReason { get; set; }
    /// <summary>Dụng cụ, phụ tùng kèm theo: danh sách tên, đơn vị, số lượng, giá trị.</summary>
    public string? AccessoriesJson { get; set; }
    /// <summary>TSCĐ mà khoản chi phí trả trước này phục vụ: đại tu phân bổ nhiều kỳ, phí bảo hiểm. Chỉ khai cho chi phí trả trước; thông tin quản lý, không đổi số phân bổ.</summary>
    public Guid? ParentAssetId { get; set; }
    /// <summary>Phiếu sửa chữa (SCTS) đã tập hợp chi phí của khoản trả trước này.</summary>
    public Guid? SourceRepairId { get; set; }
    public DateOnly? WarrantyUntil { get; set; }
    public string? WarrantyProvider { get; set; }
    public string? WarrantyNote { get; set; }
    /// <summary>Nguyên giá tối đa được tính khấu hao vào chi phí được trừ khi tính thuế TNDN (ví dụ ô tô chở người đến 9 chỗ). Do người dùng khai, không đổi khấu hao kế toán.</summary>
    public decimal? TaxOriginalCostCap { get; set; }
    /// <summary>Số tháng khấu hao tối thiểu theo quy định thuế; trống là theo kế toán.</summary>
    public int? TaxUsefulLifeMonths { get; set; }
    public DateTime CreatedAt { get; set; }
    public Guid CreatedBy { get; set; }
    public DateTime? ActivatedAt { get; set; }
    public Guid? ActivatedBy { get; set; }
    public long RowVersion { get; set; }
    public List<AssetCostSource> CostSources { get; set; } = [];

    /// <summary>Amount the schedule still has to depreciate from <see cref="ScheduleStartDate"/>.</summary>
    public decimal ScheduleBase => OriginalCost - ResidualValue - OpeningAccumulated;

    /// <summary>Số kỳ tháng của lịch để hiển thị: số tháng sử dụng, hoặc số tháng dương lịch phủ khoảng ngày của phương pháp theo thời gian.</summary>
    public int ScheduleSpanMonths => Method == DepreciationMethod.TimeBased && ScheduleEndDate is { } e
        ? (e.Year * 12 + e.Month) - (ScheduleStartDate.Year * 12 + ScheduleStartDate.Month) + 1
        : ScheduleMonths;
    public int ScheduleMonths => RemainingLifeMonths ?? UsefulLifeMonths;

    /// <summary>Các khoảng ngừng trích khấu hao của thẻ, gắn vào bản sao khi tính (AssetService.Stage). Không lưu ở thẻ; lịch sử nằm ở <see cref="AssetSuspension"/>.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public IReadOnlyList<DepreciationPause> Pauses { get; private set; } = [];

    public LongTermAsset With(IReadOnlyList<DepreciationPause> pauses)
    {
        var a = (LongTermAsset)MemberwiseClone();
        a.Pauses = pauses;
        return a;
    }

    /// <summary>Bản sao để tính khấu hao sau một lần đánh giá lại hoặc nâng cấp: nguyên giá, hao mòn mới và phần thời gian còn lại. Thẻ gốc không đổi; số đã ghi trước <see cref="ScheduleStartDate"/> của bản sao đã nằm trong hao mòn mới.</summary>
    public LongTermAsset After(AssetValueChange r)
    {
        var a = (LongTermAsset)MemberwiseClone();
        (a.OriginalCost, a.OpeningAccumulated, a.ScheduleStartDate) = (r.NewCost, r.NewWear, r.ScheduleStart);
        a.RemainingLifeMonths = r.RemainingMonths ?? a.RemainingLifeMonths;
        a.ScheduleEndDate = r.ScheduleEnd ?? a.ScheduleEndDate;
        a.TotalUnits = r.RemainingUnits ?? a.TotalUnits;
        a.DecliningFactor = r.DecliningFactor ?? a.DecliningFactor;
        return a;
    }
}

/// <summary>Part of a posted journal line (debit on the asset account) that makes up an asset's cost.</summary>
public sealed class AssetCostSource
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public Guid AssetId { get; set; }
    public Guid JournalLineId { get; set; }
    public decimal Amount { get; set; }
}

public enum DepreciationRunStatus { Active = 1, Reversed = 2 }

/// <summary>Depreciation / allocation of all active assets for one accounting period, with the GL voucher it produced.</summary>
public sealed class DepreciationRun
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public Guid PeriodId { get; set; }
    public DateOnly PeriodStart { get; set; }
    public DateOnly PeriodEnd { get; set; }
    public DepreciationRunStatus Status { get; set; } = DepreciationRunStatus.Active;
    public Guid? VoucherId { get; set; }
    public DateTime CreatedAt { get; set; }
    public Guid CreatedBy { get; set; }
    public DateTime? ReversedAt { get; set; }
    public Guid? ReversedBy { get; set; }
}

/// <summary>
/// One asset's depreciation for a run, or its final part booked by a disposal (RunId null, IsDisposal).
/// Append-only; voided once when the run or disposal is reversed.
/// </summary>
public sealed class DepreciationEntry
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public Guid AssetId { get; set; }
    public Guid? RunId { get; set; }
    public bool IsDisposal { get; set; }
    public DateOnly PeriodStart { get; set; }
    public DateOnly PeriodEnd { get; set; }
    public decimal Amount { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? VoidedAt { get; set; }
}

/// <summary>
/// Pure straight-line schedule. Each period books (cumulative target at period end) − (already booked), so rounding never
/// accumulates and the last month always closes exactly at the schedule base. Rounding: MidpointRounding.AwayFromZero.
/// </summary>
public static class DepreciationCalculator
{
    /// <summary>
    /// Kỳ này có phải ghi sổ không: luôn ghi nếu thẻ ghi hàng tháng; hàng quý thì ở tháng cuối quý, hàng năm thì ở tháng cuối năm (tính từ ngày đầu năm tài chính);
    /// và luôn ghi nốt khi kế hoạch hoàn tất trong kỳ này (<paramref name="planComplete"/>), để thẻ kết thúc giữa quý / năm không bị bỏ sót.
    /// </summary>
    public static bool IsBookingPeriod(AllocationFrequency frequency, DateOnly fiscalYearStart, DateOnly fiscalYearEnd, DateOnly periodEnd, bool planComplete)
    {
        if (frequency == AllocationFrequency.Monthly || planComplete) return true;
        if (frequency == AllocationFrequency.Yearly) return periodEnd >= fiscalYearEnd;
        var monthsIn = (periodEnd.Year * 12 + periodEnd.Month) - (fiscalYearStart.Year * 12 + fiscalYearStart.Month) + 1;
        return monthsIn % 3 == 0 || periodEnd >= fiscalYearEnd;
    }

    /// <summary>
    /// Depreciation that should have been booked from <paramref name="start"/> up to and including <paramref name="through"/>.
    /// </summary>
    public static decimal CumulativeTarget(decimal scheduleBase, int months, DateOnly start, DateOnly through, ProrationPolicy proration, int decimals, IReadOnlyList<DepreciationPause>? pauses = null)
    {
        if (months <= 0) throw new DomainException(ErrorCodes.ValidationFailed, "Thời gian khấu hao phải lớn hơn 0 tháng.");
        if (scheduleBase <= 0 || through < start) return 0;
        var (num, den) = Elapsed(start, through, proration, pauses);
        // elapsed = num / den months; target = base × elapsed / months, computed as one exact division before rounding.
        if (num >= (long)months * den) return scheduleBase;
        return MoneyMath.Round(scheduleBase * num / (den * (decimal)months), decimals);
    }

    /// <summary>Theo thời gian: tỷ lệ số ngày đã qua (từ <paramref name="start"/> đến <paramref name="through"/>) trên tổng số ngày đến <paramref name="end"/>; một phép chia chính xác rồi mới làm tròn.</summary>
    public static decimal CumulativeTargetByTime(decimal scheduleBase, DateOnly start, DateOnly end, DateOnly through, int decimals, IReadOnlyList<DepreciationPause>? pauses = null)
    {
        if (end < start) throw new DomainException(ErrorCodes.ValidationFailed, "Ngày kết thúc phân bổ không được trước ngày bắt đầu.");
        if (scheduleBase <= 0 || through < start) return 0;
        // Ngày tạm dừng không tính là đã qua, nên ngày kết thúc lùi đúng số ngày đã dừng.
        long total = end.DayNumber - start.DayNumber + 1, elapsed = through.DayNumber - start.DayNumber + 1 - DepreciationPause.Days(pauses, start, through);
        if (elapsed >= total) return scheduleBase;
        return MoneyMath.Round(scheduleBase * elapsed / total, decimals);
    }

    /// <summary>Theo sản lượng: nguyên giá × sản lượng lũy kế ÷ tổng sản lượng dự kiến (đủ hoặc vượt tổng thì phân bổ hết).</summary>
    public static decimal CumulativeTargetByUnits(decimal scheduleBase, decimal totalUnits, decimal cumulativeUnits, int decimals)
    {
        if (totalUnits <= 0) throw new DomainException(ErrorCodes.ValidationFailed, "Tổng sản lượng dự kiến phải lớn hơn 0.");
        if (scheduleBase <= 0 || cumulativeUnits <= 0) return 0;
        if (cumulativeUnits >= totalUnits) return scheduleBase;
        return MoneyMath.Round(scheduleBase * cumulativeUnits / totalUnits, decimals);
    }

    /// <summary>Hệ số mặc định của số dư giảm dần theo thời gian sử dụng (tháng): ≤ 48 → 1,5; ≤ 72 → 2,0; còn lại 2,5 (Thông tư 45/2013 Điều 13 khoản 2).</summary>
    public static decimal DefaultDecliningFactor(int months) => months <= 48 ? 1.5m : months <= 72 ? 2.0m : 2.5m;

    /// <summary>Hệ số dùng được với thời gian này: tỷ lệ một năm (hệ số × 12 ÷ số tháng) phải dưới 100%, nếu không tài sản hết giá trị trước lịch. Thời gian từ 12 tháng trở xuống chỉ có một năm, chia đều, không dùng đến hệ số.</summary>
    public static bool DecliningFactorFits(int months, decimal factor) => factor > 0 && (months <= 12 || factor * 12m < months);

    /// <summary>
    /// Số phải khấu hao theo từng năm (12 tháng; năm cuối có thể ngắn hơn) của phương pháp số dư giảm dần có điều chỉnh: mỗi năm = giá trị còn lại đầu năm × (hệ số ÷ số năm sử dụng);
    /// khi mức đó nhỏ hơn mức đường thẳng của phần còn lại (còn lại ÷ số năm còn lại) thì các năm còn lại chia đều theo đường thẳng. Tổng các năm đúng bằng <paramref name="scheduleBase"/>.
    /// </summary>
    public static List<(int Months, decimal Amount)> DecliningYears(decimal scheduleBase, int months, decimal factor)
    {
        if (months <= 0) throw new DomainException(ErrorCodes.ValidationFailed, "Thời gian khấu hao phải lớn hơn 0 tháng.");
        if (factor <= 0) throw new DomainException(ErrorCodes.ValidationFailed, "Hệ số số dư giảm dần phải lớn hơn 0.");
        var years = new List<(int, decimal)>();
        var rate = factor * 12m / months;
        var rem = scheduleBase;
        for (var done = 0; done < months;)
        {
            var left = months - done;
            if (left <= 12) { years.Add((left, rem)); break; }
            var remYears = left / 12m;
            var straight = rem / remYears;
            var declining = rem * rate;
            if (declining >= straight) { years.Add((12, declining)); rem -= declining; done += 12; continue; }
            for (var m = left; m > 0; m -= 12) years.Add((Math.Min(12, m), straight * Math.Min(12, m) / 12m));   // chuyển sang đường thẳng cho phần còn lại
            break;
        }
        return years;
    }

    /// <summary>Số dư giảm dần: lũy kế đến <paramref name="through"/>; trong năm chia đều theo tháng (tháng đầu / cuối theo <paramref name="proration"/>).</summary>
    public static decimal CumulativeTargetDeclining(decimal scheduleBase, int months, DateOnly start, DateOnly through, ProrationPolicy proration, decimal factor, int decimals, IReadOnlyList<DepreciationPause>? pauses = null)
    {
        if (scheduleBase <= 0 || through < start) return 0;
        var (num, den) = Elapsed(start, through, proration, pauses);
        if (num >= (long)months * den) return scheduleBase;
        var elapsed = (decimal)num / den;
        decimal cum = 0, covered = 0;
        foreach (var (m, amount) in DecliningYears(scheduleBase, months, factor))
        {
            if (elapsed >= covered + m) { cum += amount; covered += m; continue; }
            cum += amount * (elapsed - covered) / m;
            break;
        }
        // Thẻ mới bị chặn hệ số quá lớn (DecliningFactorFits); thẻ cũ đã ghi theo hệ số đó thì dừng đúng ở cơ sở, không ghi vượt và không đổi số đã ghi.
        return Math.Min(MoneyMath.Round(cum, decimals), scheduleBase);
    }

    /// <summary>Số phải khấu hao / phân bổ lũy kế đến hết <paramref name="through"/> theo phương pháp của thẻ. <paramref name="cumulativeUnits"/>: sản lượng thực tế lũy kế (chỉ phương pháp theo sản lượng).</summary>
    public static decimal Target(LongTermAsset a, DateOnly through, int decimals, decimal cumulativeUnits = 0) => a.Method switch
    {
        DepreciationMethod.TimeBased => CumulativeTargetByTime(a.ScheduleBase, a.ScheduleStartDate,
            a.ScheduleEndDate ?? throw new DomainException(ErrorCodes.ValidationFailed, $"Thẻ {a.Code} chưa có ngày kết thúc phân bổ."), through, decimals, a.Pauses),
        DepreciationMethod.UnitsOfProduction => CumulativeTargetByUnits(a.ScheduleBase,
            a.TotalUnits ?? throw new DomainException(ErrorCodes.ValidationFailed, $"Thẻ {a.Code} chưa có tổng sản lượng dự kiến."), cumulativeUnits, decimals),
        DepreciationMethod.DecliningBalance => CumulativeTargetDeclining(a.ScheduleBase, a.ScheduleMonths, a.ScheduleStartDate, through, a.Proration,
            a.DecliningFactor ?? DefaultDecliningFactor(a.ScheduleMonths), decimals, a.Pauses),
        _ => CumulativeTarget(a.ScheduleBase, a.ScheduleMonths, a.ScheduleStartDate, through, a.Proration, decimals, a.Pauses),
    };

    /// <summary>Số tháng của lịch còn lại từ ngày <paramref name="from"/>, làm tròn lên tháng; hết lịch thì 0. Chỉ cho đường thẳng và số dư giảm dần.</summary>
    public static int MonthsLeft(LongTermAsset a, DateOnly from)
    {
        if (from <= a.ScheduleStartDate) return a.ScheduleMonths;
        var (num, den) = Elapsed(a.ScheduleStartDate, from.AddDays(-1), a.Proration, a.Pauses);
        return (int)Math.Max(0, a.ScheduleMonths - num / den);
    }

    /// <summary>Hệ số số dư giảm dần cho phần lịch còn lại: giữ hệ số đang dùng; không còn dùng được với số tháng còn lại thì lấy hệ số mặc định, cuối cùng là 1 (bằng đường thẳng).</summary>
    public static decimal FactorFor(LongTermAsset a, int months)
        => new[] { a.DecliningFactor ?? DefaultDecliningFactor(a.ScheduleMonths), DefaultDecliningFactor(months), 1m }.First(f => DecliningFactorFits(months, f));

    /// <summary>Ngày cuối cùng còn khấu hao khi ghi giảm: theo thời gian đến hết ngày trước ngày ghi giảm; theo sản lượng đến hết tháng trước (sản lượng tháng ghi giảm chưa có); còn lại theo chính sách tháng đầu / cuối.</summary>
    public static DateOnly LastDay(LongTermAsset a, DateOnly disposalDate) => a.Method switch
    {
        DepreciationMethod.TimeBased => disposalDate.AddDays(-1),
        DepreciationMethod.UnitsOfProduction => new DateOnly(disposalDate.Year, disposalDate.Month, 1).AddDays(-1),
        _ => LastDepreciationDay(disposalDate, a.Proration),
    };

    /// <summary>Số tháng đã trích (phân số đúng), đã bỏ phần tạm dừng: cách tròn tháng bỏ trọn các tháng từ tháng dừng đến trước tháng dùng lại; cách theo ngày bỏ đúng số ngày dừng của từng tháng.</summary>
    internal static (long Num, long Den) Elapsed(DateOnly start, DateOnly through, ProrationPolicy proration, IReadOnlyList<DepreciationPause>? pauses)
    {
        var (num, den) = Elapsed(start, through, proration);
        if (pauses is null || pauses.Count == 0) return (num, den);
        if (proration == ProrationPolicy.FullMonth) return (num - DepreciationPause.WholeMonths(pauses, start, through), 1);
        const long Common = 28L * 29 * 15 * 31;   // bội chung nhỏ nhất của 28, 29, 30, 31 là 377.580
        long paused = 0;
        for (var m = new DateOnly(start.Year, start.Month, 1); m <= through; m = m.AddMonths(1))
        {
            var last = m.AddMonths(1).AddDays(-1);
            paused += DepreciationPause.Days(pauses, m > start ? m : start, last < through ? last : through) * (Common / last.Day);
        }
        if (paused == 0) return (num, den);
        var (n, d) = (num * Common - paused * den, den * Common);
        var g = Gcd(n, d);
        return (n / g, d / g);
    }

    /// <summary>Số tháng (phân số) khấu hao của thẻ sau ngày <paramref name="before"/> đến hết <paramref name="through"/>, tính trong lịch đang áp dụng và đã bỏ phần tạm dừng.</summary>
    public static decimal MonthsBetween(LongTermAsset a, DateOnly before, DateOnly through)
    {
        if (through < a.ScheduleStartDate) return 0;
        var (n1, d1) = Elapsed(a.ScheduleStartDate, through, a.Proration, a.Pauses);
        if (before < a.ScheduleStartDate) return (decimal)n1 / d1;
        var (n0, d0) = Elapsed(a.ScheduleStartDate, before, a.Proration, a.Pauses);
        return (decimal)n1 / d1 - (decimal)n0 / d0;
    }

    private static long Gcd(long a, long b) { while (b != 0) (a, b) = (b, a % b); return Math.Max(1, a); }

    /// <summary>Elapsed months as an exact fraction num/den.</summary>
    internal static (long Num, long Den) Elapsed(DateOnly start, DateOnly through, ProrationPolicy proration)
    {
        var monthIndex = (through.Year * 12 + through.Month) - (start.Year * 12 + start.Month);
        if (proration == ProrationPolicy.FullMonth) return (monthIndex + 1, 1);

        long d1 = DateTime.DaysInMonth(start.Year, start.Month);
        if (monthIndex == 0) return (through.Day - start.Day + 1, d1);
        long d2 = DateTime.DaysInMonth(through.Year, through.Month);
        long first = d1 - start.Day + 1;       // days used in the first month, over d1
        long last = through.Day;               // days used in the last month, over d2
        long full = monthIndex - 1;            // whole months in between
        return (first * d2 + full * d1 * d2 + last * d1, d1 * d2);
    }

    /// <summary>Last day the asset depreciates when disposed on <paramref name="disposalDate"/>.</summary>
    public static DateOnly LastDepreciationDay(DateOnly disposalDate, ProrationPolicy proration)
        => proration == ProrationPolicy.FullMonth ? new DateOnly(disposalDate.Year, disposalDate.Month, 1).AddDays(-1) : disposalDate.AddDays(-1);
}

/// <summary>
/// Chia chi phí khấu hao / phân bổ của một thẻ cho nhiều bộ phận hưởng lợi (ví dụ bảo hiểm, tiền thuê nhà xưởng trả trước). Mỗi dòng là một tài khoản chi phí (và nhãn bộ phận) kèm tỷ lệ %;
/// tổng các dòng cùng <see cref="EffectiveFrom"/> đúng 100. Không có dòng nào thì dùng tài khoản chi phí của thẻ. Mỗi lần đổi là một bộ tỷ lệ mới có ngày hiệu lực, bộ cũ giữ lại:
/// chạy lại một kỳ cũ vẫn lấy đúng tỷ lệ của kỳ đó. Các kỳ đã chạy giữ nguyên (xem <see cref="DepreciationEntrySplit"/>).
/// </summary>
public sealed class AssetExpenseSplit
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public Guid AssetId { get; set; }
    public Guid ExpenseAccountId { get; set; }
    /// <summary>Tên bộ phận / đối tượng hưởng lợi (hiển thị trên diễn giải bút toán và báo cáo).</summary>
    public string? Label { get; set; }
    public decimal Percent { get; set; }
    /// <summary>Trung tâm chi phí nhận phần này: dòng chi phí khấu hao, phân bổ ghi sổ mang bộ phận này để báo cáo theo bộ phận. Trống là không gắn bộ phận.</summary>
    public Guid? CostCenterId { get; set; }
    /// <summary>Bộ tỷ lệ áp dụng cho các kỳ bắt đầu từ ngày này; ngày nhỏ nhất = từ đầu (dữ liệu trước khi có ngày hiệu lực).</summary>
    public DateOnly EffectiveFrom { get; set; } = DateOnly.MinValue;
}

/// <summary>Phần chi phí của một dòng khấu hao / phân bổ chia cho từng tài khoản và bộ phận, ghi lại lúc chạy kỳ. Chỉ thêm, không sửa, không xóa; bị hủy cùng dòng khấu hao cha.</summary>
public sealed class DepreciationEntrySplit
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public Guid EntryId { get; set; }
    public Guid ExpenseAccountId { get; set; }
    public string? Label { get; set; }
    public decimal Amount { get; set; }
    /// <summary>Trung tâm chi phí ghi trên dòng bút toán lúc chạy kỳ / ghi giảm. Chỉ tin khi <see cref="CenterRecorded"/>.</summary>
    public Guid? CostCenterId { get; set; }
    /// <summary>Sai với dòng ghi trước khi có cột trung tâm: trống nghĩa là chưa biết, không phải "không gắn trung tâm".</summary>
    public bool CenterRecorded { get; set; }
    /// <summary>Loại thẻ phân bổ (CCDC / trả trước) tại ngày ghi sổ; trống nếu thẻ chưa phân loại, là TSCĐ, hoặc dòng cũ.</summary>
    public AllocationKind? AllocationKind { get; set; }
}

/// <summary>
/// Một phiên bản thông tin quản lý của thẻ CCDC / chi phí trả trước (loại, số lượng, đơn vị, hợp đồng, liên kết đại tu). Chỉ thêm, không sửa, không xóa.
/// Giá trị tại ngày D là phiên bản có <see cref="EffectiveFrom"/> không sau D, lấy ngày lớn nhất rồi số thứ tự lớn nhất. Ngày nhỏ nhất = từ đầu.
/// </summary>
public sealed class AssetInfoVersion
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public Guid AssetId { get; set; }
    public int Sequence { get; set; }
    public DateOnly EffectiveFrom { get; set; }
    public AllocationKind? AllocationKind { get; set; }
    public decimal? Quantity { get; set; }
    public string? QuantityUnit { get; set; }
    public string? ContractRef { get; set; }
    public Guid? SupplierId { get; set; }
    public Guid? ParentAssetId { get; set; }
    public Guid? SourceRepairId { get; set; }
    /// <summary>Giá trị đang có trên thẻ trước lần sửa đầu tiên (chụp tự động).</summary>
    public bool IsBaseline { get; set; }
    /// <summary>Sửa nhầm (hồi tố), khác với thay đổi thực tế từ một ngày.</summary>
    public bool IsCorrection { get; set; }
    public string? Reason { get; set; }
    public DateTime CreatedAt { get; set; }
    /// <summary>Người có quyền duyệt đã ghi lần sửa.</summary>
    public Guid CreatedBy { get; set; }
}

/// <summary>Chia một số tiền theo tỷ lệ phần trăm: mỗi phần làm tròn tới <c>decimals</c> chữ số, phần chênh do làm tròn dồn vào dòng có tỷ lệ lớn nhất (dòng đầu khi bằng nhau) nên tổng luôn đúng số gốc.
/// Khi cách đó làm dòng lớn nhất trái dấu (số tiền rất nhỏ chia nhiều nơi), chia lại: mỗi phần lấy phần nguyên, các đơn vị nhỏ nhất còn lại giao lần lượt cho phần dư lớn nhất, hòa thì theo thứ tự dòng.</summary>
public static class ExpenseSplitter
{
    public static List<(int Index, decimal Amount)> Split(decimal amount, IReadOnlyList<decimal> percents, int decimals)
    {
        if (percents.Count == 0) throw new DomainException(ErrorCodes.ValidationFailed, "Chưa có tỷ lệ chia.");
        if (percents.Sum() != 100m) throw new DomainException(ErrorCodes.ValidationFailed, "Tổng tỷ lệ chia phải đúng 100%.");
        var parts = percents.Select((p, i) => (Index: i, Amount: MoneyMath.Round(amount * p / 100m, decimals))).ToList();
        var diff = amount - parts.Sum(x => x.Amount);
        if (diff != 0)
        {
            var big = percents.Select((p, i) => (p, i)).OrderByDescending(x => x.p).ThenBy(x => x.i).First().i;
            parts[big] = (big, parts[big].Amount + diff);
            if (percents.All(p => p >= 0) && parts[big].Amount * Math.Sign(amount) < 0) return LargestRemainder(amount, percents, decimals);
        }
        return parts;
    }

    private static List<(int Index, decimal Amount)> LargestRemainder(decimal amount, IReadOnlyList<decimal> percents, int decimals)
    {
        var unit = 1m;
        for (var i = 0; i < decimals; i++) unit /= 10m;
        var sign = Math.Sign(amount);
        var exact = percents.Select(p => Math.Abs(amount) * p / 100m).ToList();
        var floor = exact.Select(x => Math.Round(x, decimals, MidpointRounding.ToZero)).ToList();
        var left = (int)((Math.Abs(amount) - floor.Sum()) / unit);
        foreach (var i in Enumerable.Range(0, percents.Count).OrderByDescending(i => exact[i] - floor[i]).ThenBy(i => i).Take(left)) floor[i] += unit;
        return floor.Select((x, i) => (i, sign * x)).ToList();
    }
}

/// <summary>Sản lượng thực tế của một thẻ trong một kỳ kế toán (phương pháp theo sản lượng). Sửa được cho đến khi kỳ đó được chạy khấu hao; hủy kỳ thì sửa lại được.</summary>
public sealed class AssetUsage
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public Guid AssetId { get; set; }
    public Guid PeriodId { get; set; }
    public decimal Quantity { get; set; }
    public DateTime RecordedAt { get; set; }
    public Guid RecordedBy { get; set; }
}
