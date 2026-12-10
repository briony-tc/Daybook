// Client view's colours. Mixing several highlighters into one would go muddy, so they blend from top to bottom, in page order.

const isDark = () => matchMedia('(prefers-color-scheme: dark)').matches
const deskTone = (name: string) => (isDark() ? `oklch(from var(--${name}) 0.3 c h)` : `var(--${name})`)
const barTone = (name: string) => `oklch(from var(--${name}) 0.43 max(c, 0.07) h)`
const blend = (colours: string[]) =>
  `linear-gradient(to bottom in oklab, ${(colours.length > 1 ? colours : [colours[0], colours[0]]).join(', ')})`

let first: string | null = null

/** Colours the desk and bar with these categories' colours, or puts them back if null. */
export function paintDesk(colours: string[] | null) {
  const root = document.documentElement
  const names = [...new Set(colours ?? [])]
  if (colours && !names.length) names.push('lilac') // client view with nothing to show yet
  first = names[0] ?? null
  root.classList.toggle('client', !!first)
  if (!first) return
  root.style.setProperty('--client-desk', blend(names.map(deskTone)))
  root.style.setProperty('--client-bar', barTone(first))
}

/** The desk's colour (its top one, if there are several) as #rrggbb, for the title bar. */
export function deskColour(): string {
  const probe = document.body.appendChild(document.createElement('i'))
  probe.style.color = first ? deskTone(first) : 'var(--desk)'
  const pixel = document.createElement('canvas').getContext('2d')!
  pixel.fillStyle = getComputedStyle(probe).color
  pixel.fillRect(0, 0, 1, 1)
  probe.remove()
  const [r, g, b] = pixel.getImageData(0, 0, 1, 1).data
  return '#' + [r, g, b].map((n) => n.toString(16).padStart(2, '0')).join('')
}
