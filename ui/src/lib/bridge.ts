// Talks to the C# side (MainWindow.xaml.cs) over WebView2 messages.
interface Reply { id: number; result?: unknown; error?: string }
const webview = (window as any).chrome.webview
const waiting = new Map<number, (reply: Reply) => void>()
let nextId = 1

/** Called when a to-do is added from outside this page, by quick add. */
export function onChanged(handler: () => void) {
  changed = handler
}
let changed = () => {}

webview.addEventListener('message', (e: { data: Reply & { event?: string } }) => {
  if (e.data.event === 'changed') return changed()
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
