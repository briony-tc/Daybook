<script lang="ts">
  import { onMount } from 'svelte'
  import { call } from './bridge'
  import { short, weekday } from './dates'
  import Tick from './Tick.svelte'
  import type { SearchHit } from './types'

  interface Props { today: string; onpick: (hit: SearchHit) => void; onclose: () => void; onerror: (message: string) => void }
  let { today, onpick, onclose, onerror }: Props = $props()

  let query = $state('')
  let hits = $state<SearchHit[] | null>(null)
  let box: HTMLInputElement
  let timer: ReturnType<typeof setTimeout>

  onMount(() => {
    box.focus()
    return () => clearTimeout(timer)
  })

  function search() {
    clearTimeout(timer)
    timer = setTimeout(async () => {
      const asked = query
      try {
        const found = asked.trim() ? await call<SearchHit[]>('search', { query: asked }) : null
        if (asked === query) hits = found
      } catch (e) {
        onerror(`Couldn't search. ${(e as Error).message}`)
      }
    }, 120)
  }

  const when = (hit: SearchHit) => (hit.date === today ? 'Today' : `${weekday(hit.date, 'short')} ${short(hit.date)}`)
</script>

<svelte:window onkeydown={(e) => e.key === 'Escape' && onclose()} />

<header class="search">
  <input bind:this={box} bind:value={query} oninput={search} placeholder="Search your pages" aria-label="Search your pages" spellcheck="false" />
  <button class="link" onclick={onclose}>Close</button>
</header>
<p class="note" aria-live="polite">
  {#if hits}{hits.length ? `${hits.length} found, newest first` : 'Nothing found. Try fewer words.'}{/if}
</p>

<ul class="hits">
  {#each hits ?? [] as hit (hit.date + hit.itemId)}
    <li>
      <button onclick={() => onpick(hit)}>
        <Tick static done={hit.done} waiting={hit.waiting} seed={hit.itemId} />
        <span class="text">{#if hit.category}<b>{hit.category}</b>{/if}{hit.text}</span>
        <span class="since">{hit.done ? 'done ' : ''}{when(hit)}</span>
      </button>
    </li>
  {/each}
</ul>
