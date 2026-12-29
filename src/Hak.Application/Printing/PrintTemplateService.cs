using System.Security.Cryptography;
using Hak.Application.Audit;
using Hak.Application.Common;
using Hak.Application.Security;
using Hak.Data;
using Hak.Domain.Common;
using Hak.Domain.Printing;
using Hak.Domain.Security;
using Microsoft.EntityFrameworkCore;

namespace Hak.Application.Printing;

/// <summary>Nature: Internal = mẫu nội bộ; Voucher = mẫu chứng từ Phụ lục I Thông tư 99, năm không theo TT99 thì in không có ký hiệu mẫu; Statutory = nhãn, mã số, cột do quy định, chỉ in theo bộ mẫu đã xác minh. Customizable: công ty được đổi phần trình bày.</summary>
public sealed record PrintCatalogEntry(string Kind, string Name, string Where, string Nature, bool Customizable, string Note);

/// <summary>Danh mục các bản in của phần mềm. Thêm bản in mới thì khai ở đây.</summary>
public static class PrintCatalog
{
    public const string Cash = "cash";
    public const string Voucher = "voucher";
    public const string Stock = "stock";
    public const string Payment = "payment";
    public const string Table = "table";

    /// <summary>Mẫu chứng từ Phụ lục I Thông tư 99/2025/TT-BTC, trừ 01-TT, 02-TT (loại cash) và 01-VT, 02-VT (loại stock). Mẫu nào cũng in được cả bản có số liệu và bản trống. Nội dung mẫu khai ở web/src/voucherform.ts, mẫu trống ở web/src/blankforms.ts.</summary>
    public static readonly IReadOnlyList<(string No, string Name, string Where)> Forms =
    [
        ("01-LĐTL", "Bảng thanh toán tiền lương", "Lương › Bảng lương đã nhận"),
        ("02-LĐTL", "Bảng thanh toán tiền thưởng", "Tiền lương › Thưởng, làm thêm, giao khoán"),
        ("03-LĐTL", "Bảng thanh toán tiền làm thêm giờ", "Tiền lương › Thưởng, làm thêm, giao khoán"),
        ("04-LĐTL", "Bảng thanh toán tiền thuê ngoài", "Tiền lương › Thưởng, làm thêm, giao khoán"),
        ("05-LĐTL", "Hợp đồng giao khoán", "Tiền lương › Thưởng, làm thêm, giao khoán"),
        ("06-LĐTL", "Biên bản thanh lý (nghiệm thu) hợp đồng giao khoán", "Tiền lương › Thưởng, làm thêm, giao khoán"),
        ("07-LĐTL", "Bảng kê trích nộp các khoản theo lương", "Lương › Bảng lương đã nhận"),
        ("08-LĐTL", "Bảng phân bổ tiền lương và các khoản trích theo lương", "Lương › Bảng lương đã nhận"),
        ("03-VT", "Biên bản kiểm nghiệm vật tư, công cụ, sản phẩm, hàng hóa", "Mua hàng › Kiểm nghiệm"),
        ("04-VT", "Bảng kê chi tiết vật tư còn lại cuối kỳ", "Kho › Bảng kê mua hàng, vật tư"),
        ("05-VT", "Biên bản tổng hợp kiểm kê vật tư, công cụ, sản phẩm, hàng hóa", "Kho › Kiểm kê"),
        ("06-VT", "Bảng kê mua hàng", "Kho › Bảng kê mua hàng, vật tư"),
        ("07-VT", "Bảng phân bổ nguyên liệu, vật liệu, công cụ, dụng cụ", "Kho › Báo cáo"),
        ("01-BH", "Bảng thanh toán hàng đại lý, ký gửi", "Bán hàng › Đại lý, thẻ quầy hàng"),
        ("02-BH", "Thẻ quầy hàng", "Bán hàng › Đại lý, thẻ quầy hàng"),
        ("03-TT", "Giấy đề nghị tạm ứng", "Tạm ứng"),
        ("04-TT", "Giấy thanh toán tiền tạm ứng", "Tạm ứng"),
        ("05-TT", "Giấy đề nghị thanh toán", "Ngân hàng › Lệnh chi"),
        ("06-TT", "Biên lai thu tiền", "Chứng từ kế toán › Phiếu thu"),
        ("07-TT", "Bảng kê vàng tiền tệ", "Quỹ & Ngân hàng › Kiểm kê ngoại tệ, vàng"),
        ("08a-TT", "Bảng kiểm kê quỹ (dùng cho VNĐ)", "Kiểm kê quỹ"),
        ("08b-TT", "Bảng kiểm kê quỹ (dùng cho ngoại tệ, vàng tiền tệ)", "Quỹ & Ngân hàng › Kiểm kê ngoại tệ, vàng"),
        ("09-TT", "Bảng kê chi tiền", "Chứng từ kế toán › Phiếu chi"),
        ("01-TSCĐ", "Biên bản giao nhận TSCĐ", "Tài sản › Bàn giao"),
        ("02-TSCĐ", "Biên bản thanh lý TSCĐ", "Tài sản › Thẻ đã ghi giảm"),
        ("03-TSCĐ", "Biên bản bàn giao TSCĐ sửa chữa, bảo dưỡng hoặc nâng cấp, cải tạo hoàn thành", "Tài sản › Bảo trì"),
        ("04-TSCĐ", "Biên bản đánh giá lại TSCĐ", "Tài sản, CCDC › Đánh giá lại TSCĐ"),
        ("05-TSCĐ", "Biên bản tổng hợp kiểm kê tài sản cố định", "Tài sản › Kiểm kê"),
        ("06-TSCĐ", "Bảng tính và phân bổ khấu hao TSCĐ", "Khấu hao, phân bổ"),
    ];

    public static readonly IReadOnlyList<PrintCatalogEntry> All =
    [
        new(Cash, "Phiếu thu, phiếu chi, báo Có, báo Nợ", "Tổng hợp › Chứng từ kế toán", "Voucher", true, "Mẫu 01-TT, 02-TT; báo Có, báo Nợ là mẫu nội bộ. Số tiền lấy theo dòng tiền thật."),
        new(Voucher, "Phiếu kế toán", "Tổng hợp › Chứng từ kế toán", "Internal", true, "Mọi chứng từ ghi sổ khác phiếu thu, chi."),
        new(Stock, "Phiếu nhập, xuất, điều chuyển kho", "Kho › Phiếu kho", "Voucher", true, "Mẫu 01-VT, 02-VT; điều chuyển kho là mẫu nội bộ. Đơn giá và giá trị theo quyền xem chứng từ."),
        new(Payment, "Ủy nhiệm chi", "Ngân hàng › Lệnh chi", "Partner", true, "Mẫu nội bộ, chưa đối chiếu mẫu của ngân hàng."),
        new(Table, "Bảng số liệu và danh sách", "Nút In trên các bảng", "Internal", true, "Sổ, báo cáo quản trị, danh sách đang lọc."),
        new("statements", "Bộ báo cáo tài chính", "Báo cáo theo mẫu › In cả bộ", "Statutory", false, "Theo mẫu TT99, TT133 đã nạp và xác minh. Không đổi nhãn, mã số, cột."),
        new("narratives", "Thuyết minh báo cáo tài chính", "Báo cáo › Thuyết minh", "Statutory", false, "Phần lời của B09."),
        new("debt", "Đối chiếu công nợ, nhắc nợ quá hạn", "Báo cáo, Bán hàng", "Internal", false, "Bố cục cố định."),
        new("equity", "Vốn góp, cổ tức", "Tài chính › Vốn góp", "Internal", false, "Bố cục cố định."),
        new("assetqr", "Nhãn QR tài sản", "Tài sản", "Internal", false, "Bố cục cố định."),
        new("DNMH", "Phiếu đề nghị mua vật tư, hàng hóa", "Mua hàng › Đề nghị mua hàng", "Internal", true, "Mẫu nội bộ, không có trong Phụ lục I."),
        .. Forms.Select(f => new PrintCatalogEntry(f.No, $"Mẫu {f.No} {f.Name}", f.Where, "Voucher", true, f.No is "01-LĐTL" or "02-LĐTL" or "03-LĐTL" or "04-LĐTL" or "05-LĐTL" or "06-LĐTL" ? "Cần quyền xem thông tin nhạy cảm." : "")),
    ];

    public static PrintCatalogEntry Customizable(string kind) => All.FirstOrDefault(k => k.Kind == kind && k.Customizable)
        ?? throw new DomainException(ErrorCodes.ValidationFailed, All.Any(k => k.Kind == kind) ? "Mẫu này không cho đổi cách trình bày." : "Loại mẫu in không có.");
}

public sealed record PrintTemplateRow(Guid Id, string Kind, string Name, int Version, string Status, PrintLayout Layout, DateOnly? EffectiveFrom, DateOnly? RetiredFrom,
    string CreatedBy, DateTime CreatedAt, string? ApprovedBy, DateTime? ApprovedAt, bool InUse, long RowVersion);

public sealed record PrintLogoRow(Guid Id, string Name, int Size, DateTime CreatedAt);
public sealed record PrintPreferenceRow(string Kind, string Name, PrintLayout Company, string CompanyName, PrintPersonal Mine);

/// <summary>
/// Thư viện mẫu in nội bộ: nhân bản, sửa nháp, duyệt có ngày áp dụng, ngừng dùng. Mẫu đã duyệt không sửa; chứng từ in theo mẫu có hiệu lực vào ngày chứng từ, nên đổi mẫu không
/// làm đổi bản in của chứng từ cũ. Ngày áp dụng và ngày ngừng không được lùi về trước hôm nay vì lý do đó.
/// </summary>
public sealed class PrintTemplateService(HakDbContext db, AuditService audit, IClock clock)
{
    public DateOnly Today => DateOnly.FromDateTime(clock.UtcNow.AddHours(7));

    public const string StandardName = "Bản chuẩn của phần mềm";

    public async Task<(PrintLayout Layout, string Name)> ActiveAsync(Guid companyId, string kind, DateOnly date)
    {
        var t = await InForce(companyId, date).Where(x => x.Kind == kind).OrderByDescending(x => x.EffectiveFrom).ThenByDescending(x => x.Version).FirstOrDefaultAsync();
        return t is null ? (new PrintLayout(), StandardName) : (PrintLayout.Parse(t.LayoutJson), $"{t.Name}, phiên bản {t.Version}");
    }

    private IQueryable<PrintTemplate> InForce(Guid companyId, DateOnly date) => db.PrintTemplates.AsNoTracking()
        .Where(t => t.CompanyId == companyId && t.EffectiveFrom != null && t.EffectiveFrom <= date && (t.RetiredFrom == null || t.RetiredFrom > date));

    public async Task<IReadOnlyList<PrintTemplateRow>> ListAsync(SessionContext ctx)
    {
        ctx.RequireAny(Permissions.CatalogManage, Permissions.PeriodLock, Permissions.VoucherView);
        var all = await db.PrintTemplates.AsNoTracking().Where(t => t.CompanyId == ctx.CompanyId).ToListAsync();
        var userIds = all.SelectMany(t => new[] { t.CreatedBy, t.ApprovedBy ?? t.CreatedBy }).Distinct().ToList();
        var users = await db.Users.AsNoTracking().Where(u => userIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.FullName);
        var today = Today;
        var inUse = all.Where(t => t.EffectiveFrom <= today && (t.RetiredFrom is null || t.RetiredFrom > today)).GroupBy(t => t.Kind)
            .Select(g => g.OrderByDescending(t => t.EffectiveFrom).ThenByDescending(t => t.Version).First().Id).ToHashSet();
        return all.OrderBy(t => t.Kind, StringComparer.Ordinal).ThenByDescending(t => t.Version).Select(t => new PrintTemplateRow(t.Id, t.Kind, t.Name, t.Version, t.Status.ToString(), PrintLayout.Parse(t.LayoutJson),
            t.EffectiveFrom, t.RetiredFrom, users.GetValueOrDefault(t.CreatedBy, ""), t.CreatedAt, t.ApprovedBy is { } a ? users.GetValueOrDefault(a, "") : null, t.ApprovedAt, inUse.Contains(t.Id), t.RowVersion)).ToList();
    }

    public async Task<PrintTemplate> CreateAsync(SessionContext ctx, string kind, string name, PrintLayout layout)
    {
        ctx.Require(Permissions.CatalogManage);
        PrintCatalog.Customizable(kind);
        var (n, json) = (Name(name), layout.Checked().ToJson());
        await RequireLogoAsync(ctx, layout);
        return await db.InTransactionAsync(async () =>
        {
            var last = await db.PrintTemplates.Where(t => t.CompanyId == ctx.CompanyId && t.Kind == kind).MaxAsync(t => (int?)t.Version) ?? 0;
            var t = new PrintTemplate { Id = Ids.New(), CompanyId = ctx.CompanyId, Kind = kind, Name = n, Version = last + 1, LayoutJson = json, CreatedAt = clock.UtcNow, CreatedBy = ctx.UserId, RowVersion = 1 };
            db.PrintTemplates.Add(t);
            await LogAsync(ctx, "create", t);
            return t;
        });
    }

    public async Task<PrintTemplate> UpdateAsync(SessionContext ctx, Guid id, long rowVersion, string name, PrintLayout layout)
    {
        ctx.Require(Permissions.CatalogManage);
        await RequireLogoAsync(ctx, layout);
        return await ChangeAsync(ctx, id, rowVersion, "update", t =>
        {
            if (t.Status != PrintTemplateStatus.Draft) throw new DomainException(ErrorCodes.InvalidStateTransition, "Chỉ sửa được mẫu nháp. Mẫu đã duyệt thì nhân bản thành phiên bản mới.");
            (t.Name, t.LayoutJson, t.CreatedBy) = (Name(name), layout.Checked().ToJson(), ctx.UserId);   // người sửa là người lập của bản này
            return Task.CompletedTask;
        });
    }

    public Task<PrintTemplate> ApproveAsync(SessionContext ctx, Guid id, long rowVersion, DateOnly effectiveFrom)
    {
        ctx.Require(Permissions.PeriodLock);
        return ChangeAsync(ctx, id, rowVersion, "approve", async t =>
        {
            if (t.Status != PrintTemplateStatus.Draft) throw new DomainException(ErrorCodes.InvalidStateTransition, "Chỉ duyệt được mẫu nháp.");
            if (t.CreatedBy == ctx.UserId && await db.Companies.AsNoTracking().Where(c => c.Id == ctx.CompanyId).Select(c => c.RequireDistinctApprover).FirstAsync())
                throw new DomainException(ErrorCodes.SodViolation, "Người duyệt mẫu in không được trùng người lập mẫu.");
            if (effectiveFrom < Today) throw new DomainException(ErrorCodes.ValidationFailed, "Ngày áp dụng không được trước hôm nay: chứng từ đã in giữ nguyên cách trình bày cũ.");
            (t.Status, t.EffectiveFrom, t.ApprovedAt, t.ApprovedBy) = (PrintTemplateStatus.Approved, effectiveFrom, clock.UtcNow, ctx.UserId);
        });
    }

    /// <summary>Bỏ mẫu nháp, hoặc ngừng dùng mẫu đã duyệt cho chứng từ có ngày từ <paramref name="from"/>.</summary>
    public Task<PrintTemplate> RetireAsync(SessionContext ctx, Guid id, long rowVersion, DateOnly? from = null)
        => ChangeAsync(ctx, id, rowVersion, "retire", t => { Retire(ctx, t, from ?? Today); return Task.CompletedTask; });

    /// <summary>Quay lại bản chuẩn: ngừng mọi mẫu đã duyệt của loại này từ hôm nay. Chứng từ có ngày trước hôm nay vẫn in như cũ.</summary>
    public async Task<int> UseStandardAsync(SessionContext ctx, string kind)
    {
        ctx.Require(Permissions.PeriodLock);
        PrintCatalog.Customizable(kind);
        return await db.InTransactionAsync(async () =>
        {
            var approved = await db.PrintTemplates.Where(t => t.CompanyId == ctx.CompanyId && t.Kind == kind && t.Status == PrintTemplateStatus.Approved).ToListAsync();
            foreach (var t in approved) { Retire(ctx, t, Today); t.RowVersion++; await LogAsync(ctx, "retire", t); }
            return approved.Count;
        });
    }

    private void Retire(SessionContext ctx, PrintTemplate t, DateOnly from)
    {
        if (t.Status == PrintTemplateStatus.Retired) throw new DomainException(ErrorCodes.InvalidStateTransition, "Mẫu đã ngừng dùng.");
        ctx.Require(t.Status == PrintTemplateStatus.Draft ? Permissions.CatalogManage : Permissions.PeriodLock);
        if (t.Status == PrintTemplateStatus.Approved)
        {
            if (from < Today) throw new DomainException(ErrorCodes.ValidationFailed, "Ngày ngừng dùng không được trước hôm nay.");
            t.RetiredFrom = from;
        }
        (t.Status, t.RetiredAt, t.RetiredBy) = (PrintTemplateStatus.Retired, clock.UtcNow, ctx.UserId);
    }

    // ---- Logo ----

    /// <summary>Thêm tệp logo. Cùng nội dung thì dùng lại tệp đã có. Thêm xong chưa in ra đâu: phải chọn trong mẫu nháp rồi được duyệt.</summary>
    public async Task<PrintLogoRow> AddLogoAsync(SessionContext ctx, string name, byte[] data)
    {
        ctx.Require(Permissions.CatalogManage);
        if (string.IsNullOrWhiteSpace(name) || name.Trim().Length > 100) throw new DomainException(ErrorCodes.ValidationFailed, "Tên logo bắt buộc, tối đa 100 ký tự.");
        if (data.Length is 0 or > PrintLogo.MaxBytes) throw new DomainException(ErrorCodes.ValidationFailed, $"Tệp logo phải có nội dung và không quá {PrintLogo.MaxBytes / 1024} KB.");
        // Xét theo chữ ký đầu tệp, không tin tên tệp. SVG bị từ chối vì chứa được mã và liên kết ra ngoài.
        var type = Attachments.AttachmentService.Sniff(data)?.ContentType;
        if (type is not ("image/png" or "image/jpeg")) throw new DomainException(ErrorCodes.ValidationFailed, "Logo chỉ nhận ảnh PNG hoặc JPEG.");
        var sha = Convert.ToHexString(SHA256.HashData(data));
        return await db.InTransactionAsync(async () =>
        {
            var logo = await db.PrintLogos.AsNoTracking().FirstOrDefaultAsync(l => l.CompanyId == ctx.CompanyId && l.Sha256 == sha);
            if (logo is null)
            {
                logo = new PrintLogo { Id = Ids.New(), CompanyId = ctx.CompanyId, Name = name.Trim(), ContentType = type, Data = data, Sha256 = sha, CreatedAt = clock.UtcNow, CreatedBy = ctx.UserId };
                db.PrintLogos.Add(logo);
                await audit.AppendAsync(ctx.CompanyId, ctx, "print_logo.add", "print_logo", logo.Id.ToString(), new { logo.Name, logo.ContentType, size = data.Length, logo.Sha256 });
                await db.SaveChangesAsync();
            }
            return new PrintLogoRow(logo.Id, logo.Name, logo.Data.Length, logo.CreatedAt);
        });
    }

    public async Task<IReadOnlyList<PrintLogoRow>> LogosAsync(SessionContext ctx)
    {
        ctx.RequireAny(Permissions.CatalogManage, Permissions.PeriodLock, Permissions.VoucherView);
        return await db.PrintLogos.AsNoTracking().Where(l => l.CompanyId == ctx.CompanyId).OrderByDescending(l => l.CreatedAt).Select(l => new PrintLogoRow(l.Id, l.Name, l.Data.Length, l.CreatedAt)).ToListAsync();
    }

    public async Task<string> LogoAsync(SessionContext ctx, Guid id)
    {
        ctx.RequireAny(Permissions.CatalogManage, Permissions.PeriodLock, Permissions.VoucherView);
        return await LogoDataAsync(ctx.CompanyId, id) ?? throw new DomainException(ErrorCodes.NotFound, "Tệp logo không tồn tại.");
    }

    /// <summary>Ảnh dạng data URI để trang in không phải tải thêm gì.</summary>
    internal async Task<string?> LogoDataAsync(Guid companyId, Guid? id)
    {
        if (id is null) return null;
        var l = await db.PrintLogos.AsNoTracking().Where(x => x.Id == id && x.CompanyId == companyId).Select(x => new { x.ContentType, x.Data }).FirstOrDefaultAsync();
        return l is null ? null : $"data:{l.ContentType};base64,{Convert.ToBase64String(l.Data)}";
    }

    private async Task RequireLogoAsync(SessionContext ctx, PrintLayout layout)
    {
        if (layout.LogoId is { } id && !await db.PrintLogos.AnyAsync(l => l.Id == id && l.CompanyId == ctx.CompanyId)) throw new DomainException(ErrorCodes.NotFound, "Tệp logo không tồn tại.");
    }

    // ---- Tùy chọn in riêng của từng người ----

    /// <summary>Mỗi loại bản in công ty cho đổi: cách in của công ty hôm nay và phần người đang đăng nhập tự chọn.</summary>
    public async Task<IReadOnlyList<PrintPreferenceRow>> PreferencesAsync(SessionContext ctx)
    {
        var mine = await db.PrintPreferences.AsNoTracking().Where(p => p.CompanyId == ctx.CompanyId && p.UserId == ctx.UserId).ToDictionaryAsync(p => p.Kind, p => p.ChoiceJson);
        var rows = new List<PrintPreferenceRow>();
        foreach (var k in PrintCatalog.All.Where(k => k.Customizable))
        {
            var (layout, name) = await ActiveAsync(ctx.CompanyId, k.Kind, Today);
            rows.Add(new PrintPreferenceRow(k.Kind, k.Name, layout, name, mine.TryGetValue(k.Kind, out var json) ? PrintPersonal.Parse(json) : new PrintPersonal()));
        }
        return rows;
    }

    /// <summary>Lưu lựa chọn của chính người đang đăng nhập; mọi ô để trống thì quay về mẫu công ty.</summary>
    public async Task SetPreferenceAsync(SessionContext ctx, string kind, PrintPersonal choice)
    {
        PrintCatalog.Customizable(kind);
        choice.Over(new PrintLayout()).Checked();   // cùng giới hạn khổ, cỡ chữ, số liên với mẫu công ty
        await db.InTransactionAsync(async () =>
        {
            var row = await db.PrintPreferences.FirstOrDefaultAsync(p => p.CompanyId == ctx.CompanyId && p.UserId == ctx.UserId && p.Kind == kind);
            if (choice.IsEmpty) { if (row is not null) db.PrintPreferences.Remove(row); }
            else
            {
                if (row is null) db.PrintPreferences.Add(row = new PrintPreference { Id = Ids.New(), CompanyId = ctx.CompanyId, UserId = ctx.UserId, Kind = kind });
                (row.ChoiceJson, row.UpdatedAt) = (choice.ToJson(), clock.UtcNow);
            }
            await db.SaveChangesAsync();
        });
    }

    internal async Task<PrintPersonal> PersonalAsync(SessionContext ctx, string kind)
        => await db.PrintPreferences.AsNoTracking().Where(p => p.CompanyId == ctx.CompanyId && p.UserId == ctx.UserId && p.Kind == kind).Select(p => p.ChoiceJson).FirstOrDefaultAsync() is { } json
            ? PrintPersonal.Parse(json) : new PrintPersonal();

    private static string Name(string name) => string.IsNullOrWhiteSpace(name) || name.Trim().Length > 100
        ? throw new DomainException(ErrorCodes.ValidationFailed, "Tên mẫu bắt buộc, tối đa 100 ký tự.") : name.Trim();

    private async Task<PrintTemplate> ChangeAsync(SessionContext ctx, Guid id, long rowVersion, string action, Func<PrintTemplate, Task> change) => await db.InTransactionAsync(async () =>
    {
        var t = await db.PrintTemplates.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == ctx.CompanyId) ?? throw new DomainException(ErrorCodes.NotFound, "Mẫu in không tồn tại.");
        if (t.RowVersion != rowVersion) throw new DomainException(ErrorCodes.ConcurrencyConflict, "Mẫu in vừa được người khác thay đổi. Tải lại rồi làm lại.");
        await change(t);
        t.RowVersion++;
        await LogAsync(ctx, action, t);
        return t;
    });

    private async Task LogAsync(SessionContext ctx, string action, PrintTemplate t)
    {
        await audit.AppendAsync(ctx.CompanyId, ctx, $"print_template.{action}", "print_template", t.Id.ToString(),
            new { t.Kind, t.Name, t.Version, status = t.Status.ToString(), t.EffectiveFrom, t.RetiredFrom, t.LayoutJson }, t.RowVersion);
        await db.SaveChangesAsync();
    }
}
