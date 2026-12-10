const parse = (iso: string) => {
  const [y, m, d] = iso.split('-').map(Number)
  return new Date(y, m - 1, d)
}
export const localIso = (d = new Date()) =>
  `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`
export const addDays = (iso: string, days: number) => {
  const d = parse(iso)
  d.setDate(d.getDate() + days)
  return localIso(d)
}
export const nextMonday = (iso: string) => addDays(iso, ((8 - parse(iso).getDay()) % 7) || 7)
/** 17/11, the way it's written in the notebook. */
export const short = (iso: string) => `${parse(iso).getDate()}/${parse(iso).getMonth() + 1}`
/** "November 2026", from 2026-11 or a date in it. */
export const monthName = (iso: string) =>
  parse(`${iso.slice(0, 7)}-01`).toLocaleDateString('en-GB', { month: 'long', year: 'numeric' })
export const weekday = (iso: string, style: 'long' | 'short' = 'long') =>
  parse(iso).toLocaleDateString('en-GB', { weekday: style })
