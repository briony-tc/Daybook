// Talks to the C# side (MainWindow.xaml.cs) over WebView2 messages.
interface Reply { id: number; result?: unknown; error?: string }
const webview = (window as any).chrome.webview
const waiting = new Map<number, (reply: Reply) => void>()
let nextId = 1

/** Called when the page changed without this window doing it - quick add, or an agent. */
export function onChanged(handler: (by: string) => void) {
  changed = handler
}
let changed: (by: string) => void = () => {}
let tasks = () => {}
let teamsReady = () => {}
export function onTeamsReady(handler: () => void) {
  teamsReady = handler
}
export function onShowTasks(handler: () => void) {
  tasks = handler
}
const teamsChanged = new Set<() => void>()
export function onTeamsChanged(handler: () => void) {
  teamsChanged.add(handler)
  return () => { teamsChanged.delete(handler) }
}

webview.addEventListener('message', (e: { data: Reply & { event?: string; by?: string } }) => {
  if (e.data.event === 'changed') return changed(e.data.by ?? 'quick add')
  if (e.data.event === 'tasks') return tasks()
  if (e.data.event === 'teamsReady') return teamsReady()
  if (e.data.event === 'teamsChanged') return teamsChanged.forEach(handler => handler())
  waiting.get(e.data.id)?.(e.data)
  waiting.delete(e.data.id)
})

export function call<T = void>(method: string, args: unknown = {}): Promise<T> {
  return new Promise((resolve, reject) => {
    const id = nextId++
    waiting.set(id, (r) => (r.error ? reject(new Error(r.error)) : resolve(r.result as T)))
    webview.postMessage({ id, method, args })
  })
}
