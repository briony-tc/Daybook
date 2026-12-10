export interface FocusTask {
  id: string
  title: string
  category: string
}

export type SessionKind = 'focus' | 'shortBreak' | 'longBreak'

export const sessionLabels: Record<SessionKind, string> = {
  focus: 'Focus', shortBreak: 'Short break', longBreak: 'Long break',
}

export interface Session {
  task: FocusTask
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
