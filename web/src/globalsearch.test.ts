import test from 'node:test'
import assert from 'node:assert/strict'
import { readFileSync, readdirSync } from 'node:fs'
import { MODULES } from './appmodules.ts'
import { fold } from './filter.ts'
import { QUICK_GROUPS } from './navIntents.ts'
import { familyOf, formsOf, latestForms, yearToDate, type FormRef } from './reportpick.ts'
import { CATALOG, allowed, keepRecent, moduleLabel, recentIds, search, withForms, type SearchItem } from './searchcatalog.ts'
import { searchKey } from './shortcuts.ts'

const SRC = new URL('.', import.meta.url)
const source = readdirSync(SRC).filter(f => f.endsWith('.tsx')).map(f => ({ f, text: readFileSync(new URL(f, SRC), 'utf8') }))
const first = (q: string, items: readonly SearchItem[] = CATALOG) => search(items, q)[0]?.id
const can = (...have: string[]) => (p: string) => have.includes(p)
const seen = (has: (p: string) => boolean, admin = false) => CATALOG.filter(i => allowed(i, has, admin))
const form = (code: string, version = 1, status = 'Verified'): FormRef => ({ id: `${code}-${version}`, code, version, name: `Mẫu ${code}`, status })

test('chữ viết tắt kế toán đưa đúng mục lên đầu', () => {
  const want: Record<string, string> = {
    pt: 'pt', pc: 'pc', bn: 'bn', bc: 'bc', nkc: 'nkc', cdps: 'cdps', b01: 'b01', 'B01-DN': 'b01', b02: 'b02', kqkd: 'b02', b03: 'b03', lctt: 'b03', b09: 'b09', 4212: 'lai-lo', 'chuyen lai lo': 'lai-lo',
    gtgt: 'vat', vat: 'vat', nxt: 'nxt', pnk: 'pn', pxk: 'px', lsx: 'lsx', unc: 'unc', hddt: 'hddt', sddk: 'sddk', '01/GTGT': 'tk-gtgt', '03/TNDN': 'tk-tndn', '05/TNCN': 'tk-tncn', bdmt: 'bdmt', s21: 'so-ts', s34: 'vay-bk', 'phân bổ 627': 'pb-627', 'đăng kiểm': 'kd-ts', 'bảo hiểm tài sản': 'bh-ts', 'nâng cấp tài sản': 'nc-ts', 'tạm dừng khấu hao': 'td-ts', 'khấu hao tính thuế': 'kh-thue', 'đại tu': 'cp-sua', dcdl: 'dc-lien-ph', 'doi chieu': 'dc-lien-ph', 'ra soat': 'dc-lien-ph', 'doi chieu lien man hinh': 'dc-lien-ph', 'Đối chiếu & Rà soát dữ liệu liên màn hình': 'dc-lien-ph', tscd: 'ts', ccdc: 'ccdc', cptt: 'cptt', 'doi mat khau': 'mat-khau',
  }
  for (const [q, id] of Object.entries(want)) assert.equal(first(q), id, `gõ "${q}"`)
})

test('gõ có dấu, không dấu, chữ hoa cho cùng kết quả', () => {
  for (const [q, id] of [['Phiếu chi', 'pc'], ['sổ cái', 'socai'], ['Bảng cân đối kế toán', 'b01'], ['Đơn bán hàng', 'dbh'], ['Sao lưu', 'sao-luu'], ['thẻ kho', 'thekho']]) {
    assert.equal(first(q), id, q); assert.equal(first(fold(q)), id, fold(q)); assert.equal(first(q.toUpperCase()), id, q.toUpperCase())
  }
})

test('nhãn chính đứng trên mục chỉ khớp ở từ khóa, khớp giữa từ đứng cuối; gõ dở vẫn ra', () => {
  const item = (id: string, label: string, keywords: string[] = []): SearchItem => ({ id, group: 'report', label, screen: 'tb', keywords })
  const list = [item('trong', 'Xem báo cáokho'), item('tu-khoa', 'Việc khác', ['nói về kho hàng']), item('nhan', 'Thẻ kho'), item('dau', 'Kho hàng'), item('dung', 'Kho')]
  assert.deepEqual(search(list, 'kho').map(i => i.id), ['dung', 'dau', 'nhan', 'tu-khoa', 'trong'])
  assert.equal(first('phieu ch'), 'pc'); assert.equal(first('nhat ky ch'), 'nkc')
  assert.ok(search(CATALOG, 'hang mua tra lai').some(i => i.id === 'dcm'))
})

test('ô trống, chỉ có ký hiệu hoặc chữ lạ thì không có kết quả', () => {
  for (const q of ['', '   ', '/', '--', 'zzzz']) assert.deepEqual(search(CATALOG, q), [])
})

test('lọc quyền: nhập liệu cần quyền lập, báo cáo cần quyền mở màn, lương và thuế TNCN cần quyền xem dữ liệu nhạy cảm', () => {
  const viewer = seen(can('voucher.view', 'report.view')).map(i => i.id)
  for (const id of ['pt', 'mh', 'pn', 'gj', 'gt-ts', 'lsx']) assert.ok(!viewer.includes(id), id)
  for (const id of ['socai', 'cdps', 'b01', 'tk']) assert.ok(viewer.includes(id), id)
  for (const has of [can('voucher.view', 'report.view', 'data.import', 'data.export'), () => true]) {
    const sensitive = seen(has, true).filter(i => i.screen === 'payroll' || /TNCN|lương/i.test(i.label)).map(i => i.id)
    assert.equal(sensitive.length > 0, has('sensitive.view'), sensitive.join())
  }
  const cashier = seen(can('voucher.view', 'cash.document')).map(i => i.id)
  assert.ok(cashier.includes('pt') && cashier.includes('tu') && !cashier.includes('mh') && !cashier.includes('b01') && !cashier.includes('gt-ts'))
  assert.ok(!seen(can('voucher.view', 'stock.document')).some(i => i.id === 'thekho'), 'thẻ kho cần quyền xem báo cáo')
  assert.deepEqual(seen(() => false).map(i => i.id), ['mat-khau', 'ma-xac-thuc'], 'chưa có quyền nào thì chỉ còn đổi mật khẩu và mã xác thực của mình')
  assert.ok(!seen(() => true).some(i => i.id === 'sao-luu') && seen(() => true, true).some(i => i.id === 'sao-luu'), 'sao lưu chỉ quản trị hệ thống thấy')
})

test('mã quyền trong chỉ mục là mã có thật', () => {
  const known = readFileSync(new URL('../../src/Hak.Domain/Security/Security.cs', SRC), 'utf8')
  for (const p of new Set(CATALOG.flatMap(i => i.needs ?? []))) assert.ok(known.includes(`"${p}"`), p)
})

test('chỉ mục phủ đủ Thêm nhanh, mọi màn của phân hệ, mọi báo cáo và khóa không trùng', () => {
  assert.equal(new Set(CATALOG.map(i => i.id)).size, CATALOG.length)
  const within = (part: unknown, whole: unknown) => Object.entries(part ?? {}).every(([k, v]) => (whole as Record<string, unknown> | undefined)?.[k] === v)
  for (const q of QUICK_GROUPS.flatMap(g => g.items)) assert.ok(CATALOG.some(i => i.group === 'entry' && i.screen === q.screen && i.kind === q.kind && within(q.intent, i.intent)), `Thêm nhanh: ${q.label}`)
  const TWO_WAY = new Set(MODULES.find(m => m.key === 'purchase')!.screens.filter(s => MODULES.find(m => m.key === 'sales')!.screens.includes(s)))
  for (const m of MODULES) {
    const kind = m.key === 'sales' ? 'Sales' : m.key === 'purchase' ? 'Purchase' : undefined
    for (const s of m.screens) assert.ok(CATALOG.some(i => i.screen === s && (!kind || i.kind === kind)), `màn ${s} của ${m.label}`)
    for (const r of m.reports) {
      const hit = search(CATALOG, r.label).find(i => i.screen === r.screen)
      assert.ok(hit, `báo cáo "${r.label}" của ${m.label}`)
    }
  }
  for (const i of CATALOG) {
    assert.ok(moduleLabel(i), i.id)
    assert.equal(!!i.kind, TWO_WAY.has(i.screen) || ['procurement', 'revenue', 'salesapproval', 'salesforms'].includes(i.screen), `${i.id}: màn theo chiều mua, bán phải khai kind`)
  }
})

test('khối, tab và biểu mẫu mở sẵn mà chỉ mục trỏ tới có trong mã nguồn', () => {
  const code = readdirSync(SRC).filter(f => /\.tsx?$/.test(f) && !f.endsWith('.test.ts') && f !== 'searchcatalog.ts').map(f => readFileSync(new URL(f, SRC), 'utf8')).join('\n')
  const app = source.find(s => s.f === 'App.tsx')!.text
  for (const i of CATALOG) {
    assert.ok(app.includes(`{ key: '${i.screen}'`), `${i.id}: màn ${i.screen}`)
    if (i.intent?.section) assert.ok(code.includes(`data-section="${i.intent.section}"`), `${i.id}: khối ${i.intent.section}`)
    for (const tab of [i.intent?.tab, i.intent?.setupTab, i.intent?.stockTab]) if (tab) assert.ok(code.includes(`'${tab}'`), `${i.id}: tab ${tab}`)
  }
})

test('hộp tìm kiếm và chỉ mục không bị nạp tĩnh vào gói tải lần đầu', () => {
  for (const f of readdirSync(SRC).filter(f => /\.tsx?$/.test(f) && !f.endsWith('.test.ts') && f !== 'GlobalSearchModal.tsx'))
    assert.doesNotMatch(readFileSync(new URL(f, SRC), 'utf8'), /from '\.\/(GlobalSearchModal|searchcatalog)(\.ts)?'/, f)
})

test('mẫu của công ty thay mục chung cùng họ; chưa tải được thì giữ mục chung', () => {
  assert.deepEqual(withForms([]).map(i => i.id), CATALOG.map(i => i.id))
  const items = withForms([form('B01-DN', 1), form('B01-DN', 2), form('B02-DN', 1, 'Draft'), form('QT-01')])
  assert.equal(first('b01', items), 'form:B01-DN'); assert.equal(first('kqkd', items), 'form:B02-DN'); assert.equal(first('b03', items), 'b03'); assert.equal(first('qt 01', items), 'form:QT-01')
  assert.ok(!items.some(i => i.id === 'b01'))
  assert.equal(items.find(i => i.id === 'form:B01-DN')!.intent!.report!.definitionId, 'B01-DN-2')
  assert.equal(items.find(i => i.id === 'form:B02-DN')!.note, 'Mẫu chưa xác minh')
  // Có cả mẫu giữa niên độ, mẫu gián tiếp: gõ "b01", "b03" vẫn ra mẫu năm trước.
  const many = withForms(['B01A-DN', 'B01-DN', 'B03-DN-GT', 'B03-DN', 'B01-DNKLT'].map(c => form(c)))
  assert.equal(first('b01', many), 'form:B01-DN'); assert.equal(first('b03', many), 'form:B03-DN'); assert.equal(first('b01a', many), 'form:B01A-DN')
})

test('chọn bản mẫu: ưu tiên bản đã xác minh mới nhất, nhiều chế độ thì không đoán', () => {
  assert.equal(latestForms([form('B01-DN', 1), form('B01-DN', 3, 'Draft'), form('B01-DN', 2)])[0].version, 2)
  assert.equal(latestForms([form('X', 1, 'Draft'), form('X', 2, 'Draft')])[0].version, 2)
  assert.deepEqual(['B01-DN', 'B01A-DN', 'B03-DN-GT', 'B01B-DNN', 'B01-DNKLT', 'QT-01'].map(familyOf), ['B01', 'B01', 'B03', 'B01', null, null])
  assert.deepEqual(formsOf([form('B01A-DN'), form('B01-DN')], 'B01').map(d => d.code), ['B01-DN'])
  assert.deepEqual(formsOf([form('B01A-DNN'), form('B01B-DNN')], 'B01').map(d => d.code), ['B01A-DNN', 'B01B-DNN'])
  const p = yearToDate('x'); assert.match(p.from, /^\d{4}-01-01$/); assert.equal(p.from.slice(0, 4), p.to.slice(0, 4))
})

test('mở gần đây: riêng từng công ty, mới nhất trước, không trùng, tối đa 6; dữ liệu hỏng không làm lỗi', () => {
  const data = new Map<string, string>(), store = { getItem: (k: string) => data.get(k) ?? null, setItem: (k: string, v: string) => void data.set(k, v) }
  for (const id of ['a', 'b', 'c', 'd', 'e', 'f', 'g', 'c']) keepRecent(store, 'ct1', id)
  assert.deepEqual(recentIds(store, 'ct1'), ['c', 'g', 'f', 'e', 'd', 'b']); assert.deepEqual(recentIds(store, 'ct2'), [])
  for (const bad of ['{', '5', '{"a":1}', 'null']) { data.set('hak.search.recent.ct1', bad); assert.deepEqual(recentIds(store, 'ct1'), []) }
  const blocked = { getItem: () => { throw new Error('chặn') }, setItem: () => { throw new Error('chặn') } }
  assert.deepEqual(recentIds(blocked, 'x'), []); assert.doesNotThrow(() => keepRecent(blocked, 'x', 'a'))
})

test('phím mở: Ctrl+K, Cmd+K luôn chặn trình duyệt; "/" chỉ mở khi không gõ chữ; bộ gõ và hộp thoại khác thì không mở', () => {
  const both = { take: true, act: true }, hold = { take: true, act: false }, none = { take: false, act: false }
  assert.deepEqual(searchKey({ key: 'k', ctrlKey: true }, true, false), both); assert.deepEqual(searchKey({ key: 'K', metaKey: true }, false, false), both)
  assert.deepEqual(searchKey({ key: 'k', ctrlKey: true }, false, true), hold); assert.deepEqual(searchKey({ key: 'k', ctrlKey: true, isComposing: true }, true, false), hold)
  assert.deepEqual(searchKey({ key: 'k' }, false, false), none); assert.deepEqual(searchKey({ key: 'k', ctrlKey: true, altKey: true }, false, false), none)
  assert.deepEqual(searchKey({ key: '/' }, false, false), both)
  assert.deepEqual(searchKey({ key: '/' }, true, false), none); assert.deepEqual(searchKey({ key: '/' }, false, true), none); assert.deepEqual(searchKey({ key: '/', isComposing: true }, false, false), none)
})

test('cụm trong ngoặc kép giữ thứ tự và nằm gọn trong một tên hoặc từ khóa', () => {
  assert.equal(first('"thu phiếu"'), undefined, '"thu phiếu" không phải Phiếu thu')
  assert.equal(first('"phiếu thu"'), 'pt')
  assert.equal(first('"phieu thu"'), 'pt')
  assert.equal(first('thu phieu'), 'pt', 'không có ngoặc kép thì vẫn là nhiều từ')
})
