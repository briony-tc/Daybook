// How an agent's changes arrive on the page.
//
// A change that lands all at once looks like the page glitched. These make it look like someone is
// typing: each new to-do writes itself out a couple of characters at a time, one row starting as the
// last is finishing, and a to-do that only changed status gets a brief highlight instead.

/** To-dos being written out, and how much of each has been written. Gone when a row is finished. */
export const typing = $state<Record<string, string>>({})

/** To-dos whose status only changed - ticked, blocked, moved - and so just get a flash. */
export const settled = $state<Record<string, boolean>>({})

let timers: ReturnType<typeof setTimeout>[] = []

/** Clears whatever was mid-animation: a newer change takes the page from here. */
function stop() {
  for (const timer of timers) clearTimeout(timer)
  timers = []
  for (const id of Object.keys(typing)) delete typing[id]
}

const CHARS = 1
const BEAT = 24
const BETWEEN = 340

/** Writes out each new to-do, in order. Returns when the last one is on the page. */
export function typeIn(items: { id: string; text: string }[]) {
  stop()
  items.forEach((item, row) => {
    typing[item.id] = ''
    let written = 0
    const write = () => {
      written += CHARS
      if (written >= item.text.length) {
        delete typing[item.id]
        return
      }
      typing[item.id] = item.text.slice(0, written)
      timers.push(setTimeout(write, BEAT))
    }
    timers.push(setTimeout(write, row * BETWEEN))
  })
  return new Promise<void>((done) => timers.push(setTimeout(done, items.length * BETWEEN + 200)))
}

/** Points at the rows whose status just moved, for a moment. */
export function settle(ids: string[], ms = 1200) {
  for (const id of ids) settled[id] = true
  if (!ids.length) return
  timers.push(setTimeout(() => {
    for (const id of ids) delete settled[id]
  }, ms))
}

/** True while anything is still being written out. */
export function busy() {
  return Object.keys(typing).length > 0
}
