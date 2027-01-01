import { get } from './api'
import { loadEveryPage as collect } from './exportfile'

export const readVersion = async () => (await get<{ version: string }>('/exports/version')).version

/** Kiểm tra mốc trước và sau cả lượt đọc, kể cả khi dữ liệu đổi rồi trở về giá trị cũ. */
export function loadEveryPage<T>(page: (skip: number, take: number) => Promise<{ items: T[]; total: number }>, key: (row: T) => string, options: { size?: number; expected?: number } = {}) {
  return collect(page, key, { ...options, version: readVersion })
}
