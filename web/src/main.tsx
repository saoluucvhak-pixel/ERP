import { StrictMode } from 'react'
import { createRoot } from 'react-dom/client'
import './index.css'
import './print.css'
import './themes.css'
import App from './App.tsx'
import { ErrorBoundary } from './common.tsx'
import { UpdateBanner } from './UpdateBanner.tsx'
import { watchServiceWorker } from './appbuild.ts'
import { startTheme } from './theme.ts'

startTheme()

createRoot(document.getElementById('root')!).render(
  <StrictMode>
    <ErrorBoundary>
      <App />
    </ErrorBoundary>
    <UpdateBanner />
  </StrictMode>,
)

// Ứng dụng cài được lên điện thoại (PWA): trình duyệt chỉ cho đăng ký service worker ở HTTPS hoặc localhost; bản chạy thử (vite dev) không đăng ký để khỏi lưu đệm.
if (import.meta.env.PROD && 'serviceWorker' in navigator && window.isSecureContext) {
  navigator.serviceWorker.register('/sw.js').then(reg => watchServiceWorker(reg, navigator.serviceWorker)).catch(() => undefined)
}
