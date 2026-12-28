// Calls our own backend, showing the sign-in token so the backend knows who we are.
export async function apiFetch(path: string, accessToken: string, init: RequestInit = {}) {
  const headers = new Headers(init.headers)
  headers.set('Authorization', `Bearer ${accessToken}`)
  if (init.body !== undefined) headers.set('Content-Type', 'application/json')
  return fetch(path, { ...init, headers })
}

// Field name → messages, from a 400 response in ASP.NET's ValidationProblem shape
// ({ errors: { "name": ["A name is required."] } }). Empty if the body isn't one.
export type FieldErrors = Record<string, string[]>

export async function readFieldErrors(res: Response): Promise<FieldErrors> {
  const problem = (await res.json().catch(() => null)) as { errors?: FieldErrors } | null
  return problem?.errors ?? {}
}

// What a call to our backend came to: its answer, or why not. `status` is the HTTP status (0: no connection), and
// `errors` the reasons to show (the server's own for a 400, a plain one otherwise).
export type ApiResult<T> = { ok: true; value: T } | { ok: false; status: number; errors: string[] }

const plainReason = (status: number) =>
  status === 0
    ? "Couldn't reach the server. Check your connection and try again."
    : status === 404
      ? "That's no longer there. Refresh the page."
      : status === 409
        ? 'That was changed somewhere else (another tab or device). Refresh the page to see the latest.'
        : 'Something went wrong on the server. Try again.'

// Calls the backend and reads its JSON answer (nothing to read for a 204: `value` is then undefined).
export async function apiCall<T>(path: string, accessToken: string, init: RequestInit = {}): Promise<ApiResult<T>> {
  let res: Response
  try {
    res = await apiFetch(path, accessToken, init)
  } catch {
    return { ok: false, status: 0, errors: [plainReason(0)] }
  }
  if (res.ok) return { ok: true, value: (res.status === 204 ? undefined : await res.json()) as T }
  if (res.status === 400) {
    const errors = Object.values(await readFieldErrors(res)).flat()
    return { ok: false, status: 400, errors: errors.length ? errors : [plainReason(400)] }
  }
  return { ok: false, status: res.status, errors: [plainReason(res.status)] }
}
