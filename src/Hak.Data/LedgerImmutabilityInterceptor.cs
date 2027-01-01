using Hak.Domain.Common;
using Hak.Domain.Ledger;
using Hak.Domain.Rules;
using Hak.Domain.Settlement;
using Hak.Domain.Security;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Metadata;

namespace Hak.Data;

/// <summary>
/// First layer of ledger immutability (docs/02 ADR-07). The second layer is DB triggers,
/// which also catch writes that bypass EF.
/// </summary>
public sealed class LedgerImmutabilityInterceptor : SaveChangesInterceptor
{
    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        if (eventData.Context is not null) Check(eventData.Context);
        return result;
    }

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        if (eventData.Context is not null) Check(eventData.Context);
        return ValueTask.FromResult(result);
    }

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<IEntityType, IProperty[]> DecimalColumns = new();

    /// <summary>Cùng một giới hạn số lẻ ở SQLite và PostgreSQL (HakDbContext.DecimalLimits): từ chối ngay lúc ghi, không để một bên nhận còn bên kia làm tròn hoặc không chuyển sang được.</summary>
    private static void CheckDecimals(EntityEntry entry)
    {
        foreach (var p in DecimalColumns.GetValue(entry.Metadata, t => [.. t.GetProperties().Where(x => (Nullable.GetUnderlyingType(x.ClrType) ?? x.ClrType) == typeof(decimal))]))
        {
            var cell = entry.Property(p);
            if ((entry.State == EntityState.Added || cell.IsModified) && cell.CurrentValue is decimal value && HakDbContext.DecimalProblem(p, value) is { } why)
                throw new DomainException(ErrorCodes.AmountPrecision, $"Số {why} (ô {entry.Metadata.ClrType.Name}.{p.Name}). Nhập lại với ít chữ số lẻ hơn.");
        }
    }

    private static void Check(DbContext ctx)
    {
        foreach (var entry in ctx.ChangeTracker.Entries())
        {
            if (entry.State is EntityState.Added or EntityState.Modified) CheckDecimals(entry);
            if (ManagementModel.Problem(ctx, entry) is { } why) throw Immutable(why);
            switch (entry.Entity)
            {
                case JournalEntry or JournalLine or AuditLog or VoucherHistory
                    when entry.State is EntityState.Modified or EntityState.Deleted:
                    throw Immutable($"{entry.Entity.GetType().Name} không được sửa hoặc xóa.");

                case Domain.Printing.DocumentPrintFacts when entry.State is EntityState.Modified or EntityState.Deleted:
                    throw Immutable("Bản chụp thông tin in lúc ghi sổ không được sửa hoặc xóa.");

                case Domain.Printing.PrintLogo when entry.State is EntityState.Modified or EntityState.Deleted:
                    throw Immutable("Tệp logo không được sửa hoặc xóa; thêm tệp mới rồi chọn trong phiên bản mẫu mới.");

                case Domain.Printing.PrintTemplate when entry.State == EntityState.Deleted:
                    throw Immutable("Mẫu in không được xóa; dùng chức năng ngừng dùng.");

                case Domain.Printing.PrintTemplate when entry.State == EntityState.Modified
                                                        && (Domain.Printing.PrintTemplateStatus)entry.OriginalValues[nameof(Domain.Printing.PrintTemplate.Status)]! != Domain.Printing.PrintTemplateStatus.Draft:
                    if (entry.Properties.Any(p => p.IsModified && !Equals(p.OriginalValue, p.CurrentValue)
                            && p.Metadata.Name is not (nameof(Domain.Printing.PrintTemplate.Status) or nameof(Domain.Printing.PrintTemplate.RetiredFrom) or nameof(Domain.Printing.PrintTemplate.RetiredAt)
                                or nameof(Domain.Printing.PrintTemplate.RetiredBy) or nameof(Domain.Printing.PrintTemplate.RowVersion))))
                        throw Immutable("Mẫu in đã duyệt không được sửa; nhân bản thành phiên bản mới.");
                    break;

                case Voucher when entry.State == EntityState.Deleted:
                    throw Immutable("Chứng từ không được xóa vật lý; dùng chức năng Hủy (nháp) hoặc Đảo (đã ghi sổ).");

                case Voucher v when entry.State == EntityState.Modified:
                    CheckPostedVoucher(entry, v);
                    break;

                case VoucherLine line when entry.State is EntityState.Added or EntityState.Modified or EntityState.Deleted:
                    var status = OriginalVoucherStatus(ctx, line.VoucherId);
                    if (status is not null && status != VoucherStatus.Draft)
                        throw Immutable($"Không được thay đổi dòng của chứng từ đang ở trạng thái {status}.");
                    break;

                case SettlementAllocation when entry.State == EntityState.Deleted:
                    throw Immutable("Phân bổ thanh toán không được xóa; dùng chức năng hủy phân bổ.");

                case SettlementAllocation when entry.State == EntityState.Modified:
                    // Only a single void (VoidedAt/By/Reason set once) is allowed.
                    if (entry.OriginalValues[nameof(SettlementAllocation.VoidedAt)] is not null
                        || entry.Properties.Any(p => p.IsModified && !Equals(p.OriginalValue, p.CurrentValue)
                            && p.Metadata.Name is not (nameof(SettlementAllocation.VoidedAt) or nameof(SettlementAllocation.VoidedBy) or nameof(SettlementAllocation.VoidReason) or nameof(SettlementAllocation.VoidEffectiveDate))))
                        throw Immutable("Phân bổ thanh toán chỉ được hủy một lần, không được sửa.");
                    break;

                case Domain.Banking.BankStatement when entry.State is EntityState.Modified or EntityState.Deleted:
                case Domain.Banking.BankStatementLine when entry.State == EntityState.Deleted:
                case Domain.Banking.ReconciliationMatch when entry.State == EntityState.Deleted:
                    throw Immutable("Sao kê đã nhập và kết quả đối chiếu không được sửa hoặc xóa.");

                case Domain.Banking.BankStatementLine when entry.State == EntityState.Modified:
                    if (entry.Properties.Any(p => p.IsModified && !Equals(p.OriginalValue, p.CurrentValue)
                            && p.Metadata.Name is not (nameof(Domain.Banking.BankStatementLine.Status) or nameof(Domain.Banking.BankStatementLine.CandidatesJson))))
                        throw Immutable("Dữ liệu dòng sao kê là chứng cứ gốc, không được sửa.");
                    break;

                case Domain.Banking.ReconciliationMatch when entry.State == EntityState.Modified:
                    if (entry.OriginalValues[nameof(Domain.Banking.ReconciliationMatch.VoidedAt)] is not null)
                        throw Immutable("Kết quả đối chiếu đã hủy, không sửa tiếp.");
                    break;

                case Domain.Inventory.StockMovement or Domain.Inventory.StockValueAdjustment or Domain.Inventory.StockLot or Domain.Inventory.StockLotEntry when entry.State is EntityState.Modified or EntityState.Deleted:
                case Domain.Inventory.StockValuation when entry.State == EntityState.Deleted:
                case Domain.Inventory.CostingRun when entry.State == EntityState.Deleted:
                    throw Immutable("Sổ kho (số lượng, giá trị, lần tính giá) không được sửa hoặc xóa.");

                case Domain.Inventory.LandedCost when entry.State == EntityState.Deleted:
                    throw Immutable("Bảng phân bổ chi phí mua không được xóa; hủy (nháp) hoặc đảo (đã ghi sổ).");

                case Domain.Inventory.StockValuation when entry.State == EntityState.Modified:
                    if (entry.OriginalValues[nameof(Domain.Inventory.StockValuation.VoidedAt)] is not null
                        || entry.Properties.Any(p => p.IsModified && !Equals(p.OriginalValue, p.CurrentValue) && p.Metadata.Name != nameof(Domain.Inventory.StockValuation.VoidedAt)))
                        throw Immutable("Giá trị kho chỉ được hủy một lần khi hủy lần tính giá, không được sửa.");
                    break;

                case Domain.Inventory.StockMeasurement when entry.State == EntityState.Deleted:
                    throw Immutable("Kết quả đo độ khô không được xóa; dùng chức năng thay thế có ghi lý do.");

                case Domain.Inventory.StockMeasurement when entry.State == EntityState.Modified:
                    if (entry.OriginalValues[nameof(Domain.Inventory.StockMeasurement.SupersededAt)] is not null
                        || entry.Properties.Any(p => p.IsModified && !Equals(p.OriginalValue, p.CurrentValue) && p.Metadata.Name is not (
                            nameof(Domain.Inventory.StockMeasurement.SupersededAt) or nameof(Domain.Inventory.StockMeasurement.SupersededBy) or nameof(Domain.Inventory.StockMeasurement.SupersedeReason))))
                        throw Immutable("Kết quả đo độ khô không được sửa; lập kết quả đo mới thay thế.");
                    break;

                case Domain.Trade.CommercialInvoice when entry.State == EntityState.Deleted:
                    throw Immutable("Hóa đơn không được xóa; hủy (nháp) hoặc đảo (đã ghi sổ).");

                case Domain.Trade.CommercialInvoice inv when entry.State == EntityState.Modified
                                                            && (Domain.Trade.InvoiceStatus)entry.OriginalValues[nameof(Domain.Trade.CommercialInvoice.Status)]! != Domain.Trade.InvoiceStatus.Draft:
                    if (entry.Properties.Any(p => p.IsModified && !Equals(p.OriginalValue, p.CurrentValue)
                            && p.Metadata.Name is not (nameof(Domain.Trade.CommercialInvoice.Status) or nameof(Domain.Trade.CommercialInvoice.RowVersion))))
                        throw Immutable($"Hóa đơn {inv.Number} đã ghi sổ, không được sửa.");
                    break;

                case Domain.Trade.CommercialInvoiceLine il when entry.State is EntityState.Added or EntityState.Modified or EntityState.Deleted:
                {
                    var head = ctx.ChangeTracker.Entries<Domain.Trade.CommercialInvoice>().FirstOrDefault(e => e.Entity.Id == il.InvoiceId);
                    var st = head is null
                        ? ctx.Set<Domain.Trade.CommercialInvoice>().AsNoTracking().Where(x => x.Id == il.InvoiceId).Select(x => (Domain.Trade.InvoiceStatus?)x.Status).FirstOrDefault()
                        : head.State == EntityState.Added ? null : (Domain.Trade.InvoiceStatus)head.OriginalValues[nameof(Domain.Trade.CommercialInvoice.Status)]!;
                    if (st is not null && st != Domain.Trade.InvoiceStatus.Draft)
                        throw Immutable("Không được thay đổi dòng của hóa đơn đã ghi sổ.");
                    break;
                }

                case Domain.Trade.DiscountSettlementInvoiceLink when entry.State is EntityState.Modified or EntityState.Deleted:
                    throw Immutable("Liên kết hóa đơn quyết toán là chứng cứ, không được sửa/xóa.");

                case Domain.Trade.DiscountAgreementRunInvoice when entry.State is EntityState.Modified or EntityState.Deleted:
                    throw Immutable("Phân bổ quyết toán chiết khấu đã lưu không được sửa/xóa.");

                case Domain.Trade.DiscountAgreementRun when entry.State == EntityState.Deleted:
                    throw Immutable("Quyết toán chiết khấu không được xóa; hủy có lý do để làm lại.");
                case Domain.Trade.DiscountAgreementRun when entry.State == EntityState.Modified:
                    if (entry.OriginalValues[nameof(Domain.Trade.DiscountAgreementRun.SettlementSnapshot)] is not null
                        && entry.Properties.Any(p => p.IsModified && !Equals(p.OriginalValue, p.CurrentValue)
                            && p.Metadata.Name is not (nameof(Domain.Trade.DiscountAgreementRun.VoidedAt) or nameof(Domain.Trade.DiscountAgreementRun.VoidedBy))))
                        throw Immutable("Số liệu và bảng kê quyết toán đã lưu không được sửa; tạo lần xử lý mới có dấu vết.");
                    break;

                case Domain.Tax.EInvoiceRecord or Domain.Tax.EInvoiceRateLine or Domain.Tax.EInvoiceImportBatch or Domain.Tax.EInvoiceStatusChange
                    when entry.State is EntityState.Modified or EntityState.Deleted:
                    throw Immutable("Dữ liệu hóa đơn điện tử đã nhập là chứng cứ gốc, không được sửa/xóa.");

                case Domain.Tax.EInvoiceMessage or Domain.Tax.EInvoiceOutboxItem when entry.State == EntityState.Deleted:
                case Domain.Tax.EInvoiceMessage when entry.State == EntityState.Modified:
                    throw Immutable("Nhật ký thông điệp và hàng đợi hóa đơn điện tử là chứng cứ: chỉ thêm, không sửa hoặc xóa.");

                case Domain.Tax.EInvoiceDocument when entry.State == EntityState.Deleted:
                    throw Immutable("Hóa đơn điện tử đã phát hành không được xóa; dùng thông báo sai sót / hóa đơn điều chỉnh, thay thế.");

                case Domain.Tax.EInvoiceDocument when entry.State == EntityState.Modified
                    && (Domain.Tax.EInvoiceDocStatus)entry.OriginalValues[nameof(Domain.Tax.EInvoiceDocument.Status)]! is not (Domain.Tax.EInvoiceDocStatus.Issuing or Domain.Tax.EInvoiceDocStatus.Rejected):
                    // Đã phát hành: số, ký hiệu, ngày ký, mã cơ quan thuế, XML và băm không đổi; chỉ trạng thái (→ Thay thế / Hủy) và ghi chú lỗi ghi sổ được đổi.
                    foreach (var prop in new[] { nameof(Domain.Tax.EInvoiceDocument.Series), nameof(Domain.Tax.EInvoiceDocument.Number), nameof(Domain.Tax.EInvoiceDocument.SignedAt),
                                 nameof(Domain.Tax.EInvoiceDocument.TaxAuthorityCode), nameof(Domain.Tax.EInvoiceDocument.XmlContent), nameof(Domain.Tax.EInvoiceDocument.XmlSha256),
                                 nameof(Domain.Tax.EInvoiceDocument.InvoiceId), nameof(Domain.Tax.EInvoiceDocument.IssueDate) })
                        if (!Equals(entry.OriginalValues[prop], entry.CurrentValues[prop]))
                            throw Immutable("Số, ký hiệu, ngày ký, mã cơ quan thuế và XML của hóa đơn điện tử đã phát hành không được sửa.");
                    break;

                case Domain.Tax.TaxDeclaration when entry.State == EntityState.Deleted:
                case Domain.Tax.TaxDeclaration when entry.State == EntityState.Modified
                                                    && (Domain.Tax.DeclarationStatus)entry.OriginalValues[nameof(Domain.Tax.TaxDeclaration.Status)]! == Domain.Tax.DeclarationStatus.Filed:
                    throw Immutable("Tờ khai đã nộp không được sửa/xóa; lập tờ khai bổ sung theo quy định.");

                case Domain.Regime.AccountCodeHistory when entry.State is EntityState.Modified or EntityState.Deleted:
                case Domain.Regime.RegimeChange when entry.State == EntityState.Deleted:
                    throw Immutable("Hồ sơ chuyển chế độ và số hiệu tài khoản cũ không được sửa hoặc xóa.");
                case Domain.Regime.RegimeChange when entry.State == EntityState.Modified
                                                     && (Domain.Regime.RegimeChangeStatus)entry.OriginalValues[nameof(Domain.Regime.RegimeChange.Status)]! != Domain.Regime.RegimeChangeStatus.Draft:
                    throw Immutable("Hồ sơ chuyển chế độ đã áp dụng hoặc đã hủy, không sửa tiếp.");

                case Domain.Tax.TaxDossierAppendix or Domain.Tax.TaxDossierEvent or Domain.Tax.TaxFormVerification or Domain.Tax.TaxObligationEntry when entry.State is EntityState.Modified or EntityState.Deleted:
                    throw Immutable("Phụ lục đã khóa, nhật ký hồ sơ thuế, xác nhận mẫu và sổ nghĩa vụ thuế chỉ được thêm; ghi sai thì thêm dòng ngược.");

                case Domain.Tax.TaxDossier or Domain.Tax.TaxObligation or Domain.Tax.CitAdjustment or Domain.Tax.CitLoss or Domain.Tax.CitLossUse or Domain.Tax.CitIncentive or Domain.Tax.CitAllocationUnit
                    or Domain.Tax.PitProfile or Domain.Tax.PitDependant or Domain.Tax.PitIncomeItem when entry.State == EntityState.Deleted:
                    throw Immutable("Hồ sơ và dữ liệu thuế không được xóa; dùng chức năng hủy có ghi lý do.");

                case Domain.Tax.TaxDossier when entry.State == EntityState.Modified:
                    CheckTaxDossier(entry);
                    break;

                case Domain.Tax.TaxDossierLine dl when entry.State is EntityState.Added or EntityState.Modified or EntityState.Deleted:
                {
                    var head = ctx.ChangeTracker.Entries<Domain.Tax.TaxDossier>().FirstOrDefault(e => e.Entity.Id == dl.DossierId);
                    var st = head is null
                        ? ctx.Set<Domain.Tax.TaxDossier>().AsNoTracking().Where(x => x.Id == dl.DossierId).Select(x => (Domain.Tax.TaxDossierStatus?)x.Status).FirstOrDefault()
                        : head.State == EntityState.Added ? null : (Domain.Tax.TaxDossierStatus)head.OriginalValues[nameof(Domain.Tax.TaxDossier.Status)]!;
                    if (st is not null && st != Domain.Tax.TaxDossierStatus.Draft) throw Immutable("Chỉ sửa được chỉ tiêu của hồ sơ thuế còn là bản nháp.");
                    break;
                }

                case Domain.Tax.CitAdjustment or Domain.Tax.CitLoss or Domain.Tax.CitLossUse or Domain.Tax.CitIncentive or Domain.Tax.CitAllocationUnit or Domain.Tax.PitProfile or Domain.Tax.PitDependant or Domain.Tax.PitIncomeItem when entry.State == EntityState.Modified:
                    if (entry.OriginalValues["VoidedAt"] is not null
                        || entry.Properties.Any(p => p.IsModified && !Equals(p.OriginalValue, p.CurrentValue) && p.Metadata.Name is not ("VoidedAt" or "VoidedBy" or "VoidReason")
                            && !(p.Metadata.Name == "EffectiveTo" && p.OriginalValue is null)))
                        throw Immutable("Dữ liệu thuế đã ghi chỉ được hủy một lần (hoặc ghi ngày hết hiệu lực), không sửa; ghi sai thì hủy rồi nhập lại.");
                    break;

                case Domain.Books.VatReliefEntry when entry.State == EntityState.Deleted || (entry.State == EntityState.Modified && (entry.OriginalValues["VoidedAt"] is not null
                        || entry.Properties.Any(p => p.IsModified && !Equals(p.OriginalValue, p.CurrentValue) && p.Metadata.Name is not ("VoidedAt" or "VoidedBy" or "VoidReason")))):
                    throw Immutable("Dòng theo dõi thuế được hoàn, miễn giảm chỉ được hủy một lần, không sửa, không xóa; ghi sai thì hủy rồi ghi lại.");

                case Domain.Trade.AllowancePolicy or Domain.Trade.AllowanceRun or Domain.Trade.AllowanceLine or Domain.Trade.DebtRecovery when entry.State is EntityState.Modified or EntityState.Deleted:
                    throw Immutable("Bậc trích dự phòng, lần trích dự phòng và khoản thu hồi nợ đã xóa chỉ được thêm, không sửa, không xóa.");

                case Domain.Inventory.InventoryCount when entry.State == EntityState.Deleted:
                    throw Immutable("Biên bản kiểm kê kho không được xóa; lập sai thì hủy kèm lý do.");

                case Domain.Inventory.InventoryCount ic when entry.State == EntityState.Modified
                                                             && (Domain.Inventory.InventoryCountStatus)entry.OriginalValues[nameof(Domain.Inventory.InventoryCount.Status)]! != Domain.Inventory.InventoryCountStatus.Draft:
                    if (entry.Properties.Any(p => p.IsModified && !Equals(p.OriginalValue, p.CurrentValue)
                            && p.Metadata.Name is not (nameof(Domain.Inventory.InventoryCount.Status) or nameof(Domain.Inventory.InventoryCount.CancelReason) or nameof(Domain.Inventory.InventoryCount.RowVersion))))
                        throw Immutable($"Biên bản kiểm kê {ic.Number} đã xác nhận, không sửa được; hủy kèm lý do rồi lập biên bản mới.");
                    break;

                case Domain.Inventory.InventoryCountLine cl when entry.State is EntityState.Added or EntityState.Modified or EntityState.Deleted:
                    var countEntry = ctx.ChangeTracker.Entries<Domain.Inventory.InventoryCount>().FirstOrDefault(c => c.Entity.Id == cl.CountId);
                    var countStatus = countEntry is null ? ctx.Set<Domain.Inventory.InventoryCount>().AsNoTracking().Where(c => c.Id == cl.CountId).Select(c => (Domain.Inventory.InventoryCountStatus?)c.Status).FirstOrDefault()
                        : countEntry.State == EntityState.Added ? null : (Domain.Inventory.InventoryCountStatus?)countEntry.OriginalValues[nameof(Domain.Inventory.InventoryCount.Status)];
                    if (countStatus is not null && countStatus != Domain.Inventory.InventoryCountStatus.Draft) throw Immutable("Số đếm và số sổ của biên bản kiểm kê đã xác nhận không sửa được.");
                    break;

                case Domain.Forms.FormRecord when entry.State == EntityState.Deleted:
                    throw Immutable("Chứng từ ghi nhận số liệu không được xóa; ghi sai thì hủy kèm lý do.");

                case Domain.Forms.FormRecord fr when entry.State == EntityState.Modified:
                {
                    var was = (Domain.Forms.FormRecordStatus)entry.OriginalValues[nameof(fr.Status)]!;
                    if (was == Domain.Forms.FormRecordStatus.Voided || was == Domain.Forms.FormRecordStatus.Confirmed && (fr.Status != Domain.Forms.FormRecordStatus.Voided
                            || entry.Properties.Any(p => p.IsModified && !Equals(p.OriginalValue, p.CurrentValue) && p.Metadata.Name is not ("Status" or "VoidedAt" or "VoidedBy" or "VoidReason" or "RowVersion"))))
                        throw Immutable("Chứng từ đã chốt chỉ được hủy kèm lý do, không sửa; ghi sai thì hủy rồi lập lại.");
                    break;
                }

                case Domain.Forms.FormRecordLine fl when entry.State is EntityState.Added or EntityState.Modified or EntityState.Deleted:
                {
                    var head = ctx.ChangeTracker.Entries<Domain.Forms.FormRecord>().FirstOrDefault(e => e.Entity.Id == fl.RecordId);
                    var st = head is null
                        ? ctx.Set<Domain.Forms.FormRecord>().AsNoTracking().Where(x => x.Id == fl.RecordId).Select(x => (Domain.Forms.FormRecordStatus?)x.Status).FirstOrDefault()
                        : head.State == EntityState.Added ? null : (Domain.Forms.FormRecordStatus)head.OriginalValues[nameof(Domain.Forms.FormRecord.Status)]!;
                    if (st is not null && st != Domain.Forms.FormRecordStatus.Draft) throw Immutable("Chỉ sửa được dòng của chứng từ còn là bản nháp.");
                    break;
                }

                case Domain.Attachments.FileAttachment when entry.State is EntityState.Modified or EntityState.Deleted:
                    throw Immutable("Tệp đính kèm (ảnh sự cố, ảnh nghiệm thu) là chứng cứ: chỉ thêm, không sửa hoặc xóa.");

                case Domain.Assets.LongTermAsset when entry.State == EntityState.Deleted:
                case Domain.Assets.AssetCostSource or Domain.Assets.DepreciationEntrySplit or Domain.Assets.AssetInfoVersion or Domain.Assets.AssetRevaluation or Domain.Assets.AssetImprovementSource or Domain.Trade.ConsignmentCost or Domain.Trade.ConsignmentInvoice when entry.State is EntityState.Modified or EntityState.Deleted:
                case Domain.Assets.DepreciationRun or Domain.Assets.DepreciationEntry or Domain.Fx.FxRevaluationRun when entry.State == EntityState.Deleted:
                    throw Immutable("Thẻ tài sản, nguồn nguyên giá và số khấu hao đã ghi không được sửa hoặc xóa.");

                case Domain.Assets.AssetImprovement when entry.State == EntityState.Deleted || (entry.State == EntityState.Modified && (entry.OriginalValues["VoidedAt"] is not null
                        || entry.Properties.Any(p => p.IsModified && !Equals(p.OriginalValue, p.CurrentValue) && p.Metadata.Name is not ("VoidedAt" or "VoidedBy" or "VoidReason")))):
                    throw Immutable("Lần nâng cấp tài sản đã ghi chỉ được hủy một lần kèm lý do, không sửa, không xóa.");

                case Domain.Assets.AssetSuspension when entry.State == EntityState.Deleted || (entry.State == EntityState.Modified && (entry.OriginalValues["CancelledAt"] is not null
                        || entry.Properties.Any(p => p.IsModified && !Equals(p.OriginalValue, p.CurrentValue) && p.Metadata.Name is not ("ResumedDate" or "CancelledAt" or "CancelledBy" or "CancelReason")))):
                    throw Immutable("Lần tạm dừng tài sản chỉ được ghi ngày dùng lại hoặc hủy kèm lý do, không sửa, không xóa.");

                case Domain.Assets.LongTermAsset a when entry.State == EntityState.Modified
                                                       && (Domain.Assets.AssetStatus)entry.OriginalValues[nameof(Domain.Assets.LongTermAsset.Status)]! != Domain.Assets.AssetStatus.Draft:
                    if (entry.Properties.Any(p => p.IsModified && !Equals(p.OriginalValue, p.CurrentValue) && p.Metadata.Name is not (
                            nameof(Domain.Assets.LongTermAsset.Status) or nameof(Domain.Assets.LongTermAsset.DisposalDate)
                            or nameof(Domain.Assets.LongTermAsset.DisposalVoucherId) or nameof(Domain.Assets.LongTermAsset.RowVersion)
                            or nameof(Domain.Assets.LongTermAsset.AllocationFrequency)
                            // Thông tin quản lý CCDC / chi phí trả trước, không vào phép tính phân bổ (AssetService.SetAllocationInfoAsync có ghi nhật ký).
                            or nameof(Domain.Assets.LongTermAsset.AllocationKind) or nameof(Domain.Assets.LongTermAsset.Quantity) or nameof(Domain.Assets.LongTermAsset.QuantityUnit)
                            or nameof(Domain.Assets.LongTermAsset.ContractRef) or nameof(Domain.Assets.LongTermAsset.SupplierId)
                            // Thông tin nhận dạng ghi trên sổ, thẻ TSCĐ (AssetService.SetProfileAsync có ghi nhật ký).
                            or nameof(Domain.Assets.LongTermAsset.Specs) or nameof(Domain.Assets.LongTermAsset.Origin) or nameof(Domain.Assets.LongTermAsset.MadeYear) or nameof(Domain.Assets.LongTermAsset.Capacity)
                            or nameof(Domain.Assets.LongTermAsset.HandoverNo) or nameof(Domain.Assets.LongTermAsset.HandoverDate) or nameof(Domain.Assets.LongTermAsset.SuspendedOn)
                            or nameof(Domain.Assets.LongTermAsset.SuspendReason) or nameof(Domain.Assets.LongTermAsset.AccessoriesJson)
                            // Liên kết quản lý, bảo hành và mức khấu hao tính thuế: không vào phép tính khấu hao kế toán, có ghi nhật ký.
                            or nameof(Domain.Assets.LongTermAsset.ParentAssetId) or nameof(Domain.Assets.LongTermAsset.SourceRepairId)
                            or nameof(Domain.Assets.LongTermAsset.WarrantyUntil) or nameof(Domain.Assets.LongTermAsset.WarrantyProvider) or nameof(Domain.Assets.LongTermAsset.WarrantyNote)
                            or nameof(Domain.Assets.LongTermAsset.TaxOriginalCostCap) or nameof(Domain.Assets.LongTermAsset.TaxUsefulLifeMonths))))
                        throw Immutable($"Tài sản {a.Code} đã ghi tăng, thông số khấu hao không được sửa.");
                    break;

                case Domain.Assets.DepreciationEntry when entry.State == EntityState.Modified:
                    if (entry.OriginalValues[nameof(Domain.Assets.DepreciationEntry.VoidedAt)] is not null
                        || entry.Properties.Any(p => p.IsModified && !Equals(p.OriginalValue, p.CurrentValue) && p.Metadata.Name != nameof(Domain.Assets.DepreciationEntry.VoidedAt)))
                        throw Immutable("Số khấu hao chỉ được hủy một lần khi hủy lần chạy / hủy ghi giảm, không được sửa.");
                    break;

                case Domain.Production.ProductionCostRun when entry.State == EntityState.Deleted:
                    throw Immutable("Lần tính giá thành không được xóa; dùng chức năng hủy.");

                case Domain.Books.ConstructionHandover or Domain.Books.ConstructionHandoverLine when entry.State is EntityState.Modified or EntityState.Deleted:
                    throw Immutable("Biên bản bàn giao công trình không được sửa hoặc xóa; lập sai thì hủy chứng từ bàn giao rồi lập biên bản khác.");

                case Domain.Payroll.PayrollInsurancePolicy or Domain.Payroll.EmployeeCompensation or Domain.Payroll.InternalPayrollRun when entry.State == EntityState.Deleted:
                    throw Immutable("Tham số lương, mức lương và bảng tính lương không được xóa; ghi sai thì hủy kèm lý do.");

                case Domain.Payroll.PayrollInsurancePolicy or Domain.Payroll.EmployeeCompensation when entry.State == EntityState.Modified:
                    if (entry.OriginalValues["VoidedAt"] is not null
                        || entry.Properties.Any(p => p.IsModified && !Equals(p.OriginalValue, p.CurrentValue) && p.Metadata.Name is not ("VoidedAt" or "VoidedBy" or "VoidReason")
                            && !(p.Metadata.Name == "EffectiveTo" && p.OriginalValue is null)))
                        throw Immutable("Tham số lương và mức lương đã khai chỉ được hủy hoặc ghi ngày hết hiệu lực; thay đổi thì khai mức mới.");
                    break;

                case Domain.Payroll.InternalPayrollRun run when entry.State == EntityState.Modified:
                {
                    var was = (Domain.Payroll.PayrollRunStatus)entry.OriginalValues[nameof(run.Status)]!;
                    if (was == Domain.Payroll.PayrollRunStatus.Cancelled || was == Domain.Payroll.PayrollRunStatus.Confirmed && !(run.Status == Domain.Payroll.PayrollRunStatus.Cancelled
                            || run.Status == Domain.Payroll.PayrollRunStatus.Draft && run.Version == (int)entry.OriginalValues[nameof(run.Version)]! + 1))
                        throw Immutable("Bảng lương đã xác nhận không sửa được; hủy chứng từ lương rồi mở lại thành bản mới.");
                    break;
                }

                case Domain.Payroll.InternalPayrollLine pl when entry.State is EntityState.Added or EntityState.Modified or EntityState.Deleted:
                {
                    var head = ctx.ChangeTracker.Entries<Domain.Payroll.InternalPayrollRun>().FirstOrDefault(e => e.Entity.Id == pl.RunId);
                    var st = head is null
                        ? ctx.Set<Domain.Payroll.InternalPayrollRun>().AsNoTracking().Where(x => x.Id == pl.RunId).Select(x => (Domain.Payroll.PayrollRunStatus?)x.Status).FirstOrDefault()
                        : head.State == EntityState.Added ? null : (Domain.Payroll.PayrollRunStatus)head.OriginalValues[nameof(Domain.Payroll.InternalPayrollRun.Status)]!;
                    if (st is not null && st != Domain.Payroll.PayrollRunStatus.Draft) throw Immutable("Chỉ sửa được dòng của bảng lương còn là bản nháp.");
                    break;
                }

                case Domain.Payroll.PayrollSheet or Domain.Payroll.PayrollSheetLine when entry.State is EntityState.Modified or EntityState.Deleted:
                    throw Immutable("Bảng lương đã nhận là chứng cứ gốc, không được sửa hoặc xóa; bảng lương tính lại gửi phiên bản mới.");

                case Domain.Loans.LoanContract or Domain.Loans.LoanInterestRun or Domain.Loans.LoanInterestEntry when entry.State == EntityState.Deleted:
                case Domain.Loans.LoanRate or Domain.Loans.LoanLink when entry.State is EntityState.Modified or EntityState.Deleted:
                    throw Immutable("Khế ước vay, lãi suất, liên kết giải ngân/trả nợ và số lãi đã trích không được sửa hoặc xóa.");

                case Domain.Loans.LoanContract loan when entry.State == EntityState.Modified
                                                         && (Domain.Loans.LoanStatus)entry.OriginalValues[nameof(Domain.Loans.LoanContract.Status)]! != Domain.Loans.LoanStatus.Draft:
                    if (entry.Properties.Any(p => p.IsModified && !Equals(p.OriginalValue, p.CurrentValue)
                            && p.Metadata.Name is not (nameof(Domain.Loans.LoanContract.Status) or nameof(Domain.Loans.LoanContract.RowVersion)
                                or nameof(Domain.Loans.LoanContract.IsRelatedParty) or nameof(Domain.Loans.LoanContract.ConstructionProjectId) or nameof(Domain.Loans.LoanContract.CapitalizationAccountId)
                                or nameof(Domain.Loans.LoanContract.CapitalizationPercent) or nameof(Domain.Loans.LoanContract.CapitalizeFrom) or nameof(Domain.Loans.LoanContract.CapitalizeTo))))
                        throw Immutable($"Khế ước {loan.Code} đã hiệu lực, không được sửa; lãi suất mới thêm bằng dòng lãi suất có ngày hiệu lực.");
                    break;

                case Domain.Loans.LoanInterestEntry when entry.State == EntityState.Modified:
                    if (entry.OriginalValues[nameof(Domain.Loans.LoanInterestEntry.VoidedAt)] is not null
                        || entry.Properties.Any(p => p.IsModified && !Equals(p.OriginalValue, p.CurrentValue) && p.Metadata.Name != nameof(Domain.Loans.LoanInterestEntry.VoidedAt)))
                        throw Immutable("Số lãi đã trích chỉ được hủy một lần khi hủy lần trích lãi.");
                    break;

                case PostingRule when entry.State == EntityState.Deleted:
                    throw Immutable("Quy tắc định khoản không được xóa; dùng trạng thái Retired.");

                case PostingRule when entry.State == EntityState.Modified
                                      && (RuleStatus)entry.OriginalValues[nameof(PostingRule.Status)]! != RuleStatus.Draft:
                    if (entry.Properties.Any(p => p.IsModified && !Equals(p.OriginalValue, p.CurrentValue)
                            && p.Metadata.Name is not (nameof(PostingRule.Status) or nameof(PostingRule.RowVersion))))
                        throw Immutable("Quy tắc đã kích hoạt không được sửa; hãy tạo phiên bản mới.");
                    break;

                case ClosingRuleSet when entry.State is EntityState.Modified or EntityState.Deleted
                                         && (RuleStatus)entry.OriginalValues[nameof(ClosingRuleSet.Status)]! != RuleStatus.Draft:
                    if (entry.State == EntityState.Deleted || entry.Properties.Any(p => p.IsModified && !Equals(p.OriginalValue, p.CurrentValue)
                            && p.Metadata.Name is not (nameof(ClosingRuleSet.Status) or nameof(ClosingRuleSet.EffectiveTo))))
                        throw Immutable("Bộ quy tắc kết chuyển đã kích hoạt không được sửa hoặc xóa; hãy tạo phiên bản mới.");
                    break;

                // Nhóm báo cáo kết quả quản trị khai được cả khi bộ đã kích hoạt: không đổi bút toán kết chuyển.
                case ClosingStep when entry.State == EntityState.Modified && entry.Properties.Where(p => p.IsModified && !Equals(p.OriginalValue, p.CurrentValue)).All(p => p.Metadata.Name == nameof(ClosingStep.ResultGroup)):
                    break;
                case ClosingStep step when entry.State is EntityState.Added or EntityState.Modified or EntityState.Deleted:
                    var owner = ctx.ChangeTracker.Entries<ClosingRuleSet>().FirstOrDefault(e => e.Entity.Id == step.RuleSetId);
                    if (owner is null || (owner.State != EntityState.Added && (RuleStatus)owner.OriginalValues[nameof(ClosingRuleSet.Status)]! != RuleStatus.Draft))
                        throw Immutable("Các bước của bộ quy tắc kết chuyển chỉ đổi được khi bộ còn là bản nháp.");
                    break;
            }
        }
    }

    /// <summary>Hồ sơ đã nộp: chỉ đổi được trạng thái tiến lên và các ô kết quả của cơ quan thuế. Đã có kết quả hoặc đã hủy thì không đổi nữa.</summary>
    private static void CheckTaxDossier(EntityEntry entry)
    {
        var was = (Domain.Tax.TaxDossierStatus)entry.OriginalValues[nameof(Domain.Tax.TaxDossier.Status)]!;
        var now = (Domain.Tax.TaxDossierStatus)entry.CurrentValues[nameof(Domain.Tax.TaxDossier.Status)]!;
        if (was >= Domain.Tax.TaxDossierStatus.Accepted) throw Immutable("Hồ sơ thuế đã có kết quả hoặc đã hủy, không sửa; lập hồ sơ bổ sung hoặc lập lại.");
        if (was < Domain.Tax.TaxDossierStatus.Submitted) return;
        if (now < was || now == Domain.Tax.TaxDossierStatus.Cancelled
            || entry.Properties.Any(p => p.IsModified && !Equals(p.OriginalValue, p.CurrentValue) && p.Metadata.Name is not (nameof(Domain.Tax.TaxDossier.Status) or nameof(Domain.Tax.TaxDossier.RowVersion)
                or nameof(Domain.Tax.TaxDossier.ReceiptReference) or nameof(Domain.Tax.TaxDossier.ReceivedAt) or nameof(Domain.Tax.TaxDossier.DecidedAt) or nameof(Domain.Tax.TaxDossier.DecisionNote))))
            throw Immutable("Hồ sơ thuế đã nộp không được sửa; khai bổ sung bằng hồ sơ mới.");
    }

    private static void CheckPostedVoucher(EntityEntry entry, Voucher v)
    {
        var original = (VoucherStatus)entry.OriginalValues[nameof(Voucher.Status)]!;
        if (original is not (VoucherStatus.Posted or VoucherStatus.Reversed)) return;

        var allowed = new HashSet<string> { nameof(Voucher.Status), nameof(Voucher.RowVersion) };
        var changed = entry.Properties.Where(p => p.IsModified && !Equals(p.OriginalValue, p.CurrentValue)).Select(p => p.Metadata.Name);
        if (changed.Any(n => !allowed.Contains(n)) || !(original == VoucherStatus.Posted && v.Status is VoucherStatus.Posted or VoucherStatus.Reversed))
            throw Immutable($"Chứng từ {v.Number} đã ghi sổ, không được sửa trực tiếp.");
    }

    /// <summary>Status as stored in the database (null when the voucher is being inserted in this unit of work).</summary>
    private static VoucherStatus? OriginalVoucherStatus(DbContext ctx, Guid voucherId)
    {
        var tracked = ctx.ChangeTracker.Entries<Voucher>().FirstOrDefault(e => e.Entity.Id == voucherId);
        if (tracked is not null)
            return tracked.State == EntityState.Added ? null : (VoucherStatus)tracked.OriginalValues[nameof(Voucher.Status)]!;
        return ctx.Set<Voucher>().AsNoTracking().Where(x => x.Id == voucherId).Select(x => (VoucherStatus?)x.Status).FirstOrDefault();
    }

    private static DomainException Immutable(string msg) => new(ErrorCodes.LedgerImmutable, msg);
}
