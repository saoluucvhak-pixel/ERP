/** Khóa xác thực chia nhóm 4 ký tự để gõ tay vào điện thoại. */
export const groupSecret = (secret: string) => secret.replace(/(.{4})(?=.)/g, '$1 ')
