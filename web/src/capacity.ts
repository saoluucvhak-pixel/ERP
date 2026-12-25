import { parseMoney } from './money.ts'

export interface CapacityInput { fixedOverhead: string; capacityPercent: string | null; normalOutput: string | null }

/** Đọc ba ô công suất của màn tính giá thành. null = đủ công suất, không tách chi phí. Ô gõ sai báo lỗi, không lặng lẽ coi là 100%. */
export function readCapacity(basis: 'percent' | 'output', capacity: string, fixed: string): CapacityInput | null {
  const cost = fixed.trim() ? parseMoney(fixed) : '0', level = capacity.trim() ? parseMoney(capacity) : basis === 'percent' ? '100' : null
  if (cost == null) throw new Error('Chi phí chung cố định không hợp lệ.')
  if (level == null) throw new Error(basis === 'percent' ? 'Công suất thực tế không hợp lệ.' : 'Nhập sản lượng ở công suất bình thường.')
  if (Number(cost) === 0 && basis === 'percent' && Number(level) >= 100) return null
  return { fixedOverhead: cost, capacityPercent: basis === 'percent' ? level : null, normalOutput: basis === 'output' ? level : null }
}
