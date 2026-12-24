"""Sinh mẫu B01a-DN (giữa niên độ, dạng đầy đủ) từ mau-B01-DN.json: python legal/TT99-2025/tools/interim.py legal/TT99-2025

Các chỉ tiêu giống mẫu năm (ghi chú (*) của mẫu B 01a - DN); chỉ 420a và 420b có cách lấy số riêng cho báo cáo quý
(Phụ lục IV, hướng dẫn mã số 420a, 420b, Công báo 1579+1580).
"""
import json, os, sys

folder = sys.argv[1]
with open(os.path.join(folder, "mau-B01-DN.json"), encoding="utf-8") as f:
    form = json.load(f)
form["code"] = "B01A-DN"
form["name"] = "Báo cáo tình hình tài chính giữa niên độ (dạng đầy đủ)"
form["legalReference"] = "Mẫu số B 01a - DN, Phụ lục IV TT 99/2025/TT-BTC; hướng dẫn lập: Phần B mục 1.4, cách lấy số của báo cáo quý (Công báo 1579+1580)"
RULES = {
    # Phát sinh thuần của 4212 trong kỳ, bỏ phần chuyển qua lại với 4211 (chuyển lãi năm trước đầu năm) vì không phải lợi nhuận kỳ này.
    "420B": ("MOV_C(4212*) - MOV_D(4212*) - MOV_C(4212* ; 4211*) + MOV_D(4212* ; 4211*)", "BCTC quý: phần 4212 phát sinh trong kỳ báo cáo, không kể kết chuyển với 4211"),
    "420A": ("-BAL_NET(421*) - LINE(420B)", "BCTC quý: dư Có 4211 cộng phần 4212 lũy kế từ đầu năm đến đầu kỳ báo cáo"),
}
lines = {l["code"]: l for l in form["lines"]}
for code, (formula, note) in RULES.items():
    lines[code]["formula"], lines[code]["note"] = formula, note
with open(os.path.join(folder, "mau-B01a-DN.json"), "w", encoding="utf-8") as f:
    json.dump(form, f, ensure_ascii=False, indent=1)
print("B01A-DN", len(form["lines"]), "dòng")
