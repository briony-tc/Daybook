<script lang="ts">
  import { untrack } from 'svelte'
  import type { CategoryMode, FocusOptions, FocusTarget, Session } from './pomodoro'

  let { selection, choices, active, onstart, onclose }: {
    selection: string
    choices: { key: string; label: string; target: Exclude<FocusTarget, null> }[]
    active: Session | null
    onstart: (target: FocusTarget, options: FocusOptions) => void
    onclose: () => void
  } = $props()

  let dialog = $state<HTMLDialogElement>()
  let selected = $state(untrack(() => selection))
  let minutes = $state<number | undefined>(untrack(() => selection.startsWith('category:') ? 15 : 25))
  let mode = $state<CategoryMode>('sequence')
  let breakMinutes = $state<number | undefined>(5)
  const presets = [15, 25, 50]
  const target = $derived(choices.find(choice => choice.key === selected)?.target ?? null)
  const isCategory = $derived(target !== null && 'tasks' in target)
  const hasBreaks = $derived(isCategory && mode === 'sequence')
  const valid = $derived(minutes !== undefined && Number.isInteger(minutes) && minutes >= 1 && minutes <= 180
    && (!hasBreaks || (breakMinutes !== undefined && Number.isInteger(breakMinutes) && breakMinutes >= 1 && breakMinutes <= 60)))

  $effect(() => {
    if (dialog && !dialog.open) dialog.showModal()
  })

  function start(event: SubmitEvent) {
    event.preventDefault()
    if (minutes === undefined || !valid) return
    onstart(target, { minutes, mode, breakMinutes: breakMinutes ?? 5 })
  }
</script>

<dialog bind:this={dialog} aria-labelledby="focus-setup-heading" onclose={onclose}>
  <form onsubmit={start}>
    <h2 id="focus-setup-heading">Set a focus timer</h2>
    {#if active}<p class="replace">Starting a new timer ends the current session.</p>{/if}
    <label for="focus-target">Focus on</label>
    <select id="focus-target" bind:value={selected}>
      <option value="">No task or category</option>
      <optgroup label="Categories">
        {#each choices.filter(choice => 'tasks' in choice.target) as choice (choice.key)}
          <option value={choice.key}>{choice.label}</option>
        {/each}
      </optgroup>
      <optgroup label="Tasks">
        {#each choices.filter(choice => !('tasks' in choice.target)) as choice (choice.key)}
          <option value={choice.key}>{choice.label}</option>
        {/each}
      </optgroup>
    </select>
    {#if isCategory}
      <label for="category-mode">Work through this category</label>
      <select id="category-mode" bind:value={mode}>
        <option value="sequence">One timer per task, with breaks</option>
        <option value="shared">One shared timer for all tasks</option>
      </select>
    {/if}
    <label for="focus-minutes">{hasBreaks ? 'Focus duration per task' : 'Focus duration'}</label>
    <div class="duration">
      <input id="focus-minutes" type="number" min="1" max="180" step="1" required bind:value={minutes} />
      <span>minutes</span>
    </div>
    {#if hasBreaks}
      <label class="break-label" for="focus-break-minutes">Break between tasks</label>
      <div class="duration">
        <input id="focus-break-minutes" type="number" min="1" max="60" step="1" required bind:value={breakMinutes} />
        <span>minutes</span>
      </div>
    {/if}
    <div class="presets" role="group" aria-label="Duration presets">
      {#each presets as preset}
        <button type="button" aria-pressed={minutes === preset} onclick={() => (minutes = preset)}>{preset} min</button>
      {/each}
    </div>
    <div class="actions">
      <button type="button" onclick={() => dialog?.close()}>Cancel</button>
      <button class="primary" disabled={!valid}>{active ? 'Replace timer' : 'Start focus'}</button>
    </div>
  </form>
</dialog>

<style>
  dialog { width: min(400px, calc(100vw - 36px)); padding: 24px; border: 1px solid var(--rule); border-radius: 13px; background: var(--paper); color: var(--ink); box-shadow: var(--shadow); line-height: 1.55; }
  dialog::backdrop { background: rgb(25 44 62 / 26%); }
  h2 { font-size: 24px; margin: 0 0 13px; line-height: 1.35; }
  .replace { margin-bottom: 10px; font-size: 14px; }
  label { font-weight: 600; font-size: 15px; display: block; margin-bottom: 5px; }
  .duration { display: flex; align-items: center; gap: 7px; color: var(--pencil); font-size: 14px; margin-bottom: 8px; }
  input, select { border: 1px solid var(--rule); border-radius: 6px; padding: 4px 7px; color: var(--ink); background: var(--paper); font: inherit; font-size: 14px; }
  input { width: 76px; }
  select { width: 100%; margin-bottom: 12px; }
  input:focus-visible, select:focus-visible { outline: 2px solid var(--accent); outline-offset: 1px; }
  .break-label { margin-top: 10px; }
  .presets, .actions { display: flex; gap: 6px; flex-wrap: wrap; }
  .actions { justify-content: flex-end; border-top: 1px solid var(--rule); padding-top: 14px; margin-top: 18px; }
  button { border: 1px solid var(--rule); border-radius: 6px; padding: 3px 9px; font-size: 14px; }
  button[aria-pressed="true"] { background: color-mix(in srgb, var(--tab) 38%, var(--paper)); border-color: var(--tab); }
  .primary { background: var(--tab); color: var(--tab-ink); font-weight: 650; border-color: transparent; }
  button:disabled { opacity: 0.5; }
</style>
