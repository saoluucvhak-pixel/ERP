import assert from 'node:assert/strict'
import { readFileSync } from 'node:fs'
import test from 'node:test'
import { MODULES, firstTab, moduleOfScreen, tabStrip, type TabItem } from './appmodules.ts'
import { checkLinks } from './closecheck.ts'
import { QUICK_GROUPS } from './navIntents.ts'
import { SETUP_CATALOGS, SETUP_MENU, isSetupTab, stepTarget } from './setupsteps.ts'

const module = (key: string) => MODULES.find(m => m.key === key)!
const app = readFileSync(new URL('./App.tsx', import.meta.url), 'utf8')
const real = new Set([...app.matchAll(/\{ key: '([a-z]+)', label: '[^']+', el:/g)].map(m => m[1]))
const names = (items: TabItem[]) => items.map(t => ('group' in t ? `${t.group.label}: ${[...t.group.screens, ...(t.group.links ?? []).map(l => l.label)].join(', ')}` : t.screen))

test('thanh bên theo thứ tự: vận hành hằng ngày, thuế và tổng hợp, danh mục, thiết lập', () => {
  assert.deepEqual(MODULES.map(m => m.label), ['Tổng quan', 'Quỹ & Ngân hàng', 'Mua hàng', 'Bán hàng', 'Kho', 'Sản xuất', 'Tài sản, CCDC', 'Tiền lương', 'Thuế', 'Tổng hợp & Tài chính', 'Bảng dữ liệu', 'Danh mục', 'Thiết lập & Quản trị'])
  assert.deepEqual(module('money').screens, ['cash', 'bank', 'advances', 'cashcount', 'moneyforms'])
  assert.deepEqual(module('catalogs').screens, ['accounts', 'catalog', 'items', 'companybanks', 'costcenters', 'groups', 'import'])
  assert.deepEqual(module('system').screens, ['setup', 'opening', 'admin'])
})
test('mọi màn có đúng một phân hệ; chỉ các màn hai chiều mua, bán nằm ở cả Mua hàng và Bán hàng', () => {
  assert.ok(real.size > 30)
  for (const s of real) {
    const homes = MODULES.filter(m => m.screens.includes(s)).map(m => m.key)
    assert.ok(homes.length === 1 || homes.join() === 'purchase,sales', `${s}: ${homes.join()}`)
  }
  for (const m of MODULES) assert.equal(new Set(m.screens).size, m.screens.length, m.key)
})
test('mọi lối tắt trên menu, sơ đồ, nhóm tab, Thiết lập đều trỏ tới một màn có thật', () => {
  for (const m of MODULES) for (const s of [...m.screens, ...[...m.flow, ...m.reports, ...m.catalogs, ...(m.groups ?? []).flatMap(g => g.links ?? [])].map(x => x.screen)]) assert.ok(real.has(s), `${m.key}: ${s}`)
  for (const m of MODULES) for (const g of m.groups ?? []) for (const s of g.screens) assert.ok(m.screens.includes(s), `${m.key} › ${g.label}: ${s}`)
  for (const i of SETUP_MENU.flatMap(g => g.items)) assert.ok(i.screen ? real.has(i.screen) : isSetupTab(i.tab), i.label)
  for (const s of Object.values(SETUP_CATALOGS)) assert.ok(module('catalogs').screens.includes(s), s)
  assert.deepEqual([stepTarget('accounts', true), stepTarget('stock', true)].map(t => t && 'screen' in t && t.screen), ['accounts', 'items'])
  for (const k of ['roles', 'closing', 'approval', 'opening']) { const t = stepTarget(k, false); assert.ok(t && 'tab' in t && isSetupTab(t.tab), k) }
})
test('mọi phần của màn Thiết lập có mục trên danh mục dọc và ngược lại', () => {
  const drawn = [...readFileSync(new URL('./Setup.tsx', import.meta.url), 'utf8').matchAll(/\{tab === '([a-z]+)' && </g)].map(m => m[1])
  assert.deepEqual(drawn.sort(), SETUP_MENU.flatMap(g => g.items).flatMap(i => i.tab ?? []).sort())
})
test('Thêm nhanh và bảng kiểm khóa sổ dẫn tới đúng phân hệ', () => {
  for (const i of QUICK_GROUPS.flatMap(g => g.items)) assert.ok(i.kind ? module(i.kind === 'Sales' ? 'sales' : 'purchase').screens.includes(i.screen) : moduleOfScreen(i.screen), i.label)
  const at = (code: string, screen: string) => checkLinks(code, screen, { id: 'P', startDate: '2026-03-01', endDate: '2026-03-31' }).map(l => moduleOfScreen(l.screen)?.key)
  assert.deepEqual([at('BANK_UNMATCHED', 'bank'), at('LOAN_GL', 'loans'), at('VAT_OFFSET', 'vat'), at('DEPRECIATION_RUN', 'depreciation'), at('VOUCHERS_DRAFT', 'vouchers')], [['money'], ['ledger'], ['tax'], ['assets'], ['ledger']])
})
test('Mua hàng, Bán hàng: việc chính là tab trực tiếp, việc bổ sung và điều chỉnh vào nút Nghiệp vụ khác', () => {
  const all = () => true
  assert.deepEqual(names(tabStrip(module('purchase'), all)), ['procurement', 'orders', 'trade', 'arap', 'contracts', 'services', 'Nghiệp vụ khác: einvoice, discounts, paydiscount, Phân bổ chi phí mua (ở Kho)'])
  assert.deepEqual(names(tabStrip(module('sales'), all)), ['revenue', 'orders', 'trade', 'arap', 'contracts', 'services', 'Nghiệp vụ khác: einvoice, discounts, paydiscount, salesapproval, salesforms'])
  assert.deepEqual(names(tabStrip(module('purchase'), () => false)).at(-1), 'Nghiệp vụ khác: einvoice, discounts, paydiscount')
})
test('nhóm chỉ còn một màn theo quyền thì hiện thẳng thành tab; không màn nào biến mất khỏi hàng tab', () => {
  assert.deepEqual(names(tabStrip({ ...module('ledger'), screens: ['vouchers', 'equity'] }, () => true)), ['vouchers', 'equity'])
  for (const m of MODULES) assert.deepEqual(tabStrip(m, () => true).flatMap(t => ('group' in t ? t.group.screens : [t.screen])).sort(), [...m.screens].sort(), m.key)
})
test('Tổng hợp & Tài chính chia ba luồng; Tổng quan không có sơ đồ nên mở thẳng tab đầu', () => {
  assert.deepEqual([...new Set(module('ledger').flow.map(f => f.lane))], ['Chứng từ & Sổ sách', 'Vay, Vốn & Ngoại tệ', 'Khóa kỳ, BCTC & Phân tích'])
  assert.deepEqual(new Set(module('ledger').flow.map(f => f.screen)), new Set(module('ledger').screens))
  assert.deepEqual([firstTab(module('home')), firstTab(module('ledger'))], ['home', 'flow'])
})
