import { apiCall, type ApiResult } from '@/api/client'
import { fromJson, type Habit, type HabitJson } from '@/habits/api'

// A habit in a schedule: the habit (as that cycle shows it) and the days it's taken off, as positions in the cycle
// (0 = the cycle's first day).
export type ScheduleHabit = { habit: Habit; removedDays: number[] }
export type Cycle = { first: string; last: string }

// A schedule as the server sends it: its current cycle (or its first, if it hasn't started), and the cycle before
// that if there is one (shown read-only). `revision` goes back with any edit, so the server can tell if someone else
// saved it in between.
export type Schedule = {
  id: string
  revision: number
  name: string
  cycleLength: number
  currentCycle: Cycle
  started: boolean
  habits: ScheduleHabit[]
  previousCycle?: Cycle & { habits: ScheduleHabit[] }
}

type HabitInScheduleJson = Omit<HabitJson, 'id' | 'schedules'> & { habitId: string; removedDays: number[] }
type ScheduleJson = Omit<Schedule, 'habits' | 'previousCycle'> & {
  habits: HabitInScheduleJson[]
  previousCycle?: Cycle & { habits: HabitInScheduleJson[] }
}

const habitsFrom = (habits: HabitInScheduleJson[]): ScheduleHabit[] =>
  habits.map(({ habitId, removedDays, ...habit }) => ({ habit: fromJson({ ...habit, id: habitId }), removedDays }))

const fromScheduleJson = ({ habits, previousCycle, ...rest }: ScheduleJson): Schedule => ({
  ...rest,
  habits: habitsFrom(habits),
  previousCycle: previousCycle && { ...previousCycle, habits: habitsFrom(previousCycle.habits) },
})

// One change in a save:
// - a new schedule: no id or revision
// - an edit: its id, the revision it was based on, and its whole new state ("start" = the current cycle's first day)
// - a delete: its id, revision and deleted: true
export type HabitChange = { habitId: string; removedDays: number[] }
export type ScheduleChange =
  | { name: string; start: string; cycleLength: number; habits: HabitChange[] }
  | { id: string; revision: number; name: string; start: string; cycleLength: number; habits: HabitChange[] }
  | { id: string; revision: number; deleted: true }

// Your schedules, oldest first. None means a new user (the grid starts the first-run setup).
export async function listSchedules(token: string): Promise<ApiResult<Schedule[]>> {
  const result = await apiCall<ScheduleJson[]>('/api/schedules', token)
  return result.ok ? { ok: true, value: result.value.map(fromScheduleJson) } : result
}

// Saves every change from edit mode at once (all or nothing), and returns your schedules as they are now.
export async function saveSchedules(token: string, changes: ScheduleChange[]): Promise<ApiResult<Schedule[]>> {
  const result = await apiCall<ScheduleJson[]>('/api/schedules', token, {
    method: 'PUT',
    body: JSON.stringify({ schedules: changes }),
  })
  return result.ok ? { ok: true, value: result.value.map(fromScheduleJson) } : result
}
