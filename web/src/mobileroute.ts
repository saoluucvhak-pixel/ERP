export const mobileCode = () => { const m = /^#\/m\/a\/([^/?#]+)/.exec(window.location.hash); try { return m ? decodeURIComponent(m[1]) : null } catch { return m?.[1] ?? null } }

export const isMobileRoute = () => window.location.hash.startsWith('#/m')
