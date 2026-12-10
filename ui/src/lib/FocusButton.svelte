<script lang="ts">
  let { label, onclick }: { label: string; onclick: () => void } = $props()
</script>

<button class="focus-button" type="button" aria-label={label} data-tip={label} aria-haspopup="dialog" {onclick}>
  <svg viewBox="0 0 24 24" aria-hidden="true">
    <path d="M6 3h12M6 21h12M7 3v3c0 3 2 4 5 6-3 2-5 3-5 6v3M17 3v3c0 3-2 4-5 6 3 2 5 3 5 6v3" />
  </svg>
</button>

<style>
  .focus-button { display: inline-grid; place-items: center; width: 28px; height: 28px; flex: none; border-radius: 6px; color: var(--pencil); }
  .focus-button:hover { color: var(--accent); background: var(--rule); }
  svg { width: 17px; height: 17px; fill: none; stroke: currentColor; stroke-width: 1.65; stroke-linecap: round; stroke-linejoin: round; }
</style>
