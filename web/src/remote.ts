export type RemoteMode = 'Machine' | 'Lan' | 'Internet'
export type CertificateKind = 'None' | 'File' | 'LetsEncrypt'
export interface RemoteForm { mode: RemoteMode; address: string; port: string; certificate: CertificateKind; email: string; agreeTerms: boolean }
export interface RemoteSettings { mode: RemoteMode; address: string | null; port: number; certificate: CertificateKind; email: string | null }

export const LAN_PORT = '5090'

export function remoteForm(s: RemoteSettings): RemoteForm {
  return { mode: s.mode, address: s.address ?? '', port: String(s.port), certificate: s.certificate, email: s.email ?? '', agreeTerms: false }
}

/** Đổi phạm vi thì đổi theo loại chứng chỉ và cổng hợp với phạm vi đó; địa chỉ đã gõ giữ lại. */
export function withMode(f: RemoteForm, mode: RemoteMode): RemoteForm {
  if (mode === f.mode) return f
  if (mode === 'Internet') return { ...f, mode, certificate: f.certificate === 'None' ? 'LetsEncrypt' : f.certificate, port: '443' }
  if (mode === 'Lan') return { ...f, mode, certificate: 'None', port: LAN_PORT }
  return { ...f, mode }
}

/** Còn thiếu gì trước khi gửi; null = đủ. Máy chủ vẫn kiểm lại tất cả. */
export function remoteMissing(f: RemoteForm): string | null {
  if (f.mode === 'Machine') return null
  if (f.certificate !== 'None' && !f.address.trim()) return 'Nhập tên miền hoặc địa chỉ IP tĩnh.'
  if (!/^\d{1,5}$/.test(f.port.trim())) return 'Cổng là số từ 1 đến 65535.'
  if (f.certificate === 'LetsEncrypt' && !f.agreeTerms) return "Đánh dấu đồng ý điều khoản của Let's Encrypt."
  return null
}

export const remoteBody = (f: RemoteForm, acceptPlainHttp = false) => f.mode === 'Machine' ? { mode: f.mode }
  : { mode: f.mode, address: f.address.trim() || null, port: Number(f.port), certificate: f.certificate, email: f.email.trim() || null, agreeTerms: f.agreeTerms, acceptPlainHttp }

/** Các cổng phải mở trên tường lửa của máy và chuyển trên router. */
export const portsToOpen = (f: Pick<RemoteForm, 'mode' | 'port'>, httpPort: number): number[] =>
  f.mode === 'Internet' ? [...new Set([httpPort, Number(f.port)])] : f.mode === 'Lan' ? [Number(f.port)] : []

export const firewallCommand = (ports: number[]) => `netsh advfirewall firewall add rule name="ERP" dir=in action=allow protocol=TCP localport=${ports.join(',')}`

/** Tên miền đang trỏ đi đâu, nói để người dùng tự so với IP tĩnh của mình. */
export const resolvedText = (address: string, resolved: string[]) => resolved.length === 0
  ? `Tên miền ${address} chưa trỏ về đâu. Vào nơi mua tên miền, thêm bản ghi A trỏ về địa chỉ IP tĩnh của công ty.`
  : `Tên miền ${address} đang trỏ về ${resolved.join(', ')}. Số này phải đúng địa chỉ IP tĩnh nhà mạng cấp.`

export function base64(bytes: Uint8Array): string {
  let s = ''
  for (let i = 0; i < bytes.length; i += 8192) s += String.fromCharCode(...bytes.subarray(i, i + 8192))
  return btoa(s)
}

export type RunMode = 'WindowsService' | 'UserSession'
export const runModeText = (mode: RunMode) => mode === 'WindowsService' ? 'Dịch vụ Windows, tự chạy khi bật máy' : 'Theo phiên người dùng, chỉ chạy khi có người đăng nhập máy và mở phần mềm'

/** Mở ra internet mà máy khởi động lại lúc vắng người thì từ xa không ai vào được. */
export const needsService = (mode: RemoteMode, run: RunMode) => mode === 'Internet' && run !== 'WindowsService'
