"""Kiểm tra bộ cài Windows: nạp dữ liệu thử qua API, chụp dữ liệu trước khi cài đè và so lại sau khi cài đè.

Chỉ dùng thư viện chuẩn. CHỈ chạy trên máy dùng một lần (GitHub Actions, thư mục dữ liệu trống): `seed` từ chối khi CSDL đã có người dùng.

  python hak_probe.py seed     --url http://127.0.0.1:5080 --state seed.json
  python hak_probe.py snapshot --data <thư mục Production|Test> --out before.json      (HAK phải đang TẮT)
  python hak_probe.py compare  --data <thư mục Production|Test> --before before.json    (HAK phải đang TẮT)
  python hak_probe.py backup   --url http://127.0.0.1:5080 --state seed.json           (kiểm tra bản sao lưu lập lúc seed)
  python hak_probe.py check    --url http://127.0.0.1:5080 --state seed.json [--write]  (đăng nhập lại, so số liệu báo cáo)
"""
import argparse
import datetime
import hashlib
import json
import pathlib
import secrets
import shutil
import sqlite3
import struct
import sys
import tempfile
import urllib.error
import urllib.request
import zlib

for stream in (sys.stdout, sys.stderr):
    stream.reconfigure(encoding="utf-8")

# Phần mềm tự ghi các cột / bảng này mỗi lần đăng nhập, khởi động hoặc nâng cấp; khác nhau là bình thường. Mọi bảng khác phải giữ nguyên từng ô.
VOLATILE_TABLES = {"user_sessions", "__EFMigrationsHistory", "__EFMigrationsLock"}
VOLATILE_COLUMNS = {("users", "LastLoginAt"), ("users", "FailedLoginCount")}


class Api:
    def __init__(self, url):
        self.base = url.rstrip("/") + "/api"
        self.token = None
        self.company = None

    def call(self, method, path, body=None, raw=None, content_type="application/json"):
        headers = {"Content-Type": content_type}
        if self.token:
            headers["Authorization"] = "Bearer " + self.token
        if self.company:
            headers["X-Company-Id"] = self.company
        data = raw if raw is not None else (json.dumps(body).encode() if body is not None else None)
        request = urllib.request.Request(self.base + path, data=data, headers=headers, method=method)
        try:
            with urllib.request.urlopen(request, timeout=60) as response:
                payload, kind = response.read(), response.headers.get("Content-Type", "")
        except urllib.error.HTTPError as error:
            raise SystemExit(f"LỖI API {method} {path} -> {error.code} {error.read().decode('utf-8', 'replace')}")
        return json.loads(payload) if payload and "json" in kind else payload

    def login(self, user, password, company=None):
        self.token = self.company = None
        self.token = self.call("POST", "/auth/login", {"userName": user, "password": password})["token"]
        self.company = company
        return self


def png():
    def chunk(kind, data):
        return struct.pack(">I", len(data)) + kind + data + struct.pack(">I", zlib.crc32(kind + data))
    return (b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", struct.pack(">IIBBBBB", 1, 1, 8, 2, 0, 0, 0))
            + chunk(b"IDAT", zlib.compress(b"\x00\x20\x60\xa0")) + chunk(b"IEND", b""))


def post_voucher(url, state, description, lines):
    """Kế toán lập và gửi duyệt, kế toán trưởng duyệt và ghi sổ."""
    today = datetime.date.today().isoformat()
    maker = Api(url).login("ketoan", state["passwords"]["ketoan"], state["company"])
    chief = Api(url).login("ktt", state["passwords"]["ktt"], state["company"])
    v = maker.call("POST", "/vouchers", {"voucherType": "GJ", "voucherDate": today, "postingDate": today, "description": description, "lines": lines})
    v = maker.call("POST", f"/vouchers/{v['id']}/submit?rowVersion={v['rowVersion']}", {})
    v = chief.call("POST", f"/vouchers/{v['id']}/approve?rowVersion={v['rowVersion']}", {})
    chief.call("POST", f"/vouchers/{v['id']}/post?rowVersion={v['rowVersion']}", {})
    return v["id"]


def business_view(url, state):
    """Số liệu người dùng nhìn thấy; phải giống hệt trước và sau khi cài đè."""
    api = Api(url).login("ktt", state["passwords"]["ktt"], state["company"])
    year = datetime.date.today().year
    vouchers = api.call("GET", f"/vouchers?from={year}-01-01&to={year}-12-31&take=1000")["items"]
    accounts = api.call("GET", "/accounts")
    return {
        "vouchers": sorted([v["number"], v["status"], v["postingDate"], v["description"], sorted([l["accountId"], l["side"], l["amount"]] for l in v["lines"])] for v in vouchers),
        "accounts": [[a["code"], a["name"], a["isPostable"]] for a in accounts],
        "partners": [[p["code"], p["name"], p["taxCode"]] for p in api.call("GET", "/partners")],
        "trialBalance": api.call("GET", f"/reports/trial-balance?from={year}-01-01&to={year}-12-31"),
    }


def seed(args):
    api = Api(args.url)
    status = api.call("GET", "/setup/status")
    if not status["needsBootstrap"]:
        raise SystemExit("TỪ CHỐI: CSDL đã có người dùng; chỉ nạp dữ liệu thử vào CSDL trống.")
    state = {"environment": status["environment"], "passwords": {u: secrets.token_urlsafe(12) for u in ("admin", "ketoan", "ktt")}}
    pw = state["passwords"]
    api.call("POST", "/setup/bootstrap", {"userName": "admin", "fullName": "Quản trị (thử bộ cài)", "password": pw["admin"]})
    api.login("admin", pw["admin"])
    regime = api.call("POST", "/admin/regime-versions", {"regimeCode": "THU", "regimeName": "Chế độ dùng thử bộ cài", "versionCode": "THU-1", "effectiveFrom": "2020-01-01",
                                                         "effectiveTo": None, "sources": [{"ruleGroup": "THU", "documentNo": "CHI-DE-THU"}]})["id"]
    api.call("POST", f"/admin/regime-versions/{regime}/verify", {"note": "Dữ liệu giả trên máy dùng một lần"})   # Production chỉ ghi sổ khi đã xác minh
    company = state["company"] = api.call("POST", "/admin/companies", {"code": "THU01", "name": "Công ty thử bộ cài Đà Nẵng", "taxCode": "0101234567", "functionalCurrency": "VND", "regimeVersionId": regime})["id"]
    for user, name, roles in (("ketoan", "Kế toán (thử)", ["GL_ACCOUNTANT"]), ("ktt", "Kế toán trưởng (thử)", ["CHIEF_ACCOUNTANT", "ADMIN"])):
        # Quản trị giao mật khẩu tạm, người dùng tự đổi ở lần đăng nhập đầu (bản trước không bắt đổi nhưng vẫn cho đổi).
        temporary = secrets.token_urlsafe(12)
        user_id = api.call("POST", "/admin/users", {"userName": user, "fullName": name, "password": temporary})["id"]
        Api(args.url).login(user, temporary).call("POST", "/me/password", {"currentPassword": temporary, "newPassword": pw[user]})
        for role in roles:
            api.call("POST", "/admin/grants", {"userId": user_id, "companyId": company, "roleCode": role})
    api.login("ktt", pw["ktt"], company)
    year = datetime.date.today().year
    api.call("POST", "/fiscal-years", {"code": str(year), "startDate": f"{year}-01-01", "endDate": f"{year}-12-31"})
    acc = state["accounts"] = {}
    for code, name in (("CASH", "Tiền mặt (thử)"), ("REV", "Doanh thu (thử)"), ("AP", "Phải trả người bán (thử)"), ("FA", "Tài sản cố định (thử)"), ("FA_ACC", "Hao mòn (thử)"), ("EXP", "Chi phí (thử)")):
        acc[code] = api.call("POST", "/accounts", {"code": code, "name": name, "parentCode": None})["id"]
    api.call("POST", "/partners", {"code": "KH01", "name": "Khách hàng Nguyễn Thị Ánh", "roles": "Customer", "taxCode": None})
    line = lambda account, side, amount: {"accountId": acc[account], "side": side, "amount": amount}
    for i in range(1, 6):
        post_voucher(args.url, state, f"Thu tiền bán hàng lần {i} (thử)", [line("CASH", "D", f"{i}000500"), line("REV", "C", f"{i}000500")])
    post_voucher(args.url, state, "Mua máy xúc (thử)", [line("FA", "D", "120000000"), line("AP", "C", "120000000")])
    today = datetime.date.today().isoformat()
    api.call("POST", "/vouchers", {"voucherType": "GJ", "voucherDate": today, "postingDate": today, "description": "Chứng từ nháp chưa gửi duyệt (thử)", "lines": [line("EXP", "D", "77000"), line("CASH", "C", "77000")]})
    # Ảnh đính kèm nằm ngoài CSDL: phải còn đọc được sau khi cài đè.
    candidate = api.call("GET", f"/assets/cost-candidates?accountId={acc['FA']}")[0]
    asset = Api(args.url).login("ketoan", pw["ketoan"], company).call("POST", "/assets", {"code": "TS01", "name": "Máy xúc (thử)", "class": "FixedAsset", "assetAccountId": acc["FA"], "accumulatedAccountId": acc["FA_ACC"], "expenseAccountId": acc["EXP"],
                                         "proration": "FullMonth", "residualValue": "0", "usefulLifeMonths": 60, "inServiceDate": today, "costSources": [{"journalLineId": candidate["journalLineId"], "amount": "120000000"}]})
    asset_id = asset.get("id") or asset["asset"]["id"]
    api.call("POST", f"/assets/{asset_id}/activate", {})
    ticket = api.call("POST", "/assets/maintenance/requests", {"assetId": asset_id, "priority": "High", "description": "Rò dầu thủy lực (thử)"})["id"]
    state["attachment"] = api.call("POST", f"/attachments/maintenance_request/{ticket}?fileName=anh.png", raw=png(), content_type="image/png")["id"]
    api.login("admin", pw["admin"])
    state["backupPassphrase"] = secrets.token_urlsafe(18)
    state["backup"] = api.call("POST", "/admin/backups", {"passphrase": state["backupPassphrase"], "note": "Trước khi cài đè"})["fileName"]
    state["view"] = business_view(args.url, state)
    pathlib.Path(args.state).write_text(json.dumps(state, ensure_ascii=False), encoding="utf-8")
    print(f"Đã nạp dữ liệu thử ({state['environment']}): {len(state['view']['vouchers'])} chứng từ, {len(acc)} tài khoản, 1 ảnh đính kèm, 1 bản sao lưu.")


def check(args):
    state = json.loads(pathlib.Path(args.state).read_text(encoding="utf-8"))
    api = Api(args.url)
    status = api.call("GET", "/setup/status")
    if status["needsBootstrap"]:
        raise SystemExit("MẤT DỮ LIỆU: HAK mở ra CSDL trống (đòi tạo quản trị đầu tiên) dù trước đó đã có dữ liệu.")
    if status["environment"] != state["environment"]:
        raise SystemExit(f"Sai môi trường: {status['environment']} (đợi {state['environment']}).")
    view = business_view(args.url, state)
    for key, before in state["view"].items():
        if view[key] != before:
            raise SystemExit(f"SAI LỆCH '{key}':\n  trước: {json.dumps(before, ensure_ascii=False)[:1500]}\n  sau:   {json.dumps(view[key], ensure_ascii=False)[:1500]}")
    api.login("ktt", state["passwords"]["ktt"], state["company"])
    if not api.call("GET", "/audit/verify")["intact"]:
        raise SystemExit("Chuỗi nhật ký kiểm toán bị đứt sau khi cài đè.")
    if api.call("GET", f"/attachments/file/{state['attachment']}") != png():
        raise SystemExit("Ảnh đính kèm không còn đúng nội dung.")
    print("ĐẠT: đăng nhập được bằng mật khẩu cũ; chứng từ, tài khoản, đối tượng, bảng cân đối phát sinh, ảnh đính kèm, nhật ký đều nguyên.")
    if args.write:
        acc = state["accounts"]
        post_voucher(args.url, state, "Ghi sổ sau khi cài đè (thử)", [{"accountId": acc["CASH"], "side": "D", "amount": "1234"}, {"accountId": acc["REV"], "side": "C", "amount": "1234"}])
        state["view"] = business_view(args.url, state)
        pathlib.Path(args.state).write_text(json.dumps(state, ensure_ascii=False), encoding="utf-8")
        print("ĐẠT: lập, duyệt và ghi sổ chứng từ mới được.")


def backup(args):
    """Bản sao lưu lập lúc nạp dữ liệu phải còn giải mã và kiểm tra được."""
    state = json.loads(pathlib.Path(args.state).read_text(encoding="utf-8"))
    api = Api(args.url).login("admin", state["passwords"]["admin"])
    if not api.call("POST", "/admin/backups/verify", {"fileName": state["backup"], "passphrase": state["backupPassphrase"]})["isValid"]:
        raise SystemExit("Bản sao lưu không qua được kiểm tra toàn vẹn.")
    print(f"ĐẠT: bản sao lưu {state['backup']} kiểm tra được.")


def dump(data):
    """Toàn bộ các dòng của CSDL (đọc trên bản chép, không chạm tệp gốc) và mã băm các tệp còn lại."""
    root = pathlib.Path(data)
    if not (root / "hak.db").is_file():
        raise SystemExit(f"MẤT DỮ LIỆU: không có {root / 'hak.db'}")
    files = {p.relative_to(root).as_posix(): hashlib.sha256(p.read_bytes()).hexdigest() for p in sorted(root.rglob("*")) if p.is_file() and not p.name.startswith("hak.db")}
    tables = {}
    with tempfile.TemporaryDirectory(ignore_cleanup_errors=True) as tmp:
        for p in root.glob("hak.db*"):
            shutil.copy2(p, tmp)
        db = sqlite3.connect(str(pathlib.Path(tmp) / "hak.db"))
        if db.execute("PRAGMA integrity_check").fetchone()[0] != "ok":
            raise SystemExit("CSDL hỏng (integrity_check).")
        for (name,) in db.execute("SELECT name FROM sqlite_master WHERE type='table' AND name NOT LIKE 'sqlite_%'").fetchall():
            info = db.execute(f'PRAGMA table_info("{name}")').fetchall()
            keys = [c[1] for c in sorted(info, key=lambda c: c[5]) if c[5]] or [c[1] for c in info]
            columns = [c[1] for c in info]
            rows = {}
            for row in db.execute(f'SELECT * FROM "{name}"'):
                record = {c: (v.hex() if isinstance(v, bytes) else v) for c, v in zip(columns, row)}
                rows[json.dumps([record[k] for k in keys], ensure_ascii=False)] = record
            tables[name] = rows
        db.close()
    return {"files": files, "tables": tables}


def snapshot(args):
    result = dump(args.data)
    pathlib.Path(args.out).write_text(json.dumps(result, ensure_ascii=False), encoding="utf-8")
    print(f"Đã chụp {args.data}: {len(result['tables'])} bảng, {sum(map(len, result['tables'].values()))} dòng, {len(result['files'])} tệp khác.")


def compare(args):
    before, after = json.loads(pathlib.Path(args.before).read_text(encoding="utf-8")), dump(args.data)
    problems = []
    for name, digest in before["files"].items():
        if after["files"].get(name) != digest:
            problems.append(f"tệp {name}: {'đổi nội dung' if name in after['files'] else 'mất'}")
    checked = 0
    for table, rows in before["tables"].items():
        if table in VOLATILE_TABLES:
            continue
        if table not in after["tables"]:
            problems.append(f"mất bảng {table} ({len(rows)} dòng)")
            continue
        for key, old in rows.items():
            new = after["tables"][table].get(key)
            checked += 1
            if new is None:
                problems.append(f"{table}: mất dòng {key}")
                continue
            for column, value in old.items():
                if (table, column) not in VOLATILE_COLUMNS and (column not in new or new[column] != value):
                    problems.append(f"{table} {key} cột {column}: {value!r} -> {new.get(column, '(không còn cột)')!r}")
    if problems:
        raise SystemExit(f"KHÔNG ĐẠT: {len(problems)} chỗ khác sau khi cài đè:\n  " + "\n  ".join(problems[:60]))
    added = sorted(set(after["tables"]) - set(before["tables"]))
    print(f"ĐẠT: {checked} dòng trong {len(before['tables'])} bảng và {len(before['files'])} tệp ngoài CSDL giữ nguyên từng ô; bản mới thêm {len(added)} bảng.")


def main():
    parser = argparse.ArgumentParser()
    commands = parser.add_subparsers(required=True)
    for name, run, options in (("seed", seed, ["url", "state"]), ("check", check, ["url", "state"]), ("backup", backup, ["url", "state"]), ("snapshot", snapshot, ["data", "out"]), ("compare", compare, ["data", "before"])):
        command = commands.add_parser(name)
        command.set_defaults(run=run)
        for option in options:
            command.add_argument("--" + option, required=True)
        if name == "check":
            command.add_argument("--write", action="store_true")
    args = parser.parse_args()
    args.run(args)


if __name__ == "__main__":
    main()
