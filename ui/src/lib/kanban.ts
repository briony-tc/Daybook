import { setDone } from './outline'
import type { Item } from './types'

export const lanes = [
  { id: 'todo', label: 'To do', colour: 'aqua' },
  { id: 'progress', label: 'In progress', colour: 'yellow' },
  { id: 'blocked', label: 'Blocked', colour: 'coral' },
  { id: 'done', label: 'Done', colour: 'green' },
] as const

export type Lane = typeof lanes[number]['id']

export function laneOf(item: Item): Lane {
  if (item.done) return 'done'
  if (item.waiting) return 'blocked'
  return item.inProgress ? 'progress' : 'todo'
}

export function setLane(items: Item[], index: number, lane: Lane) {
  setDone(items, index, lane === 'done')
  items[index].waiting = lane === 'blocked'
  items[index].inProgress = lane === 'progress'
}
