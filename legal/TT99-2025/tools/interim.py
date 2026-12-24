"""Sinh mẫu giữa niên độ của TT99 từ các mẫu năm: python legal/TT99-2025/tools/interim.py legal/TT99-2025

Dạng đầy đủ: B01a, B02a, B03a (trực tiếp, gián tiếp). Dạng tóm lược: B01b, B02b, B03b. Chung cho cả hai dạng: B09a (bảng biến động vốn chủ sở hữu, mục VI.3).
Chỉ tiêu của dạng đầy đủ giống mẫu năm (ghi chú (*) của các mẫu). Cột "Lũy kế từ đầu năm đến cuối quý này" dùng hàm YTD(); cột "Năm trước" là kỳ so sánh.
Nguồn: Phụ lục IV TT 99/2025/TT-BTC, Công báo 1579+1580 (biểu mẫu giữa niên độ và hướng dẫn mã số 420a, 420b).
"""
import json, os, re, sys

folder = sys.argv[1]
SOURCE = "Phụ lục IV TT 99/2025/TT-BTC (Công báo 1579+1580)"
QUARTER = ["Quý này", "Lũy kế từ đầu năm"]


def load(name):
    with open(os.path.join(folder, name), encoding="utf-8") as f:
        return json.load(f)


def save(form, file, code, name, legal):
    form["code"], form["name"], form["legalReference"] = code, name, legal
    with open(os.path.join(folder, file), "w", encoding="utf-8") as f:
        json.dump(form, f, ensure_ascii=False, indent=1)
    print(code, len(form["lines"]), "dòng")


def ytd(formula):
    """Công thức lấy thẳng từ sổ thì lấy lũy kế; công thức cộng các chỉ tiêu khác giữ nguyên vì các chỉ tiêu ấy đã là số lũy kế."""
    if not formula or "LINE(" in formula:
        return formula
    return f"YTD({formula})"


def quarter_and_year(form):
    form["columns"] = QUARTER
    for l in form["lines"]:
        if l["formula"] and "LINE(" not in l["formula"]:
            l["formula"] = f"{l['formula']} | {ytd(l['formula'])}"


def line(code, name, formula, bold=False, note=None, indent=0):
    return {"code": code, "name": name, "formula": formula, "indent": indent, "bold": bold, "note": note}


def flat(form):
    """Thay LINE() bằng công thức của chỉ tiêu được dẫn, để chỉ tiêu tóm lược không phụ thuộc chỉ tiêu chi tiết không có trên mẫu."""
    formulas = {l["code"]: l["formula"] for l in form["lines"]}

    def expand(code):
        return re.sub(r"LINE\(([^)]+)\)", lambda m: "(" + expand(m.group(1)) + ")", formulas[code])
    return expand


# ---------------------------------------------------------------- B01a, B01b
form = load("mau-B01-DN.json")
RULES = {
    # Phát sinh thuần của 4212 trong kỳ, bỏ phần chuyển qua lại với 4211 (chuyển lãi năm trước đầu năm) vì không phải lợi nhuận kỳ này.
    "420B": ("MOV_C(4212*) - MOV_D(4212*) - MOV_C(4212* ; 4211*) + MOV_D(4212* ; 4211*)", "BCTC quý: phần 4212 phát sinh trong kỳ báo cáo, không kể kết chuyển với 4211"),
    "420A": ("-BAL_NET(421*) - LINE(420B)", "BCTC quý: dư Có 4211 cộng phần 4212 lũy kế từ đầu năm đến đầu kỳ báo cáo"),
}
lines = {l["code"]: l for l in form["lines"]}
for code, (formula, note) in RULES.items():
    lines[code]["formula"], lines[code]["note"] = formula, note
save(form, "mau-B01a-DN.json", "B01A-DN", "Báo cáo tình hình tài chính giữa niên độ (dạng đầy đủ)",
     "Mẫu số B 01a - DN, Phụ lục IV TT 99/2025/TT-BTC; hướng dẫn lập: Phần B mục 1.4, cách lấy số của báo cáo quý (Công báo 1579+1580)")

form = load("mau-B01-DN.json")
expand = flat(form)
lines = {l["code"]: l for l in form["lines"]}
TOTALS = {"100", "200", "280", "300", "440"}      # cộng từ các chỉ tiêu có trên mẫu tóm lược
KEEP = ["100", "110", "120", "130", "140", "150", "160", "200", "210", "220", "230", "240", "250", "260", "270", "280", "300", "310", "330", "400", "440"]
LETTER = {"300": "A - NỢ PHẢI TRẢ (300 = 310 + 330)", "400": "B - VỐN CHỦ SỞ HỮU", "100": "A - TÀI SẢN NGẮN HẠN (100=110+120+130+140+150+160)",
          "200": "B - TÀI SẢN DÀI HẠN (200 = 210 + 220 + 230 + 240 + 250 + 260 + 270)"}
short = []
for code in KEEP:
    l = lines[code]
    short.append(line(code, LETTER.get(code, l["name"]), l["formula"] if code in TOTALS else expand(code), l["bold"], f"Bằng Mã số {code} của mẫu B01a-DN", l["indent"]))
    if code in TOTALS:
        assert set(re.findall(r"LINE\((\w+)\)", l["formula"])) <= set(KEEP), code
form["lines"] = short
save(form, "mau-B01b-DN.json", "B01B-DN", "Báo cáo tình hình tài chính giữa niên độ (dạng tóm lược)", f"Mẫu số B 01b - DN, {SOURCE}")

# ---------------------------------------------------------------- B02a, B02b
form = load("mau-B02-DN.json")
expand = flat(form)
b02 = [("01", "1. Doanh thu bán hàng và cung cấp dịch vụ", expand("01"), "Bằng Mã số 01 của mẫu B02a-DN"),
       ("31", "2. Doanh thu hoạt động tài chính và thu nhập khác", f"{expand('22')} + {expand('31')}", "Bằng Mã số 22 cộng Mã số 31 của mẫu B02a-DN"),
       ("50", "3. Tổng lợi nhuận kế toán trước thuế", expand("50"), "Bằng Mã số 50 của mẫu B02a-DN"),
       ("60", "4. Lợi nhuận sau thuế thu nhập doanh nghiệp", expand("60"), "Bằng Mã số 60 của mẫu B02a-DN")]
quarter_and_year(form)
save(form, "mau-B02a-DN.json", "B02A-DN", "Báo cáo kết quả hoạt động kinh doanh giữa niên độ (dạng đầy đủ)", f"Mẫu số B 02a - DN, {SOURCE}; hướng dẫn lập: Phần C mục 3")
form = {"code": "", "name": "", "category": "BCTC", "legalReference": "", "lines": [line(c, n, f, c in ("50", "60"), t) for c, n, f, t in b02], "checks": []}
quarter_and_year(form)
save(form, "mau-B02b-DN.json", "B02B-DN", "Báo cáo kết quả hoạt động kinh doanh giữa niên độ (dạng tóm lược)", f"Mẫu số B 02b - DN, {SOURCE}")

# ---------------------------------------------------------------- B03a (chỉ có cột lũy kế), B03b
for source, file, code, method in (("mau-B03-DN.json", "mau-B03a-DN.json", "B03A-DN", "phương pháp trực tiếp"), ("mau-B03-DN-gian-tiep.json", "mau-B03a-DN-gian-tiep.json", "B03A-DN-GT", "phương pháp gián tiếp")):
    form = load(source)
    for l in form["lines"]:
        l["formula"] = ytd(l["formula"])
    for c in form["checks"]:
        left, right = c["rule"].split(" = ")
        c["rule"] = f"{left} = {ytd(right)}"
    save(form, file, code, f"Báo cáo lưu chuyển tiền tệ giữa niên độ (dạng đầy đủ, {method}), lũy kế từ đầu năm",
         f"Mẫu số B 03a - DN ({method}), {SOURCE}; hướng dẫn lập: Phần D (Công báo 1581+1582). Mẫu chỉ có cột lũy kế từ đầu năm đến cuối quý")

form = load("mau-B03-DN.json")
expand = flat(form)
form["lines"] = [
    line("20", "1. Lưu chuyển tiền thuần từ hoạt động kinh doanh", "CF(01, 02, 03, 04, 05, 06, 07)", note="Bằng Mã số 20 của mẫu B03a-DN"),
    line("30", "2. Lưu chuyển tiền thuần từ hoạt động đầu tư", "CF(21, 22, 23, 24, 25, 26, 27)", note="Bằng Mã số 30 của mẫu B03a-DN"),
    line("40", "3. Lưu chuyển tiền thuần từ hoạt động tài chính", "CF(31, 32, 33, 34, 35, 36)", note="Bằng Mã số 40 của mẫu B03a-DN"),
    line("50", "4. Lưu chuyển tiền thuần trong kỳ (50 = 20 + 30 + 40)", "LINE(20) + LINE(30) + LINE(40)", True),
    line("60", "5. Tiền và tương đương tiền đầu kỳ", expand("60"), note="Số dư đầu quý (cột quý) và đầu năm (cột lũy kế)"),
    line("61", "6. Ảnh hưởng của thay đổi tỷ giá hối đoái quy đổi ngoại tệ", "CF(61)"),
    line("62", "7. Ảnh hưởng của việc tái phân loại các khoản tương đương tiền cuối kỳ", None,
         note="Phần mềm không tự tính: sổ chuyển giữa tiền và khoản không còn là tương đương tiền đã vào Mã số 30. Nếu công ty tái phân loại mà không ghi sổ thì Mã số 70 lệch số dư và quy tắc kiểm tra sẽ báo"),
    line("70", "8. Tiền và tương đương tiền cuối kỳ (70 = 50+60+61+62)", "LINE(50) + LINE(60) + LINE(61) + LINE(62)", True),
]
quarter_and_year(form)
save(form, "mau-B03b-DN.json", "B03B-DN", "Báo cáo lưu chuyển tiền tệ giữa niên độ (dạng tóm lược)", f"Mẫu số B 03b - DN, {SOURCE}")

# ---------------------------------------------------------------- B09a mục VI.3
form = load("mau-B09-DN-V27-von-chu-so-huu.json")
for l in form["lines"]:
    l["code"] = l["code"].replace("V27A", "VI3")
    l["name"] = l["name"].replace("trong năm", "từ đầu năm").replace("Số dư cuối năm", "Số dư cuối kỳ")
    if l["formula"]:
        l["formula"] = " | ".join(f"YTD({p.strip()})" if p.strip() else "" for p in l["formula"].split("|"))
form["lines"][0]["name"] = "3. Biến động nguồn vốn chủ sở hữu, giá trị lũy kế từ đầu năm (cùng kỳ niên độ trước: chạy kèm kỳ so sánh)"
for c in form["checks"]:
    c["rule"], c["message"] = c["rule"].replace("V27A", "VI3"), "Số dư đầu năm + tăng − giảm = Số dư cuối kỳ"
save(form, "mau-B09a-DN-VI3-von-chu-so-huu.json", "B09A-DN-VI3", "Thuyết minh BCTC chọn lọc — VI.3 Biến động nguồn vốn chủ sở hữu giữa niên độ",
     f"Mẫu số B 09a - DN mục VI.3, {SOURCE}. Mẫu không kẻ bảng cho mục này; bảng dùng khoản mục của B 09 - DN mục V.27a")
