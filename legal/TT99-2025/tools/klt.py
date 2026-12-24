"""Sinh bộ mẫu TT99 cho doanh nghiệp không đáp ứng giả định hoạt động liên tục (B01, B02, B03, B09 - DNKLT) và khung lời B09-DNKLT, B09a-DN.

Căn cứ: Điều 24 TT 99/2025/TT-BTC; Phụ lục IV: biểu mẫu B01-DNKLT (Công báo 1577+1578), B09-DNKLT, B09a-DN và cách lập ở Phần B mục 2 (Công báo 1579+1580).
B02-DNKLT và B03-DNKLT dùng mẫu chung của B02-DN và B03-DN nên chép nguyên chỉ tiêu.

Cách dùng: python legal/TT99-2025/tools/klt.py legal/TT99-2025 [<Công báo 1579+1580 dạng chữ, để sinh lại khung lời>]
"""
import json, os, re, sys

folder = sys.argv[1]


def load(name):
    with open(os.path.join(folder, name), encoding="utf-8") as f:
        return json.load(f)


def save(form, file, code, name, legal):
    form["code"], form["name"], form["legalReference"] = code, name, legal
    codes = [l["code"] for l in form["lines"]]
    assert len(codes) == len(set(codes)), f"{code}: trùng mã"
    with open(os.path.join(folder, file), "w", encoding="utf-8") as f:
        json.dump(form, f, ensure_ascii=False, indent=1)
    print(code, len(form["lines"]), "dòng")


def line(code, name, formula=None, note=None, indent=1, bold=False):
    return {"code": code, "name": name, "formula": formula, "indent": indent, "bold": bold, "note": note}


def total(code, name, parts, indent=1, bold=False):
    return line(code, name, " + ".join(f"LINE({p})" for p in parts), None, indent, bold)


# ---------------------------------------------------------------- B01-DNKLT
REVALUED = "Theo giá trị ghi sổ sau khi đã đánh giá lại"
A = [
    total("100", "A - TÀI SẢN", ["110", "120", "130", "140", "150", "160", "170", "180", "190"], 0, True),
    total("110", "I. Tiền và các khoản tương đương tiền", ["111", "112"]),
    line("111", "1. Tiền", "BAL_D(111*[!HCSD], 112*[!HCSD], 113*[!HCSD])", "Dư Nợ 111, 112, 113 không bị hạn chế sử dụng"),
    line("112", "2. Các khoản tương đương tiền", "BAL_D(1281*[TDT,!HCSD], 1288*[TDT,!HCSD])", "Dư Nợ 1281, 1288 chi tiết khoản tương đương tiền (nhãn TDT)"),
    total("120", "II. Đầu tư tài chính", ["121", "122", "123", "124", "125"]),
    line("121", "1. Chứng khoán kinh doanh", "BAL_D(121*)", f"Dư Nợ 121. {REVALUED}"),
    line("122", "2. Đầu tư nắm giữ đến ngày đáo hạn", "BAL_D(128*[!TDT])", f"Dư Nợ 128 không phải tương đương tiền, gộp ngắn hạn và dài hạn. {REVALUED}"),
    line("123", "3. Đầu tư vào công ty con", "BAL_D(221*)", f"Dư Nợ 221. {REVALUED}"),
    line("124", "4. Đầu tư vào công ty liên doanh, liên kết", "BAL_D(222*)", f"Dư Nợ 222. {REVALUED}"),
    line("125", "5. Đầu tư góp vốn vào đơn vị khác", "BAL_D(2281*)", f"Dư Nợ 2281, gồm cả hợp đồng BCC. {REVALUED}"),
    total("130", "III. Các khoản phải thu", ["131", "132", "133", "134", "135", "136", "137"]),
    line("131", "1. Phải thu của khách hàng", "GROSS_D(131*)", f"Dư Nợ chi tiết 131 theo từng khách hàng. {REVALUED}"),
    line("132", "2. Trả trước cho người bán", "GROSS_D(331*)", "Dư Nợ chi tiết 331 theo từng người bán"),
    line("133", "3. Vốn kinh doanh ở đơn vị trực thuộc", "BAL_D(1361*)", "Dư Nợ 1361"),
    line("134", "4. Phải thu nội bộ", "GROSS_D(1362*, 1363*, 1368*)", "Dư Nợ chi tiết 1362, 1363, 1368"),
    line("135", "5. Phải thu theo tiến độ hợp đồng xây dựng", "GROSS_D(337*)", "Dư Nợ chi tiết 337"),
    line("136", "6. Phải thu khác", "GROSS_D(1388*, 334*, 338*, 141*, 244*)", "Dư Nợ chi tiết 1388, 334, 338, 141, 244"),
    line("137", "7. Tài sản thiếu chờ xử lý", "BAL_D(1381*)", "Dư Nợ 1381"),
    line("140", "IV. Hàng tồn kho", "BAL_D(151*, 152*, 153*, 154*, 155*, 156*, 157*, 158*)", f"Dư Nợ 151 đến 158, gồm cả dở dang và phụ tùng thay thế dài hạn. {REVALUED}"),
    total("150", "V. Tài sản cố định", ["151", "152", "153"]),
    line("151", "1. Tài sản cố định hữu hình", "BAL_D(211*) - BAL_C(2141*)", f"Dư Nợ 211 trừ dư Có 2141. {REVALUED}"),
    line("152", "2. Tài sản cố định thuê tài chính", "BAL_D(212*) - BAL_C(2142*)", f"Dư Nợ 212 trừ dư Có 2142. {REVALUED}"),
    line("153", "3. Tài sản cố định vô hình", "BAL_D(213*) - BAL_C(2143*)", f"Dư Nợ 213 trừ dư Có 2143. {REVALUED}"),
    total("160", "VI. Tài sản sinh học", ["161", "162", "163"]),
    line("161", "1. Súc vật nuôi cho sản phẩm định kỳ", "BAL_D(21511*, 215121*) - BAL_C(215122*)", f"Dư Nợ 21511, 215121 trừ dư Có 215122. {REVALUED}"),
    line("162", "2. Súc vật nuôi lấy sản phẩm một lần", "BAL_D(2152*)", f"Dư Nợ 2152. {REVALUED}"),
    line("163", "3. Cây trồng theo mùa vụ hoặc lấy sản phẩm một lần", "BAL_D(2153*)", f"Dư Nợ 2153. {REVALUED}"),
    line("170", "VI. Bất động sản đầu tư", "BAL_D(217*) - BAL_C(2147*)", f"Dư Nợ 217 trừ dư Có 2147. {REVALUED}. Mẫu gốc đánh số mục VI hai lần"),
    line("180", "VII. Chi phí xây dựng cơ bản dở dang", "BAL_D(241*)", "Dư Nợ 241"),
    total("190", "VIII. Tài sản khác", ["191", "192", "193", "194", "195", "196"]),
    line("191", "1. Chi phí chờ phân bổ", "BAL_D(242*)", "Dư Nợ 242"),
    line("192", "2. Thuế GTGT được khấu trừ", "BAL_D(133*)", "Dư Nợ 133"),
    line("193", "3. Thuế và các khoản khác phải thu Nhà nước", "GROSS_D(1383*, 333*)", "Dư Nợ chi tiết 1383, 333"),
    line("194", "4. Giao dịch mua bán lại trái phiếu Chính phủ", "BAL_D(171*)", "Dư Nợ 171"),
    line("195", "5. Tài sản thuế thu nhập hoãn lại", "BAL_D(243*)", "Dư Nợ 243"),
    line("196", "6. Tài sản khác", "BAL_D(2288*, 111*[HCSD], 112*[HCSD], 113*[HCSD], 128*[TDT,HCSD])", "Dư Nợ 2288 và tiền, tương đương tiền bị hạn chế sử dụng (nhãn HCSD)"),
]
DEBTS = [
    ("311", "1. Phải trả người bán", "GROSS_C(331*)", "Dư Có chi tiết 331 theo từng người bán"),
    ("312", "2. Người mua trả tiền trước", "GROSS_C(131*)", "Dư Có chi tiết 131 theo từng khách hàng"),
    ("313", "3. Phải trả về cổ tức, lợi nhuận", "BAL_C(332*)", "Dư Có 332"),
    ("314", "4. Thuế và các khoản phải nộp Nhà nước", "GROSS_C(333*)", "Dư Có chi tiết 333"),
    ("315", "5. Phải trả người lao động", "GROSS_C(334*)", "Dư Có chi tiết 334"),
    ("316", "6. Chi phí phải trả", "BAL_C(335*)", "Dư Có 335"),
    ("317", "7. Phải trả nội bộ về vốn kinh doanh", "BAL_C(3361*)", "Dư Có 3361"),
    ("318", "8. Phải trả nội bộ khác", "GROSS_C(3362*, 3363*, 3368*)", "Dư Có chi tiết 3362, 3363, 3368"),
    ("319", "9. Phải trả theo tiến độ hợp đồng xây dựng", "GROSS_C(337*)", "Dư Có chi tiết 337"),
    ("320", "10. Doanh thu chờ phân bổ", "BAL_C(3387*)", "Dư Có 3387"),
    ("321", "11. Phải trả khác", "GROSS_C(338*, !3387*, 138*, 344*)", "Dư Có chi tiết 338 (trừ 3387), 138, 344"),
    ("322", "12. Vay và nợ thuê tài chính", "GROSS_C(341*, 3431*)", "Dư Có 341, 3431"),
    ("323", "13. Trái phiếu chuyển đổi", "BAL_C(3432*)", "Dư Có 3432"),
    ("324", "14. Cổ phiếu ưu đãi", "BAL_C(41112*[NO])", "Dư Có chi tiết 41112 phân loại là nợ phải trả (nhãn NO)"),
    ("325", "15. Thuế thu nhập hoãn lại phải trả", "BAL_C(347*)", "Dư Có 347"),
    ("326", "16. Dự phòng phải trả", "BAL_C(352*)", "Dư Có 352"),
    ("327", "17. Quỹ khen thưởng, phúc lợi", "BAL_C(353*)", "Dư Có 353"),
    ("328", "18. Quỹ phát triển khoa học và công nghệ", "BAL_C(356*)", "Dư Có 356"),
    ("329", "19. Quỹ bình ổn giá", "BAL_C(357*)", "Dư Có 357"),
    ("330", "20. Giao dịch mua bán lại trái phiếu Chính phủ", "BAL_C(171*)", "Dư Có 171"),
]
C = [
    total("400", "C - VỐN CHỦ SỞ HỮU", [str(c) for c in range(411, 419)], 0, True),
    line("411", "1. Vốn góp của chủ sở hữu", "BAL_C(4111*) - LINE(324)", "Dư Có 4111 trừ phần cổ phiếu ưu đãi là nợ phải trả"),
    line("411A", "- Cổ phiếu phổ thông có quyền biểu quyết", "BAL_C(41111*)", "Dư Có 41111", 2),
    line("411B", "- Cổ phiếu ưu đãi", "BAL_C(41112*[!NO])", "Dư Có chi tiết 41112 phân loại là vốn", 2),
    line("412", "2. Thặng dư vốn", "-BAL_NET(4112*)", "Dư Có 4112; dư Nợ ghi âm"),
    line("413", "3. Quyền chọn chuyển đổi trái phiếu", "BAL_C(4113*)", "Dư Có 4113"),
    line("414", "4. Vốn khác của chủ sở hữu", "BAL_C(4118*)", "Dư Có 4118"),
    line("415", "5. Cổ phiếu mua lại của chính mình (*)", "-BAL_D(419*)", "Dư Nợ 419, ghi âm"),
    line("416", "6. Quỹ đầu tư phát triển", "BAL_C(414*)", "Dư Có 414"),
    line("417", "7. Quỹ khác thuộc vốn chủ sở hữu", "BAL_C(418*)", "Dư Có 418"),
    total("418", "8. Lợi nhuận sau thuế chưa phân phối", ["418A", "418B"]),
    line("418A", "- LNST chưa phân phối lũy kế đến cuối kỳ trước", "-BAL_NET(4211*)", "Dư Có 4211; dư Nợ ghi âm", 2),
    line("418B", "- LNST chưa phân phối kỳ này", "-BAL_NET(4212*)", "Dư Có 4212; dư Nợ ghi âm", 2),
    total("440", "TỔNG CỘNG NGUỒN VỐN (440 = 300 + 400)", ["300", "400"], 0, True),
]
GONE = "phải xử lý xong trước khi lập báo cáo theo mẫu này (Điều 24)"
save({"code": "", "name": "", "category": "BCTC", "legalReference": "",
      "lines": A + [total("300", "B - NỢ PHẢI TRẢ", [d[0] for d in DEBTS], 0, True)] + [line(*d) for d in DEBTS] + C,
      "checks": [
          {"rule": "LINE(100) = LINE(440)", "message": "Tổng tài sản (100) = Tổng cộng nguồn vốn (440); nếu lệch: kiểm tra đã kết chuyển kết quả chưa, TK nào còn số dư mà chưa chỉ tiêu nào lấy"},
          {"rule": "BAL_C(229*) = 0", "message": f"Mẫu không có chỉ tiêu dự phòng tổn thất tài sản: số dư 229 {GONE}"},
          {"rule": "BAL_C(214*, 215122*) = 0", "message": f"Khấu hao được ghi giảm thẳng vào giá trị tài sản: số dư 214, 215122 {GONE}"},
          {"rule": "BAL_NET(412*) = 0", "message": f"Mẫu không có chỉ tiêu chênh lệch đánh giá lại tài sản: số dư 412 {GONE}"},
          {"rule": "BAL_NET(413*) = 0", "message": f"Mẫu không có chỉ tiêu chênh lệch tỷ giá: số dư 413 {GONE}"}]},
     "mau-B01-DNKLT.json", "B01-DNKLT", "Báo cáo tình hình tài chính (không đáp ứng giả định hoạt động liên tục)",
     "Mẫu số B 01 - DNKLT, Phụ lục IV TT 99/2025/TT-BTC (Công báo 1577+1578); hướng dẫn lập: Phần B mục 2 (Công báo 1579+1580)")

# ---------------------------------------------------------------- B02, B03: mẫu chung
for source, file, code in (("mau-B02-DN.json", "mau-B02-DNKLT.json", "B02-DNKLT"), ("mau-B03-DN.json", "mau-B03-DNKLT.json", "B03-DNKLT"), ("mau-B03-DN-gian-tiep.json", "mau-B03-DNKLT-gian-tiep.json", "B03-DNKLT-GT")):
    form = load(source)
    save(form, file, code, form["name"] + " (không đáp ứng giả định hoạt động liên tục)",
         f"Mẫu số {code[:3]} - DNKLT, lập theo mẫu chung với {code[:3]}-DN (khoản 3 Điều 24 TT 99/2025/TT-BTC). {form['legalReference']}")

# ---------------------------------------------------------------- B09-DNKLT, phần số liệu
NOTES = "Mẫu số B 09 - DNKLT, Phụ lục IV TT 99/2025/TT-BTC (Công báo 1579+1580)"
TITLE = "Thuyết minh BCTC (không hoạt động liên tục) — "
undo = lambda p: re.sub(r"\[(?:!?DH)\]", "", re.sub(r",!?DH(?=[,\]])|(?<=\[)!?DH,", "", p))
balance = lambda side, p: f"BAL_{side}({p}) | OPEN_{side}({p})"
gross = lambda side, p: f"GROSS_{side}({p}) | OPEN_GROSS_{side}({p})"
opening = lambda p: f" | OPEN_C({p})"          # dự phòng chỉ còn ở cột đầu năm


def one(prefix, name, formula, bold=True):
    return line(prefix, name, formula, None, 0, bold)


src = {l["code"]: l for l in load("mau-B09-DN-V-so-du.json")["lines"]}
copy = lambda *codes: [dict(src[c]) for c in codes]
V = copy("V1", "V1.1", "V1.2", "V1.3", "V1.4", "V1.9") + copy("V2", "V2.A") + [
    line("V2.A1", "   Giá trị dự phòng (chỉ cột đầu năm)", opening("2291*"), None, 2),
    total("V2.B", "b) Đầu tư nắm giữ đến ngày đáo hạn", ["V2.B3", "V2.B4", "V2.B5", "V2.B6"], 1, True)] + copy("V2.B3", "V2.B4", "V2.B5", "V2.B6") + [
    line("V2.B7", "   Giá trị dự phòng (chỉ cột đầu năm)", opening("2292*[HTM]"), None, 2)] + copy("V2.C", "V2.C1", "V2.C2", "V2.C3") + [
    line("V2.C4", "   Giá trị dự phòng (chỉ cột đầu năm)", opening("2292*[!HTM]"), None, 2),
    one("V3", "3. Phải thu của khách hàng (giá trị ghi sổ)", gross("D", "131*")),
    line("V3.D", "   Giá trị dự phòng phải thu khó đòi (chỉ cột đầu năm)", opening("2293*"), None, 2),
    line("V4", "4. Phải thu khác (giá trị ghi sổ)", None, None, 0, True),
    line("V4.1", "- Phải thu của người lao động (tạm ứng, 334 dư Nợ)", gross("D", "141*, 334*")),
    line("V4.2", "- Ký cược, ký quỹ", gross("D", "244*")),
    line("V4.3", "- Phải thu khác (1388, 338 dư Nợ)", gross("D", "1388*, 338*")),
    total("V4.9", "Cộng", ["V4.1", "V4.2", "V4.3"], 1, True)] + copy("V5", "V7", "V7.1", "V7.2", "V7.3", "V7.4", "V7.5", "V7.6", "V7.7", "V7.8", "V7.9") + [
    line("V7.D", "   Dự phòng giảm giá hàng tồn kho (chỉ cột đầu năm)", opening("2294*"), None, 2),
    line("V8", "8. Xây dựng cơ bản dở dang", None, None, 0, True)] + copy("V8.B1", "V8.B2", "V8.B3", "V8.B4") + [
    total("V8.9", "Cộng", ["V8.B1", "V8.B2", "V8.B3", "V8.B4"], 1, True),
    line("V12", "12. Tài sản sinh học", None, None, 0, True),
    line("V12.1", "1. Súc vật nuôi lấy sản phẩm một lần", balance("D", "2152*")),
    line("V12.2", "2. Cây trồng theo mùa vụ hoặc lấy sản phẩm một lần", balance("D", "2153*")),
    line("V12.3", "3. Súc vật cho sản phẩm định kỳ chưa đạt đến giai đoạn trưởng thành", balance("D", "21511*")),
    one("V14", "14. Chi phí chờ phân bổ được tính cho đến khi chính thức dừng hoạt động", balance("D", "242*")),
    one("V15", "15. Tài sản khác", balance("D", "2288*")),
    one("V17", "17. Phải trả người bán", gross("C", "331*"))] + copy("V18") + [
    one("V20", "20. Chi phí phải trả", balance("C", "335*")),
    line("V21", "21. Phải trả khác", None, None, 0, True)] + copy("V21.A1", "V21.A2", "V21.A3", "V21.A4", "V21.A5") + [
    line("V21.A6", "- Nhận ký quỹ, ký cược", gross("C", "344*"), None, 2),
    line("V21.A7", "- Các khoản phải trả, phải nộp khác", gross("C", "3388*, 138*"), None, 2),
    total("V21.9", "Cộng", [f"V21.A{i}" for i in range(1, 8)], 1, True),
    one("V22", "22. Doanh thu chờ phân bổ", balance("C", "3387*"))] + copy("V23", "V23.1", "V23.2", "V26", "V26.A", "V26.B", "V27B", "V27B.9")
for l in V:
    if l["formula"]:
        l["formula"] = undo(l["formula"])
        assert "DH" not in l["formula"], l
form = load("mau-B09-DN-V-so-du.json")
form["lines"] = V
save(form, "mau-B09-DNKLT-V-so-du.json", "B09-DNKLT-V", TITLE + "V. Số dư các khoản mục", f"{NOTES}; mục V, phần số dư. Giá trị có thể thu hồi, giá trị đánh giá lại: ghi ở phần lời")

mov = lambda p: f"OPEN_C({p}) | PS_C({p}) | PS_D({p}) | BAL_C({p})"
form = load("mau-B09-DN-V-bien-dong.json")
form["lines"] = [
    line("V13", "13. Tăng, giảm bất động sản đầu tư", None, None, 0, True),
    line("V13.1", "Nguyên giá", "OPEN_D(217*) | PS_D(217*) | PS_C(217*) | ", "Mẫu không trình bày số cuối năm"),
    line("V13.2", "Giá trị hao mòn lũy kế", "OPEN_C(2147*) | PS_C(2147*) | PS_D(2147*) | ", "Mẫu không trình bày số cuối năm"),
    line("V13.3", "Giá trị còn lại", "OPEN_D(217*) - OPEN_C(2147*) | | | BAL_D(217*) - BAL_C(2147*)", "Số cuối năm theo giá trị ghi sổ sau khi đã đánh giá lại"),
    line("V16", "16. Vay và nợ thuê tài chính", None, None, 0, True),
    line("V16.A", "a) Vay", mov("3411*")),
    line("V16.B", "b) Các khoản nợ thuê tài chính", mov("3412*")),
    total("V16.9", "Cộng", ["V16.A", "V16.B"], 1, True),
    line("V25", "25. Dự phòng phải trả", mov("352*"), None, 0, True)]
save(form, "mau-B09-DNKLT-V-bien-dong.json", "B09-DNKLT-V-BD", TITLE + "V. Biến động bất động sản đầu tư, vay, dự phòng phải trả", f"{NOTES}; mục V.13, V.16, V.25")

for part, title in (("V9-tscd-huu-hinh", "V.9 Tăng, giảm tài sản cố định hữu hình"), ("V10-tscd-vo-hinh", "V.10 Tăng, giảm tài sản cố định vô hình"), ("V11-tscd-thue-tai-chinh", "V.11 Tăng, giảm tài sản cố định thuê tài chính"),
                    ("V19-thue", "V.19 Thuế và các khoản phải nộp nhà nước"), ("V27-von-chu-so-huu", "V.27a Biến động vốn chủ sở hữu")):
    form = load(f"mau-B09-DN-{part}.json")
    for l in form["lines"]:
        if re.search(r"\.(NG|HM)9$", l["code"]):
            l["note"] = "Mẫu không kẻ dòng này; giữ lại để đối chiếu với sổ"
        if l["code"].endswith(".CL9"):
            l["name"] = "- Tại ngày cuối năm đã đánh giá lại"
    save(form, f"mau-B09-DNKLT-{part}.json", form["code"].replace("B09-DN-", "B09-DNKLT-"), TITLE + title, f"{NOTES}; mục {title.split(' ')[0]}")

form = load("mau-B09-DN-VII-VIII.json")
for l in form["lines"]:
    assert not re.search(r"^VI(?!I)", l["code"]), l["code"]
    fix = lambda t: re.sub(r"\bVIII", "VI~", re.sub(r"\bVII(?!I)", "VI", t)).replace("VI~", "VII")
    l["code"], l["name"], l["formula"] = fix(l["code"]), fix(l["name"]), l["formula"] and fix(l["formula"])
save(form, "mau-B09-DNKLT-VI-VII.json", "B09-DNKLT-VI", TITLE + "VI, VII. Thông tin bổ sung cho Báo cáo kết quả hoạt động kinh doanh và Báo cáo lưu chuyển tiền tệ",
     f"{NOTES}; mục VI, VII; chạy kèm kỳ so sánh để có cột Năm trước")

# ---------------------------------------------------------------- Khung lời, trích đề mục từ bản Công báo
if len(sys.argv) > 2:
    with open(sys.argv[2], encoding="utf-8") as f:
        text = f.read().split("\n")

    def outline(start, stop, file, title, tables):
        a = next(i for i, l in enumerate(text) if start in l)
        b = next(i for i, l in enumerate(text) if i > a and stop in l)
        out, table = [f"# {title}", "", "Căn cứ: Phụ lục IV TT 99/2025/TT-BTC (Công báo 1579+1580). Các đề mục dưới đây trích từ mẫu; doanh nghiệp tự soạn nội dung, kế toán trưởng đối chiếu lại với văn bản gốc.", tables], False
        begun = False
        for raw in text[a:b]:
            t = " ".join(raw.split())
            if t.startswith("#### TABLE"): table = True; continue
            if t.startswith("#### END"): table = False; continue
            if re.match(r"^I\. ", t): begun = True
            if table and re.match(r"^1\. Tổng doanh thu bán hàng và cung cấp dịch vụ \|", t): t = t.split(" |")[0]      # mục VI.1 nằm trong bảng
            elif table: continue
            if not begun or not t: continue
            if t.startswith("Phê duyệt, ngày"): break
            t = re.sub(r"^(\d) ?(\d?) ?\. ", r"\1\2. ", t)
            t = re.sub(r"[:.…]*\.{4,}\.?$", "", t).strip()
            if re.match(r"^\(\d\):?$|^Đơn vị tính", t) or not t: continue
            if re.match(r"^[IVX]+\. ", t): out += ["", f"## {t}"]
            else: out.append(t)
        with open(os.path.join(folder, file), "w", encoding="utf-8") as f:
            f.write("\n".join(out).rstrip() + "\n")
        print(file, len(out), "dòng")

    outline("6. Bản thuyết minh Báo cáo tài chính năm của doanh nghiệp không đáp ứng", "7. Báo cáo tình hình tài chính giữa niên độ", "mau-B09-DNKLT-thuyet-minh.md",
            "Bản thuyết minh Báo cáo tài chính, Mẫu số B 09 - DNKLT (khung soạn thảo)", "Số liệu lấy từ sổ nằm ở các tệp `mau-B09-DNKLT-*.json`. Giá trị có thể thu hồi, bên liên quan, nợ quá hạn, tài sản thế chấp phải tự thuyết minh.")
    outline("10. Bản thuyết minh Báo cáo tài chính chọn lọc", "11. Báo cáo tình hình tài chính giữa niên độ", "mau-B09a-DN-thuyet-minh.md",
            "Bản thuyết minh Báo cáo tài chính chọn lọc, Mẫu số B 09a - DN (khung soạn thảo)", "Dùng cho cả bộ giữa niên độ dạng đầy đủ và tóm lược. Bảng số của mục VI.3 nằm ở `mau-B09a-DN-VI3-von-chu-so-huu.json`. Mẫu gốc không có mục V.")
