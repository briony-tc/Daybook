<script lang="ts">
  // The ⋯ menu on a to-do.
  import { onMount } from 'svelte'
  import { addDays, nextMonday, short } from './dates'
  import { DAYS, type Item, type Repeat, type RepeatRule } from './types'

  interface Props {
    item: Item
    today: string
    rule?: RepeatRule
    x: number
    y: number
    onwaiting: () => void
    onpostpone: (date: string) => void
    onrepeat: (repeat: Repeat | null) => void
    onclose: () => void
  }
  let { item, today, rule, x, y, onwaiting, onpostpone, onrepeat, onclose }: Props = $props()

  let el: HTMLDivElement
  let left = $state(0)
  let top = $state(0)
  let date = $state('')

  const tomorrow = $derived(addDays(today, 1))
  const monday = $derived(nextMonday(today))
  const current = $derived(!rule ? '' : rule.kind === 'weekly' ? rule.day : rule.kind)

  onMount(() => {
    left = Math.max(8, Math.min(x - el.offsetWidth, document.documentElement.clientWidth - el.offsetWidth - 8))
    top = Math.max(8, Math.min(y, innerHeight - el.offsetHeight - 8))
    el.querySelector<HTMLElement>('button, select')?.focus({ preventScroll: true })
    const away = (e: Event) => {
      if (!(e.target instanceof Node && el.contains(e.target))) onclose()
    }
    const stop = new AbortController()
    addEventListener('pointerdown', away, { capture: true, signal: stop.signal })
    addEventListener('scroll', away, { signal: stop.signal })
    addEventListener('resize', away, { signal: stop.signal })
    return () => stop.abort()
  })

  function chooseRepeat(value: string) {
    if (!value) onrepeat(null)
    else if (value === 'daily' || value === 'weekdays') onrepeat({ kind: value, day: 'sunday' })
    else onrepeat({ kind: 'weekly', day: value })
  }
</script>

<div class="menu" bind:this={el} role="dialog" aria-label="Options for {item.text}" tabindex="-1" style="left: {left}px; top: {top}px"
  onkeydown={(e) => { if (e.key === 'Escape') { e.stopPropagation(); onclose() } }}>
  {#if !item.done}
    <button class="wide" onclick={onwaiting}>
      {item.waiting ? 'Not waiting any more' : 'Waiting on someone'} <kbd>Alt W</kbd>
    </button>
    <h2>Not today</h2>
    <div class="chips">
      <button class="chip" onclick={() => onpostpone(tomorrow)}>Tomorrow</button>
      {#if monday !== tomorrow}<button class="chip" onclick={() => onpostpone(monday)}>Mon {short(monday)}</button>{/if}
    </div>
    <div class="chips">
      <input type="date" aria-label="Choose a date" bind:value={date} min={tomorrow} />
      <button class="chip" disabled={!(date > today)} onclick={() => onpostpone(date)}>Move</button>
    </div>
  {/if}
  <label>
    <span>Repeat</span>
    <select value={current} onchange={(e) => chooseRepeat(e.currentTarget.value)}>
      <option value="">Never</option>
      <option value="daily">Every day</option>
      <option value="weekdays">Weekdays</option>
      {#each DAYS as day}<option value={day}>{day[0].toUpperCase() + day.slice(1)}s</option>{/each}
    </select>
  </label>
</div>
