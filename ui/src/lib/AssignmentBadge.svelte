<script lang="ts">
  let { count }: { count: number } = $props()
</script>

{#if count > 0}
  <span class="badge">
    <span aria-hidden="true">{count > 99 ? '99+' : count}</span>
    <span class="sr-only">{count} pending Teams {count === 1 ? 'assignment' : 'assignments'}</span>
  </span>
{/if}

<style>
  .badge { min-width: 16px; border-radius: 999px; padding: 0 3px; background: var(--accent); color: var(--paper); font: 650 10px/16px system-ui, sans-serif; text-align: center; }
  .sr-only { position: absolute; width: 1px; height: 1px; overflow: hidden; clip-path: inset(50%); }
</style>
