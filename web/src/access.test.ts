import assert from 'node:assert/strict'
import test from 'node:test'
import { effectivePermissions, grantEffect, revokeEffect } from './access.ts'

const catalog = [{ key: 'g', label: 'Tổng hợp', permissions: [{ code: 'v', label: 'Xem' }, { code: 'a', label: 'Duyệt' }] }, { key: 's', label: 'Kho', permissions: [{ code: 'k', label: 'Phiếu kho' }] }]
const roles = [{ code: 'R1', name: 'Kho', permissions: ['v', 'k'] }, { code: 'R2', name: 'Duyệt', permissions: ['v', 'a'] }]
const g = (companyId: string, roleCode: string) => ({ companyId, companyCode: companyId, roleCode, roleName: roleCode })

test('quyền thực tế gộp theo công ty và ghi vai trò cấp', () => {
  const r = effectivePermissions([g('A', 'R1'), g('A', 'R2'), g('B', 'R1')], 'A', roles, catalog)
  assert.deepEqual(r[0].permissions[0].from, ['Kho', 'Duyệt'])
  assert.deepEqual(effectivePermissions([g('A', 'R2'), g('B', 'R1')], 'B', roles, catalog).flatMap(m => m.permissions.map(p => p.code)), ['v', 'k'])
})
test('thu hồi: quyền còn từ vai trò khác được nêu riêng, công ty khác không tính', () => {
  assert.deepEqual(revokeEffect([g('A', 'R1'), g('A', 'R2'), g('B', 'R1')], g('A', 'R1'), roles, catalog), { lost: ['Phiếu kho'], kept: ['Xem'] })
  assert.deepEqual(revokeEffect([g('A', 'R1'), g('B', 'R2')], g('A', 'R1'), roles, catalog), { lost: ['Xem', 'Phiếu kho'], kept: [] })
})
test('cấp thêm: chỉ nêu quyền chưa có', () => assert.deepEqual(grantEffect([g('A', 'R1')], 'A', 'R2', roles, catalog), ['Duyệt']))
