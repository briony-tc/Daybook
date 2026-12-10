<script lang="ts">
  // Chooses which categories a client can see.
  import { onMount } from 'svelte'
  import { closeOnLeave } from './popover'
  import type { Category } from './types'

  interface Props { categories: Category[]; x: number; y: number; onstart: (ids: string[]) => void; onclose: () => void }
  let { categories, x, y, onstart, onclose }: Props = $props()

  let el: HTMLFormElement
  // Always starts empty, so nothing is shown that wasn't chosen this time.
  let picked = $state<string[]>([])

  onMount(() => {
    el.querySelector<HTMLElement>('input')?.focus({ preventScroll: true })
    return closeOnLeave(el, () => onclose())
  })
</script>

<svelte:window onkeydown={(e) => e.key === 'Escape' && onclose()} />

<form class="menu picker" bind:this={el} aria-label="Client view" style="right: {x}px; top: {y}px"
  onsubmit={(e) => { e.preventDefault(); if (picked.length) onstart(picked) }}>
  {#if categories.length}
    <h2>Show a client only these</h2>
    <div class="list">
      {#each categories as cat (cat.id)}
        <label style="--marker: var(--{cat.colour})">
          <input type="checkbox" value={cat.id} bind:group={picked} />
          <b>{cat.name || 'Untitled'}</b>
        </label>
      {/each}
    </div>
    <button class="chip" type="submit" disabled={!picked.length}>Start client view</button>
  {:else}
    <h2>Add a category first, then choose what a client can see.</h2>
  {/if}
</form>
