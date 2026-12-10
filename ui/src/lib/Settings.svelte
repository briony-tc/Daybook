<script lang="ts">
  import { onMount } from 'svelte'
  import { call } from './bridge'

  interface Props { x: number; y: number; showShortcuts: boolean; onclose: () => void; onerror: (message: string) => void }
  let { x, y, showShortcuts = $bindable(), onclose, onerror }: Props = $props()

  let el: HTMLDivElement
  let box: HTMLInputElement
  let startup = $state<boolean | null>(null)

  onMount(() => {
    const away = (e: Event) => {
      if (!(e.target instanceof Node && el.contains(e.target))) onclose()
    }
    const stop = new AbortController()
    addEventListener('pointerdown', away, { capture: true, signal: stop.signal })
    addEventListener('scroll', away, { signal: stop.signal })
    addEventListener('resize', away, { signal: stop.signal })
    // Asked for each time, since Windows can change it too.
    call<boolean>('getOpenAtStartup').then((on) => {
      startup = on
      box.focus()
    })
    return () => stop.abort()
  })

  async function set(on: boolean) {
    try {
      startup = await call<boolean>('setOpenAtStartup', { on })
    } catch (e) {
      startup = !on
      onerror(`Couldn't change that setting. ${(e as Error).message}`)
    }
  }
</script>

<div class="menu settings" bind:this={el} role="dialog" aria-label="Settings" tabindex="-1" style="right: {x}px; top: {y}px"
  onkeydown={(e) => { if (e.key === 'Escape') onclose() }}>
  <label>
    <input bind:this={box} type="checkbox" checked={startup ?? false} disabled={startup === null} onchange={(e) => set(e.currentTarget.checked)} />
    Open Daybook when Windows starts
  </label>
  <label>
    <input type="checkbox" bind:checked={showShortcuts} />
    Show keyboard shortcuts on the page
  </label>
</div>
