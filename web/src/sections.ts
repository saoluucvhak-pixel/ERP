/**
 * Cuộn tới khối `data-section` của màn vừa mở. Các khối phía trên còn tải số liệu nên vị trí đổi vài lần: bám theo trong chốc lát,
 * dừng ngay khi người dùng tự cuộn, bấm hoặc gõ.
 */
export function followSection(name: string): () => void {
  const go = () => document.querySelector(`.main [data-section="${name}"]`)?.scrollIntoView({ block: 'start' })
  const watch = new MutationObserver(go), hands = ['wheel', 'touchstart', 'mousedown', 'keydown'] as const
  const stop = () => { watch.disconnect(); clearTimeout(timer); for (const e of hands) window.removeEventListener(e, stop) }
  const timer = setTimeout(stop, 4000)
  watch.observe(document.body, { childList: true, subtree: true })
  for (const e of hands) window.addEventListener(e, stop)
  go()
  return stop
}
