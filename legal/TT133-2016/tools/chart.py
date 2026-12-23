"""Trích Phụ lục 1 (danh mục hệ thống tài khoản) của TT 133/2016/TT-BTC từ bản Công báo 1103+1104 đã chuyển sang chữ
(pdftotext -layout), và lập tệp nhập đề xuất cho HAK.

Cách dùng: python chart.py <1103-1104.txt> <thư mục ra>"""
import csv, json, os, re, sys

src, out = sys.argv[1], sys.argv[2]
text = open(src, encoding="utf-8").read().replace("\f", "\n").split("\n")
start = next(i for i, l in enumerate(text) if "DANH MỤC HỆ THỐNG TÀI KHOẢN KẾ TOÁN ÁP DỤNG" in l)
end = next(i for i, l in enumerate(text) if i > start and "BIỂU MẪU BÁO CÁO TÀI CHÍNH NĂM" in l)

rows, group = [], ""
for l in text[start:end]:
    t = " ".join(l.split())
    if m := re.match(r"^(\d{2}) (\d{3}) (\D.*)$", t):
        rows.append({"stt": m[1], "code": m[2], "name": m[3]})
    elif m := re.match(r"^(\d{4,5}) (\D.*)$", t):
        rows.append({"stt": "", "code": m[1], "name": m[2]})
    elif t.startswith(("LOẠI TÀI KHOẢN", "TÀI KHOẢN XÁC ĐỊNH")):
        group = "TÀI KHOẢN XÁC ĐỊNH KẾT QUẢ KINH DOANH" if t.startswith("TÀI KHOẢN XÁC") else t
        continue
    else:
        continue
    rows[-1]["group"] = group

codes = {r["code"] for r in rows}
assert len(codes) == len(rows), "trùng số hiệu"
for r in rows:
    r["parent"] = next((r["code"][:k] for k in range(len(r["code"]) - 1, 2, -1) if r["code"][:k] in codes), "")
    assert r["parent"] or len(r["code"]) == 3, r
for r in rows:
    r["level"] = 1 if not r["parent"] else 1 + next(p["level"] for p in rows if p["code"] == r["parent"])
    r["postable"] = not any(o["parent"] == r["code"] for o in rows)
top = [r for r in rows if r["level"] == 1]
assert [int(r["stt"]) for r in top] == list(range(1, 50)), "STT cấp 1 phải liên tục 01-49"

os.makedirs(out, exist_ok=True)
with open(os.path.join(out, "phu-luc-1-danh-muc-tai-khoan.json"), "w", encoding="utf-8") as f:
    json.dump(rows, f, ensure_ascii=False, indent=1)
with open(os.path.join(out, "phu-luc-1-danh-muc-tai-khoan.csv"), "w", encoding="utf-8-sig", newline="") as f:
    w = csv.writer(f, delimiter=";")
    w.writerow(["STT", "Số hiệu TK", "Tên tài khoản", "TK cấp trên", "Cấp", "Chi tiết", "Loại tài khoản"])
    for r in rows: w.writerow([r["stt"], r["code"], r["name"], r["parent"], r["level"], "Có" if r["postable"] else "Không", r["group"]])

# Cấu hình quản lý HAK đề xuất, KHÔNG phải quy định của Thông tư; kế toán trưởng quyết định.
ATTR = {
    "1111": dict(cash="Tiền mặt", neg="Chặn"), "1112": dict(cash="Tiền mặt", neg="Chặn"),
    "1121": dict(cash="Ngân hàng", neg="Cảnh báo"), "1122": dict(cash="Ngân hàng", neg="Cảnh báo"),
    "131": dict(partner="Có", open="Phải thu", display="Lưỡng tính"), "331": dict(partner="Có", open="Phải trả", display="Lưỡng tính"),
    "141": dict(partner="Có", open="Phải thu"), "334": dict(partner="Có"),
}
assert all(next(r for r in rows if r["code"] == c)["postable"] for c in ATTR)
with open(os.path.join(out, "nhap-he-thong-tk-de-xuat.csv"), "w", encoding="utf-8-sig", newline="") as f:
    w = csv.writer(f, delimiter=";")
    w.writerow(["Mã TK", "Tên TK", "TK cấp trên", "Chi tiết", "Theo dõi đối tượng", "Công nợ", "Loại tiền", "Số dư âm", "Trình bày số dư"])
    for r in rows:
        a = ATTR.get(r["code"], {})
        w.writerow([r["code"], r["name"], r["parent"], "Có" if r["postable"] else "Không", a.get("partner", ""), a.get("open", ""), a.get("cash", ""), a.get("neg", ""), a.get("display", "")])
print(len(rows), "TK;", len(top), "cấp 1;", sum(r["postable"] for r in rows), "TK chi tiết")
