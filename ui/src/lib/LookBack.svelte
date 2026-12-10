<script lang="ts">
  // What got finished, a month at a time.
  import { call } from './bridge'
  import { monthName, short, weekday } from './dates'
  import Tick from './Tick.svelte'
  import type { HistoryDay } from './types'

  interface Props {
    /** Every day with a page, newest first. */
    days: string[]
    /** yyyy-mm */
    month: string
    onopen: (date: string) => void
    onclose: () => void
    onerror: (message: string) => void
  }
  let { days, month = $bindable(), onopen, onclose, onerror }: Props = $props()

  let history = $state<HistoryDay[] | null>(null)

  const months = $derived([...new Set(days.map((d) => d.slice(0, 7)))])
  const older = $derived(months.find((m) => m < month))
  const newer = $derived(months.findLast((m) => m > month))
  const total = $derived(history?.reduce((sum, d) => sum + d.done.length, 0) ?? 0)

  $effect(() => {
    const asked = month
    if (!asked) return
    call<HistoryDay[]>('history', { month: `${asked}-01` })
      .then((found) => {
        if (asked === month) history = found
      })
      .catch((e: Error) => onerror(`Couldn't look back. ${e.message}`))
  })

  function go(to: string | undefined) {
    if (to) month = to
    scrollTo(0, 0)
  }
</script>

<svelte:window onkeydown={(e) => e.key === 'Escape' && onclose()} />

<header>
  <div class="month">
    <button aria-label="Earlier month" data-tip={older ? monthName(older) : undefined} disabled={!older} onclick={() => go(older)}>‹</button>
    <h1>{monthName(month)}</h1>
    <button aria-label="Later month" data-tip={newer ? monthName(newer) : undefined} disabled={!newer} onclick={() => go(newer)}>›</button>
  </div>
  <button class="link" onclick={onclose}>Close</button>
</header>
<p class="note" aria-live="polite">{#if history}{total} {total === 1 ? 'to-do' : 'to-dos'} finished{/if}</p>

{#each history ?? [] as day (day.date)}
  <section class="past">
    <h2>
      <button onclick={() => onopen(day.date)}>{weekday(day.date)} {short(day.date)}</button>
    </h2>
    <ul>
      {#each day.done as item}
        <li>
          <Tick static done seed={item.text} />
          <span>{#if item.category}<b>{item.category}</b>{/if}{item.text}</span>
        </li>
      {:else}
        <li class="none">Nothing finished</li>
      {/each}
    </ul>
  </section>
{/each}
