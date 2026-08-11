const authPaths = new Set(['/login', '/change-password'])

export function resolvePostAuthRedirect(value: unknown, fallback = '/overview'): string {
  if (typeof value !== 'string' || !value.startsWith('/') || value.startsWith('//')) return fallback
  try {
    const base = new URL('https://dps.local')
    const target = new URL(value, base)
    if (target.origin !== base.origin || authPaths.has(target.pathname)) return fallback
    return `${target.pathname}${target.search}${target.hash}`
  } catch {
    return fallback
  }
}
