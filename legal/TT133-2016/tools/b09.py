"""Lập phần số liệu và khung văn bản của Bản thuyết minh BCTC TT 133/2016/TT-BTC: B09-DNN và B09-DNNKLT.

Phần sổ cái không biết (giá trị hợp lý, bên liên quan, nợ quá hạn, tài sản thế chấp, chi tiết 511/515/635/711/811 mà công ty chưa mở
tài khoản con) để trống ở tệp văn bản, không tự suy ra. Tên khoản mục được đối chiếu lại với bản Công báo khi chạy.

Cách dùng: python b09.py <1105-1106.txt> <thư mục ra>"""
import json, os, re, sys

src, out = sys.argv[1], sys.argv[2]
text = open(src, encoding="utf-8").read().replace("\f", "\n").split("\n")
at = lambda s: next(i for i, l in enumerate(text) if s in l)
PARTS = {"DNN": (at("6. Bản thuyết minh Báo cáo tài chính (Mẫu số B09 - DNN)"), at("7. Bản thuyết minh Báo cáo tài chính (Mẫu số B09 - DNNKLT)")),
         "DNNKLT": (at("7. Bản thuyết minh Báo cáo tài chính (Mẫu số B09 - DNNKLT)"), at("II. BIỂU MẪU BÁO CÁO TÀI CHÍNH NĂM CỦA DOANH NGHIỆP"))}
squeeze = lambda s: re.sub(r"[\s.;:…]+", "", s).lower()
BODY = {k: squeeze(" ".join(re.sub(r"\s\.\.\..*$", "", l) for l in text[a:b] if "CÔNG BÁO/Số" not in l)) for k, (a, b) in PARTS.items()}

def line(code, name, formula=None, indent=1, bold=False, note=None):
    return {"code": code, "name": name, "formula": formula, "indent": indent, "bold": bold, "note": note}
head = lambda code, name, indent=0: line(code, name, None, indent, True)
total = lambda code, parts, name="Cộng", indent=1: line(code, name, " + ".join(f"LINE({p})" for p in parts), indent, True)

def save(kind, suffix, title, file, lines, columns=None, checks=(), note="", own=()):
    """own: mã của dòng HAK thêm (không có nguyên văn trong mẫu), được ghi rõ ở ghi chú."""
    code = f"B09-{kind}-{suffix}"
    codes = [l["code"] for l in lines]
    assert len(codes) == len(set(codes)), code
    for l in lines:
        if l["code"] in own: assert l["note"], (code, l["code"]); continue
        name = squeeze(re.sub(r"^\s*(\d+\.|[a-zđ]\)|[A-C]\.|[-+])\s*", "", l["name"]))
        assert name in BODY[kind], f"{code} {l['code']}: '{l['name']}' không có trong mẫu"
    t = {"code": code, "name": title, "category": "BCTC", "legalReference": f"Mẫu số B09 - {kind}, Phụ lục 2 TT 133/2016/TT-BTC (Công báo 1105+1106); hướng dẫn lập: Điều 81 (Công báo 1103+1104)" + (f"; {note}" if note else ""),
         "columns": columns, "lines": lines, "checks": list(checks)}
    with open(os.path.join(out, file), "w", encoding="utf-8") as f:
        json.dump(t, f, ensure_ascii=False, indent=1)
    print(code, len(lines), "dòng")

bal = lambda side, p: f"BAL_{side}({p}) | OPEN_{side}({p})"
gross = lambda side, p: f"GROSS_{side}({p}) | OPEN_GROSS_{side}({p})"

def balances(kind):
    klt = kind == "DNNKLT"
    L = [
        head("V1", "1. Tiền và tương đương tiền"),
        line("V1.1", "- Tiền mặt", bal("D", "111*")),
        line("V1.2", "- Tiền gửi ngân hàng không kỳ hạn", bal("D", "112*")),
        line("V1.3", "- Tương đương tiền", bal("D", "1281*[TDT], 1288*[TDT]")),
        total("V1.9", ["V1.1", "V1.2", "V1.3"]),
        head("V2", "2. Các khoản đầu tư tài chính"),
        line("V2.A", "a) Chứng khoán kinh doanh", bal("D", "121*"), bold=True, note="Tách cổ phiếu, trái phiếu, loại khác: mở TK con của 121 hoặc ghi ở phần văn bản"),
        head("V2.B", "b) Đầu tư nắm giữ đến ngày đáo hạn", 1),
        line("V2.B1", "- Tiền gửi có kỳ hạn", bal("D", "1281*[!TDT]"), 2),
        line("V2.B2", "- Các khoản đầu tư khác nắm giữ đến ngày đáo hạn", bal("D", "1288*[!TDT,!CV]"), 2),
    ]
    if klt:
        L.append(line("V2.C", "c) Đầu tư góp vốn vào đơn vị khác", bal("D", "228*"), bold=True))
    else:
        L += [head("V2.C", "c) Dự phòng tổn thất đầu tư tài chính", 1),
              line("V2.C1", "- Dự phòng giảm giá chứng khoán kinh doanh", bal("C", "2291*"), 2),
              line("V2.C2", "- Dự phòng tổn thất đầu tư vào đơn vị khác", bal("C", "2292*"), 2)]
    L += [
        head("V3", "3. Các khoản phải thu"),
        line("V3.A", "a) Phải thu của khách hàng", gross("D", "131*"), bold=True),
        line("V3.B", "b) Trả trước cho người bán", gross("D", "331*"), bold=True),
        line("V3.C", "c) Phải thu khác", "LINE(V3.C1) + LINE(V3.C2) + LINE(V3.C3) + LINE(V3.C4)", bold=True),
        line("V3.C1", "- Phải thu về cho vay", bal("D", "1288*[CV,!TDT]"), 2),
        line("V3.C2", "- Tạm ứng", gross("D", "141*"), 2),
        line("V3.C3", "- Phải thu nội bộ khác", gross("D", "1368*"), 2),
        line("V3.C4", "- Phải thu khác", gross("D", "1386*, 1388*, 334*, 338*"), 2, note="Dư Nợ 1386, 1388 và dư Nợ chi tiết 334, 338"),
        line("V3.D", "d) Tài sản thiếu chờ xử lý", bal("D", "1381*"), bold=True),
        head("V4", "4. Hàng tồn kho"),
        *[line(f"V4.{i}", n, bal("D", f"15{i}*")) for i, n in enumerate(["- Hàng đang đi trên đường", "- Nguyên liệu, vật liệu", "- Công cụ, dụng cụ", "- Chi phí sản xuất kinh doanh dở dang", "- Thành phẩm", "- Hàng hóa",
                                                                       "- Hàng gửi bán" if klt else "- Hàng gửi đi bán"], 1)],
        total("V4.9", [f"V4.{i}" for i in range(1, 8)]),
    ]
    if not klt:
        L += [head("V7", "7. Xây dựng cơ bản dở dang"), line("V7.1", "- Mua sắm", bal("D", "2411*")), line("V7.2", "- XDCB", bal("D", "2412*")), line("V7.3", "- Sửa chữa lớn TSCĐ", bal("D", "2413*")),
              total("V7.9", ["V7.1", "V7.2", "V7.3"]),
              head("V8", "8. Tài sản khác"), line("V8.1", "- Chi phí trả trước", bal("D", "242*")), line("V8.2", "- Các khoản phải thu của Nhà nước", gross("D", "333*"))]
    p, d = ("V7", "V9") if klt else ("V9", "V12")
    L += [
        head(p, f"{p[1:]}. Các khoản phải trả"),
        line(f"{p}.A", "a) Phải trả người bán", gross("C", "331*"), bold=True),
        line(f"{p}.B", "b) Người mua trả tiền trước", gross("C", "131*"), bold=True),
        head(f"{p}.C", "c) Phải trả khác", 1),
        line(f"{p}.C1", "- Chi phí phải trả", bal("C", "335*"), 2),
        line(f"{p}.C2", "- Phải trả nội bộ khác", gross("C", "3368*"), 2),
        line(f"{p}.C3", "- Phải trả, phải nộp khác", f"LINE({p}.C4) + LINE({p}.C5) + LINE({p}.C6)", 2),
        line(f"{p}.C4", "+ Tài sản thừa chờ xử lý", bal("C", "3381*"), 3),
        line(f"{p}.C5", "+ Các khoản phải nộp theo lương", gross("C", "3382*, 3383*, 3384*, 3385*"), 3),
        line(f"{p}.C6", "+ Các khoản khác", gross("C", "3386*, 3387*, 3388*, 1388*"), 3),
        head(d, f"{d[1:]}. Dự phòng phải trả"),
        line(f"{d}.1", "- Dự phòng bảo hành sản phẩm hàng hóa", bal("C", "3521*")),
        line(f"{d}.2", "- Dự phòng bảo hành công trình xây dựng", bal("C", "3522*")),
        line(f"{d}.3", "- Dự phòng phải trả khác", bal("C", "3524*")),
        total(f"{d}.9", [f"{d}.1", f"{d}.2", f"{d}.3"]),
    ]
    return L

mov = lambda side, p: f"OPEN_{side}({p}) | {'PS_D' if side == 'D' else 'PS_C'}({p}) | {'PS_C' if side == 'D' else 'PS_D'}({p}) | BAL_{side}({p})"
net = lambda cost, dep: f"OPEN_D({cost}) - OPEN_C({dep}) | PS_D({cost}) + PS_D({dep}) | PS_C({cost}) + PS_C({dep}) | BAL_D({cost}) - BAL_C({dep})"
FOUR = ["Đầu năm", "Tăng trong năm", "Giảm trong năm", "Cuối năm"]

def loans(prefix, no, klt):
    L = [head(prefix, f"{no}. Vay và nợ thuê tài chính")]
    if klt: L.append(line(f"{prefix}.A", "a) Vay", mov("C", "3411*")))
    else: L += [line(f"{prefix}.A", "a) Vay ngắn hạn", mov("C", "3411*[!DH]")), line(f"{prefix}.B", "b) Vay dài hạn", mov("C", "3411*[DH]"), note="TK chi tiết gắn nhãn DH")]
    last = "B" if klt else "C"
    L.append(line(f"{prefix}.{last}", f"{last.lower()}) Các khoản nợ gốc thuê tài chính", mov("C", "3412*")))
    return L + [total(f"{prefix}.9", [l["code"] for l in L[1:]])]

groups = [("A", "A. TSCĐ hữu hình", "2111*", "2141*"), ("B", "B. TSCĐ vô hình", "2113*", "2143*"), ("C", "C. TSCĐ thuê tài chính", "2112*", "2142*")]
BD = [head("V5", "5. Tăng, giảm tài sản cố định")]
for g, name, cost, dep in groups:
    BD += [head(f"V5.{g}", name, 1), line(f"V5.{g}1", "Nguyên giá", mov("D", cost), 2), line(f"V5.{g}2", "Giá trị hao mòn lũy kế", mov("C", dep), 2),
           line(f"V5.{g}3", "Giá trị còn lại", f"LINE(V5.{g}1) - LINE(V5.{g}2) | | | LINE(V5.{g}1) - LINE(V5.{g}2)", 2, True)]
BD += [head("V6", "6. Tăng, giảm bất động sản đầu tư"), line("V6.1", "- Nguyên giá", mov("D", "217*")), line("V6.2", "- Giá trị hao mòn lũy kế", mov("C", "2147*")),
       line("V6.3", "- Giá trị còn lại", "LINE(V6.1) - LINE(V6.2) | | | LINE(V6.1) - LINE(V6.2)", 1, True), *loans("V11", 11, False)]
save("DNN", "V", "Thuyết minh BCTC, mục V: số dư các khoản mục", "mau-B09-DNN-V-so-du.json", balances("DNN"), ["Cuối năm", "Đầu năm"])
save("DNN", "V-BD", "Thuyết minh BCTC, mục V.5, V.6, V.11: tăng giảm tài sản và khoản vay", "mau-B09-DNN-V-bien-dong.json", BD, FOUR)
save("DNNKLT", "V", "Thuyết minh BCTC (không hoạt động liên tục), mục V: số dư các khoản mục", "mau-B09-DNNKLT-V-so-du.json", balances("DNNKLT"), ["Cuối năm", "Đầu năm"])
save("DNNKLT", "V-BD", "Thuyết minh BCTC (không hoạt động liên tục), mục V.5, V.6: tăng giảm tài sản và khoản vay", "mau-B09-DNNKLT-V-bien-dong.json",
     [head("V5", "5. Tăng, giảm tài sản cố định và bất động sản đầu tư"), line("V5.1", "- Giá trị còn lại TSCĐ hữu hình", net("2111*", "2141*")), line("V5.2", "- Giá trị còn lại TSCĐ vô hình", net("2113*", "2143*")),
      line("V5.3", "- Giá trị còn lại TSCĐ thuê tài chính", net("2112*", "2142*")), line("V5.4", "- Giá trị còn lại BĐSĐT", net("217*", "2147*")), *loans("V6", 6, True)], FOUR)

TAX = [("3331", "Thuế giá trị gia tăng"), ("3332", "Thuế tiêu thụ đặc biệt"), ("3333", "Thuế xuất, nhập khẩu"), ("3334", "Thuế thu nhập doanh nghiệp"), ("3335", "Thuế thu nhập cá nhân"), ("3336", "Thuế tài nguyên"),
       ("3337", "Thuế nhà đất, tiền thuê đất"), ("3338", "Thuế bảo vệ môi trường và các loại thuế khác"), ("3339", "Phí, lệ phí và các khoản phải nộp khác")]
def tax(a):
    p = f"{a}*"
    paid = f"MOV_D({p} ; 111*, 112*) - MOV_C({p} ; 111*, 112*)"
    return f"-OPEN_NET({p}) | OPEN_NET({p}) - BAL_NET({p}) + {paid} | {paid} | -BAL_NET({p})"
for kind, no, file in (("DNN", 10, "mau-B09-DNN-V10-thue.json"), ("DNNKLT", 8, "mau-B09-DNNKLT-V8-thue.json")):
    v = f"V{no}"
    save(kind, v, f"Thuyết minh BCTC, mục V.{no}: thuế và các khoản phải nộp nhà nước", file,
         [head(v, f"{no}. Thuế và các khoản phải nộp nhà nước")] + [line(f"{v}.{a}", f"- {n}", tax(a), note="Chi tiết từng loại thuế theo TK cấp 2 của 333") for a, n in TAX] + [total(f"{v}.9", [f"{v}.{a}" for a, _ in TAX])],
         ["Đầu năm", "Số phải nộp trong năm", "Số đã thực nộp trong năm", "Cuối năm"], own={f"{v}.{a}" for a, _ in TAX},
         note="số dương: phải nộp, số âm: nộp thừa; đã nộp = Nợ 333 đối ứng tiền, phải nộp = phần còn lại của biến động")

EQ = ["4111*", "4112*", "4118*", "419*", "413*", "418*, 421*"]
row = lambda f: " | ".join([f(p) for p in EQ] + [f(", ".join(EQ))])
# Cả TK 421 là một khoản mục của bảng: chuyển 4212 sang 4211 đầu năm là chuyển nội bộ, không phải tăng hay giảm vốn.
move = lambda s: row(lambda p: f"PS_{s}({p})" + (f" - PS_{s}(421* ; 421*)" if "421*" in p else ""))
for kind, no, file in (("DNN", 13, "mau-B09-DNN-V13-von-chu-so-huu.json"), ("DNNKLT", 10, "mau-B09-DNNKLT-V10-von-chu-so-huu.json")):
    v = f"V{no}"
    save(kind, v, f"Thuyết minh BCTC, mục V.{no}: đối chiếu biến động vốn chủ sở hữu", file,
         [head(v, "a) Bảng đối chiếu biến động của vốn chủ sở hữu"), line(f"{v}.1", "Số dư đầu năm", row(lambda p: f"-OPEN_NET({p})"), bold=True), line(f"{v}.2", "Tăng vốn trong năm", move("C")),
          line(f"{v}.3", "Giảm vốn trong năm", move("D")), line(f"{v}.4", "Số dư cuối năm", row(lambda p: f"-BAL_NET({p})"), bold=True)],
         ["Vốn góp", "Thặng dư vốn cổ phần", "Vốn khác", "Cổ phiếu quỹ", "Chênh lệch tỷ giá", "LNST chưa phân phối và các quỹ", "Cộng"],
         [{"rule": f"LINE({v}.1) + LINE({v}.2) - LINE({v}.3) = LINE({v}.4)", "message": "Đầu năm + tăng - giảm = cuối năm"}])

DED = "PS_D(511*) - VT_D(511* ; CLS) - (MOV_D(511* ; 333*) - MOV_C(511* ; 333*))"
rev = lambda p: f"NET_C({p}) + PS_D({p}) - VT_D({p} ; CLS) - (MOV_D({p} ; 333*) - MOV_C({p} ; 333*))"
for kind, file in (("DNN", "mau-B09-DNN-VI.json"), ("DNNKLT", "mau-B09-DNNKLT-VI.json")):
    save(kind, "VI", "Thuyết minh BCTC, mục VI: kết quả hoạt động kinh doanh", file, [
        head("VI1", "1. Tổng doanh thu bán hàng và cung cấp dịch vụ"),
        line("VI1.1", "- Doanh thu bán hàng hóa", rev("5111*")), line("VI1.2", "- Doanh thu bán thành phẩm", rev("5112*")), line("VI1.3", "- Doanh thu cung cấp dịch vụ", rev("5113*")), line("VI1.4", "- Doanh thu khác", rev("5118*")),
        total("VI1.9", ["VI1.1", "VI1.2", "VI1.3", "VI1.4"]),
        line("VI2", "2. Các khoản giảm trừ doanh thu", DED, 0, True, "Tách chiết khấu, giảm giá, hàng trả lại: ghi ở phần văn bản"),
        line("VI3", "3. Giá vốn hàng bán", "NET_D(632*)", 0, True), line("VI4", "4. Doanh thu hoạt động tài chính", "NET_C(515*)", 0, True),
        line("VI5", "5. Chi phí tài chính", "NET_D(635*)", 0, True), line("VI5.1", "- Lãi tiền vay", "NET_D(635*[LV])"),
        head("VI6", "6. Chi phí quản lý kinh doanh"),
        line("VI6.A", "a) Các khoản chi phí quản lý doanh nghiệp phát sinh trong kỳ", "PS_D(6422*)"),
        line("VI6.B", "b) Các khoản chi phí bán hàng phát sinh trong kỳ", "PS_D(6421*)"),
        line("VI6.C", "c) Các khoản ghi giảm chi phí quản lý kinh doanh", "PS_C(642*) - VT_C(642* ; CLS)"),
        line("VI6.9", "Cộng thuần (bằng Mã số 24 của B02-DNN)", "LINE(VI6.A) + LINE(VI6.B) - LINE(VI6.C)", 1, True, "Dòng HAK thêm để đối chiếu với B02-DNN"),
        line("VI7", "7. Thu nhập khác", "NET_C(711*)", 0, True), line("VI8", "8. Chi phí khác", "NET_D(811*)", 0, True),
        line("VI9", "9. Chi phí thuế thu nhập doanh nghiệp hiện hành", "NET_D(821*)", 0, True)],
        checks=[{"rule": "LINE(VI1.9) - LINE(VI2) = NET_C(511*)", "message": "Tổng doanh thu trừ khoản giảm trừ = doanh thu thuần 511; nếu lệch: có TK con của 511 ngoài 5111, 5112, 5113, 5118"},
                {"rule": "LINE(VI6.9) = NET_D(642*)", "message": "Chi phí quản lý kinh doanh khớp Mã số 24; nếu lệch: có TK con của 642 ngoài 6421, 6422"}], own={"VI6.9"})

# Khung văn bản: nguyên đề mục của mẫu, bỏ cột số và phần ký.
for kind, (a, b) in PARTS.items():
    body, buffer = [], ""
    def flush():
        global buffer
        if buffer: body.append(buffer); buffer = ""
    i0 = next(i for i in range(a, b) if "I. Đặc điểm hoạt động của doanh nghiệp" in text[i])
    for l in text[i0:b]:
        if "Lập, ngày" in l: break
        t = " ".join(re.sub(r"(\s{2,}|\s)\(?\.\.\.+\)?.*$|\.{4,}$", "", l).split())
        t = re.sub(r"\s*(?:\b(?:Cuối năm|Đầu năm|Năm nay|Năm trước|Cộng|Đơn vị tính:?)\s*)+$", "", t)      # tiêu đề cột và dòng cộng của bảng số
        if not t or "CÔNG BÁO/Số" in l: flush(); continue
        if re.match(r"^[IVX]+\. ", buffer) and re.match(r"^Tuyên bố", t): flush()
        if re.match(r"^([IVX]+\.|\d+\.|[a-zđ]\)|[-+])\s", t): flush(); buffer = t
        else: buffer = (buffer + " " + t).strip()
    flush()
    md = [f"# Bản thuyết minh Báo cáo tài chính, Mẫu số B09 - {kind} (khung soạn thảo)", "",
          "Căn cứ: Phụ lục 2 TT 133/2016/TT-BTC (Công báo 1105+1106). Các đề mục dưới đây trích từ mẫu; doanh nghiệp tự soạn nội dung.",
          f"Số liệu lấy từ sổ nằm ở các tệp `mau-B09-{kind}-*.json`; những khoản sổ cái không có (bên liên quan, nợ quá hạn, tài sản thế chấp, tiền bị hạn chế sử dụng) phải tự thuyết minh.", ""]
    for t in body:
        # Bảng số bị trải thành chữ: chỉ giữ tên bảng, số liệu nằm ở tệp JSON.
        if m := re.search(r"\s*(?:Số dư Tăng Giảm|Số Tăng Giảm|Đầu Số Số đã|Cuối Trong năm|Trong năm Đầu năm|Đầu Số phải|Số phải Số đã|Cuối năm Trong năm|Cuối Đầu năm năm|Các khoản mục thuộc vốn chủ sở hữu Vốn)", t):
            t = t[:m.start()].rstrip(" :")
            if not t: continue
            t += " (bảng số liệu: xem các tệp mẫu JSON)"
        if re.search(r"^(Các khoản mục thuộc vốn chủ sở hữu|Vốn Thặng|Chỉ tiêu )", t): continue
        if re.match(r"^[IVX]+\. ", t): md += ["", f"## {t}", ""]
        elif re.match(r"^\d+\. ", t): md.append(f"**{t}**  ")
        else: md.append(("- " + t[2:] if t.startswith("- ") else t) + "  ")
    with open(os.path.join(out, f"mau-B09-{kind}-thuyet-minh.md"), "w", encoding="utf-8") as f:
        f.write("\n".join(md).rstrip() + "\n")
