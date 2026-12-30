namespace Hak.Application.Rules;

/// <summary>Optional roles fall back to another role when unmapped (payroll expense groups → PAYROLL_EXPENSE_GENERAL).</summary>
public sealed record AccountRoleInfo(string Code, string Module, string Description, bool Optional = false);

/// <summary>
/// Every account role the modules book through. Roles keep legal account codes out of the program: each company maps a role
/// to an account of its own chart (verified against the regime by the chief accountant). Used by the setup screen to show
/// what still has to be mapped; a module refuses to post with RULE_ROLE_UNMAPPED when a role it needs is missing.
/// </summary>
public static class AccountRoles
{
    /// <summary>Lỗi thiếu ánh xạ chỉ nêu mã vai trò (AR_TRADE): thêm tên tiếng Việt và nơi khai để người dùng tự xử lý được.</summary>
    public static string Explain(string message)
    {
        var role = Known.FirstOrDefault(k => System.Text.RegularExpressions.Regex.IsMatch(message, $@"\b{k.Code}\b"));
        return role is null ? message : $"{message} {role.Code} là tài khoản \"{role.Description}\". Chọn tài khoản này ở Thiết lập, tab Vai trò tài khoản.";
    }

    public static readonly IReadOnlyList<AccountRoleInfo> Known =
    [
        new("AR_TRADE", "Bán hàng / công nợ", "Phải thu khách hàng (hóa đơn bán, thu tiền)"),
        new("AP_TRADE", "Mua hàng / công nợ", "Phải trả người bán (hóa đơn mua, trả tiền)"),
        new("BANK_PAYMENT_DEFAULT", "Thanh toán", "Tài khoản ngân hàng mặc định để chu trình thanh toán TỰ tạo lệnh thanh toán Nháp khi nhận bàn giao từ Cung ứng (không ánh xạ thì lệnh chờ trong hộp thư, người thanh toán chọn tài khoản)", Optional: true),
        new("CASH_DEFAULT", "Thu chi", "Tài khoản tiền mặc định của quy tắc định khoản thu/chi"),
        new("GRNI", "Mua hàng / kho", "Hàng về chưa có hóa đơn (đối ứng phiếu nhập chờ hóa đơn, xuất trả nhà cung cấp)"),
        new("VAT_INPUT", "Thuế GTGT", "Thuế GTGT đầu vào được khấu trừ"),
        new("VAT_OUTPUT", "Thuế GTGT", "Thuế GTGT đầu ra phải nộp"),
        new("CIT_PAYABLE", "Thuế TNDN", "Thuế thu nhập doanh nghiệp phải nộp, dùng để tìm khoản đã nộp và so sổ nghĩa vụ thuế với sổ cái", Optional: true),
        new("SALES_REVENUE", "Bán hàng", "Doanh thu bán hàng (mặc định khi dòng hóa đơn không chọn TK)"),
        new("SALES_RETURNS", "Bán hàng", "Hàng bán bị trả lại"),
        new("SALES_DISCOUNT", "Bán hàng", "Giảm giá hàng bán (và chiết khấu thương mại nếu chưa tách tài khoản riêng)"),
        new("SALES_TRADE_DISCOUNT", "Bán hàng", "Chiết khấu thương mại (giảm trừ doanh thu) — Nợ khi điều chỉnh giảm loại chiết khấu thương mại sau bán; để trống thì dùng SALES_DISCOUNT", Optional: true),
        new("REBATE_PAYABLE", "Bán hàng", "Phải trả chiết khấu thương mại theo doanh số đã trích trước (chiều bán; theo đối tượng) — Có khi trích trước, Nợ khi quyết toán bù trừ công nợ hoặc hoàn nhập", Optional: true),
        new("PURCHASE_TRADE_DISCOUNT", "Mua hàng", "Chiết khấu thương mại được hưởng sau mua (chiều mua) — Có khi trích trước / quyết toán bằng hạch toán điều chỉnh giảm; ghi giảm giá vốn hàng mua, không định giá lại tồn kho", Optional: true),
        new("REBATE_RECEIVABLE", "Mua hàng", "Phải thu chiết khấu thương mại của nhà cung cấp đã trích trước (chiều mua; theo đối tượng) — Nợ khi trích trước, Có khi quyết toán bù trừ công nợ", Optional: true),
        new("COGS", "Kho / giá thành", "Giá vốn: chênh lệch giá mua phần đã xuất, chênh lệch trả hàng mua, chênh lệch giá thành phần đã xuất"),
        new("ADVANCE", "Tiền", "Tạm ứng cho nhân viên (theo từng người, theo dõi từng khoản để bù trừ khi quyết toán): phải theo dõi theo đối tượng và công nợ phải thu"),
        new("ADVANCE_EXCESS_PAYABLE", "Tiền", "Phải trả nhân viên phần chi vượt số tạm ứng (thường là tài khoản chi tiết của 3388): Có khi quyết toán chi nhiều hơn số đang giữ, Nợ khi chi bổ sung; phải theo dõi theo đối tượng và công nợ phải trả. Cần khi có quyết toán chi vượt", Optional: true),
        new("CASH_SHORTAGE", "Tiền", "Tài sản thiếu chờ xử lý — đối ứng xử lý chênh lệch thiếu khi kiểm kê quỹ", Optional: true),
        new("CASH_SURPLUS", "Tiền", "Tài sản thừa chờ xử lý — đối ứng xử lý chênh lệch thừa khi kiểm kê quỹ", Optional: true),
        new("CAPITAL_CONTRIBUTED", "Vốn chủ sở hữu", "Vốn góp của chủ sở hữu (ghi nhận góp vốn: Nợ tiền / Có vốn góp; rút vốn ngược lại)"),
        new("DIVIDEND_SOURCE", "Vốn chủ sở hữu", "Lợi nhuận sau thuế chưa phân phối — nguồn chia cổ tức, lợi nhuận (Nợ khi ghi nhận cổ tức phải trả)"),
        new("YEAR_RESULT_CURRENT", "Vốn chủ sở hữu", "Lợi nhuận chưa phân phối năm nay: nguồn của bước chuyển lãi, lỗ đầu năm mới; để trống thì dùng tài khoản 4212", Optional: true),
        new("YEAR_RESULT_PRIOR", "Vốn chủ sở hữu", "Lợi nhuận chưa phân phối đến cuối năm trước: nơi nhận của bước chuyển lãi, lỗ đầu năm mới; để trống thì dùng tài khoản 4211", Optional: true),
        new("DIVIDEND_PAYABLE", "Vốn chủ sở hữu", "Cổ tức, lợi nhuận phải trả cổ đông / thành viên (theo từng người, theo dõi từng khoản để bù trừ khi chi)"),
        new("DIVIDEND_PIT_PAYABLE", "Vốn chủ sở hữu", "Thuế TNCN khấu trừ trên cổ tức phải nộp (khi có cổ đông cá nhân)", Optional: true),
        new("BAD_DEBT_PROVISION", "Bán hàng", "Dự phòng phải thu khó đòi: Có khi trích, Nợ khi hoàn nhập và khi xóa nợ phần đã trích", Optional: true),
        new("BAD_DEBT_EXPENSE", "Bán hàng", "Chi phí nợ phải thu khó đòi: Nợ khi trích dự phòng và khi xóa nợ phần không có dự phòng", Optional: true),
        new("BAD_DEBT_RECOVERY", "Bán hàng", "Thu nhập khi thu lại được nợ khó đòi đã xóa (thu nhập khác)", Optional: true),
        new("INVENTORY_SURPLUS", "Kho / giá thành", "Đối ứng hàng thừa khi kiểm kê kho (tài sản thừa chờ xử lý, hoặc tài khoản khác theo quyết định xử lý)", Optional: true),
        new("INVENTORY_SHORTAGE", "Kho / giá thành", "Đối ứng hàng thiếu khi kiểm kê kho (tài sản thiếu chờ xử lý, hoặc tài khoản khác theo quyết định xử lý)", Optional: true),
        new("INVENTORY_PROVISION", "Kho / giá thành", "Dự phòng giảm giá hàng tồn kho: Có khi trích, Nợ khi hoàn nhập", Optional: true),
        new("INVENTORY_PROVISION_EXPENSE", "Kho / giá thành", "Chi phí trích dự phòng giảm giá hàng tồn kho; để trống thì ghi vào giá vốn (COGS)", Optional: true),
        new("PAYMENT_DISCOUNT_INCOME", "Mua hàng", "Chiết khấu thanh toán được hưởng (doanh thu hoạt động tài chính) — Có khi trả tiền nhà cung cấp trong hạn chiết khấu", Optional: true),
        new("PAYMENT_DISCOUNT_EXPENSE", "Bán hàng", "Chiết khấu thanh toán cho khách hàng (chi phí tài chính) — Nợ khi khách trả tiền trong hạn chiết khấu", Optional: true),
        new("BANK_FEE", "Ngân hàng", "Chi phí phí ngân hàng — chỉ dùng để GỢI Ý TK khi tạo chứng từ từ dòng sao kê", Optional: true),
        new("BANK_INTEREST_INCOME", "Ngân hàng", "Lãi tiền gửi — chỉ dùng để GỢI Ý TK khi tạo chứng từ từ dòng sao kê", Optional: true),
        new("ASSET_COST_DEFAULT", "TSCĐ / CCDC", "Tài khoản nguyên giá TSCĐ mặc định khi lập thẻ mới (điền sẵn, vẫn đổi được)", Optional: true),
        new("ASSET_ACCUMULATED_DEFAULT", "TSCĐ / CCDC", "Tài khoản hao mòn lũy kế TSCĐ mặc định khi lập thẻ mới", Optional: true),
        new("ASSET_EXPENSE_DEFAULT", "TSCĐ / CCDC", "Tài khoản chi phí khấu hao TSCĐ mặc định khi lập thẻ mới", Optional: true),
        new("TOOL_COST_DEFAULT", "TSCĐ / CCDC", "Tài khoản CCDC / chi phí trả trước mặc định khi lập thẻ CCDC (242, 153…)", Optional: true),
        new("TOOL_EXPENSE_DEFAULT", "TSCĐ / CCDC", "Tài khoản chi phí phân bổ CCDC mặc định khi lập thẻ CCDC", Optional: true),
        new("CONSIGNMENT_GOODS", "Đại lý, ký gửi", "Hàng gửi đi bán (157): hàng của công ty đang ở đại lý, đối ứng phiếu xuất kho gửi đại lý", Optional: true),
        new("CONSIGNMENT_COMMISSION", "Đại lý, ký gửi", "Chi phí hoa hồng trả đại lý (641)", Optional: true),
        new("CONSIGNMENT_INCOME", "Đại lý, ký gửi", "Doanh thu hoa hồng khi công ty nhận bán hàng đại lý, ký gửi (511)", Optional: true),
        new("ASSET_REVALUATION", "TSCĐ / CCDC", "Chênh lệch đánh giá lại tài sản (412): đánh giá lại TSCĐ theo quyết định của Nhà nước hoặc trường hợp khác theo pháp luật", Optional: true),
        new("ASSET_REVALUATION_GAIN", "TSCĐ / CCDC", "Thu nhập khác (711): giá trị còn lại tăng khi đánh giá lại TSCĐ để góp vốn, tổ chức lại doanh nghiệp. Gắn nhãn TLTS cho tài khoản này để Báo cáo lưu chuyển tiền tệ gián tiếp loại khoản chưa phải tiền", Optional: true),
        new("ASSET_REVALUATION_LOSS", "TSCĐ / CCDC", "Chi phí khác (811): giá trị còn lại giảm khi đánh giá lại TSCĐ để góp vốn, tổ chức lại doanh nghiệp. Gắn nhãn TLTS như tài khoản lãi", Optional: true),
        new("FX_REVALUATION", "Ngoại tệ", "Chênh lệch tỷ giá do đánh giá lại cuối kỳ (413): năm áp dụng TT133 và các năm trước TT99; năm áp dụng TT99 dùng hai vai trò dưới đây", Optional: true),
        new("FX_UNREALIZED_GAIN", "Ngoại tệ", "Lãi đánh giá lại cuối kỳ, ghi thẳng doanh thu tài chính theo TT99 (tài khoản chi tiết của 515, gắn nhãn DGL); để trống thì dùng tài khoản lãi tỷ giá đã thực hiện", Optional: true),
        new("FX_UNREALIZED_LOSS", "Ngoại tệ", "Lỗ đánh giá lại cuối kỳ, ghi thẳng chi phí tài chính theo TT99 (tài khoản chi tiết của 635, gắn nhãn DGL); để trống thì dùng tài khoản lỗ tỷ giá đã thực hiện", Optional: true),
        new("FX_REALIZED_GAIN", "Ngoại tệ", "Lãi chênh lệch tỷ giá đã thực hiện (thu/chi ngoại tệ theo hóa đơn)"),
        new("FX_REALIZED_LOSS", "Ngoại tệ", "Lỗ chênh lệch tỷ giá đã thực hiện"),
        new("PROD_MATERIAL_DIRECT", "Sản xuất", "Chi phí nguyên vật liệu trực tiếp (621): phiếu xuất, trả vật tư của lệnh sản xuất theo TT99 ghi qua tài khoản này rồi chuyển sang tài khoản dở dang; để trống thì dùng 621 nếu chỉ có một tài khoản. TT133 không dùng", Optional: true),
        new("PROD_LABOR_APPLIED", "Sản xuất", "Chi phí nhân công trực tiếp phân bổ cho lệnh sản xuất theo giờ công (đối ứng Nợ TK dở dang); chỉ cần khi lệnh có báo công", Optional: true),
        new("PROD_OVERHEAD_APPLIED", "Sản xuất", "Chi phí máy và sản xuất chung phân bổ cho lệnh sản xuất theo giờ máy (đối ứng Nợ TK dở dang); chỉ cần khi lệnh có báo công", Optional: true),
        new("PROD_OVERHEAD_FIXED", "Sản xuất", "Chi phí sản xuất chung cố định (ví dụ khấu hao 6274, gồm tài khoản con): chỉ để GỢI Ý số cố định khi tính giá thành dưới công suất bình thường", Optional: true),
        new("PAYROLL_EXPENSE_GENERAL", "Lương", "Chi phí lương — mặc định cho mọi nhóm chưa có vai trò riêng"),
        new("PAYROLL_EXPENSE_PRODUCTION", "Lương", "Chi phí lương nhóm sản xuất (không ánh xạ thì dùng GENERAL)", Optional: true),
        new("PAYROLL_EXPENSE_DIRECT_LABOR", "Lương", "Chi phí lương nhân công trực tiếp sản xuất (không ánh xạ thì dùng PRODUCTION, rồi GENERAL)", Optional: true),
        new("PAYROLL_EXPENSE_FACTORY_OVERHEAD", "Lương", "Chi phí lương nhân viên quản lý phân xưởng (không ánh xạ thì dùng PRODUCTION, rồi GENERAL)", Optional: true),
        new("PAYROLL_EXPENSE_CONSTRUCTION", "Lương", "Chi phí lương ban quản lý dự án, công trình xây dựng cơ bản (phải ánh xạ khi có người thuộc nhóm này)", Optional: true),
        new("PAYROLL_EXPENSE_SELLING", "Lương", "Chi phí lương nhóm bán hàng (không ánh xạ thì dùng GENERAL)", Optional: true),
        new("PAYROLL_EXPENSE_ADMIN", "Lương", "Chi phí lương nhóm quản lý (không ánh xạ thì dùng GENERAL)", Optional: true),
        new("PAYROLL_PAYABLE", "Lương", "Phải trả người lao động (theo từng người)"),
        new("PAYROLL_SI_PAYABLE", "Lương", "Bảo hiểm xã hội phải nộp (phần NLĐ + DN)"),
        new("PAYROLL_HI_PAYABLE", "Lương", "Bảo hiểm y tế phải nộp"),
        new("PAYROLL_UI_PAYABLE", "Lương", "Bảo hiểm thất nghiệp phải nộp"),
        new("PAYROLL_PIT_PAYABLE", "Lương", "Thuế TNCN khấu trừ phải nộp"),
        new("PAYROLL_UNION_PAYABLE", "Lương", "Kinh phí công đoàn phải nộp"),
        new("PASSTHROUGH_FEE_PAYABLE", "Thuế và khoản thu hộ", "Phải trả khoản thu hộ trên hóa đơn bán: phí bảo vệ môi trường nước thải, tiền dịch vụ môi trường rừng", Optional: true),
        new("RESOURCE_TAX_PAYABLE", "Thuế và khoản thu hộ", "Thuế tài nguyên phải nộp", Optional: true),
        new("VAT_NON_DEDUCTIBLE_EXPENSE", "Thuế và khoản thu hộ", "Chi phí hoặc giá vốn nhận phần thuế GTGT đầu vào không được khấu trừ sau khi phân bổ", Optional: true),
        new("TAX_PENALTY_EXPENSE", "Thuế và khoản thu hộ", "Chi phí tiền phạt vi phạm hành chính, chậm nộp thuế (gồm tài khoản con): dùng để gợi ý khoản không được trừ khi tính thuế TNDN", Optional: true),
        new("CIT_INTEREST_EXPENSE", "Thuế và khoản thu hộ", "Chi phí lãi vay (gồm tài khoản con) dùng cho bảng trần chi phí lãi vay thuế TNDN; không khai thì lấy lãi đã trích ở phân hệ Vay (phần không vốn hóa)", Optional: true),
        new("CIT_INTEREST_INCOME", "Thuế và khoản thu hộ", "Doanh thu lãi tiền gửi, lãi cho vay (gồm tài khoản con), trừ khi tính chi phí lãi vay thuần cho trần lãi vay thuế TNDN", Optional: true),
        new("FCT_VAT_PAYABLE", "Thuế và khoản thu hộ", "Thuế GTGT nhà thầu nước ngoài phải nộp", Optional: true),
        new("FCT_CIT_PAYABLE", "Thuế và khoản thu hộ", "Thuế TNDN nhà thầu nước ngoài phải nộp", Optional: true),
        new("PAYROLL_OTHER_DEDUCTION", "Lương", "Các khoản khấu trừ khác từ lương (tài khoản theo dõi đối tượng như tạm ứng thì ghi riêng từng người)"),
    ];
}
