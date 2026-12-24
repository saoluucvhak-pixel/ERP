/** Tài khoản có trong nguồn của một chỉ tiêu ("111", "511 / 131", "[Cuối năm] 214", "112 (BP, BR)"); nguồn khác tài khoản (hằng số, mã luồng tiền) trả rỗng. */
export function sourceAccounts<T extends { code: string }>(source: string, byCode: Map<string, T>): T[] {
  const bare = source.replace(/^\[[^\]]*\]\s*/, '').replace(/\s*\([^)]*\)\s*$/, '')
  return bare.split(' / ').map(c => byCode.get(c.trim())).filter((a): a is T => !!a)
}
