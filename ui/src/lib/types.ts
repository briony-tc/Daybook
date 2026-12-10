export const COLOURS = ['aqua', 'yellow', 'pink', 'green', 'lilac', 'coral'] as const

export const DAYS = ['monday', 'tuesday', 'wednesday', 'thursday', 'friday', 'saturday', 'sunday'] as const

export interface Item {
  id: string; text: string; done: boolean; waiting: boolean; inProgress?: boolean; depth: number; addedOn: string; repeatId: string | null
}
export interface Repeat { kind: 'daily' | 'weekdays' | 'weekly'; day: string }
export interface RepeatRule extends Repeat { id: string; text: string; category: string; colour: string }
export interface LaterEntry { id: string; date: string; category: string; colour: string; items: Item[] }
export interface HistoryDay { date: string; done: { category: string; text: string }[] }
export interface SearchHit { date: string; itemId: string; category: string; text: string; done: boolean; waiting: boolean }
export interface Category { id: string; name: string; colour: string; done: boolean; collapsed: boolean; inClientView: boolean; items: Item[] }
export interface Page { date: string; carriedFrom: string | null; carriedCount: number; categories: Category[] }
export interface PageView {
  page: Page
  readOnly: boolean
  today: string
  days: string[]
  recentCategories: { name: string; colour: string }[]
  later: LaterEntry[]
  repeats: RepeatRule[]
  clientViewSince: string | null
}
