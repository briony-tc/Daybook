<script lang="ts">
  import { onMount } from 'svelte'
  import { call, onTeamsChanged } from './bridge'
  import type { PageView } from './types'

  interface Assignment { key: string; text: string; sender: string; created: string }
  interface TeamsView {
    account: string | null
    status: string | null
    inbox: { pending: Assignment[]; muted: Assignment[] }
  }
  type Decision = 'accept' | 'mute' | 'unmute'

  let { onpage }: { onpage: (view: PageView) => void } = $props()
  let teams = $state<TeamsView>()
  let busy = $state(false)
  let error = $state('')
  let notice = $state('')
  const dates = new Intl.DateTimeFormat(undefined, { dateStyle: 'medium', timeStyle: 'short' })

  async function load() {
    teams = await call<TeamsView>('teamsView')
  }

  async function run(action: () => Promise<void>) {
    if (busy) return
    busy = true
    error = ''
    try { await action() }
    catch (e) { error = (e as Error).message }
    finally { busy = false }
  }

  onMount(() => {
    void run(load)
    return onTeamsChanged(() => { if (!busy) void run(load) })
  })

  function connection(on: boolean) {
    return run(async () => { teams = await call<TeamsView>('teamsConnect', { on }) })
  }

  function sync() {
    return run(async () => { teams = await call<TeamsView>('teamsSync') })
  }

  function decide(key: string, decision: Decision) {
    return run(async () => {
      onpage(await call<PageView>('teamsDecision', { key, decision }))
      await load()
      notice = decision === 'accept' ? 'Added to today’s Teams tasks.'
        : decision === 'mute' ? 'Assignment muted.' : 'Assignment returned to the inbox.'
    })
  }
</script>

<div class="connection">
  <div>
    <h2>Microsoft Teams</h2>
    {#if teams}<p>{teams.account ?? 'Disconnected'}</p>{/if}
    {#if teams?.account}<p>Checks every 30 seconds while Daybook is running.</p>{/if}
  </div>
  <div class="actions">
    {#if teams?.account}
      {#if teams.status?.startsWith('Sign in')}
        <button class="primary" disabled={busy} onclick={() => connection(true)}>Sign in again</button>
      {/if}
      <button disabled={busy} onclick={sync}>Sync now</button>
      <button disabled={busy} onclick={() => connection(false)}>Disconnect</button>
    {:else if teams}
      <button class="primary" disabled={busy} onclick={() => connection(true)}>Connect to Teams</button>
    {:else if error}
      <button disabled={busy} onclick={() => run(load)}>Retry</button>
    {/if}
  </div>
</div>

{#if error}<p role="alert" class="feedback">{error}</p>{/if}
{#if teams?.status}<p class="feedback" role="status">{teams.status}</p>{/if}
<p class="feedback" role="status">{busy ? 'Working…' : notice}</p>

{#if teams}
  <h2>Incoming assignments</h2>
  {#if !teams.inbox.pending.length}
    <p class="empty">{teams.account ? 'No assignments waiting.' : 'Connect Teams to see new assignments.'}</p>
  {/if}

  {#each teams.inbox.pending as assignment (assignment.key)}
    {@render card(assignment, false)}
  {/each}

  {#if teams.inbox.muted.length}
    <details>
      <summary>Muted assignments ({teams.inbox.muted.length})</summary>
      {#each teams.inbox.muted as assignment (assignment.key)}
        {@render card(assignment, true)}
      {/each}
    </details>
  {/if}
{/if}

{#snippet card(assignment: Assignment, muted: boolean)}
  <article>
    <div>
      <p class="meta">{assignment.sender} · <time datetime={assignment.created}>{dates.format(new Date(assignment.created))}</time></p>
      <p class="message">{assignment.text}</p>
    </div>
    <div class="actions">
      <button disabled={busy} onclick={() => run(() => call('teamsOpen', { id: assignment.key }))}>Open in Teams</button>
      {#if muted}
        <button disabled={busy} onclick={() => decide(assignment.key, 'unmute')}>Unmute</button>
      {:else}
        <button disabled={busy} onclick={() => decide(assignment.key, 'mute')}>Mute</button>
        <button class="primary" disabled={busy} onclick={() => decide(assignment.key, 'accept')}>Accept</button>
      {/if}
    </div>
  </article>
{/snippet}

<style>
  .connection, article { display: flex; align-items: center; justify-content: space-between; flex-wrap: wrap; gap: 12px 20px; border: 1px solid var(--rule); border-radius: 10px; padding: 14px 16px; margin-bottom: 10px; }
  .connection { margin-top: 14px; background: color-mix(in srgb, var(--lilac) 22%, var(--paper)); }
  .connection p, .meta, .feedback, .empty { color: var(--pencil); font-size: 14px; line-height: 1.5; }
  .connection p, .message { overflow-wrap: anywhere; }
  .message { line-height: 1.5; user-select: text; }
  article > div:first-child { flex: 1 1 230px; min-width: 0; }
  h2 { font-size: 18px; font-weight: 600; margin: 12px 0 6px; }
  .connection h2 { margin: 0; }
  .actions { display: flex; flex-wrap: wrap; align-items: center; gap: 6px; }
  button { padding: 3px 9px; font-size: 14px; line-height: 1.5; border: 1px solid var(--rule); border-radius: 6px; }
  button:hover:not(:disabled) { border-color: var(--accent); }
  .primary { background: var(--tab); color: var(--tab-ink); border-color: transparent; font-weight: 650; }
  .feedback:not(:empty) { margin-bottom: 8px; }
  summary { cursor: pointer; font-size: 15px; margin: 14px 0 8px; }
</style>
