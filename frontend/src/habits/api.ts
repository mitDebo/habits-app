import { apiCall, type ApiResult } from '@/api/client'
import type { ChoiceSettings, NewGoal, NumberSettings, ToggleMark } from '@/week/goalKinds'

// A habit as the app uses it: its id (it never changes, even after edits), its name, kind and settings, and the
// active schedules it's in (their ids).
export type Habit = NewGoal & { id: string; schedules: string[] }

// How the server sends a habit: the settings as one object, whatever the kind.
export type HabitJson = {
  id: string
  name: string
  kind: 'toggle' | 'number' | 'choice'
  settings: Record<string, unknown>
  schedules?: string[]
}

// The server sends a setting that isn't set as null; the app's habit boxes expect it to be missing.
function withoutNulls(value: unknown): unknown {
  if (Array.isArray(value)) return value.map(withoutNulls)
  if (value && typeof value === 'object')
    return Object.fromEntries(
      Object.entries(value)
        .filter(([, v]) => v !== null)
        .map(([k, v]) => [k, withoutNulls(v)]),
    )
  return value
}

// Server → app. ("displayType" on the server is "show" in the app's habit boxes.)
export function fromJson(json: HabitJson): Habit {
  const base = { id: json.id, name: json.name, schedules: json.schedules ?? [] }
  const settings = withoutNulls(json.settings) as Record<string, unknown>
  const { displayType, ...rest } = settings as { displayType?: string } & Record<string, unknown>
  if (json.kind === 'toggle') return { ...base, kind: 'toggle', mark: (settings.mark as ToggleMark) ?? '✓' }
  if (json.kind === 'number')
    return { ...base, kind: 'number', number: { ...(rest as NumberSettings), show: displayType as NumberSettings['show'] } }
  return { ...base, kind: 'choice', choice: { ...(rest as ChoiceSettings), show: displayType as ChoiceSettings['show'] } }
}

// App → server: { name, kind, settings }. Empty settings are left out, so the server fills in its defaults.
function toJson(habit: NewGoal) {
  const settings =
    habit.kind === 'toggle'
      ? { mark: habit.mark ?? '✓' }
      : habit.kind === 'number'
        ? withDisplayType(habit.number)
        : withDisplayType(habit.choice)
  return JSON.stringify({ name: habit.name, kind: habit.kind, settings })
}

function withDisplayType<S extends { show?: string }>(settings: S) {
  const { show, ...rest } = settings
  const kept = Object.fromEntries(Object.entries(rest).filter(([, value]) => value !== undefined && value !== ''))
  return show ? { ...kept, displayType: show } : kept
}

const read =
  <T,>(convert: (json: HabitJson) => T) =>
  (result: ApiResult<HabitJson>): ApiResult<T> =>
    result.ok ? { ok: true, value: convert(result.value) } : result

// Every habit you have, oldest first.
export async function listHabits(token: string): Promise<ApiResult<Habit[]>> {
  const result = await apiCall<HabitJson[]>('/api/habits', token)
  return result.ok ? { ok: true, value: result.value.map(fromJson) } : result
}

// Makes a habit (it isn't in any schedule yet).
export async function createHabit(token: string, habit: NewGoal): Promise<ApiResult<Habit>> {
  return read(fromJson)(await apiCall<HabitJson>('/api/habits', token, { method: 'POST', body: toJson(habit) }))
}

// Saves a habit's new name and settings (its kind can't change).
export async function updateHabit(token: string, id: string, habit: NewGoal): Promise<ApiResult<Habit>> {
  return read(fromJson)(await apiCall<HabitJson>(`/api/habits/${id}`, token, { method: 'PUT', body: toJson(habit) }))
}

// Deletes a habit: it's gone from your habits and every schedule (what was recorded for it is kept on the server).
export function deleteHabit(token: string, id: string): Promise<ApiResult<void>> {
  return apiCall<void>(`/api/habits/${id}`, token, { method: 'DELETE' })
}

// A habit's settings in a few words, for lists: "Toggle ✓", "Number, 1–10 pages", "Choice 😀 🙂 😐".
export function describeHabit(habit: NewGoal): string {
  if (habit.kind === 'toggle') return `Toggle ${habit.mark ?? '✓'}`
  if (habit.kind === 'choice') return `Choice ${habit.choice.options.map((o) => o.emoji).join(' ')}`
  const { min, max, unit } = habit.number
  const bounds =
    min != null && max != null ? `${min}–${max}` : min != null ? `${min} or more` : max != null ? `up to ${max}` : ''
  return ['Number', [bounds, unit].filter(Boolean).join(' ')].filter(Boolean).join(', ')
}
