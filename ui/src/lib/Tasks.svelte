<script lang="ts">
  import { tick } from 'svelte'
  import { laneOf, lanes, type Lane } from './kanban'
  import TeamsInbox from './TeamsInbox.svelte'
  import AssignmentBadge from './AssignmentBadge.svelte'
  import FocusButton from './FocusButton.svelte'
  import type { Category, Item, PageView } from './types'

  let { categories, days, day, locked, pendingTeams, pomodoroEnabled, tab = $bindable(), onadd, onedit, onmove, onremove, onday, onfocus, onpage }: {
    categories: Category[]
    days: { date: string; label: string }[]
    day: string
    locked: boolean
    pendingTeams: number
    pomodoroEnabled: boolean
    tab: 'board' | 'teams'
    onadd: (text: string, lane: Lane) => Promise<boolean>
    onedit: (category: Category, item: Item, text: string, lane: Lane) => Promise<boolean>
    onmove: (category: Category, item: Item, lane: Lane) => Promise<boolean>
    onremove: (category: Category, item: Item) => void
    onday: (date: string) => void
    onfocus: (item: Item) => void
    onpage: (view: PageView) => void
  } = $props()

  type Card = { category: Category; item: Item }
  const cards = $derived(categories.flatMap(category => category.items.filter(item => item.text.trim()).map(item => ({ category, item }))))
  let editor = $state<{ lane: Lane; id?: string } | null>(null)
  let draft = $state('')
  let saving = $state(false)
  let menu = $state('')
  let deleting = $state('')
  let notice = $state('')
  let opener: HTMLElement | null = null
  let press: { pointer: number; id: string; x: number; y: number; card: HTMLElement } | null = null
  let drag = $state<{ id: string; x: number; y: number; lane: Lane | null } | null>(null)
  let ignoreClick = false

  async function edit(lane: Lane, id?: string, text = '') {
    if (saving || ignoreClick) return
    const focusId = id ? 'board-title-' + id : 'board-add-' + lane
    opener = document.getElementById(focusId)
    menu = deleting = ''
    draft = text
    editor = { lane, id }
    await tick()
    document.getElementById('board-draft')?.focus()
  }

  function closeEditor() {
    editor = null
    void tick().then(() => opener?.focus())
  }

  async function commit(event: SubmitEvent) {
    event.preventDefault()
    const text = draft.trim()
    if (!editor || !text || saving) return
    const { lane, id } = editor
    const card = id ? cards.find(entry => entry.item.id === id) : undefined
    saving = true
    try {
      if (id && !card) return closeEditor()
      const ok = card ? await onedit(card.category, card.item, text, lane) : await onadd(text, lane)
      if (ok) closeEditor()
    } finally { saving = false }
  }

  async function move(id: string, next: Lane, focus = false) {
    const card = cards.find(entry => entry.item.id === id)
    if (!card || laneOf(card.item) === next || saving) return
    const ok = await onmove(card.category, card.item, next)
    if (ok) notice = 'Moved to ' + lanes.find(column => column.id === next)?.label + '.'
    if (focus) {
      await tick()
      document.getElementById('board-status-' + id)?.focus()
    }
  }

  function grab(event: PointerEvent, id: string) {
    if (event.button !== 0 || !event.isPrimary || press || editor || deleting) return
    const target = event.target as Element
    const handle = target.closest('.drag-handle')
    if (!handle && (event.pointerType !== 'mouse' || target.closest('button:not(.task-title), input, select, textarea'))) return
    if (!(event.currentTarget instanceof HTMLElement)) return
    press = { pointer: event.pointerId, id, x: event.clientX, y: event.clientY, card: event.currentTarget }
  }

  function laneAt(x: number, y: number) {
    return (document.elementFromPoint(x, y)?.closest<HTMLElement>('[data-board-lane]')?.dataset.boardLane as Lane | undefined) ?? null
  }

  function track(event: PointerEvent) {
    if (!press || press.pointer !== event.pointerId) return
    if (!drag) {
      if (Math.hypot(event.clientX - press.x, event.clientY - press.y) < 6) return
      press.card.setPointerCapture(event.pointerId)
      menu = ''
    }
    drag = { id: press.id, x: event.clientX, y: event.clientY, lane: laneAt(event.clientX, event.clientY) }
  }

  function finishDrag(event: PointerEvent) {
    if (!press || press.pointer !== event.pointerId) return
    const id = press.id
    const landing = drag && event.type === 'pointerup' ? laneAt(event.clientX, event.clientY) : null
    if (drag) {
      ignoreClick = true
      setTimeout(() => { ignoreClick = false }, 0)
    }
    press = drag = null
    if (landing) void move(id, landing)
  }

  function openMenu(id: string) {
    if (editor || drag) return
    menu = menu === id ? '' : id
    deleting = ''
    if (menu) void tick().then(() => document.getElementById('board-menu-edit-' + id)?.focus())
  }

  function confirmDelete(card: Card) {
    onremove(card.category, card.item)
    deleting = ''
    void tick().then(() => document.querySelector<HTMLElement>('.lane .add-card')?.focus())
  }
</script>

<svelte:window onpointermove={track} onpointerup={finishDrag} onpointercancel={finishDrag}
  onclick={(event) => { if (!(event.target as Element | null)?.closest('.card-menu-wrap')) menu = '' }}
  onkeydown={(event) => {
    if (event.key === 'Escape' && menu) {
      const id = menu
      menu = ''
      document.getElementById('board-menu-' + id)?.focus()
    }
  }} />

{#snippet inlineEditor(label: string)}
  <form class="inline-editor" onsubmit={commit}>
    <textarea id="board-draft" aria-label={label} placeholder="Task description" rows="2" required bind:value={draft}
      onkeydown={(event) => {
        if (event.key === 'Escape' && !saving) { event.preventDefault(); closeEditor() }
        if (event.key === 'Enter' && !event.shiftKey && !event.isComposing) {
          event.preventDefault()
          event.currentTarget.form?.requestSubmit()
        }
      }}></textarea>
    <div class="inline-actions">
      <button type="button" disabled={saving} onclick={closeEditor}>Cancel</button>
      <button class="primary" disabled={!draft.trim() || saving}>{editor?.id ? 'Save' : 'Add'}</button>
    </div>
  </form>
{/snippet}

<div class="tasks">
  <div class="heading">
    <h1>Tasks</h1>
    <div class="heading-right">
      <label class="day-pick">
        <span>Day</span>
        <select value={day} aria-label="Which day's tasks to show" onchange={(event) => onday(event.currentTarget.value)}>
          {#each days as option (option.date)}
            <option value={option.date} selected={option.date === day}>{option.label}</option>
          {/each}
        </select>
      </label>
      <div class="switch" role="group" aria-label="Tasks view">
        <button aria-pressed={tab === 'board'} onclick={() => (tab = 'board')}>Board</button>
        <button class="inbox-tab" aria-pressed={tab === 'teams'} onclick={() => (tab = 'teams')}>
          Teams inbox <AssignmentBadge count={pendingTeams} />
        </button>
      </div>
    </div>
  </div>

  {#if tab === 'board'}
    <p class="sr-only" role="status">{notice}</p>
    <div class="board">
      {#each lanes as column (column.id)}
        {@const matches = cards.filter(card => laneOf(card.item) === column.id)}
        <section class="lane" class:over={drag?.lane === column.id} data-board-lane={column.id}
          style:--lane-colour={'var(--' + column.colour + ')'} aria-label={column.label}>
          <div class="column-head">
            <h2>{column.label}</h2>
            <span aria-label={matches.length + ' tasks'}>{matches.length}</span>
          </div>
          {#if editor?.lane === column.id && !editor.id}
            {@render inlineEditor('New task in ' + column.label)}
          {:else if !locked}
            <button id={'board-add-' + column.id} class="add-card" aria-label={'Add task to ' + column.label}
              disabled={saving} onclick={() => edit(column.id)}>+ Add task</button>
          {/if}
          <ul>
            {#each matches as card (card.item.id)}
              {@const id = card.item.id}
              <li class:dragging={drag?.id === id} onpointerdown={(event) => { if (!locked) grab(event, id) }}
                oncontextmenu={(event) => { event.preventDefault(); if (!locked) openMenu(id) }}>
                <div class="card-top">
                  <p class="category">{card.category.name || 'Uncategorised'}</p>
                  {#if !locked}<span class="drag-handle" aria-hidden="true">⠿</span>{/if}
                </div>
                {#if locked}
                  <p class="task-title">{card.item.text}</p>
                {:else if editor?.id === id}
                  {@render inlineEditor('Edit ' + card.item.text)}
                {:else}
                  <button class="task-title" id={'board-title-' + id} aria-label={'Edit ' + card.item.text}
                    onclick={() => edit(column.id, id, card.item.text)}>{card.item.text}</button>
                  <div class="card-actions">
                    <select id={'board-status-' + id} aria-label={'Status for ' + card.item.text}
                      value={column.id} onchange={(event) => move(id, event.currentTarget.value as Lane, true)}>
                      {#each lanes as option}<option value={option.id}>{option.label}</option>{/each}
                    </select>
                    <span class="card-tools">
                      {#if pomodoroEnabled && !card.item.done && !card.item.waiting}
                        <span class="card-focus"><FocusButton label={'Set timer for ' + card.item.text} onclick={() => onfocus(card.item)} /></span>
                      {/if}
                      <span class="card-menu-wrap">
                        <button class="more" id={'board-menu-' + id} aria-label={'Actions for ' + card.item.text}
                          aria-expanded={menu === id} onclick={() => openMenu(id)}>⋯</button>
                        {#if menu === id}
                          <span class="card-menu">
                            <button id={'board-menu-edit-' + id} onclick={() => edit(column.id, id, card.item.text)}>Edit task</button>
                            <button onclick={() => {
                              menu = ''
                              deleting = id
                              void tick().then(() => document.getElementById('board-delete-cancel-' + id)?.focus())
                            }}>Delete task</button>
                          </span>
                        {/if}
                      </span>
                    </span>
                  </div>
                  {#if deleting === id}
                    <div class="delete-confirm" role="group" aria-label="Confirm delete">
                      <p>Delete this task and its subtasks?</p>
                      <div class="inline-actions">
                        <button id={'board-delete-cancel-' + id} onclick={() => {
                          deleting = ''
                          void tick().then(() => document.getElementById('board-menu-' + id)?.focus())
                        }}>Cancel</button>
                        <button class="danger" onclick={() => confirmDelete(card)}>Delete</button>
                      </div>
                    </div>
                  {/if}
                {/if}
              </li>
            {/each}
          </ul>
        </section>
      {/each}
    </div>
    {#if drag}
      <div class="drag-preview" aria-hidden="true" style:left={drag.x + 12 + 'px'} style:top={drag.y + 12 + 'px'}>
        {cards.find(card => card.item.id === drag?.id)?.item.text}
      </div>
    {/if}
  {:else}
    <TeamsInbox {onpage} />
  {/if}
</div>

<style>
  .tasks { container-type: inline-size; background: var(--paper); min-height: calc(100vh - 124px); padding-bottom: 12px; }
  .heading, .column-head, .card-actions, .card-top { display: flex; align-items: center; justify-content: space-between; gap: 8px; }
  .heading { flex-wrap: wrap; padding-bottom: 16px; border-bottom: 1px solid var(--rule); }
  .heading h1 { margin: 0; }
  .switch { display: flex; gap: 3px; padding: 3px; border: 1px solid var(--rule); border-radius: 9px; }
  button, select { border: 1px solid var(--rule); border-radius: 6px; padding: 3px 8px; line-height: 1.5; font-size: 14px; }
  button:hover:not(:disabled), select:hover { border-color: var(--accent); }
  .switch button { border-color: transparent; }
  .inbox-tab { display: inline-flex; align-items: center; gap: 5px; }
  .switch button[aria-pressed="true"] { background: var(--page-tab); color: var(--page-tab-ink); box-shadow: inset 0 -2px var(--accent); font-weight: 650; }
  .primary { background: var(--tab); color: var(--tab-ink); border-color: transparent; font-weight: 650; }
  .board { display: grid; grid-template-columns: repeat(4, minmax(0, 1fr)); gap: 10px; align-items: stretch; margin-top: 14px; }
  .lane { margin: 0; padding: 8px; border: 1px solid var(--rule); border-radius: 10px; background: color-mix(in srgb, var(--lane-colour) 13%, var(--paper)); min-height: 126px; }
  .lane.over { outline: 2px dashed var(--accent); outline-offset: -3px; }
  .column-head { padding: 2px 7px; border-radius: 6px; background: var(--lane-colour); line-height: 1.6; }
  .column-head h2 { margin: 0; font-size: 15px; font-weight: 650; }
  .column-head span { font-size: 13px; }
  li { margin-top: 8px; padding: 8px; border: 1px solid var(--rule); background: var(--paper); border-radius: 7px; }
  li.dragging { opacity: 0.45; }
  .drag-handle { color: var(--pencil); padding: 0 3px; font-size: 16px; line-height: 1; cursor: grab; touch-action: none; }
  .drag-preview { position: fixed; z-index: 10; pointer-events: none; max-width: min(220px, 40vw); border: 1px solid var(--accent); border-radius: 7px; padding: 4px 9px; background: var(--paper); box-shadow: var(--shadow); overflow-wrap: anywhere; font-size: 14px; line-height: 1.5; }
  .task-title, .category { overflow-wrap: anywhere; line-height: 1.45; }
  .task-title { display: block; width: 100%; text-align: left; padding: 1px 0; border: 0; font-size: 15px; white-space: pre-wrap; }
  .task-title:hover { color: var(--accent); text-decoration: underline; }
  .category { color: var(--pencil); font-size: 12px; }
  .card-actions { flex-wrap: wrap; gap: 4px; margin-top: 6px; }
  .card-actions select { font-size: 12px; max-width: 100%; padding: 2px 4px; }
  .card-tools, .card-focus { display: inline-flex; align-items: center; }
  .card-tools { margin-left: auto; gap: 2px; }
  @media (hover: hover) {
    .card-focus { opacity: 0; }
    li:hover .card-focus, li:focus-within .card-focus { opacity: 1; }
  }
  select { font-family: inherit; background: var(--paper); color: var(--ink); }
  .add-card { display: block; margin-top: 6px; color: var(--accent); border-color: transparent; }
  .card-menu-wrap { position: relative; display: inline-flex; }
  .more { width: 28px; height: 28px; border-color: transparent; padding: 0; font-size: 17px; line-height: 1; color: var(--pencil); }
  .card-menu { position: absolute; top: calc(100% + 2px); right: 0; z-index: 2; display: grid; min-width: 104px; padding: 4px; background: var(--paper); border: 1px solid var(--rule); border-radius: 7px; box-shadow: var(--shadow); }
  .card-menu button { text-align: left; white-space: nowrap; border-color: transparent; }
  .inline-editor { display: grid; gap: 6px; margin-top: 6px; }
  textarea { width: 100%; min-height: 46px; border: 1px solid var(--rule); border-radius: 6px; padding: 5px; background: var(--paper); font-size: 14px; line-height: 1.4; }
  textarea:focus, select:focus-visible { outline: 2px solid var(--accent); outline-offset: 1px; }
  .inline-actions { display: flex; flex-wrap: wrap; justify-content: flex-end; gap: 4px; }
  .inline-actions button { font-size: 12px; }
  .delete-confirm { margin-top: 7px; border-top: 1px solid var(--rule); padding-top: 6px; }
  .delete-confirm p { font-size: 13px; line-height: 1.45; margin-bottom: 5px; }
  .danger { background: var(--coral); color: var(--ink); font-weight: 650; }
  .sr-only { position: absolute; width: 1px; height: 1px; overflow: hidden; clip-path: inset(50%); }
  .heading-right { display: flex; align-items: center; gap: 10px; flex-wrap: wrap; }
  .day-pick { display: inline-flex; align-items: center; gap: 6px; color: var(--pencil); font-size: 13px; }
  .day-pick select { font-family: inherit; background: var(--paper); color: var(--ink); }
  @container (max-width: 800px) { .board { grid-template-columns: repeat(2, minmax(0, 1fr)); } }
  @container (max-width: 390px) { .board { grid-template-columns: minmax(0, 1fr); } }
</style>
