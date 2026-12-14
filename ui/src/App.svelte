<script lang="ts">
  import { onMount, tick } from 'svelte'
  import { call, onChanged, onShowTasks, onTeamsChanged, onTeamsReady } from './lib/bridge'
  import AssignmentBadge from './lib/AssignmentBadge.svelte'
  import { addDays, localIso, short, weekday } from './lib/dates'
  import * as outline from './lib/outline'
  import { COLOURS, type Category, type Item, type Page, type PageView, type Repeat, type RepeatRule, type SearchHit } from './lib/types'
  import { deskColour, paintDesk } from './lib/desk'
  import { drag, startDrag } from './lib/drag.svelte'
  import { settle, settled, typeIn, typing } from './lib/arriving.svelte'
  import ClientPicker from './lib/ClientPicker.svelte'
  import LookBack from './lib/LookBack.svelte'
  import Menu from './lib/Menu.svelte'
  import Search from './lib/Search.svelte'
  import Settings from './lib/Settings.svelte'
  import Tick from './lib/Tick.svelte'
  import Tasks from './lib/Tasks.svelte'
  import FocusSetup from './lib/FocusSetup.svelte'
  import FocusButton from './lib/FocusButton.svelte'
  import Pomodoro from './lib/Pomodoro.svelte'
  import { focusCountKey, loadPomodoro, nextCategorySession, remaining, savePomodoro, timedSession,
    type CategoryPlan, type FocusOptions, type FocusTarget, type FocusTask, type SessionKind } from './lib/pomodoro'
  import { setLane, type Lane } from './lib/kanban'
  import Tooltip from './lib/Tooltip.svelte'

  let view = $state<PageView | null>(null)
  let error = $state('')
  let notice = $state('')
  let searching = $state(false)
  let tasks = $state(false)
  let tasksView = $state<'board' | 'teams'>('board')
  let pomodoro = $state(loadPomodoro())
  let timerOpen = $state(false)
  let timerSetup = $state<string | null>(null)
  let pomodoroEnabled = $state(localStorage.getItem('daybook.pomodoroEnabled') !== 'no')
  let clock = $state(Date.now())
  let finishedSession = $state<{ task: FocusTask | null; kind: SessionKind } | null>(null)
  let applyingTeams = $state(false)
  let pendingTeams = $state(0)
  let teamsQueued = false
  /** The month (yyyy-mm) being looked back on, if any. */
  let lookBack = $state('')
  let settings = $state<{ x: number; y: number } | null>(null)
  let picker = $state<{ x: number; y: number } | null>(null)
  let found = $state('')
  let hasQuickAddKey = $state(false)
  let showShortcuts = $state(localStorage.getItem('showShortcuts') !== 'no')
  $effect(() => localStorage.setItem('showShortcuts', showShortcuts ? 'yes' : 'no'))
  let menu = $state<{ cat: Category; item: Item; x: number; y: number } | null>(null)
  let undo = $state<{ label: string; restore: () => void } | null>(null)
  let undoTimer: ReturnType<typeof setTimeout> | undefined

  const page = $derived(view?.page as Page)
  const locked = $derived(view?.readOnly ?? true)
  const clientView = $derived(!!view?.clientViewSince)
  const showTimer = $derived(pomodoroEnabled && timerOpen && pomodoro.session !== null && !clientView)
  const timeLeft = $derived(pomodoro.session ? remaining(pomodoro.session, clock) : 0)
  const completedFocusCount = $derived(pomodoro.session ? pomodoro.completed[focusCountKey(pomodoro.session) ?? ''] ?? 0 : 0)
  const showTeamsCount = $derived(view !== null && !clientView)
  /** The categories on show. Everything the page displays must come from here, so client view hides the rest. */
  const shown = $derived(view ? view.page.categories.filter((c) => !clientView || c.inClientView) : [])
  const all = $derived(shown.flatMap((c) => c.items))
  const doneCount = $derived(all.filter((i) => i.done).length)
  const waitingCount = $derived(all.filter((i) => i.waiting && !i.done).length)
  const finished = $derived(all.length > 0 && doneCount === all.length)

  // ---- Opening and saving ----

  async function open(date?: string) {
    try {
      const next = await call<PageView>('open', { date })
      undo = menu = null
      searching = false
      lookBack = ''
      found = ''
      show(next)
      scrollTo(0, 0)
    } catch (e) {
      error = `Couldn't open that page. ${(e as Error).message}`
    }
  }

  async function save() {
    if (!view || locked) return false
    try {
      await call('save', $state.snapshot(view.page))
      error = ''
      return true
    } catch (e) {
      error = `Your last change wasn't saved. ${(e as Error).message}`
      return false
    }
  }

  async function showTasks() {
    if (!view) await open()
    if (!view || clientView) return
    if (locked && !await change('open', {})) return
    timerOpen = false
    tasks = true
    searching = false
    lookBack = ''
    menu = null
    scrollTo(0, 0)
  }

  function focusChoices() {
    return shown.flatMap(category => {
      const title = category.name.trim() || 'Uncategorised'
      const tasks = category.items.filter(item => !item.done && !item.waiting && item.text.trim())
        .map(item => ({ id: item.id, title: item.text.trim(), category: title }))
      if (!tasks.length) return []
      const choices: { key: string; label: string; target: Exclude<FocusTarget, null> }[] = [
        { key: 'category:' + category.id, label: title, target: { id: category.id, title, tasks } },
      ]
      for (const task of tasks)
        choices.push({ key: 'task:' + task.id, label: task.title + ' · ' + title, target: task })
      return choices
    })
  }

  function setPomodoroEnabled(on: boolean) {
    if (!on) {
      endSession()
      timerSetup = finishedSession = null
    }
    localStorage.setItem('daybook.pomodoroEnabled', on ? 'yes' : 'no')
    pomodoroEnabled = on
  }

  function showPomodoro() {
    if (!pomodoroEnabled || !pomodoro.session || clientView) return
    timerOpen = true
    scrollTo(0, 0)
  }

  function startFocus(target: FocusTarget, options: FocusOptions) {
    if (!target || !('tasks' in target)) {
      startSession(target, options.minutes)
      return
    }
    const plan: CategoryPlan = { category: target, mode: options.mode, index: 0,
      focusMinutes: options.minutes, breakMinutes: options.breakMinutes }
    startSession(target.tasks[0], options.minutes, 'focus', plan)
  }

  function startSession(task: FocusTask | null, minutes: number, kind: SessionKind = 'focus', plan?: CategoryPlan) {
    if (!pomodoroEnabled || clientView) return
    updateClock()
    clock = Date.now()
    pomodoro.session = timedSession(task, kind, minutes, clock, plan)
    savePomodoro(pomodoro)
    timerSetup = finishedSession = null
    showPomodoro()
    void tick().then(() => document.getElementById('pomodoro-tab')?.focus())
  }

  function endSession() {
    const shouldRestoreFocus = timerOpen
    pomodoro.session = null
    timerOpen = false
    savePomodoro(pomodoro)
    if (shouldRestoreFocus)
      void tick().then(() => document.querySelector<HTMLElement>('.tabs [aria-current="page"]')?.focus())
  }

  function updateClock() {
    if (!pomodoroEnabled || !pomodoro.session) return
    clock = Date.now()
    const session = pomodoro.session
    if (remaining(session, clock) > 0) return
    const countKey = focusCountKey(session)
    if (session.kind === 'focus' && countKey)
      pomodoro.completed[countKey] = (pomodoro.completed[countKey] ?? 0) + 1
    const next = nextCategorySession(session, clock)
    if (next) {
      pomodoro.session = next
      savePomodoro(pomodoro)
    } else {
      finishedSession = { task: session.task, kind: session.kind }
      endSession()
    }
    void call('pomodoroFinished', { focus: session.kind === 'focus' }).catch(() => {})
  }

  function nextSharedTask() {
    updateClock()
    const session = pomodoro.session
    const plan = session?.plan
    if (!session || !plan || plan.mode !== 'shared') return
    const index = plan.index + 1
    const task = plan.category.tasks[index]
    if (!task) return
    pomodoro.session = { ...session, task, plan: { ...plan, index } }
    savePomodoro(pomodoro)
  }

  function pauseOrResumeSession() {
    updateClock()
    const session = pomodoro.session
    if (!session) return
    session.clock = 'pausedAt' in session.clock
      ? { endsAt: clock + session.clock.pausedAt }
      : { pausedAt: remaining(session, clock) }
    savePomodoro(pomodoro)
  }

  function resetSession() {
    updateClock()
    const session = pomodoro.session
    if (!session) return
    session.clock = 'pausedAt' in session.clock
      ? { pausedAt: session.duration }
      : { endsAt: clock + session.duration }
    savePomodoro(pomodoro)
  }

  // Apply chat changes after already posted saves and pause editing until the page comes back.
  function queueTeamsChanges() {
    teamsQueued = true
    void applyTeamsChanges()
  }

  async function refreshTeamsCount() {
    if (!showTeamsCount) return
    try {
      pendingTeams = await call<number>('teamsCount')
    } catch {
      // The inbox still handles errors when the user opens it.
    }
  }

  $effect(() => {
    if (showTeamsCount) void refreshTeamsCount()
    else pendingTeams = 0
  })

  async function applyTeamsChanges() {
    if (!teamsQueued || applyingTeams || document.activeElement?.matches('input, textarea, select')) return
    if (document.querySelector('dialog[open]')) return
    applyingTeams = true
    teamsQueued = false
    try {
      const date = view?.readOnly ? view.page.date : undefined
      const next = await call<PageView | null>('teamsApply', { date })
      if (next) view = next
    } catch (e) {
      error = `Couldn't import Teams tasks. ${(e as Error).message}`
    } finally {
      applyingTeams = false
      if (teamsQueued) void applyTeamsChanges()
    }
  }

  async function saveBoard(previous: Page) {
    if (await save()) return true
    if (view?.page.date === previous.date) view.page = previous
    return false
  }

  async function addBoardTask(text: string, lane: Lane) {
    if (locked || clientView) return false
    const previous = $state.snapshot(page)
    let category = page.categories.find(cat => !cat.inClientView && cat.name.trim().toLowerCase() === 'tasks')
    if (!category) {
      page.categories.push({ id: newId(), name: 'Tasks', colour: 'aqua', done: false, collapsed: false, inClientView: false, items: [] })
      category = page.categories[page.categories.length - 1]
    }
    category.items.push(newItem(text))
    setLane(category.items, category.items.length - 1, lane)
    return saveBoard(previous)
  }

  async function editBoardTask(category: Category, item: Item, text: string, lane: Lane) {
    if (locked || clientView) return false
    const current = page.categories.find(cat => cat.id === category.id)
    const index = current?.items.findIndex(entry => entry.id === item.id) ?? -1
    if (!current || index < 0) return false
    const previous = $state.snapshot(page)
    current.items[index].text = text
    setLane(current.items, index, lane)
    return saveBoard(previous)
  }

  /** Asks for a change that C# makes, such as moving a to-do to another day. */
  async function change(method: string, args: object, byAgent = false): Promise<boolean> {
    try {
      undo = null
      show(await call<PageView>(method, args), byAgent)
      error = ''
      return true
    } catch (e) {
      error = `That didn't work. ${(e as Error).message}`
      return false
    }
  }

  const mark = (i: Item) => (i.done ? 'done' : i.waiting ? 'blocked' : i.inProgress ? 'progress' : 'todo')

  /**
   * Puts a fresh page on the screen. When an agent made it, whatever it wrote is typed out and
   * whatever it only ticked gets a flash, so it's plain that the change wasn't yours.
   */
  function show(next: PageView, byAgent = false) {
    const before = byAgent ? new Map(all.map((i) => [i.id, i.text + '\u0000' + mark(i)])) : null
    view = next
    if (!before) return
    const written: { id: string; text: string }[] = []
    const moved: string[] = []
    for (const item of all) {
      const was = before.get(item.id)
      if (was === undefined || (was.split('\u0000')[0] ?? '') !== item.text) written.push(item)
      else if (was.split('\u0000')[1] !== mark(item)) moved.push(item.id)
    }
    if (written.length) void typeIn(written)
    if (moved.length) settle(moved)
  }

  /** If the app has been left open overnight, turn to the new day's page. */
  function turnPage() {
    if (view && view.today !== localIso()) open()
  }

  // In client view the desk takes the colours of the categories on show. It tells you it's on without telling the client.
  $effect(() => {
    repaint()
  })

  function repaint() {
    paintDesk(clientView ? shown.map((c) => c.colour) : null)
    syncTheme()
  }

  /** Matches the title bar to the desk. */
  function syncTheme() {
    call('theme', { background: deskColour(), dark: matchMedia('(prefers-color-scheme: dark)').matches }).catch(() => {})
  }

  onMount(() => {
    open()
    const stopWatchingTeams = onTeamsChanged(refreshTeamsCount)
    onShowTasks(showTasks)
    onTeamsReady(queueTeamsChanges)
    queueTeamsChanges()
    addEventListener('focusout', () => setTimeout(applyTeamsChanges, 0))
    matchMedia('(prefers-color-scheme: dark)').addEventListener('change', repaint)
    addEventListener('focus', turnPage)
    addEventListener('focus', updateClock)
    document.addEventListener('visibilitychange', updateClock)
    updateClock()
    const timerTick = setInterval(updateClock, 250)
    onChanged((by) => {
      if (view?.page.date === localIso()) change('open', {}, by === 'agent')
    })
    call<boolean>('hasQuickAddKey').then((has) => (hasQuickAddKey = has))
    addEventListener('keydown', (e) => {
      if (applyingTeams) return
      if (e.ctrlKey && e.key.toLowerCase() === 'f') {
        e.preventDefault()
        if (clientView) return
        timerOpen = false
        tasks = false
        menu = null
        lookBack = ''
        searching = true
      } else if (e.ctrlKey && e.shiftKey && e.key.toLowerCase() === 'c') {
        e.preventDefault()
        if (!e.repeat) toggleClientView()
      }
    })
    // Never mid-sentence: only while nothing is being typed.
    setInterval(() => {
      const typing = document.hasFocus() && document.activeElement?.matches('input, textarea')
      if (!typing) turnPage()
      void applyTeamsChanges()
    }, 20_000)
    return () => {
      stopWatchingTeams()
      clearInterval(timerTick)
      removeEventListener('focus', updateClock)
      document.removeEventListener('visibilitychange', updateClock)
    }
  })

  // ---- Editing ----

  const newId = () => crypto.randomUUID().replaceAll('-', '')
  const newItem = (text = '', depth = 0): Item => ({ id: newId(), text, done: false, waiting: false, depth, addedOn: view!.today, repeatId: null })
  const at = (cat: Category, item: Item) => cat.items.findIndex((i) => i.id === item.id)

  async function focus(id: string, caret: 'start' | 'end' = 'end') {
    await tick()
    const el = document.getElementById(id) as HTMLTextAreaElement | null
    el?.focus()
    const pos = caret === 'start' ? 0 : (el?.value.length ?? 0)
    el?.setSelectionRange(pos, pos)
    el?.scrollIntoView({ block: 'nearest' })
  }

  function toggle(cat: Category, item: Item) {
    outline.setDone(cat.items, at(cat, item), !item.done)
    save()
  }

  function toggleCategory(cat: Category) {
    const done = !outline.isComplete(cat)
    cat.done = done
    for (const item of cat.items) {
      item.done = done
      if (done) {
        item.waiting = false
        item.inProgress = false
      }
    }
    save()
  }

  function addItem(cat: Category) {
    const item = newItem()
    cat.items.push(item)
    focus(item.id)
  }

  function addCategory(name = '', colour?: string) {
    const unused = COLOURS.find((c) => !page.categories.some((x) => x.colour === c))
    const cat: Category = {
      id: newId(), name, done: false, collapsed: false, inClientView: clientView, items: [],
      colour: colour ?? unused ?? COLOURS[page.categories.length % COLOURS.length],
    }
    page.categories.push(cat)
    view!.recentCategories = view!.recentCategories.filter((r) => r.name !== name)
    save()
    if (name) addItem(page.categories.at(-1)!)
    else focus(cat.id)
  }

  /** On past pages this only changes what you see; save() leaves them alone. */
  function toggleCollapsed(cat: Category) {
    cat.collapsed = !cat.collapsed
    save()
  }

  function cycleColour(cat: Category) {
    cat.colour = COLOURS[(COLOURS.indexOf(cat.colour as any) + 1) % COLOURS.length]
    save()
  }

  function offerUndo(label: string, restore: () => void) {
    clearTimeout(undoTimer)
    undo = { label, restore }
    undoTimer = setTimeout(() => (undo = null), 8000)
  }

  function removeItem(cat: Category, item: Item) {
    const i = at(cat, item)
    const removed = cat.items.splice(i, outline.subtreeEnd(cat.items, i) - i)
    save()
    offerUndo(`Deleted “${item.text}”${ruleFor(item) ? ' for today' : ''}`, () => {
      const target = page.categories.find((c) => c.id === cat.id)
      if (!target) return
      target.collapsed = false
      target.items.splice(Math.min(i, target.items.length), 0, ...removed)
      outline.tidyDepths(target.items)
      outline.reopenAllParents(target.items)
      save()
    })
  }

  function removeCategory(cat: Category) {
    const i = page.categories.findIndex((c) => c.id === cat.id)
    const [removed] = page.categories.splice(i, 1)
    save()
    offerUndo(`Deleted “${cat.name || 'Untitled'}”`, () => {
      page.categories.splice(i, 0, removed)
      save()
    })
  }

  // ---- Waiting, not today, repeats ----

  function openMenu(anchor: Element, cat: Category, item: Item) {
    if (clientView) return
    const r = anchor.getBoundingClientRect()
    menu = { cat, item, x: r.right, y: r.bottom }
  }

  function closeMenu() {
    const id = menu?.item.id
    menu = null
    if (id) document.querySelector<HTMLElement>(`#row-${id} .more`)?.focus({ preventScroll: true })
  }

  function toggleWaiting(item: Item) {
    if (item.done || clientView) return
    item.waiting = !item.waiting
    if (item.waiting) item.inProgress = false
    save()
  }

  async function postpone(item: Item, date: string) {
    menu = null
    const entryId = newId()
    if (await change('postpone', { page: $state.snapshot(page), itemId: item.id, date, entryId })) {
      const day = date === addDays(view!.today, 1) ? 'tomorrow' : `${weekday(date, 'short')} ${short(date)}`
      offerUndo(`Moved to ${day}: “${item.text}”`, () => change('bringBack', { id: entryId }))
    }
  }

  function setRepeat(item: Item, repeat: Repeat | null) {
    menu = null
    change('setRepeat', { page: $state.snapshot(page), itemId: item.id, kind: repeat?.kind ?? null, day: repeat?.day ?? 'sunday' })
  }

  const ruleFor = (item: Item) => (item.repeatId ? view?.repeats.find((r) => r.id === item.repeatId) : undefined)
  const repeatLabel = (r: RepeatRule) =>
    r.kind === 'daily' ? 'every day' : r.kind === 'weekdays' ? 'weekdays' : `${r.day[0].toUpperCase()}${r.day.slice(1)}s`

  /** The small print after a to-do. */
  function details(item: Item): string {
    if (clientView) return ''
    const rule = ruleFor(item)
    const parts = []
    if (rule) parts.push(`↻ ${repeatLabel(rule)}`)
    if (!item.done) {
      const since = item.addedOn < page.date ? `since ${short(item.addedOn)}` : ''
      const text = [item.waiting ? 'waiting' : '', since].filter(Boolean).join(' ')
      if (text) parts.push(text)
    }
    return parts.join(' · ')
  }

  // ---- Client view ----

  async function toggleClientView() {
    tasks = false
    timerOpen = false
    timerSetup = null
    if (!view) return
    if (clientView) {
      await change('setClientView', { on: false })
      return
    }
    if (locked) await open()
    searching = false
    lookBack = ''
    menu = settings = null
    await tick()
    const r = document.querySelector('.eye')?.getBoundingClientRect()
    if (r) picker = { x: document.documentElement.clientWidth - r.right, y: Math.max(r.bottom, 8) }
  }

  async function startClientView(ids: string[]) {
    picker = null
    notice = found = ''
    for (const cat of page.categories) cat.inClientView = ids.includes(cat.id)
    await change('setClientView', { on: true, page: $state.snapshot(page) })
    scrollTo(0, 0)
  }

  // ---- Looking back ----

  /** Tabs show today and the week before it; older pages are under Earlier. */
  const weekAgo = $derived(view ? addDays(view.today, -7) : '')
  const recentDays = $derived(view?.days.filter((d) => d >= weekAgo) ?? [])

  // The board shows one day at a time: the pages there are, plus the days something is postponed to,
  // which have no page of their own until they're opened.
  const boardDays = $derived(view
    ? [...new Set([...view.days, view.today, ...view.later.map((e) => e.date)])]
        .filter((d) => d >= weekAgo || d > view!.today)
        .sort()
        .map((d) => ({ date: d, label: d === view!.today ? `Today ${short(d)}` : `${weekday(d, 'short')} ${short(d)}` }))
    : [])
  const lastOlderDay = $derived(view?.days.find((d) => d < weekAgo))
  const onOlderPage = $derived(!!view && view.page.date < weekAgo)

  function openLookBack() {
    searching = false
    lookBack = (onOlderPage ? page.date : lastOlderDay!).slice(0, 7)
    scrollTo(0, 0)
  }

  // ---- Search and stand-up ----

  async function showHit(hit: SearchHit) {
    await open(hit.date)
    const cat = view?.page.categories.find((c) => c.items.some((i) => i.id === hit.itemId))
    if (cat) cat.collapsed = false
    found = hit.itemId
    await tick()
    document.getElementById(`row-${hit.itemId}`)?.scrollIntoView({ block: 'center' })
  }

  async function copyStandup() {
    try {
      const text = await call<string>('standup')
      notice = text ? 'Copied. Paste it into Teams or Slack.' : 'Nothing to copy yet.'
      setTimeout(() => (notice = ''), 3500)
    } catch (e) {
      error = `Couldn't copy. ${(e as Error).message}`
    }
  }

  function runUndo() {
    const restore = undo?.restore
    undo = null
    restore?.()
  }

  /** Blank lines don't stay on the page. */
  function dropIfBlank(cat: Category, item: Item) {
    const i = at(cat, item)
    if (i < 0 || item.text.trim()) return
    cat.items.splice(i, 1)
    outline.tidyDepths(cat.items)
    outline.reopenAllParents(cat.items)
    save()
  }

  function leaveCategory(cat: Category) {
    if (cat.name.trim() || cat.items.length) return
    const i = page.categories.findIndex((c) => c.id === cat.id)
    if (i >= 0) page.categories.splice(i, 1)
    save()
  }

  function focusNeighbour(el: HTMLElement, by: 1 | -1) {
    const fields = [...document.querySelectorAll<HTMLElement>('[data-field]')]
    const next = fields[fields.indexOf(el) + by]
    if (next) focus(next.id)
  }

  const wraps = (el: HTMLElement) => el.clientHeight > 50

  function itemKeys(e: KeyboardEvent & { currentTarget: HTMLTextAreaElement }, cat: Category, item: Item) {
    if (locked || e.isComposing) return
    const el = e.currentTarget
    const c = shown.findIndex((x) => x.id === cat.id)
    const i = at(cat, item)

    if (e.key === 'Enter' && e.ctrlKey) {
      e.preventDefault()
      if (item.text.trim()) toggle(cat, item)
    } else if (e.key === 'Enter' && e.altKey) {
      e.preventDefault()
      if (item.text.trim()) openMenu(el, cat, item)
    } else if (e.altKey && e.key.toLowerCase() === 'w') {
      e.preventDefault()
      if (item.text.trim()) toggleWaiting(item)
    } else if (e.key === 'Enter') {
      e.preventDefault()
      if (!item.text.trim()) {
        if (!outline.indent(cat.items, i, -1)) el.blur()
        return
      }
      const before = item.text.slice(0, el.selectionStart)
      const after = item.text.slice(el.selectionEnd)
      // At the very start, open a blank line above and leave this one be.
      if (!before && after) {
        const above = newItem('', item.depth)
        cat.items.splice(i, 0, above)
        outline.reopenParents(cat.items, i)
        focus(above.id)
        return
      }
      const hasChildren = outline.subtreeEnd(cat.items, i) > i + 1
      const next = newItem(after.trimStart(), hasChildren ? item.depth + 1 : item.depth)
      item.text = before
      cat.items.splice(i + 1, 0, next)
      outline.reopenParents(cat.items, i + 1)
      save()
      focus(next.id, 'start')
    } else if (e.key === 'Tab') {
      e.preventDefault()
      if (outline.indent(cat.items, i, e.shiftKey ? -1 : 1)) save()
    } else if (e.key === 'Backspace' && !item.text) {
      e.preventDefault()
      focusNeighbour(el, -1)
    } else if (e.altKey && (e.key === 'ArrowUp' || e.key === 'ArrowDown')) {
      e.preventDefault()
      if (outline.move(shown, c, i, e.key === 'ArrowUp' ? -1 : 1)) {
        save()
        focus(item.id)
      }
    } else if (e.key === 'ArrowUp' && (el.selectionEnd === 0 || !wraps(el))) {
      e.preventDefault()
      focusNeighbour(el, -1)
    } else if (e.key === 'ArrowDown' && (el.selectionStart === el.value.length || !wraps(el))) {
      e.preventDefault()
      focusNeighbour(el, 1)
    } else if (e.key === 'Escape') {
      el.blur()
    }
  }

  function nameKeys(e: KeyboardEvent & { currentTarget: HTMLInputElement }, cat: Category) {
    if (locked || e.isComposing) return
    const i = page.categories.findIndex((x) => x.id === cat.id)
    if (e.key === 'Enter') {
      e.preventDefault()
      if (!cat.name.trim()) return e.currentTarget.blur()
      cat.collapsed = false
      const first = newItem()
      cat.items.unshift(first)
      focus(first.id)
    } else if (e.altKey && (e.key === 'ArrowUp' || e.key === 'ArrowDown')) {
      e.preventDefault()
      const at = shown.findIndex((x) => x.id === cat.id)
      const neighbour = shown[at + (e.key === 'ArrowUp' ? -1 : 1)]
      if (!neighbour) return
      const to = page.categories.findIndex((x) => x.id === neighbour.id)
      const [moved] = page.categories.splice(i, 1)
      page.categories.splice(to, 0, moved)
      save()
      focus(cat.id)
    } else if (e.key === 'ArrowUp' || e.key === 'ArrowDown') {
      e.preventDefault()
      focusNeighbour(e.currentTarget, e.key === 'ArrowUp' ? -1 : 1)
    } else if (e.key === 'Escape') {
      e.currentTarget.blur()
    }
  }

  /** Pasting several lines makes several to-dos. */
  function paste(e: ClipboardEvent & { currentTarget: HTMLTextAreaElement }, cat: Category, item: Item) {
    const lines = (e.clipboardData?.getData('text/plain') ?? '').split(/\r?\n/).map((l) => l.trim()).filter(Boolean)
    if (locked || lines.length < 2) return
    e.preventDefault()
    const el = e.currentTarget
    const after = item.text.slice(el.selectionEnd)
    item.text = item.text.slice(0, el.selectionStart) + lines[0]
    const added = lines.slice(1).map((l) => newItem(l, item.depth))
    added.at(-1)!.text += after
    const i = at(cat, item)
    cat.items.splice(i + 1, 0, ...added)
    outline.tidyDepths(cat.items)
    outline.reopenAllParents(cat.items)
    save()
    focus(added.at(-1)!.id)
  }

  function typed(item: Item) {
    if (/[\r\n]/.test(item.text)) item.text = item.text.replace(/[\r\n]+/g, ' ')
    save()
  }
</script>

<!-- Says nothing about what it's for, as the client can see it too. -->
{#if clientView}
  <div class="clientbar">
    <button aria-label="Turn off client view" onclick={toggleClientView}>Turn off</button>
  </div>
{/if}

{#if view}
  <div class="book" class:task-book={(tasks || showTimer) && !clientView} inert={applyingTeams}>
    <main class="paper" aria-label={showTimer ? 'Pomodoro' : tasks && !clientView ? 'Tasks' : weekday(page.date) + ' ' + short(page.date)}>
      <div class="rings" aria-hidden="true"></div>

      {#if showTimer && pomodoro.session}
        <Pomodoro session={pomodoro.session} remaining={timeLeft} completed={completedFocusCount}
          onpause={pauseOrResumeSession} onreset={resetSession} onstop={endSession} onnext={nextSharedTask} />
      {:else if tasks && !clientView}
        <Tasks categories={shown} days={boardDays} day={view.page.date} locked={view.readOnly}
          onday={(date) => void open(date)} {pendingTeams} bind:tab={tasksView} onadd={addBoardTask} onedit={editBoardTask}
          onmove={(category, item, lane) => editBoardTask(category, item, item.text, lane)}
          onremove={removeItem}
          {pomodoroEnabled} onfocus={(item) => (timerSetup = 'task:' + item.id)}
          onpage={(next) => { view = next }} />
      {:else if searching}
        <Search today={view.today} onpick={showHit} onclose={() => (searching = false)} onerror={(m) => (error = m)} />
      {:else if lookBack}
        <LookBack days={view.days} bind:month={lookBack} onopen={open} onclose={() => (lookBack = '')} onerror={(m) => (error = m)} />
      {:else}
        <div class="toolbar">
          {#if !clientView}
            {#if pomodoroEnabled && !locked}
              <FocusButton label="Set focus timer" onclick={() => (timerSetup = '')} />
            {/if}
            <button class="eye" aria-label="Client view" data-tip="Client view (Ctrl+Shift+C)" aria-haspopup="dialog" disabled={locked} onclick={toggleClientView}>
              <svg viewBox="0 0 24 24" aria-hidden="true"><path d="M1.8 12 C5.5 3 18.5 3 22.2 12 C18.5 21 5.5 21 1.8 12 Z" /><circle cx="12" cy="12" r="3.4" /></svg>
            </button>
            <button aria-label="Search" data-tip="Search (Ctrl+F)" onclick={() => (searching = true)}>
              <svg viewBox="0 0 24 24" aria-hidden="true"><circle cx="10.5" cy="10.5" r="6.5" /><path d="M15.4 15.4 L20.5 20.5" /></svg>
            </button>
            <button aria-label="Copy for stand-up" data-tip="Copy for stand-up" onclick={copyStandup}>
              <svg viewBox="0 0 24 24" aria-hidden="true"><path d="M9 8.5 H18.5 Q20 8.5 20 10 V19 Q20 20.5 18.5 20.5 H10 Q8.5 20.5 8.5 19 V8.5 Z" /><path d="M5.5 15.5 Q4 15.5 4 14 V5 Q4 3.5 5.5 3.5 H14 Q15.5 3.5 15.5 5" /></svg>
            </button>
          {/if}
          <button class="cog" aria-label="Settings" data-tip="Settings" aria-haspopup="dialog" onclick={(e) => {
            const r = e.currentTarget.getBoundingClientRect()
            settings = { x: document.documentElement.clientWidth - r.right, y: r.bottom }
          }}>
            <svg viewBox="0 0 24 24" aria-hidden="true"><path d="M10.2 5.2 L10.5 2.5 L13.5 2.5 L13.8 5.2 L15.5 5.9 L17.6 4.2 L19.8 6.4 L18.1 8.5 L18.8 10.2 L21.5 10.5 L21.5 13.5 L18.8 13.8 L18.1 15.5 L19.8 17.6 L17.6 19.8 L15.5 18.1 L13.8 18.8 L13.5 21.5 L10.5 21.5 L10.2 18.8 L8.5 18.1 L6.4 19.8 L4.2 17.6 L5.9 15.5 L5.2 13.8 L2.5 13.5 L2.5 10.5 L5.2 10.2 L5.9 8.5 L4.2 6.4 L6.4 4.2 L8.5 5.9 Z" /><circle cx="12" cy="12" r="2.8" /></svg>
          </button>
        </div>

        <header>
          <h1>{short(page.date)} - To Do</h1>
          <p>
            {weekday(page.date)}{#if all.length}<span class="count">{doneCount} of {all.length} done{#if waitingCount && !clientView}, {waitingCount} waiting{/if}</span>{/if}
          </p>
        </header>

        <p class="note">
          {#if locked}
            A past page. Anything left open was carried forward.
            <button class="link" onclick={() => open()}>Back to today</button>
          {:else if page.carriedFrom && page.carriedCount && !clientView}
            {page.carriedCount} brought over from {weekday(page.carriedFrom)} {short(page.carriedFrom)}
          {/if}
        </p>

        {#if !locked && !shown.length}
          <div class="empty">
            <p>A fresh page.</p>
            <p>Start with a category, like a project, then list what needs doing.</p>
          </div>
        {/if}

        {#each shown as cat (cat.id)}
          <section data-cat={cat.id} class:lifted={drag.id === cat.id} style="--marker: var(--{cat.colour})">
            <div class="row cat">
              <button class="fold" class:collapsed={cat.collapsed} aria-expanded={!cat.collapsed}
                aria-label="Show to-dos in {cat.name || 'category'}" data-tip={cat.collapsed ? 'Expand' : 'Collapse'} onclick={() => toggleCollapsed(cat)}>
                <svg viewBox="0 0 24 24" aria-hidden="true"><path d="M5.5 9 C8 11.2 10 13.4 12.1 15.6 C14 13.2 16.2 11 18.6 8.8" /></svg>
              </button>
              <Tick big done={outline.isComplete(cat)} disabled={locked} seed={cat.id}
                label="{cat.name || 'Category'}, all done" onclick={() => toggleCategory(cat)} />
              <input id={cat.id} data-field class="name" bind:value={cat.name} readonly={locked} placeholder="Category name"
                aria-label="Category name" spellcheck="false" oninput={save} onblur={() => !locked && leaveCategory(cat)}
                onkeydown={(e) => nameKeys(e, cat)} />
              {#if cat.collapsed && cat.items.length}
                <button class="tally" tabindex="-1" onclick={() => toggleCollapsed(cat)}>{cat.items.filter((i) => i.done).length} of {cat.items.length} done</button>
              {/if}
              {#if !locked}
                <span class="tools">
                  {#if pomodoroEnabled && !clientView && cat.items.some(item => !item.done && !item.waiting && item.text.trim())}
                    <FocusButton label={'Set timer for category ' + (cat.name || 'Uncategorised')} onclick={() => (timerSetup = 'category:' + cat.id)} />
                  {/if}
                  <button class="grip" tabindex="-1" aria-hidden="true" data-tip="Drag to move (or Alt + arrows)" onpointerdown={(e) => startDrag(e, 'category', cat.id, page.categories, save)}></button>
                  <button class="swatch" aria-label="Change highlighter colour" data-tip="Change colour" onclick={() => cycleColour(cat)}></button>
                  <button class="x" aria-label="Delete category {cat.name}" data-tip="Delete category" onclick={() => removeCategory(cat)}>×</button>
                </span>
              {/if}
            </div>

            {#if !cat.collapsed}
              <ul>
                {#each cat.items as item (item.id)}
                  <li id="row-{item.id}" class="row" class:done={item.done} class:settled={settled[item.id]} class:found={found === item.id} class:lifted={drag.id === item.id} style="--depth: {item.depth}">
                    {#if !locked && item.text}
                      <button class="grip" tabindex="-1" aria-hidden="true" data-tip="Drag to move (or Alt + arrows)" onpointerdown={(e) => startDrag(e, 'item', item.id, page.categories, save)}></button>
                    {/if}
                    <Tick done={item.done} waiting={item.waiting && !clientView} disabled={locked} seed={item.id} label={item.text || 'New to-do'} onclick={() => toggle(cat, item)} />
                    {#if typing[item.id] !== undefined}
                      <span class="typed" aria-hidden="true">{typing[item.id]}<i></i></span>
                    {:else}
                      <textarea id={item.id} data-field rows="1" bind:value={item.text} readonly={locked}
                        placeholder="What needs doing?" aria-label="To-do" oninput={() => typed(item)}
                        onblur={() => !locked && dropIfBlank(cat, item)} onkeydown={(e) => itemKeys(e, cat, item)}
                        onpaste={(e) => paste(e, cat, item)}></textarea>
                    {/if}
                    {#if details(item)}<span class="since">{details(item)}</span>{/if}
                    {#if !locked && item.text}
                      <span class="tools">
                        {#if pomodoroEnabled && !clientView && !item.done && !item.waiting && item.text.trim()}
                          <FocusButton label={'Set timer for ' + item.text} onclick={() => (timerSetup = 'task:' + item.id)} />
                        {/if}
                        {#if !clientView}<button class="x more" aria-label="Options for {item.text}" aria-haspopup="dialog" data-tip="Waiting, not today, repeat" onclick={(e) => openMenu(e.currentTarget, cat, item)}>⋯</button>{/if}
                        <button class="x" aria-label="Delete {item.text}" data-tip="Delete" onclick={() => removeItem(cat, item)}>×</button>
                      </span>
                    {/if}
                  </li>
                {/each}
              </ul>

              {#if !locked}
                <button class="add" onclick={() => addItem(cat)}><span aria-hidden="true">+</span> Add a to-do</button>
              {/if}
            {/if}
          </section>
        {/each}

        {#if !locked}
          {#if finished}<p class="alldone">All done. See you on the next page.</p>{/if}
          <div class="newcat">
            <button class="addcat" onclick={() => addCategory()}>+ New category</button>
            {#each clientView ? [] : view.recentCategories as r (r.name)}
              <button class="recent" style="--marker: var(--{r.colour})" data-tip="Use {r.name} again"
                onclick={() => addCategory(r.name, r.colour)}>{r.name}</button>
            {/each}
          </div>
          {#if !clientView && (view.later.length || view.repeats.length)}
            <div class="later">
              <h2>Coming up</h2>
              <ul>
                {#each view.later as entry (entry.id)}
                  <li>
                    <span class="when">{weekday(entry.date, 'short')} {short(entry.date)}</span>
                    <span class="what">{entry.category}: {entry.items[0]?.text}</span>
                    <button class="link" onclick={() => change('bringBack', { id: entry.id })}>Do today</button>
                  </li>
                {/each}
                {#each view.repeats as rule (rule.id)}
                  <li>
                    <span class="when">↻ {repeatLabel(rule)}</span>
                    <span class="what">{rule.category}: {rule.text}</span>
                    <button class="link" onclick={() => change('stopRepeat', { id: rule.id })}>Stop</button>
                  </li>
                {/each}
              </ul>
            </div>
          {/if}
          {#if showShortcuts}
            <p class="hint">
              <span><kbd>Enter</kbd> next to-do</span>
              <span><kbd>Tab</kbd> make it a sub-task</span>
              <span><kbd>Alt</kbd> <kbd>↑</kbd> <kbd>↓</kbd> move</span>
              <span><kbd>Ctrl</kbd> <kbd>Enter</kbd> tick off</span>
              {#if !clientView}
                <span><kbd>Alt</kbd> <kbd>W</kbd> waiting</span>
                <span><kbd>Alt</kbd> <kbd>Enter</kbd> more options</span>
                <span><kbd>Ctrl</kbd> <kbd>F</kbd> search</span>
                <span><kbd>Ctrl</kbd> <kbd>Shift</kbd> <kbd>C</kbd> client view</span>
              {/if}
              {#if hasQuickAddKey}<span><kbd>Ctrl</kbd> <kbd>Alt</kbd> <kbd>T</kbd> quick add from any app</span>{/if}
            </p>
          {/if}
        {/if}
      {/if}
    </main>

    {#if !clientView}
      <nav class="tabs" aria-label="Pages">
        {#if pomodoroEnabled && pomodoro.session}
          <button id="pomodoro-tab" class="pomodoro-tab" class:current={showTimer} aria-current={showTimer ? 'page' : undefined} onclick={showPomodoro}>
            <span class="wd">Pomodoro</span>
          </button>
        {/if}
        <button class="tasks-tab" class:current={tasks && !showTimer} aria-current={tasks && !showTimer ? 'page' : undefined} onclick={showTasks}>
          <span class="wd">Tasks</span><AssignmentBadge count={pendingTeams} />
        </button>
        {#each recentDays as day (day)}
          <button class:current={!showTimer && !tasks && day === page.date && !lookBack} aria-current={!showTimer && !tasks && day === page.date && !lookBack ? 'page' : undefined} onclick={() => { timerOpen = tasks = false; open(day) }}>
            <span class="wd">{day === view.today ? 'Today' : weekday(day, 'short')}</span>
            <span>{short(day)}</span>
          </button>
        {/each}
        {#if lastOlderDay}
          <button class="earlier" class:current={!showTimer && !tasks && (onOlderPage || !!lookBack)} aria-label="Earlier pages" data-tip="Pages from more than a week ago" onclick={() => { timerOpen = tasks = false; openLookBack() }}>
            <span class="wd">Earlier</span>
          </button>
        {/if}
      </nav>
    {/if}
  </div>
{/if}

{#if drag.slot}
  <div class="dropline" style="left: {drag.slot.left}px; top: {drag.slot.y}px; width: {drag.slot.width}px"></div>
{/if}

{#if settings}
  <Settings {...settings} bind:showShortcuts {pomodoroEnabled} onpomodoro={setPomodoroEnabled}
    onclose={() => (settings = null)} onerror={(m) => (error = m)} />
{/if}

{#if picker && view}
  <ClientPicker categories={page.categories} {...picker} onstart={startClientView} onclose={() => (picker = null)} />
{/if}

{#if menu && view}
  {@const m = menu}
  <Menu item={m.item} today={view.today} rule={ruleFor(m.item)} x={m.x} y={m.y} onclose={closeMenu}
    onwaiting={() => { toggleWaiting(m.item); closeMenu() }}
    onpostpone={(date) => postpone(m.item, date)} onrepeat={(repeat) => setRepeat(m.item, repeat)} />
{/if}

<Tooltip />

{#if timerSetup !== null && pomodoroEnabled && !clientView}
  <FocusSetup selection={timerSetup} choices={focusChoices()} active={pomodoro.session}
    onstart={startFocus} onclose={() => (timerSetup = null)} />
{/if}

<div class="toasts" aria-live="polite">
  {#if error}<div class="toast bad">{error}</div>{/if}
  {#if notice}<div class="toast">{notice}</div>{/if}
  {#if finishedSession && !clientView}
    {@const session = finishedSession}
    <div class="toast pomodoro-notice">
      <span>{session.kind === 'focus' ? 'Focus session complete.' : 'Break complete.'}</span>
      {#if session.kind === 'focus'}
        <button onclick={() => startSession(session.task, 5, 'shortBreak')}>5-min break</button>
        <button onclick={() => startSession(session.task, 15, 'longBreak')}>15-min break</button>
      {/if}
      <button onclick={() => (finishedSession = null)}>Dismiss</button>
    </div>
  {/if}
  {#if undo}
    <div class="toast"><span>{undo.label}</span><button onclick={runUndo}>Undo</button></div>
  {/if}
</div>
