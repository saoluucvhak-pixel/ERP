import type { Account } from './api.ts'

/** Tài khoản xếp theo cây, tài khoản con thụt vào dưới tài khoản cha. */
export function accountTree(accounts: Account[], keep: string) {
  const byId = new Map(accounts.map(a => [a.id, a]))
  const depth = (a: Account) => { let n = 0, p = a.parentId; while (p && byId.has(p)) { n++; p = byId.get(p)!.parentId } return n }
  return accounts.filter(a => a.isActive || a.id === keep).map(a => ({ id: a.id, code: a.code, name: a.name, label: `${'\u00a0\u00a0'.repeat(depth(a))}${a.code} – ${a.name}` }))
}
