import assert from 'node:assert/strict'
import { readFileSync } from 'node:fs'
import test from 'node:test'
import { MODULES, moduleOfScreen, splitTabs } from './appmodules.ts'
import { SETUP_CATALOGS, stepTarget } from './setupsteps.ts'

const module = (key: string) => MODULES.find(m => m.key === key)!

test('Danh mục và Hệ thống là hai phân hệ riêng, không màn nào nằm ở cả hai', () => {
  assert.deepEqual([module('catalogs').label, module('system').label], ['Danh mục', 'Hệ thống'])
  assert.deepEqual(module('catalogs').screens, ['accounts', 'catalog', 'items', 'companybanks', 'groups', 'import'])
  assert.deepEqual(module('system').screens, ['setup', 'opening', 'admin'])
})
test('thanh bên còn 14 mục: Phân tích tài chính ở Tổng hợp, Số dư ban đầu ở Hệ thống; mỗi màn chỉ một chỗ, trừ màn chung mua – bán', () => {
  assert.equal(MODULES.length, 14)
  assert.ok(!MODULES.some(m => m.key === 'analysis' || m.key === 'opening'))
  assert.deepEqual([moduleOfScreen('analysis')?.key, moduleOfScreen('opening')?.key, moduleOfScreen('reports')?.key], ['ledger', 'system', 'ledger'])
  const both = module('purchase').screens.filter(s => module('sales').screens.includes(s)), all = MODULES.flatMap(m => m.screens).filter(s => !both.includes(s))
  assert.equal(new Set(all).size, all.length)
})
test('hàng tab mua, bán chỉ giữ nghiệp vụ chính; phần còn lại ở Nghiệp vụ khác, không mất màn nào', () => {
  assert.deepEqual(splitTabs(module('purchase')), { main: ['procurement', 'contracts', 'orders', 'services', 'trade', 'arap'], more: ['einvoice', 'discounts', 'paydiscount'] })
  assert.deepEqual(splitTabs(module('sales')), { main: ['revenue', 'contracts', 'orders', 'services', 'trade', 'arap'], more: ['einvoice', 'salesapproval', 'discounts', 'paydiscount'] })
  for (const m of MODULES) { const t = splitTabs(m); assert.deepEqual([...t.main, ...t.more].sort(), [...m.screens].sort(), m.key); for (const s of m.more ?? []) assert.ok(m.screens.includes(s), s) }
  assert.deepEqual(splitTabs({ screens: ['orders'], more: ['einvoice'] }).more, [], 'không có quyền mở màn nào trong nhóm thì không có nút')
})
test('mọi lối tắt trên menu và sơ đồ đều trỏ tới một màn có thật; chỗ cũ trong Thiết lập trỏ sang phân hệ Danh mục', () => {
  const real = new Set([...readFileSync(new URL('./App.tsx', import.meta.url), 'utf8').matchAll(/\{ key: '([a-z]+)', label: '[^']+', el:/g)].map(m => m[1]))
  assert.ok(real.size > 30)
  for (const m of MODULES) for (const s of [...m.screens, ...[...m.flow, ...m.reports, ...m.catalogs].map(x => x.screen)]) assert.ok(real.has(s), `${m.key}: ${s}`)
  for (const s of Object.values(SETUP_CATALOGS)) assert.ok(module('catalogs').screens.includes(s), s)
  assert.deepEqual([stepTarget('accounts', true), stepTarget('stock', true)].map(t => t && 'screen' in t && t.screen), ['accounts', 'items'])
})
