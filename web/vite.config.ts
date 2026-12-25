import react from '@vitejs/plugin-react'
import { defineConfig, type Plugin } from 'vite'

/** Vite chỉ cảnh báo khi gói quá lớn; ở đây dừng hẳn để gói chính không âm thầm phình lại. */
const CHUNK_LIMIT_KB = 500
const chunkBudget: Plugin = {
  name: 'hak-chunk-budget',
  apply: 'build',
  generateBundle(_, bundle) {
    for (const c of Object.values(bundle)) {
      const kb = c.type === 'chunk' ? new TextEncoder().encode(c.code).length / 1000 : 0
      if (kb > CHUNK_LIMIT_KB) this.error(`Gói ${c.fileName} nặng ${kb.toFixed(0)} kB, vượt ${CHUNK_LIMIT_KB} kB. Tải màn mới bằng lazy() thay vì import thẳng vào App.`)
    }
  },
}

// API runs locally (Hak.Api). In the packaged Tauri app the base URL and token come from the shell instead.
export default defineConfig({
  plugins: [react(), chunkBudget],
  // React đứng riêng: ít đổi giữa các bản nên trình duyệt giữ lại được, và gói chính chỉ còn mã của ứng dụng.
  build: { rolldownOptions: { output: { codeSplitting: { groups: [{ name: 'react', test: /node_modules[\\/](react|react-dom|scheduler)[\\/]/ }] } } } },
  server: {
    port: Number(process.env.HAK_WEB_PORT ?? 5173),
    proxy: { '/api': process.env.HAK_API_ORIGIN ?? 'http://127.0.0.1:5080' },   // HAK_* chỉ dùng cho test e2e (cổng riêng)
  },
})
