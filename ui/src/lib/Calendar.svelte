<script lang="ts">
  // Picks a day. Part of the page rather than a Windows pop-up, which can open in the wrong place.
  import { tick } from 'svelte'
  import { addDays, addMonths, longDate, monthName, mondayOf } from './dates'

  interface Props { min: string; onpick: (date: string) => void }
  let { min, onpick }: Props = $props()

  let grid: HTMLDivElement
  /** The day the arrow keys are on. Svelte only needs its starting value from min. */
  // svelte-ignore state_referenced_locally
  let cursor = $state(min)

  const month = $derived(cursor.slice(0, 7))
  const first = $derived(mondayOf(`${month}-01`))
  const days = $derived(Array.from({ length: 42 }, (_, i) => addDays(first, i))
    // Leave off a last week that's entirely next month.
    .filter((_, i, all) => all[i - (i % 7)].slice(0, 7) <= month))

  const steps: Record<string, (d: string) => string> = {
    ArrowLeft: (d) => addDays(d, -1),
    ArrowRight: (d) => addDays(d, 1),
    ArrowUp: (d) => addDays(d, -7),
    ArrowDown: (d) => addDays(d, 7),
    PageUp: (d) => addMonths(d, -1),
    PageDown: (d) => addMonths(d, 1),
  }

  function go(to: string) {
    cursor = to < min ? min : to
  }

  async function keys(e: KeyboardEvent) {
    const step = steps[e.key]
    if (!step) return
    e.preventDefault()
    go(step(cursor))
    await tick()
    focus()
  }

  export function focus() {
    grid.querySelector<HTMLElement>('[tabindex="0"]')?.focus({ preventScroll: true })
  }
</script>

<div class="calendar">
  <div class="top">
    <button type="button" aria-label="Earlier month" disabled={month <= min.slice(0, 7)} onclick={() => go(addMonths(cursor, -1))}>‹</button>
    <b aria-live="polite">{monthName(month)}</b>
    <button type="button" aria-label="Later month" onclick={() => go(addMonths(cursor, 1))}>›</button>
  </div>
  <!-- svelte-ignore a11y_no_static_element_interactions -->
  <div class="grid" bind:this={grid} onkeydown={keys}>
    {#each ['M', 'T', 'W', 'T', 'F', 'S', 'S'] as day}<span aria-hidden="true">{day}</span>{/each}
    {#each days as day (day)}
      <button type="button" class:outside={day.slice(0, 7) !== month} tabindex={day === cursor ? 0 : -1} disabled={day < min}
        aria-label={longDate(day)} onclick={() => onpick(day)}>{Number(day.slice(8))}</button>
    {/each}
  </div>
</div>

<style>
  .calendar { margin-bottom: 8px; }
  .top { display: flex; align-items: center; justify-content: space-between; }
  .top button { width: 32px; height: 32px; font-size: 24px; line-height: 28px; color: var(--accent); border-radius: 8px; }
  .top b { font-weight: 600; }
  .grid { display: grid; grid-template-columns: repeat(7, 1fr); text-align: center; font-size: 15px; line-height: 30px; }
  .grid span { color: var(--pencil); font-size: 13px; }
  .grid button { height: 30px; border-radius: 8px; }
  .outside { color: var(--pencil); }
  button:hover:not(:disabled) { background: var(--tab); color: var(--tab-ink); }
  button:disabled { opacity: 0.35; }
</style>
