/** Nối một trang vào danh sách đã tải: giữ thứ tự, không lặp dòng, dòng có ở cả hai thì lấy bản vừa tải. */
export function mergeById<T extends { id: string }>(list: T[], next: T[]): T[] {
  const fresh = new Map(next.map(x => [x.id, x])), seen = new Set(list.map(x => x.id))
  return [...list.map(x => fresh.get(x.id) ?? x), ...next.filter(x => !seen.has(x.id))]
}
