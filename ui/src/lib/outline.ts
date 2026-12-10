import type { Category, Item } from './types'

export const MAX_DEPTH = 2
/** Pixels per level; app.css uses the same. */
export const indentStep = 30

/** Index just past an item and all its sub-tasks. */
export function subtreeEnd(items: Item[], i: number): number {
  let end = i + 1
  while (end < items.length && items[end].depth > items[i].depth) end++
  return end
}

/** Pulls in any item indented further than its neighbour above allows. */
export function tidyDepths(items: Item[]) {
  let max = 0
  for (const item of items) {
    item.depth = Math.min(item.depth, max)
    max = Math.min(item.depth + 1, MAX_DEPTH)
  }
}

/** Ticking a to-do ticks its sub-tasks; unticking one reopens the to-dos it belongs to. */
export function setDone(items: Item[], i: number, done: boolean) {
  items[i].done = done
  if (done) {
    items[i].waiting = false
    items[i].inProgress = false
    const end = subtreeEnd(items, i)
    for (let j = i + 1; j < end; j++) {
      items[j].done = true
      items[j].waiting = false
      items[j].inProgress = false
    }
  } else {
    reopenParents(items, i)
  }
}

/** A finished to-do can't have an unfinished sub-task. */
export function reopenParents(items: Item[], i: number) {
  if (items[i].done) return
  let depth = items[i].depth
  for (let j = i - 1; j >= 0 && depth > 0; j--) {
    if (items[j].depth < depth) {
      items[j].done = false
      depth = items[j].depth
    }
  }
}

export function reopenAllParents(items: Item[]) {
  items.forEach((_, i) => reopenParents(items, i))
}

export function indent(items: Item[], i: number, by: 1 | -1): boolean {
  const limit = i === 0 ? 0 : Math.min(items[i - 1].depth + 1, MAX_DEPTH)
  const to = items[i].depth + by
  if (to < 0 || to > limit) return false
  const end = subtreeEnd(items, i)
  for (let j = i; j < end; j++) items[j].depth = Math.min(items[j].depth + by, MAX_DEPTH)
  reopenAllParents(items)
  return true
}

/** Moves a to-do and its sub-tasks past its neighbour, or on into the next category. */
export function move(cats: Category[], c: number, i: number, by: 1 | -1): boolean {
  const items = cats[c].items
  const end = subtreeEnd(items, i)
  const take = () => items.splice(i, end - i)
  if (by < 0 && i > 0) {
    let to = i - 1
    while (to > 0 && items[to].depth > items[i].depth) to--
    items.splice(to, 0, ...take())
  } else if (by > 0 && end < items.length) {
    const to = i + subtreeEnd(items, end) - end
    items.splice(to, 0, ...take())
  } else {
    const other = cats[c + by]
    if (!other) return false
    other.collapsed = false // so the to-do doesn't vanish
    const block = take()
    const base = block[0].depth
    for (const b of block) b.depth -= base
    if (by < 0) other.items.push(...block)
    else other.items.unshift(...block)
    tidyDepths(other.items)
    reopenAllParents(other.items)
  }
  tidyDepths(items)
  reopenAllParents(items)
  return true
}

/** Drops a dragged to-do. The index and depth are where it lands once lifted out. */
export function placeItem(cats: Category[], id: string, to: number, index: number, depth: number) {
  const from = cats.find((c) => c.items.some((i) => i.id === id))
  if (!from || !cats[to]) return
  const start = from.items.findIndex((i) => i.id === id)
  const block = from.items.splice(start, subtreeEnd(from.items, start) - start)
  const shift = depth - block[0].depth
  for (const b of block) b.depth = Math.max(0, Math.min(b.depth + shift, MAX_DEPTH))
  cats[to].items.splice(index, 0, ...block)
  cats[to].collapsed = false
  for (const cat of [from, cats[to]]) {
    tidyDepths(cat.items)
    reopenAllParents(cat.items)
  }
}

export function placeCategory(cats: Category[], id: string, index: number) {
  const from = cats.findIndex((c) => c.id === id)
  if (from < 0) return
  const [cat] = cats.splice(from, 1)
  cats.splice(index, 0, cat)
}

export const isComplete = (c: Category) =>
  c.items.length ? c.items.every((i) => i.done) : c.done
