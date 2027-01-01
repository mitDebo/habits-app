import { useEffect, useState } from 'react'
import { Copy, Pencil, Plus, Trash2 } from 'lucide-react'
import { Button } from '@/components/ui/button'
import { useAuth } from '@/auth/context'
import { createHabit, deleteHabit, describeHabit, listHabits, updateHabit, type Habit } from '@/habits/api'
import { listSchedules } from '@/schedules/api'
import { GoalDialog, MAX_GOAL_NAME } from '@/week/GoalDialog'
import type { NewGoal } from '@/week/goalKinds'

const corners = 'rounded-[5px]'

// A copy's starting name: "Reading copy", or the same name if that wouldn't fit the name limit (duplicate names
// are fine, and you can rename it before saving).
const copyName = (name: string) => ([...name].length + 5 <= MAX_GOAL_NAME ? `${name} copy` : name)

// Your habits, from the server. Each shows its kind and settings and which schedules it's in. New habit opens
// the same Add a habit box as the grid (just the New tabs); a habit made here isn't in any schedule until you
// add it to one from the grid's edit mode.
export function GoalsPage() {
  const token = useAuth().session?.access_token ?? ''
  // Null while loading.
  const [habits, setHabits] = useState<Habit[] | null>(null)
  // Schedule id → name, for "In Mornings, Evenings".
  const [scheduleNames, setScheduleNames] = useState<Record<string, string>>({})
  const [error, setError] = useState<string | null>(null)
  const [adding, setAdding] = useState(false)
  // The habit open in the Edit habit box (null when none is).
  const [editing, setEditing] = useState<Habit | null>(null)
  // The habit open in the Copy habit box (null when none is).
  const [copying, setCopying] = useState<Habit | null>(null)
  // The goal whose Delete is waiting for a "yes" (null when none is).
  const [confirming, setConfirming] = useState<string | null>(null)

  // Loads your habits and the names of your schedules.
  useEffect(() => {
    let current = true
    Promise.all([listHabits(token), listSchedules(token)]).then(([habitsResult, schedulesResult]) => {
      if (!current) return
      if (!habitsResult.ok) return setError(habitsResult.errors.join(' '))
      setHabits(habitsResult.value)
      if (schedulesResult.ok) setScheduleNames(Object.fromEntries(schedulesResult.value.map((s) => [s.id, s.name])))
    })
    return () => {
      current = false
    }
  }, [token])

  // Every change goes to the server straight away; the list then shows what the server has.
  const create = async (newGoal: NewGoal) => {
    const result = await createHabit(token, newGoal)
    if (!result.ok) return setError(result.errors.join(' '))
    setError(null)
    setHabits((all) => [...(all ?? []), result.value])
  }

  // Saving an edit: the habit keeps its id (so its schedules and records stay with it) and its kind (the box
  // only offers that kind); everything else is replaced by what was saved.
  const saveEdit = async (changed: NewGoal) => {
    if (!editing || changed.kind !== editing.kind) return
    const result = await updateHabit(token, editing.id, changed)
    if (!result.ok) return setError(result.errors.join(' '))
    setError(null)
    setHabits((all) => (all ?? []).map((h) => (h.id === result.value.id ? result.value : h)))
  }

  // Deleting a habit takes it out of every schedule too. (What was recorded for it stays on the server, hidden.)
  const remove = async (id: string) => {
    setConfirming(null)
    const result = await deleteHabit(token, id)
    if (!result.ok) return setError(result.errors.join(' '))
    setError(null)
    setHabits((all) => (all ?? []).filter((h) => h.id !== id))
  }

  const plansWith = (habit: Habit) => habit.schedules.map((id) => scheduleNames[id]).filter(Boolean)

  return (
    <section className="flex max-w-xl flex-col gap-4">
      <div className="flex items-center justify-between gap-3">
        <h2 className="text-xl font-semibold">Your habits</h2>
        <Button className={corners} onClick={() => setAdding(true)}>
          <Plus aria-hidden="true" className="size-4" />
          New habit
        </Button>
      </div>

      {error && (
        <p role="alert" className="text-destructive">
          {error}
        </p>
      )}

      {habits === null ? (
        !error && <p>Loading…</p>
      ) : habits.length === 0 ? (
        <p className="text-base text-muted-foreground">
          No habits yet. Make one here with New habit, or from the week grid's edit mode (the gear, then +).
        </p>
      ) : (
        <ul className="flex flex-col divide-y rounded-md border">
          {habits.map((goal) => {
            const plans = plansWith(goal)
            return (
              <li key={goal.id} className="flex items-center gap-3 px-3 py-2">
                <div className="flex min-w-0 flex-1 flex-col">
                  <span className="font-medium [overflow-wrap:anywhere]">{goal.name}</span>
                  <span className="text-sm text-muted-foreground">{describeHabit(goal)}</span>
                  <span className="text-xs text-muted-foreground italic">
                    {plans.length > 0 ? `In ${plans.join(', ')}` : 'Not in any schedule'}
                  </span>
                </div>
                {confirming === goal.id ? (
                  // Asks first: deleting also takes it out of its schedules.
                  <div className="flex items-center gap-2 text-sm">
                    <span>{plans.length > 0 ? 'Delete it from your schedules?' : 'Delete?'}</span>
                    <Button size="sm" variant="destructive" className={corners} onClick={() => remove(goal.id)}>
                      Delete
                    </Button>
                    <Button size="sm" variant="outline" className={corners} onClick={() => setConfirming(null)}>
                      Keep
                    </Button>
                  </div>
                ) : (
                  <>
                    <button
                      type="button"
                      aria-label={`Edit ${goal.name}`}
                      onClick={() => setEditing(goal)}
                      className="rounded-md p-1.5 text-muted-foreground hover:bg-accent hover:text-foreground"
                    >
                      <Pencil aria-hidden="true" className="size-4" />
                    </button>
                    <button
                      type="button"
                      aria-label={`Copy ${goal.name}`}
                      onClick={() => setCopying(goal)}
                      className="rounded-md p-1.5 text-muted-foreground hover:bg-accent hover:text-foreground"
                    >
                      <Copy aria-hidden="true" className="size-4" />
                    </button>
                    <button
                      type="button"
                      aria-label={`Delete ${goal.name}`}
                      onClick={() => setConfirming(goal.id)}
                      className="rounded-md p-1.5 text-muted-foreground hover:bg-destructive hover:text-white"
                    >
                      <Trash2 aria-hidden="true" className="size-4" />
                    </button>
                  </>
                )}
              </li>
            )
          })}
        </ul>
      )}

      <GoalDialog open={adding} onClose={() => setAdding(false)} onCreate={create} />
      {/* Keyed by the habit, so it starts fresh with that habit's settings each time. */}
      <GoalDialog
        key={editing?.id ?? 'none'}
        open={editing !== null}
        onClose={() => setEditing(null)}
        onCreate={saveEdit}
        edit={editing ?? undefined}
      />
      {/* Copying: the same box, filled in with the habit's name and settings; saving makes a new habit (its own
          id, nothing recorded, in no schedule). */}
      <GoalDialog
        key={`copy-${copying?.id ?? 'none'}`}
        open={copying !== null}
        onClose={() => setCopying(null)}
        onCreate={create}
        copy={copying ? { ...copying, name: copyName(copying.name) } : undefined}
      />
    </section>
  )
}
