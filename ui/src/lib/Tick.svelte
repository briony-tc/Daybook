<script lang="ts">
  // A pen-drawn box that gets scribbled in when it's done.
  interface Props {
    done: boolean; seed: string; label?: string; waiting?: boolean; disabled?: boolean; big?: boolean
    /** Just the picture, not a button. */
    static?: boolean
    onclick?: () => void
  }
  let { done, seed, label = '', waiting = false, disabled = false, big = false, static: picture = false, onclick }: Props = $props()

  const half = 'M4.6 6.5 L5.6 12 L6.8 9 L5.2 19.4 L9.6 12 L8.4 19.8 L13 15 L12.6 20 L17 18 L20 20'

  const boxes = [
    'M4.2 4.6 C9 3.8 15 4.2 20 4 C20.4 9 19.7 15 20.2 20.1 C15 20.4 9 19.7 4 20.2 C4.4 15 3.7 10 4.6 3.6',
    'M3.8 4.2 C9 4.6 14 3.6 20.3 4.4 C19.8 9 20.4 14 19.8 19.8 C14 20.4 9 19.9 4.3 20 C3.7 14 4.4 9 4 3.4',
    'M4.5 3.9 C10 4.3 15 4.3 19.7 3.8 C20.2 10 20 15 20.4 20.3 C15 19.8 10 20.4 3.8 19.8 C4.3 14 4 9 4.2 3.2',
  ]
  const scribbles = [
    'M5 8 L8 4.5 L5 12 L12 4.5 L4.6 16.5 L16 4.4 L5 20 L19.5 5 L7.5 20 L19.8 9 L11 20 L19.6 13 L14.5 20.4 L20 17',
    'M19 7 L16 4.6 L19.6 11 L12 4.4 L20 16 L8 4.6 L19.4 20 L5 4.8 L16 20 L4.6 8.5 L12.5 20.3 L4.4 13 L9 20 L4.8 17',
    'M4.6 6.5 L19.6 5 L4.8 9 L20.2 8 L4.2 11.8 L19.5 11 L5 14.4 L20 13.8 L4.4 17.2 L19.8 16.6 L5 20 L19.4 19.4',
  ]
  const n = $derived([...seed].reduce((sum, ch) => sum + ch.charCodeAt(0), 0))
</script>

{#snippet box()}
  <svg viewBox="0 0 24 24" aria-hidden="true">
    <path class="scribble" pathLength="1" d={scribbles[n % 3]} />
    {#if waiting && !done}<path class="half" d={half} />{/if}
    <path class="box" d={boxes[(n >> 2) % 3]} />
  </svg>
{/snippet}

{#if picture}
  <span class="tick" class:done>{@render box()}</span>
{:else}
  <button type="button" class="tick" role="checkbox" aria-checked={done} aria-label={label + (waiting && !done ? ', waiting' : '')}
    class:done class:big {disabled} {onclick}>{@render box()}</button>
{/if}

<style>
  .tick { flex: none; width: 32px; height: var(--row); padding: 0; display: grid; place-items: center; }
  svg { width: 21px; height: 21px; overflow: visible; }
  .big svg { width: 24px; height: 24px; }
  path { fill: none; stroke: var(--ink); stroke-linecap: round; stroke-linejoin: round; }
  .box { stroke-width: 1.6; }
  .scribble { stroke-width: 2.3; stroke-dasharray: 1; stroke-dashoffset: 1; opacity: 0; }
  .done .scribble { opacity: 0.9; stroke-dashoffset: 0; transition: stroke-dashoffset 0.42s ease-out; }
  .half { stroke-width: 2.3; opacity: 0.9; }
  button.tick:not(:disabled, .done):hover .box { stroke-width: 2.4; }
</style>
