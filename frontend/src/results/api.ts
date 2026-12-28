import { apiCall, type ApiResult } from '@/api/client'

// What's recorded for a habit on a day, by kind: a toggle was tapped, a number, or a choice's emoji.
export type ResultValue = { toggled: true } | { number: number } | { emoji: string }
export type Result = { habitId: string; date: string; value: ResultValue }

// Results are looked up by "habitId|date".
export const resultKey = (habitId: string, date: string) => `${habitId}|${date}`

// Everything recorded from one day to another (both included), for every habit.
export function listResults(token: string, from: string, to: string): Promise<ApiResult<Result[]>> {
  return apiCall<Result[]>(`/api/results?from=${from}&to=${to}`, token)
}

// Records (or changes) a habit's day.
export function recordResult(token: string, habitId: string, date: string, value: ResultValue): Promise<ApiResult<Result>> {
  return apiCall<Result>(`/api/results/${habitId}/${date}`, token, { method: 'PUT', body: JSON.stringify(value) })
}

// Clears a habit's day (nothing recorded).
export function clearResult(token: string, habitId: string, date: string): Promise<ApiResult<void>> {
  return apiCall<void>(`/api/results/${habitId}/${date}`, token, { method: 'DELETE' })
}
