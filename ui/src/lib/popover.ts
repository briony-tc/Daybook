/** Closes a pop-up when you click elsewhere, scroll or resize. Returns a clean-up for onMount. */
export function closeOnLeave(el: HTMLElement, close: () => void): () => void {
  const away = (e: Event) => {
    if (!(e.target instanceof Node && el.contains(e.target))) close()
  }
  const stop = new AbortController()
  addEventListener('pointerdown', away, { capture: true, signal: stop.signal })
  addEventListener('scroll', away, { signal: stop.signal })
  addEventListener('resize', away, { signal: stop.signal })
  return () => stop.abort()
}
