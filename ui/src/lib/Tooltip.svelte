<script lang="ts">
  // One tooltip for the whole app: shows the data-tip of whatever is hovered or reached by keyboard.
  import { onMount, tick } from 'svelte'

  let tip = $state<{ text: string; colour: string } | null>(null)
  let left = $state(0)
  let top = $state(0)
  let el = $state<HTMLDivElement>()
  let timer: ReturnType<typeof setTimeout>
  let target: HTMLElement | null = null

  function hide() {
    clearTimeout(timer)
    target = null
    // Not straight away: removing a focused button fires focusout while Svelte is still drawing.
    queueMicrotask(() => {
      if (!target) tip = null
    })
  }

  function showFor(node: EventTarget | null, delay: number) {
    const next = node instanceof Element ? node.closest<HTMLElement>('[data-tip]') : null
    if (next === target) return
    hide()
    target = next
    if (next) timer = setTimeout(show, delay)
  }

  async function show() {
    if (!target?.isConnected) return hide()
    // In a category's colour if it belongs to one.
    const colour = getComputedStyle(target).getPropertyValue('--marker') || 'var(--yellow)'
    tip = { text: target.dataset.tip!, colour }
    await tick()
    if (!el || !target) return
    const r = target.getBoundingClientRect()
    const room = document.documentElement.clientWidth - el.offsetWidth - 8
    left = Math.max(8, Math.min(r.left + r.width / 2 - el.offsetWidth / 2, room))
    top = r.bottom + 6 + el.offsetHeight > innerHeight ? r.top - el.offsetHeight - 6 : r.bottom + 6
  }

  onMount(() => {
    const stop = new AbortController()
    const on = { signal: stop.signal }
    addEventListener('pointerover', (e) => showFor(e.buttons ? null : e.target, 250), on)
    document.documentElement.addEventListener('pointerleave', hide, on)
    addEventListener('focusin', (e) => {
      if ((e.target as Element).matches(':focus-visible')) showFor(e.target, 0)
    }, on)
    for (const event of ['focusout', 'pointerdown', 'keydown', 'blur']) addEventListener(event, hide, on)
    addEventListener('scroll', hide, { ...on, capture: true })
    return () => stop.abort()
  })
</script>

{#if tip}
  <div class="tooltip" bind:this={el} aria-hidden="true" style="left: {left}px; top: {top}px; --marker: {tip.colour}">{tip.text}</div>
{/if}
