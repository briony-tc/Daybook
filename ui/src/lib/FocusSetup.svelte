<script lang="ts">
  import type { FocusTask, Session } from './pomodoro'

  let { task, active, onstart, onclose }: {
    task: FocusTask
    active: Session | null
    onstart: (task: FocusTask, minutes: number) => void
    onclose: () => void
  } = $props()

  let dialog = $state<HTMLDialogElement>()
  let minutes = $state<number | undefined>(25)
  const presets = [15, 25, 50]
  const valid = $derived(minutes !== undefined && Number.isInteger(minutes) && minutes >= 1 && minutes <= 180)

  $effect(() => {
    if (dialog && !dialog.open) dialog.showModal()
  })

  function start(event: SubmitEvent) {
    event.preventDefault()
    if (minutes === undefined || !valid) return
    onstart(task, minutes)
  }
</script>

<dialog bind:this={dialog} aria-labelledby="focus-setup-heading" onclose={onclose}>
  <form onsubmit={start}>
    <h2 id="focus-setup-heading">Set a focus timer</h2>
    <div class="task">
      {#if task.category}<span>{task.category}</span>{/if}
      <strong>{task.title}</strong>
    </div>
    {#if active}<p class="replace">Starting a new timer ends the current session.</p>{/if}
    <label for="focus-minutes">Focus duration</label>
    <div class="duration">
      <input id="focus-minutes" type="number" min="1" max="180" step="1" required bind:value={minutes} />
      <span>minutes</span>
    </div>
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
  .task { border-radius: 8px; padding: 9px 12px; margin-bottom: 16px; background: color-mix(in srgb, var(--lilac) 25%, var(--paper)); overflow-wrap: anywhere; }
  .task span { display: block; color: var(--pencil); font-size: 13px; }
  .task strong { font-size: 17px; font-weight: 650; }
  .replace { margin-bottom: 10px; font-size: 14px; }
  label { font-weight: 600; font-size: 15px; display: block; margin-bottom: 5px; }
  .duration { display: flex; align-items: center; gap: 7px; color: var(--pencil); font-size: 14px; margin-bottom: 8px; }
  input { width: 76px; border: 1px solid var(--rule); border-radius: 6px; padding: 4px 7px; color: var(--ink); }
  input:focus-visible { outline: 2px solid var(--accent); outline-offset: 1px; }
  .presets, .actions { display: flex; gap: 6px; flex-wrap: wrap; }
  .actions { justify-content: flex-end; border-top: 1px solid var(--rule); padding-top: 14px; margin-top: 18px; }
  button { border: 1px solid var(--rule); border-radius: 6px; padding: 3px 9px; font-size: 14px; }
  button[aria-pressed="true"] { background: color-mix(in srgb, var(--tab) 38%, var(--paper)); border-color: var(--tab); }
  .primary { background: var(--tab); color: var(--tab-ink); font-weight: 650; border-color: transparent; }
  button:disabled { opacity: 0.5; }
</style>
