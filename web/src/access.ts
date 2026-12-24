export interface PermissionModule { key: string; label: string; permissions: { code: string; label: string }[] }
export interface RoleInfo { code: string; name: string; permissions: string[] }
export interface GrantInfo { companyId: string; companyCode: string; roleCode: string; roleName: string }
export interface EffectiveModule { key: string; label: string; permissions: { code: string; label: string; from: string[] }[] }

/** Quyền thực tế của một người tại một công ty: gộp mọi vai trò, mỗi quyền ghi rõ vai trò nào cấp. Bỏ phân hệ không có quyền. */
export function effectivePermissions(grants: GrantInfo[], companyId: string, roles: RoleInfo[], catalog: PermissionModule[]): EffectiveModule[] {
  const held = grants.filter(g => g.companyId === companyId).map(g => roles.find(r => r.code === g.roleCode)).filter(r => r !== undefined)
  return catalog.map(m => ({ key: m.key, label: m.label, permissions: m.permissions.map(p => ({ ...p, from: held.filter(r => r.permissions.includes(p.code)).map(r => r.name) })).filter(p => p.from.length > 0) }))
    .filter(m => m.permissions.length > 0)
}

/** Thu hồi một vai trò thì mất quyền nào và còn quyền nào nhờ vai trò khác (tên hiển thị). */
export function revokeEffect(grants: GrantInfo[], target: GrantInfo, roles: RoleInfo[], catalog: PermissionModule[]): { lost: string[]; kept: string[] } {
  const given = new Set(roles.find(r => r.code === target.roleCode)?.permissions ?? [])
  const rest = effectivePermissions(grants.filter(g => !(g.companyId === target.companyId && g.roleCode === target.roleCode)), target.companyId, roles, catalog)
  const still = new Set(rest.flatMap(m => m.permissions.map(p => p.code)))
  const labels = catalog.flatMap(m => m.permissions).filter(p => given.has(p.code))
  return { lost: labels.filter(p => !still.has(p.code)).map(p => p.label), kept: labels.filter(p => still.has(p.code)).map(p => p.label) }
}

/** Cấp thêm một vai trò thì có thêm quyền nào (tên hiển thị). */
export function grantEffect(grants: GrantInfo[], companyId: string, roleCode: string, roles: RoleInfo[], catalog: PermissionModule[]): string[] {
  const now = new Set(effectivePermissions(grants, companyId, roles, catalog).flatMap(m => m.permissions.map(p => p.code)))
  const added = new Set(roles.find(r => r.code === roleCode)?.permissions ?? [])
  return catalog.flatMap(m => m.permissions).filter(p => added.has(p.code) && !now.has(p.code)).map(p => p.label)
}

/** Vai trò có sẵn: chỉ xem, không sửa. Muốn khác thì tạo vai trò riêng (có thể lấy một vai trò có sẵn làm mẫu). */
export const DEFAULT_ROLES = ['ADMIN', 'CHIEF_ACCOUNTANT', 'GL_ACCOUNTANT', 'ACCOUNTANT', 'ARAP_ACCOUNTANT', 'BANK_ACCOUNTANT',
  'INVENTORY_ACCOUNTANT', 'CASHIER', 'APPROVER', 'DIRECTOR', 'INTERNAL_AUDITOR']
