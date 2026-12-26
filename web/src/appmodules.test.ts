import assert from 'node:assert/strict'
import { readFileSync } from 'node:fs'
import test from 'node:test'
import { MODULES } from './appmodules.ts'
import { SETUP_CATALOGS, stepTarget } from './setupsteps.ts'

const module = (key: string) => MODULES.find(m => m.key === key)!

test('Danh mục và Hệ thống là hai phân hệ riêng, không màn nào nằm ở cả hai', () => {
  assert.deepEqual([module('catalogs').label, module('system').label], ['Danh mục', 'Hệ thống'])
  assert.deepEqual(module('catalogs').screens, ['accounts', 'catalog', 'items', 'companybanks', 'groups', 'import'])
  assert.deepEqual(module('system').screens, ['setup', 'admin'])
})
test('mọi lối tắt trên menu và sơ đồ đều trỏ tới một màn có thật; chỗ cũ trong Thiết lập trỏ sang phân hệ Danh mục', () => {
  const real = new Set([...readFileSync(new URL('./App.tsx', import.meta.url), 'utf8').matchAll(/\{ key: '([a-z]+)', label: '[^']+', el:/g)].map(m => m[1]))
  assert.ok(real.size > 30)
  for (const m of MODULES) for (const s of [...m.screens, ...[...m.flow, ...m.reports, ...m.catalogs].map(x => x.screen)]) assert.ok(real.has(s), `${m.key}: ${s}`)
  for (const s of Object.values(SETUP_CATALOGS)) assert.ok(module('catalogs').screens.includes(s), s)
  assert.deepEqual([stepTarget('accounts', true), stepTarget('stock', true)].map(t => t && 'screen' in t && t.screen), ['accounts', 'items'])
})
