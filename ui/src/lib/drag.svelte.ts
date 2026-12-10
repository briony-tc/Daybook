import { indentStep, placeCategory, placeItem, subtreeEnd, MAX_DEPTH } from './outline'
import type { Category } from './types'

type Kind = 'item' | 'category'
interface Slot { y: number; left: number; width: number; cat: number; index: number; depth: number }

/** What's being dragged, and where the drop line is. */
export const drag = $state<{ id: string | null; slot: Slot | null }>({ id: null, slot: null })

const clamp = (n: number, lo: number, hi: number) => Math.max(lo, Math.min(n, hi))

function itemSlots(cats: Category[], id: string, dx: number): Slot[] {
  const from = cats.findIndex((c) => c.items.some((i) => i.id === id))
  if (from < 0) return []
  const start = cats[from].items.findIndex((i) => i.id === id)
  const end = subtreeEnd(cats[from].items, start)
  const wanted = cats[from].items[start].depth + Math.round(dx / indentStep)

  return cats.flatMap((cat, c) => {
    const section = document.querySelector(`[data-cat="${cat.id}"]`)
    if (!section) return []
    const { left, right } = section.getBoundingClientRect()
    const header = section.firstElementChild!.getBoundingClientRect().bottom
    const rest = cat.items.filter((_, i) => c !== from || i < start || i >= end)
    const slot = (index: number, y: number): Slot => {
      const prev = rest[index - 1]
      const max = prev ? Math.min(prev.depth + 1, MAX_DEPTH) : 0
      // Dropping between a to-do and its sub-tasks makes another sub-task.
      const min = Math.min(rest[index]?.depth ?? 0, max)
      const depth = clamp(wanted, min, max)
      const x = left + 30 + depth * indentStep
      return { y, left: x, width: right - x, cat: c, index, depth }
    }
    if (cat.collapsed) return [slot(rest.length, header)]
    return [
      slot(0, header),
      ...rest.map((item, i) => slot(i + 1, document.getElementById(`row-${item.id}`)!.getBoundingClientRect().bottom)),
    ]
  })
}

function categorySlots(cats: Category[], id: string): Slot[] {
  const rest = cats.filter((c) => c.id !== id)
  const slot = (index: number, y: number, r: DOMRect): Slot =>
    ({ y, left: r.left, width: r.width, cat: 0, index, depth: 0 })
  const sections = rest.map((cat) => document.querySelector(`[data-cat="${cat.id}"]`))
  const lastShown = sections.findLastIndex((s) => s)
  return sections.flatMap((section, i) => {
    if (!section) return [] // hidden by client view
    const r = section.getBoundingClientRect()
    const last = i === lastShown ? [slot(i + 1, r.bottom + 10, r)] : []
    return [slot(i, r.top - 10, r), ...last]
  })
}

/** Follows the pointer from a grip until it's let go. Escape cancels. */
export function startDrag(e: PointerEvent, kind: Kind, id: string, cats: Category[], dropped: () => void) {
  if (e.button !== 0) return
  const x0 = e.clientX
  const y0 = e.clientY
  let x = x0
  let y = y0
  const stop = new AbortController()

  function aim() {
    const slots = kind === 'item' ? itemSlots(cats, id, x - x0) : categorySlots(cats, id)
    drag.slot = slots.reduce<Slot | null>(
      (best, s) => (best && Math.abs(best.y - y) <= Math.abs(s.y - y) ? best : s), null)
  }

  // Scroll when held near the top or bottom.
  const scroller = setInterval(() => {
    const by = y < 60 ? -10 : y > innerHeight - 60 ? 10 : 0
    if (drag.id && by) {
      scrollBy(0, by)
      aim()
    }
  }, 16)

  function finish(drop: boolean) {
    stop.abort()
    clearInterval(scroller)
    const slot = $state.snapshot(drag.slot)
    const wasDragging = drag.id === id
    drag.id = drag.slot = null
    if (!drop || !wasDragging || !slot) return
    if (kind === 'item') placeItem(cats, id, slot.cat, slot.index, slot.depth)
    else placeCategory(cats, id, slot.index)
    dropped()
  }

  const on = { signal: stop.signal }
  addEventListener('pointermove', (m) => {
    x = m.clientX
    y = m.clientY
    if (!drag.id && Math.hypot(x - x0, y - y0) < 4) return
    drag.id = id
    aim()
  }, on)
  addEventListener('pointerup', () => finish(true), on)
  addEventListener('pointercancel', () => finish(false), on)
  addEventListener('blur', () => finish(false), on)
  addEventListener('keydown', (k) => k.key === 'Escape' && finish(false), on)
}
