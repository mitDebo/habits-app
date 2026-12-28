// How dates are written across the app. Both choices are kept in your profile on the server, so they follow you
// between devices (only light/dark stays per browser).
export type DateFormatId = 'd-mon-y' | 'd-month-y' | 'mon-d-y' | 'month-d-y' | 'mdy-slash' | 'dmy-slash' | 'iso'

const MONTHS = ['January', 'February', 'March', 'April', 'May', 'June', 'July', 'August', 'September', 'October', 'November', 'December']
const pad = (n: number) => String(n).padStart(2, '0')

type Parts = { y: number; m: number; d: number; month: string; mon: string }

// Each choice, in the order the Settings list shows them. The first one is the default.
export const dateFormats: { id: DateFormatId; write: (p: Parts) => string }[] = [
  { id: 'd-mon-y', write: (p) => `${p.d} ${p.mon} ${p.y}` },
  { id: 'd-month-y', write: (p) => `${p.d} ${p.month} ${p.y}` },
  { id: 'mon-d-y', write: (p) => `${p.mon} ${p.d}, ${p.y}` },
  { id: 'month-d-y', write: (p) => `${p.month} ${p.d}, ${p.y}` },
  { id: 'mdy-slash', write: (p) => `${pad(p.m)}/${pad(p.d)}/${p.y}` },
  { id: 'dmy-slash', write: (p) => `${pad(p.d)}/${pad(p.m)}/${p.y}` },
  { id: 'iso', write: (p) => `${p.y}-${pad(p.m)}-${pad(p.d)}` },
]

// Writes a "2026-10-19" date in the chosen style.
export function formatDate(iso: string, id: DateFormatId) {
  const [y, m, d] = iso.split('-').map(Number)
  const month = MONTHS[m - 1]
  const format = dateFormats.find((f) => f.id === id) ?? dateFormats[0]
  return format.write({ y, m, d, month, mon: month.slice(0, 3) })
}

// The short dates over each day in the week grid: just day and month (the year is obvious there).
// A separate choice from the full date format.
export type ShortDateFormatId = 'd-mon' | 'mon-d' | 'm/d' | 'd/m' | 'm-d'

// Each choice, in the order the Settings list shows them. The first one is the default.
export const shortDateFormats: { id: ShortDateFormatId; write: (p: Parts) => string }[] = [
  { id: 'd-mon', write: (p) => `${p.d} ${p.mon}` },
  { id: 'mon-d', write: (p) => `${p.mon} ${p.d}` },
  { id: 'm/d', write: (p) => `${pad(p.m)}/${pad(p.d)}` },
  { id: 'd/m', write: (p) => `${pad(p.d)}/${pad(p.m)}` },
  { id: 'm-d', write: (p) => `${pad(p.m)}-${pad(p.d)}` },
]

export function formatShortDate(iso: string, id: ShortDateFormatId) {
  const [y, m, d] = iso.split('-').map(Number)
  const month = MONTHS[m - 1]
  const format = shortDateFormats.find((f) => f.id === id) ?? shortDateFormats[0]
  return format.write({ y, m, d, month, mon: month.slice(0, 3) })
}
