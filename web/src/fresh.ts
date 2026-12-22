import { useCallback, useLayoutEffect, useState } from 'react'

/** Lần tải đã bị thay thế (người dùng đổi điều kiện hoặc tải lại): bỏ im lặng, không hiện như lỗi. */
export class Superseded extends Error {
  constructor() { super('Kết quả của điều kiện cũ đã bị bỏ.'); this.name = 'Superseded' }
}
export const isSuperseded = (e: unknown) => e instanceof Superseded

/**
 * Cửa nhận kết quả theo bộ điều kiện: mỗi lần đổi khóa hoặc gọi tải mới thì mọi phản hồi trước đó mất hiệu lực,
 * kể cả khi người dùng đổi A → B rồi quay lại A trong lúc phản hồi A cũ còn trên đường về.
 */
export class ResultGate {
  private generation = 0
  private key: string
  constructor(key: string) { this.key = key }
  touch(key: string) { if (key !== this.key) { this.key = key; this.generation++ } }
  async load<T>(fetcher: () => Promise<T>): Promise<T> {
    const mine = ++this.generation
    try {
      const value = await fetcher()
      if (mine !== this.generation) throw new Superseded()
      return value
    } catch (e) { throw mine === this.generation ? e : new Superseded() }
  }
}

/**
 * Số liệu đã tải gắn chặt với bộ điều kiện (khóa) đang hiện trên màn: đổi bất kỳ điều kiện nào thì `value` thành null ngay trong lần dựng đó,
 * nên bảng, tổng, xuất Excel, in và các nút thao tác không bao giờ dùng số của điều kiện cũ. Tải lại cùng điều kiện thì giữ số cũ trên màn
 * (đỡ nhảy trang) nhưng `ready` = false cho tới khi có số mới; tải lỗi thì bỏ luôn số cũ.
 */
export function useFresh<T>(key: string) {
  const [state, setState] = useState<{ key: string; value: T | null; loading: boolean }>({ key, value: null, loading: false })
  if (state.key !== key) setState({ key, value: null, loading: false })
  const [gate] = useState(() => new ResultGate(key))
  useLayoutEffect(() => { gate.touch(key) }, [gate, key])
  const load = useCallback(async (fetcher: () => Promise<T>): Promise<T | undefined> => {
    setState(s => ({ ...s, loading: true }))
    try {
      const value = await gate.load(fetcher)
      setState(s => ({ ...s, value, loading: false }))
      return value
    } catch (e) {
      if (isSuperseded(e)) return undefined
      setState(s => ({ ...s, value: null, loading: false }))
      throw e
    }
  }, [gate])
  const clear = useCallback(() => { gate.touch('\u0000cleared'); gate.touch(key); setState({ key, value: null, loading: false }) }, [gate, key])
  const value = state.key === key ? state.value : null
  return { value, ready: value !== null && !state.loading, load, clear }
}

/** Chạy `reset` ngay trong lần dựng mà khóa đổi (trước khi vẽ), để lựa chọn / bản nháp phụ thuộc không tồn tại dưới điều kiện mới. */
export function useResetOnChange(key: string, reset: () => void) {
  const [seen, setSeen] = useState(key)
  if (seen !== key) { setSeen(key); reset() }
}
