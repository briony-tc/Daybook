<script lang="ts">
  import { tick } from 'svelte'
  import { laneOf, lanes, type Lane } from './kanban'
  import TeamsInbox from './TeamsInbox.svelte'
  import AssignmentBadge from './AssignmentBadge.svelte'
  import FocusButton from './FocusButton.svelte'
  import type { Category, Item, PageView } from './types'

  let { categories, pendingTeams, pomodoroEnabled, onadd, onedit, onmove, onremove, onfocus, onpage }: {
    categories: Category[]
    pendingTeams: number
    pomodoroEnabled: boolean
    onadd: (text: string, lane: Lane) => Promise<boolean>
    onedit: (category: Category, item: Item, text: string, lane: Lane) => Promise<boolean>
    onmove: (category: Category, item: Item, lane: Lane) => Promise<boolean>
    onremove: (category: Category, item: Item) => void
    onfocus: (item?: Item) => void
    onpage: (view: PageView) => void
  } = $props()

  const cards = $derived(categories.flatMap(category => category.items.filter(item => item.text.trim()).map(item => ({ category, item }))))
  let tab = $state<'board' | 'teams'>('board')
  let dragging = $state('')
  let over = $state<Lane | null>(null)
  let notice = $state('')
  let editor: HTMLDialogElement
  let field: HTMLTextAreaElement
  let selection = $state<{ category: Category; item: Item } | null>(null)
  let title = $state('')
  let lane = $state<Lane>('todo')
  let saving = $state(false)
  let opener: HTMLElement | null = null

  async function edit(next: Lane, card?: { category: Category; item: Item }) {
    opener = document.activeElement instanceof HTMLElement ? document.activeElement : null
    selection = card ?? null
    title = card?.item.text ?? ''
    lane = next
    editor.showModal()
    await tick()
    field.focus()
  }

  async function commit(event: SubmitEvent) {
    event.preventDefault()
    if (!title.trim() || saving) return
    saving = true
    try {
      const ok = selection
        ? await onedit(selection.category, selection.item, title.trim(), lane)
        : await onadd(title.trim(), lane)
      if (ok) editor.close()
    } finally { saving = false }
  }

  async function move(id: string, next: Lane, focus = false) {
    const card = cards.find(entry => entry.item.id === id)
    if (!card || laneOf(card.item) === next) return
    const ok = await onmove(card.category, card.item, next)
    if (ok) notice = 'Moved to ' + lanes.find(column => column.id === next)?.label + '.'
    if (focus) {
      await tick()
      document.getElementById('board-status-' + id)?.focus()
    }
  }

  function startDrag(event: DragEvent, id: string) {
    dragging = id
    event.dataTransfer?.setData('text/plain', id)
    if (event.dataTransfer) event.dataTransfer.effectAllowed = 'move'
  }

  function stopDrag() {
    dragging = ''
    over = null
  }

  function drop(event: DragEvent, lane: Lane) {
    if (!dragging) return
    event.preventDefault()
    void move(dragging, lane)
    stopDrag()
  }
</script>

<div class="tasks">
  <div class="heading">
    <h1>Tasks</h1>
    <div class="switch" role="group" aria-label="Tasks view">
      <button aria-pressed={tab === 'board'} onclick={() => (tab = 'board')}>Board</button>
      <button class="inbox-tab" aria-pressed={tab === 'teams'} onclick={() => (tab = 'teams')}>
        Teams inbox <AssignmentBadge count={pendingTeams} />
      </button>
    </div>
  </div>

  {#if tab === 'board'}
    <div class="board-top">
      <p>Today’s tasks</p>
      <div class="board-controls">
        {#if pomodoroEnabled}
          <FocusButton label="Set focus timer" onclick={() => onfocus()} />
        {/if}
        <button class="primary" onclick={() => edit('todo')}>Add task</button>
      </div>
    </div>
    <p class="sr-only" role="status">{notice}</p>
    <div class="board">
      {#each lanes as column (column.id)}
        {@const matches = cards.filter(card => laneOf(card.item) === column.id)}
        <section class:over={over === column.id} style:--lane-colour={'var(--' + column.colour + ')'}
          aria-label={column.label}
          ondragover={(event) => { if (dragging) { event.preventDefault(); over = column.id } }}
          ondrop={(event) => drop(event, column.id)}>
          <div class="column-head">
            <h2>{column.label}</h2>
            <span aria-label={matches.length + ' tasks'}>{matches.length}</span>
          </div>
          <ul>
            {#each matches as card (card.item.id)}
              <li class:dragging={dragging === card.item.id} draggable="true"
                ondragstart={(event) => startDrag(event, card.item.id)} ondragend={stopDrag}>
                <p class="category">{card.category.name || 'Uncategorised'}</p>
                <p class="task">{card.item.text}</p>
                <div class="card-actions">
                  <select id={'board-status-' + card.item.id} aria-label={'Status for ' + card.item.text}
                    value={column.id} onchange={(event) => move(card.item.id, event.currentTarget.value as Lane, true)}>
                    {#each lanes as option}<option value={option.id}>{option.label}</option>{/each}
                  </select>
                  <button aria-label={'Edit ' + card.item.text} onclick={() => edit(column.id, card)}>Edit</button>
                  {#if pomodoroEnabled && !card.item.done}
                    <span class="card-focus"><FocusButton label={'Set timer for ' + card.item.text} onclick={() => onfocus(card.item)} /></span>
                  {/if}
                </div>
              </li>
            {/each}
          </ul>
          <button class="add-card" aria-label={'Add task to ' + column.label} onclick={() => edit(column.id)}>+ Add task</button>
        </section>
      {/each}
    </div>
  {:else}
    <TeamsInbox {onpage} />
  {/if}

  <dialog bind:this={editor} onclose={() => opener?.focus()} aria-labelledby="task-editor-title">
    <form onsubmit={commit}>
      <h2 id="task-editor-title">{selection ? 'Edit task' : 'Add task'}</h2>
      <label>Task <textarea bind:this={field} bind:value={title} rows="3" required></textarea></label>
      <label>Status
        <select bind:value={lane}>
          {#each lanes as option}<option value={option.id}>{option.label}</option>{/each}
        </select>
      </label>
      <div class="dialog-actions">
        {#if selection}
          <button type="button" class="delete" disabled={saving} onclick={() => {
            if (selection && confirm('Delete this task and its subtasks?')) {
              onremove(selection.category, selection.item)
              editor.close()
            }
          }}>Delete</button>
        {/if}
        <button type="button" disabled={saving} onclick={() => editor.close()}>Cancel</button>
        <button class="primary" disabled={!title.trim() || saving}>Save</button>
      </div>
    </form>
  </dialog>
</div>

<style>
  .tasks { container-type: inline-size; background: var(--paper); min-height: calc(100vh - 124px); padding-bottom: 12px; }
  .heading, .board-top, .column-head, .card-actions, .dialog-actions { display: flex; align-items: center; justify-content: space-between; gap: 8px; }
  .heading { flex-wrap: wrap; padding-bottom: 16px; border-bottom: 1px solid var(--rule); }
  .heading h1 { margin: 0; }
  .switch { display: flex; gap: 3px; padding: 3px; border: 1px solid var(--rule); border-radius: 9px; }
  button, select { border: 1px solid var(--rule); border-radius: 6px; padding: 3px 8px; line-height: 1.5; font-size: 14px; }
  button:hover:not(:disabled), select:hover { border-color: var(--accent); }
  .switch button { border-color: transparent; }
  .inbox-tab { display: inline-flex; align-items: center; gap: 5px; }
  .switch button[aria-pressed="true"], .primary { background: var(--tab); color: var(--tab-ink); border-color: transparent; font-weight: 650; }
  .board-top { margin: 13px 0; color: var(--pencil); font-size: 15px; }
  .board-controls { display: flex; align-items: center; gap: 6px; }
  .board { display: grid; grid-template-columns: repeat(4, minmax(0, 1fr)); gap: 10px; align-items: start; }
  section { margin: 0; padding: 8px; border: 1px solid var(--rule); border-radius: 10px; background: color-mix(in srgb, var(--lane-colour) 13%, var(--paper)); min-height: 126px; }
  section.over { outline: 2px dashed var(--accent); outline-offset: -3px; }
  .column-head { padding: 2px 7px; border-radius: 6px; background: var(--lane-colour); line-height: 1.6; }
  .column-head h2 { margin: 0; font-size: 15px; font-weight: 650; }
  .column-head span { font-size: 13px; }
  li { margin-top: 8px; padding: 8px; border: 1px solid var(--rule); background: var(--paper); border-radius: 7px; cursor: grab; }
  li.dragging { opacity: 0.48; }
  .task, .category { overflow-wrap: anywhere; line-height: 1.45; }
  .task { font-size: 15px; white-space: pre-wrap; }
  .category { color: var(--pencil); font-size: 12px; }
  .card-actions { flex-wrap: wrap; justify-content: flex-start; margin-top: 8px; }
  .card-actions button, .card-actions select { font-size: 12px; max-width: 100%; padding: 2px 4px; }
  .card-focus { display: inline-flex; }
  @media (hover: hover) {
    .card-focus { opacity: 0; }
    li:hover .card-focus, li:focus-within .card-focus { opacity: 1; }
  }
  select { font-family: inherit; background: var(--paper); color: var(--ink); max-width: 100%; }
  .add-card { display: block; margin-top: 8px; color: var(--accent); border-color: transparent; }
  .sr-only { position: absolute; width: 1px; height: 1px; overflow: hidden; clip-path: inset(50%); }
  dialog { color: var(--ink); background: var(--paper); border: 1px solid var(--rule); border-radius: 12px; width: min(420px, calc(100vw - 36px)); padding: 20px; box-shadow: var(--shadow); }
  dialog::backdrop { background: rgb(16 25 39 / 0.36); }
  form { display: grid; gap: 12px; }
  form h2 { margin: 0; font-size: 22px; }
  label { display: grid; gap: 4px; font-size: 15px; line-height: 1.5; }
  textarea, form select { border: 1px solid var(--rule); border-radius: 6px; padding: 6px; line-height: 1.5; }
  textarea:focus, select:focus-visible { outline: 2px solid var(--accent); outline-offset: 2px; }
  .dialog-actions { justify-content: flex-end; }
  .delete { margin-right: auto; }
  @container (max-width: 800px) { .board { grid-template-columns: repeat(2, minmax(0, 1fr)); } }
  @container (max-width: 390px) { .board { grid-template-columns: minmax(0, 1fr); } }
</style>
