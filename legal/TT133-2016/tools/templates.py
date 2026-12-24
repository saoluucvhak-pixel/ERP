"""Lập các mẫu BCTC TT 133/2016/TT-BTC (JSON của HAK Report Engine): B01a-DNN, B01b-DNN, B01-DNNKLT, B02-DNN, B03-DNN (trực tiếp, gián tiếp), F01-DNN.

Tên chỉ tiêu và mã số đọc thẳng từ bản Công báo đã chuyển sang chữ (pdftotext -layout); công thức viết theo phần hướng dẫn lập
(Điều 80, 81; Công báo 1103+1104). Mã có trong mẫu mà thiếu công thức, hoặc ngược lại, thì dừng.

Cách dùng: python templates.py <1103-1104.txt> <1105-1106.txt> <thư mục ra>"""
import json, os, re, sys

part3, part4, out = sys.argv[1], sys.argv[2], sys.argv[3]
read = lambda p: open(p, encoding="utf-8").read().replace("\f", "\n").split("\n")
P3, P4 = read(part3), read(part4)

# Dòng đầu trang và đầu bảng lặp lại ở mỗi trang (tiêu đề cột bị ngắt thành nhiều dòng).
SKIP = re.compile(r"CÔNG BÁO/Số|CHỈ TIÊU|Chỉ tiêu|Đơn vị tính|^\s*1\s+2\s+3\s+4\s+5|^\s*(?:(?:Mã|số|Mã số|Thuyết|minh|Số|cuối|đầu|năm|Năm|nay|trước)\s*)+$")

def form(lines, start, end, after=0):
    """[(mã | None, tên)] của mẫu nằm giữa hai mốc chữ; dòng tên bị ngắt được nối lại."""
    i = next(k for k, l in enumerate(lines) if k >= after and start in l)
    i = next(k for k, l in enumerate(lines) if k > i and re.match(r"^\s*1\s+2\s+3\s+4\s+5", l)) + 1
    j = next(k for k, l in enumerate(lines) if k > i and end in l)
    items, pending = [], None
    for l in lines[i:j]:
        t = " ".join(l.split())
        if not t or SKIP.search(l): continue
        if re.fullmatch(r"\d{3}", t):                       # mã đứng riêng một dòng: của tiêu đề ngay trên
            assert pending, t
            items.append([t, pending]); pending = None; continue
        m = re.match(r"^\s*(.*?\S)\s{2,}(\d{2,3})(?=\s|$)", l)
        if m:
            if pending: items.append([None, pending]); pending = None
            items.append([m[2], " ".join(m[1].split())]); continue
        if items and not pending and items[-1][0] and re.match(r"^[a-zà-ỹđ(]", t):
            items[-1][1] += " " + t; continue
        if re.match(r"^[IVX]+\. ", t) or t.isupper():
            if pending: items.append([None, pending])
            pending = t; continue
        raise SystemExit(f"không hiểu dòng: {l!r}")
    if pending: items.append([None, pending])
    return items

def build(code, title, items, formulas, legal, checks, subs=(), totals=(), extra=()):
    items = [tuple(x) for x in items]
    for before, c, name in extra:                           # chỉ tiêu mẫu in thiếu nhưng phần hướng dẫn có
        k = next(n for n, x in enumerate(items) if x[0] == before)
        items.insert(k, (c, name))
    have = [c for c, _ in items if c]
    assert len(have) == len(set(have)), (code, "trùng mã")
    missing, more = [c for c in have if c not in formulas], [c for c in formulas if c not in have]
    if missing or more: raise SystemExit(f"{code}: thiếu công thức {missing}, thừa công thức {more}")
    lines = []
    for c, name in items:
        if c is None:
            lines.append({"code": f"H{len(lines) + 1:03d}", "name": name, "formula": None, "indent": 0, "bold": True, "note": None}); continue
        f, note = formulas[c]
        lines.append({"code": c, "name": name, "formula": f, "indent": 0 if c in totals else (2 if c in subs else 1), "bold": c in totals, "note": note or None})
    return {"code": code, "name": title, "category": "BCTC", "legalReference": legal, "lines": lines, "checks": checks}

def save(t, file):
    with open(os.path.join(out, file), "w", encoding="utf-8") as f:
        json.dump(t, f, ensure_ascii=False, indent=1)
    print(t["code"], len(t["lines"]), "dòng")

plus = lambda *codes: " + ".join(f"LINE({c})" for c in codes)
span = lambda a, b: plus(*[str(c) for c in range(a, b + 1)])
# Tiền và tương đương tiền (Mã 110): 111, 112 và khoản 1281, 1288 đủ tiêu chuẩn tương đương tiền (nhãn TDT).
CASH = "111*, 112*, 1281*[TDT], 1288*[TDT]"
BALANCED = "nếu lệch: kiểm tra đã kết chuyển kết quả chưa, TK nào còn số dư mà chưa chỉ tiêu nào lấy"

EQUITY = lambda b: {                                        # vốn chủ sở hữu: cùng nội dung ở cả ba mẫu
    f"{b}1": ("BAL_C(4111*[!NO])", "Dư Có 4111 (trừ cổ phiếu ưu đãi được phân loại là nợ phải trả, nhãn NO)"),
    f"{b}2": ("-BAL_NET(4112*)", "Dư Có 4112; dư Nợ ghi âm"),
    f"{b}3": ("BAL_C(4118*)", "Dư Có 4118"),
    f"{b}4": ("-BAL_D(419*)", "Dư Nợ 419, ghi âm"),
    f"{b}5": ("-BAL_NET(413*)", "Dư Có 413; dư Nợ ghi âm"),
    f"{b}6": ("BAL_C(418*)", "Dư Có 418"),
    f"{b}7": ("-BAL_NET(421*)", "Dư Có 421; dư Nợ ghi âm"),
}

# ---------------------------------------------------------------- B01a-DNN
LIAB = {
 "300": (span(311, 320), ""),
 "311": ("GROSS_C(331*)", "Dư Có chi tiết 331 theo từng người bán"),
 "312": ("GROSS_C(131*)", "Dư Có chi tiết 131 theo từng khách hàng"),
 "313": ("GROSS_C(333*)", "Dư Có chi tiết 333"),
 "314": ("GROSS_C(334*)", "Dư Có chi tiết 334"),
 "315": ("GROSS_C(335*, 3368*, 338*, 1388*)", "Dư Có chi tiết 335, 3368, 338, 1388"),
 "316": ("BAL_C(341*, 4111*[NO])", "Dư Có 341 và cổ phiếu ưu đãi 4111 được phân loại là nợ phải trả (nhãn NO)"),
 "317": ("BAL_C(3361*)", "Dư Có 3361"),
 "318": ("BAL_C(352*)", "Dư Có 352"),
 "319": ("BAL_C(353*)", "Dư Có 353"),
 "320": ("BAL_C(356*)", "Dư Có 356"),
 "400": (span(411, 417), ""),
 **EQUITY("41"),
 "500": (plus(300, 400), ""),
}
RECEIVABLE = {
 "131": ("GROSS_D(131*)", "Dư Nợ chi tiết 131 theo từng khách hàng"),
 "132": ("GROSS_D(331*)", "Dư Nợ chi tiết 331 theo từng người bán"),
 "133": ("BAL_D(1361*)", "Dư Nợ 1361"),
 "134": ("GROSS_D(1288*[CV,!TDT], 1368*, 1386*, 1388*, 334*, 338*, 141*)", "Dư Nợ chi tiết 1288 (khoản cho vay, nhãn CV), 1368, 1386, 1388, 334, 338, 141"),
 "135": ("BAL_D(1381*)", "Dư Nợ 1381"),
}
OTHER = "GROSS_D(242*, 333*)", "Dư Nợ chi tiết 242, 333"
B01A = {
 "110": (f"BAL_D({CASH})", "Dư Nợ 111, 112 và 1281, 1288 chi tiết khoản tương đương tiền (nhãn TDT)"),
 "120": (span(121, 124), ""),
 "121": ("BAL_D(121*)", "Dư Nợ 121"),
 "122": ("BAL_D(1281*[!TDT], 1288*[!TDT,!CV])", "Dư Nợ 1281, 1288 (trừ tương đương tiền và khoản cho vay)"),
 "123": ("BAL_D(228*)", "Dư Nợ 228"),
 "124": ("-BAL_C(2291*, 2292*)", "Dư Có 2291, 2292, ghi âm"),
 "130": (span(131, 136), ""),
 **RECEIVABLE,
 "136": ("-BAL_C(2293*)", "Dư Có 2293, ghi âm"),
 "140": (plus(141, 142), ""),
 "141": ("BAL_D(151*, 152*, 153*, 154*, 155*, 156*, 157*)", "Dư Nợ 151 đến 157"),
 "142": ("-BAL_C(2294*)", "Dư Có 2294, ghi âm"),
 "150": (plus(151, 152), ""),
 "151": ("BAL_D(211*)", "Dư Nợ 211"),
 "152": ("-BAL_C(2141*, 2142*, 2143*)", "Dư Có 2141, 2142, 2143, ghi âm"),
 "160": (plus(161, 162), ""),
 "161": ("BAL_D(217*)", "Dư Nợ 217"),
 "162": ("-BAL_C(2147*)", "Dư Có 2147, ghi âm"),
 "170": ("BAL_D(241*)", "Dư Nợ 241"),
 "180": (plus(181, 182), ""),
 "181": ("BAL_D(133*)", "Dư Nợ 133"),
 "182": OTHER,
 "200": (plus(110, 120, 130, 140, 150, 160, 170, 180), ""),
 **LIAB,
}
GUIDE = "TT 133/2016/TT-BTC; hướng dẫn lập: Điều 81 (Công báo 1103+1104)"
save(build("B01a-DNN", "Báo cáo tình hình tài chính (Mẫu B01a, không tách ngắn hạn và dài hạn)", form(P3, "1. Báo cáo tình hình tài chính (Mẫu số B01a - DNN)", "Lập, ngày"), B01A,
     f"Mẫu số B01a - DNN, Phụ lục 2 {GUIDE}",
     [{"rule": "LINE(200) = LINE(500)", "message": f"Tổng cộng tài sản (200) = Tổng cộng nguồn vốn (500); {BALANCED}"}],
     {"151", "152", "161", "162"}, {"110", "120", "130", "140", "150", "160", "170", "180", "200", "300", "400", "500"}), "mau-B01a-DNN.json")

# ---------------------------------------------------------------- B01b-DNN (tách ngắn hạn, dài hạn: nhãn DH trên TK chi tiết dài hạn)
B01B = {
 "100": (plus(110, 120, 130, 140, 150), ""),
 "110": B01A["110"],
 "120": (span(121, 123), ""),
 "121": ("BAL_D(121*)", "Dư Nợ 121"),
 "122": ("-BAL_C(2291*)", "Dư Có 2291, ghi âm"),
 "123": ("BAL_D(1281*[!TDT,!DH], 1288*[!TDT,!CV,!DH])", "Dư Nợ 1281, 1288 kỳ hạn còn lại không quá 12 tháng"),
 "130": (span(131, 135), ""),
 "131": ("GROSS_D(131*[!DH])", "Dư Nợ chi tiết 131 ngắn hạn"),
 "132": ("GROSS_D(331*[!DH])", "Dư Nợ chi tiết 331 ngắn hạn"),
 "133": ("GROSS_D(1288*[CV,!TDT,!DH], 1368*[!DH], 1386*[!DH], 1388*[!DH], 334*[!DH], 338*[!DH], 141*[!DH])", "Dư Nợ chi tiết 1288 (cho vay, nhãn CV), 1368, 1386, 1388, 334, 338, 141 ngắn hạn"),
 "134": ("BAL_D(1381*)", "Dư Nợ 1381"),
 "135": ("-BAL_C(2293*[!DH])", "Dư Có 2293 dự phòng ngắn hạn, ghi âm"),
 "140": (plus(141, 142), ""), "141": B01A["141"], "142": B01A["142"],
 "150": (plus(151, 152), ""), "151": ("BAL_D(133*)", "Dư Nợ 133"),
 "152": ("GROSS_D(242*[!DH], 333*[!DH])", "Dư Nợ chi tiết 242, 333 ngắn hạn"),
 "200": (plus(210, 220, 230, 240, 250, 260), ""),
 "210": (span(211, 215), ""),
 "211": ("GROSS_D(131*[DH])", "Dư Nợ chi tiết 131 dài hạn (nhãn DH)"),
 "212": ("GROSS_D(331*[DH])", "Dư Nợ chi tiết 331 dài hạn"),
 "213": ("BAL_D(1361*)", "Dư Nợ 1361"),
 "214": ("GROSS_D(1288*[CV,!TDT,DH], 1368*[DH], 1386*[DH], 1388*[DH], 334*[DH], 338*[DH], 141*[DH])", "Dư Nợ chi tiết 1288 (cho vay), 1368, 1386, 1388, 334, 338, 141 dài hạn"),
 "215": ("-BAL_C(2293*[DH])", "Dư Có 2293 dự phòng dài hạn, ghi âm"),
 "220": (plus(221, 222), ""), "221": B01A["151"], "222": B01A["152"],
 "230": (plus(231, 232), ""), "231": B01A["161"], "232": B01A["162"],
 "240": B01A["170"],
 "250": (span(251, 253), ""), "251": B01A["123"], "252": ("-BAL_C(2292*)", "Dư Có 2292, ghi âm"),
 "253": ("BAL_D(1281*[!TDT,DH], 1288*[!TDT,!CV,DH])", "Dư Nợ 1281, 1288 kỳ hạn còn lại trên 12 tháng"),
 "260": ("GROSS_D(242*[DH], 333*[DH])", "Dư Nợ chi tiết 242, 333 dài hạn"),
 "300": (plus(100, 200), ""),
 "400": (plus(410, 420), ""),
 "410": (span(411, 418), ""),
 "411": ("GROSS_C(331*[!DH])", "Dư Có chi tiết 331 ngắn hạn"),
 "412": ("GROSS_C(131*[!DH])", "Dư Có chi tiết 131 ngắn hạn"),
 "413": LIAB["313"], "414": LIAB["314"],
 "415": ("GROSS_C(335*[!DH], 3368*[!DH], 338*[!DH], 1388*[!DH])", "Dư Có chi tiết 335, 3368, 338, 1388 ngắn hạn"),
 "416": ("BAL_C(341*[!DH])", "Dư Có chi tiết 341 đến hạn trả trong 12 tháng"),
 "417": ("BAL_C(352*[!DH])", "Dư Có chi tiết 352 ngắn hạn"),
 "418": LIAB["319"],
 "420": (span(421, 427), ""),
 "421": ("GROSS_C(331*[DH])", "Dư Có chi tiết 331 dài hạn"),
 "422": ("GROSS_C(131*[DH])", "Dư Có chi tiết 131 dài hạn"),
 "423": LIAB["317"],
 "424": ("GROSS_C(335*[DH], 3368*[DH], 338*[DH], 1388*[DH])", "Dư Có chi tiết 335, 3368, 338, 1388 dài hạn"),
 "425": ("BAL_C(341*[DH], 4111*[NO])", "Dư Có chi tiết 341 dài hạn và cổ phiếu ưu đãi 4111 được phân loại là nợ (nhãn NO)"),
 "426": ("BAL_C(352*[DH])", "Dư Có chi tiết 352 dài hạn"),
 "427": LIAB["320"],
 "500": (span(511, 517), ""),
 **EQUITY("51"),
 "600": (plus(400, 500), ""),
}
save(build("B01b-DNN", "Báo cáo tình hình tài chính (Mẫu B01b, tách ngắn hạn và dài hạn)", form(P3, "2. Báo cáo tình hình tài chính (Mẫu số B01b - DNN)", "Lập, ngày"), B01B,
     f"Mẫu số B01b - DNN, Phụ lục 2 {GUIDE}",
     [{"rule": "LINE(300) = LINE(600)", "message": f"Tổng cộng tài sản (300) = Tổng cộng nguồn vốn (600); {BALANCED}"}],
     {"221", "222", "231", "232"}, {"100", "110", "120", "130", "140", "150", "200", "210", "220", "230", "240", "250", "260", "300", "400", "410", "420", "500", "600"}), "mau-B01b-DNN.json")

# ---------------------------------------------------------------- B01-DNNKLT
KLT = {
 "110": B01A["110"], "120": (span(121, 123), ""), "121": B01A["121"], "122": B01A["122"], "123": B01A["123"],
 "130": (span(131, 135), ""), **RECEIVABLE,
 "140": ("BAL_D(151*, 152*, 153*, 154*, 155*, 156*, 157*)", "Dư Nợ 151 đến 157, theo giá trị đã đánh giá lại"),
 "150": ("BAL_D(211*, 217*) - BAL_C(214*)", "Giá trị còn lại: dư Nợ 211, 217 trừ dư Có 214"),
 "160": B01A["170"], "170": (plus(171, 172), ""), "171": B01A["181"], "172": OTHER,
 "200": (plus(110, 120, 130, 140, 150, 160, 170), ""),
 **LIAB,
}
save(build("B01-DNNKLT", "Báo cáo tình hình tài chính (doanh nghiệp không đáp ứng giả định hoạt động liên tục)", form(P4, "3. Báo cáo tình hình tài chính (Mẫu số B01 - DNNKLT)", "Lập, ngày"), KLT,
     f"Mẫu số B01 - DNNKLT, Phụ lục 2 {GUIDE}",
     [{"rule": "LINE(200) = LINE(500)", "message": f"Tổng cộng tài sản (200) = Tổng cộng nguồn vốn (500); {BALANCED}"},
      {"rule": "BAL_C(229*) = 0", "message": "Mẫu này không có chỉ tiêu dự phòng tổn thất tài sản: tài sản đã đánh giá lại nên số dư TK 229 phải được xử lý trước khi lập"}],
     (), {"110", "120", "130", "140", "150", "160", "170", "200", "300", "400", "500"}), "mau-B01-DNNKLT.json")

# ---------------------------------------------------------------- B02-DNN (TT133 không có TK 521: khoản giảm trừ ghi bên Nợ 511)
TAX_IN_REVENUE = "(MOV_D(511* ; 333*) - MOV_C(511* ; 333*))"
B02 = {
 "01": ("LINE(02) + NET_C(511*)", "Phát sinh Có 511 không gồm thuế gián thu; không tính bút toán kết chuyển"),
 "02": (f"PS_D(511*) - VT_D(511* ; CLS) - {TAX_IN_REVENUE}", "Phát sinh Nợ 511 đối ứng 111, 112, 131 (chiết khấu, giảm giá, hàng trả lại); không gồm kết chuyển và thuế gián thu (đối ứng 333)"),
 "10": ("LINE(01) - LINE(02)", ""),
 "11": ("NET_D(632*)", "Giá vốn 632 phát sinh trong kỳ"),
 "20": ("LINE(10) - LINE(11)", ""),
 "21": ("NET_C(515*)", "Doanh thu tài chính 515 phát sinh trong kỳ"),
 "22": ("NET_D(635*)", "Chi phí tài chính 635 phát sinh trong kỳ"),
 "23": ("NET_D(635*[LV])", "Chi phí lãi vay trong 635 (TK chi tiết nhãn LV)"),
 "24": ("NET_D(642*)", "Chi phí quản lý kinh doanh 642 (6421 bán hàng, 6422 quản lý doanh nghiệp)"),
 "30": ("LINE(20) + LINE(21) - LINE(22) - LINE(24)", ""),
 "31": ("NET_C(711*[!TLTS]) + MAX0(NET_C(711*[TLTS]) - NET_D(811*[TLTS]))", "Thu nhập khác 711; thanh lý, nhượng bán TSCĐ trình bày phần chênh lệch lãi (nhãn TLTS)"),
 "32": ("NET_D(811*[!TLTS]) + MAX0(NET_D(811*[TLTS]) - NET_C(711*[TLTS]))", "Chi phí khác 811; thanh lý, nhượng bán TSCĐ trình bày phần chênh lệch lỗ (nhãn TLTS)"),
 "40": ("LINE(31) - LINE(32)", ""),
 "50": ("LINE(30) + LINE(40)", ""),
 "51": ("NET_D(821*)", "Chi phí thuế TNDN 821; ghi giảm chi phí ghi âm"),
 "60": ("LINE(50) - LINE(51)", ""),
}
save(build("B02-DNN", "Báo cáo kết quả hoạt động kinh doanh", form(P4, "4. Báo cáo kết quả hoạt động kinh doanh (Mẫu số B02 - DNN)", "Lập, ngày"), B02,
     f"Mẫu số B02 - DNN, Phụ lục 2 {GUIDE}", [], {"23"}, {"10", "20", "30", "40", "50", "60"}), "mau-B02-DNN.json")

# ---------------------------------------------------------------- B03-DNN trực tiếp
# Mã luồng tiền lưu trên chứng từ theo một bộ mã chung (TT99: 23/24 cho vay, 25/26 góp vốn, 27 lãi, 34 gốc vay, 35 gốc thuê TC, 36 cổ tức);
# mẫu TT133 gộp: 23 = 23+25, 24 = 24+26, 25 = 27, 34 = 34+35, 35 = 36.
FLOW = {"01": "01", "02": "02", "03": "03", "04": "04", "05": "05", "06": "06", "07": "07", "21": "21", "22": "22", "23": "23, 25", "24": "24, 26", "25": "27",
        "31": "31", "32": "32", "33": "33", "34": "34, 35", "35": "36", "61": "61"}
B03 = {c: (f"CF({m})", f"Dòng tiền có mã luồng tiền {m} trên sổ (phân loại theo mã chọn trên chứng từ, nhãn CFxx của TK đối ứng, hoặc mặc định theo TK đối ứng)") for c, m in FLOW.items()}
B03.update({
 "20": (plus("01", "02", "03", "04", "05", "06", "07"), ""),
 "30": (span(21, 25), ""),
 "40": (span(31, 35), ""),
 "50": (plus(20, 30, 40), ""),
 "60": (f"OPEN_D({CASH})", "Bằng số đầu năm của chỉ tiêu Tiền và các khoản tương đương tiền (Mã 110)"),
 "70": (plus(50, 60, 61), "Bằng số cuối năm của chỉ tiêu Tiền và các khoản tương đương tiền (Mã 110)"),
})
CASH_CHECK = {"rule": f"LINE(70) = BAL_D({CASH})", "message": "Tiền và tương đương tiền cuối kỳ (70) = Mã 110 trên Báo cáo tình hình tài chính. Nếu lệch: TK 111, 112 phải khai báo Loại tiền, khoản tương đương tiền gắn nhãn TDT, không gắn nhãn HCSD"}
ENCOURAGED = "báo cáo khuyến khích lập, không bắt buộc (Điều 71)"
save(build("B03-DNN", "Báo cáo lưu chuyển tiền tệ (theo phương pháp trực tiếp)", form(P4, "(Theo phương pháp trực tiếp)", "Lập, ngày"), B03,
     f"Mẫu số B03 - DNN (phương pháp trực tiếp), Phụ lục 2 {GUIDE}; {ENCOURAGED}", [CASH_CHECK], (), {"20", "30", "40", "50", "70"}), "mau-B03-DNN.json")

# ---------------------------------------------------------------- B03-DNN gián tiếp
REC = "131*[!DT], 133*, 136*[!DT], 138*[!DT], 141*"
PAY = "331*[!DT], 333*, !3334*, 334*, 335*[!LV,!DT], 336*[!DT], 338*[!DT]"
FUNDS = "353*, 356*"
B03I = {c: v for c, v in B03.items() if c not in ("01", "02", "03", "04", "05", "06", "07", "20")}
B03I.update({
 "01": ("NET_C(511*, 515*, 711*) - NET_D(632*, 635*, 642*, 811*)", "Bằng Mã số 50 của Báo cáo kết quả hoạt động kinh doanh"),
 "02": (plus("03", "04", "05", "06", "07", "08"), ""),
 "03": ("PS_C(214*) - MOV_C(214* ; 211*, 217*, 241*, 353*, 356*)", "Hao mòn trích trong kỳ (Có 214, trừ bút toán đảo), loại phần vào XDCB (241), ghi giảm quỹ (353, 356) và hao mòn nhận kèm tài sản (211, 217); gồm cả khấu hao còn nằm trong hàng tồn kho nên Mã 11 cũng tính cả phần này"),
 "04": ("OPEN_NET(229*, 352*) - BAL_NET(229*, 352*)", "Chênh lệch số dư cuối kỳ và đầu kỳ các khoản dự phòng 229, 352"),
 "05": ("NET_D(635*[DGL]) - NET_C(515*[DGL])", "Lãi (ghi âm), lỗ (ghi dương) do đánh giá lại khoản mục tiền tệ có gốc ngoại tệ (515, 635 chi tiết nhãn DGL)"),
 "06": ("NET_D(811*[TLTS]) - NET_C(711*[TLTS]) + NET_D(635*[DT]) - NET_C(515*[DT])", "Lãi (ghi âm), lỗ (ghi dương) hoạt động đầu tư: thanh lý TSCĐ (nhãn TLTS), lãi tiền gửi, cho vay, cổ tức, bán khoản đầu tư (nhãn DT)"),
 "07": ("NET_D(635*[LV])", "Chi phí lãi vay trong kỳ (635 nhãn LV), khớp Mã 23 B02-DNN"),
 "08": ("MOV_C(356* ; 6*, 8*) - MOV_D(356* ; 5*, 6*, 7*)", "Trích lập (dương), hoàn nhập (âm) Quỹ phát triển khoa học và công nghệ 356"),
 "09": (span(10, 18), "Theo hướng dẫn lập: Mã số 09 = tổng Mã số 10 đến 18; Mã số 20 = 01 + 02 + 09"),
 "10": (f"OPEN_NET({REC}) - BAL_NET({REC}) + FXR({REC})", "Chênh lệch đầu kỳ và cuối kỳ phải thu hoạt động kinh doanh 131, 133, 136, 138, 141 (trừ TK nhãn DT), không kể đánh giá lại tỷ giá"),
 "11": ("OPEN_NET(15*) - BAL_NET(15*)", "Chênh lệch đầu kỳ và cuối kỳ hàng tồn kho 151 đến 157"),
 "12": (f"OPEN_NET({PAY}) - BAL_NET({PAY}) + FXR({PAY})", "Chênh lệch cuối kỳ và đầu kỳ phải trả hoạt động kinh doanh 331, 333 (trừ 3334), 334, 335 (trừ lãi vay, nhãn LV), 336, 338 (trừ TK nhãn DT), không kể đánh giá lại tỷ giá"),
 "13": ("OPEN_NET(242*[!DT]) - BAL_NET(242*[!DT])", "Chênh lệch đầu kỳ và cuối kỳ chi phí trả trước 242 (trừ khoản thuộc hoạt động đầu tư, nhãn DT)"),
 "14": ("OPEN_NET(121*) - BAL_NET(121*)", "Chênh lệch đầu kỳ và cuối kỳ chứng khoán kinh doanh 121"),
 "15": ("CF(04)", "Tiền lãi vay đã trả"),
 "16": ("CF(05)", "Thuế TNDN đã nộp"),
 "17": (f"MOV_C({FUNDS} ; {CASH})", "Tiền thu ghi tăng các quỹ 353, 356"),
 "18": (f"-MOV_D({FUNDS} ; {CASH}, 334*, 338*)", "Tiền chi từ các quỹ 353, 356, ghi âm"),
 "20": (plus("01", "02", "09"), ""),
})
save(build("B03-DNN-GT", "Báo cáo lưu chuyển tiền tệ (theo phương pháp gián tiếp)", form(P4, "(Theo phương pháp gián tiếp)", "Lập, ngày"), B03I,
     f"Mẫu số B03 - DNN (phương pháp gián tiếp), Phụ lục 2 {GUIDE}; {ENCOURAGED}",
     [CASH_CHECK, {"rule": "LINE(20) = CF(01, 02, 03, 04, 05, 06, 07)", "message": "Lưu chuyển tiền thuần từ hoạt động kinh doanh tính gián tiếp (20) = tính trực tiếp từ sổ tiền. Nếu lệch: khoản phải thu, phải trả thuộc hoạt động đầu tư, tài chính chưa gắn nhãn DT, hoặc mã luồng tiền chọn chưa đúng"}],
     ("03", "04", "05", "06", "07", "08", "10", "11", "12", "13", "14", "15", "16", "17", "18"), {"20", "30", "40", "50", "70"},
     # Mẫu in trên Công báo thiếu hai dòng này dù Mã 70 = 50 + 60 + 61; tên và công thức lấy theo mẫu trực tiếp.
     extra=[("60", "40", "Lưu chuyển tiền thuần từ hoạt động tài chính"), ("60", "50", "Lưu chuyển tiền thuần trong kỳ (50 = 20 + 30 + 40)")]), "mau-B03-DNN-gian-tiep.json")

# ---------------------------------------------------------------- F01-DNN
chart = json.load(open(os.path.join(out, "phu-luc-1-danh-muc-tai-khoan.json"), encoding="utf-8"))
six = lambda p: f"OPEN_GROSS_D({p}) | OPEN_GROSS_C({p}) | MOV_D({p}) | MOV_C({p}) | GROSS_D({p}) | GROSS_C({p})"
top = [r["code"] for r in chart if r["level"] == 1]
listed, every = ", ".join(c + "*" for c in top), ", ".join(f"{d}*" for d in range(1, 10))
f01 = {"code": "F01-DNN", "name": "Bảng cân đối tài khoản (nộp cho cơ quan thuế)", "category": "BCTC",
       "legalReference": "Mẫu số F01 - DNN, mục III Phụ lục 2 TT 133/2016/TT-BTC (Công báo 1105+1106)",
       "columns": ["Số dư đầu kỳ Nợ", "Số dư đầu kỳ Có", "Phát sinh Nợ", "Phát sinh Có", "Số dư cuối kỳ Nợ", "Số dư cuối kỳ Có"],
       "lines": [{"code": r["code"], "name": r["name"], "formula": six(r["code"] + "*"), "indent": r["level"] - 1, "bold": r["level"] == 1, "note": None} for r in chart]
                + [{"code": "TONG", "name": "Tổng cộng", "formula": plus(*top), "indent": 0, "bold": True, "note": "Chỉ cộng tài khoản cấp 1, không cộng lại tài khoản chi tiết"}],
       "checks": [{"rule": f"OPEN_GROSS_D({listed}) = OPEN_GROSS_C({listed})", "message": "Tổng số dư đầu kỳ Nợ = Có"},
                  {"rule": f"MOV_D({listed}) = MOV_C({listed})", "message": "Tổng phát sinh Nợ = Có"},
                  {"rule": f"GROSS_D({listed}) = GROSS_C({listed})", "message": "Tổng số dư cuối kỳ Nợ = Có"},
                  {"rule": f"MOV_D({every}) + MOV_C({every}) + OPEN_GROSS_D({every}) = MOV_D({listed}) + MOV_C({listed}) + OPEN_GROSS_D({listed})",
                   "message": "Mọi tài khoản có số đều thuộc một tài khoản cấp 1 của Phụ lục 1; nếu lệch: còn dùng tài khoản ngoài danh mục TT133"}]}
save(f01, "mau-F01-DNN.json")
