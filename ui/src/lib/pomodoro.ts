export interface FocusTask {
  id: string
  title: string
  category: string
}

export interface FocusCategory {
  id: string
  title: string
  tasks: FocusTask[]
}

export type FocusTarget = FocusTask | FocusCategory | null
export type CategoryMode = 'shared' | 'sequence'

export interface CategoryPlan {
  category: FocusCategory
  mode: CategoryMode
  index: number
  focusMinutes: number
  breakMinutes: number
}

export interface FocusOptions {
  minutes: number
  mode: CategoryMode
  breakMinutes: number
}

export type SessionKind = 'focus' | 'shortBreak' | 'longBreak'

export const sessionLabels: Record<SessionKind, string> = {
  focus: 'Focus', shortBreak: 'Short break', longBreak: 'Long break',
}

export interface Session {
  task: FocusTask | null
  plan?: CategoryPlan
  kind: SessionKind
  duration: number
  clock: { endsAt: number } | { pausedAt: number }
}

export interface PomodoroState {
  session: Session | null
  completed: Record<string, number>
}

const key = 'daybook.pomodoro'

export function loadPomodoro(): PomodoroState {
  try {
    const saved = localStorage.getItem(key)
    if (saved) return JSON.parse(saved) as PomodoroState
  } catch {
    // A missing or unreadable session starts empty.
  }
  return { session: null, completed: {} }
}

export function savePomodoro(state: PomodoroState) {
  localStorage.setItem(key, JSON.stringify(state))
}

export function remaining(session: Session, now: number): number {
  return 'endsAt' in session.clock ? Math.max(0, session.clock.endsAt - now) : session.clock.pausedAt
}

export function formatTime(milliseconds: number): string {
  const seconds = Math.ceil(milliseconds / 1000)
  return Math.floor(seconds / 60) + ':' + String(seconds % 60).padStart(2, '0')
}

export function focusCountKey(session: Session): string | undefined {
  return session.plan?.mode === 'shared' ? 'category:' + session.plan.category.id : session.task?.id
}

export function timedSession(task: FocusTask | null, kind: SessionKind, minutes: number, now: number, plan?: CategoryPlan): Session {
  const duration = minutes * 60_000
  return { task, kind, duration, clock: { endsAt: now + duration }, plan }
}

export function nextCategorySession(session: Session, now: number): Session | null {
  const plan = session.plan
  if (!plan || plan.mode !== 'sequence') return null
  if (session.kind !== 'focus') return timedSession(session.task, 'focus', plan.focusMinutes, now, plan)

  const index = plan.index + 1
  const task = plan.category.tasks[index]
  if (!task) return null
  return timedSession(task, plan.breakMinutes <= 5 ? 'shortBreak' : 'longBreak',
    plan.breakMinutes, now, { ...plan, index })
}
