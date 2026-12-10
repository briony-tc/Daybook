<script lang="ts">
  import { formatTime, sessionLabels, type Session } from './pomodoro'

  let { session, remaining, completed, onpause, onreset, onstop, onnext }: {
    session: Session
    remaining: number
    completed: number
    onpause: () => void
    onreset: () => void
    onstop: () => void
    onnext: () => void
  } = $props()

  const paused = $derived('pausedAt' in session.clock)
  const progress = $derived(Math.max(0, 100 * (1 - remaining / session.duration)))
  const cycle = $derived(completed % 4 || (completed > 0 && session.kind !== 'focus' ? 4 : 0))
</script>

<div class="pomodoro">
  <div class="heading"><h1>Pomodoro</h1></div>
  <div class="layout">
    <section class="focus-session" aria-label="Focus timer">
      <p class="mode">{sessionLabels[session.kind]}{paused ? ' · Paused' : ''}</p>
      <div class="timer-ring" style:--elapsed={progress + '%'}>
        <div>
          <span role="timer" aria-live="off">{formatTime(remaining)}</span>
          <p>of {session.duration / 60_000} minutes</p>
        </div>
      </div>
      <div class="actions">
        <button class="primary" onclick={onpause}>{paused ? 'Resume' : 'Pause'}</button>
        <button onclick={onreset}>Reset</button>
        <button onclick={onstop}>End session</button>
      </div>
    </section>
    <div class="details">
      {#if session.task}
        <section>
          <h2>{session.kind === 'focus' ? 'Focus task' : session.plan ? 'Up next' : 'Focus task'}</h2>
          {#if session.task.category}<p class="category">{session.task.category}</p>{/if}
          <p class="task-title">{session.task.title}</p>
          {#if session.plan}
            <p class="small">Task {session.plan.index + 1} of {session.plan.category.tasks.length}
              {#if session.plan.mode === 'shared'} · Shared timer{/if}
            </p>
            {#if session.plan.mode === 'shared' && session.plan.index + 1 < session.plan.category.tasks.length}
              <button class="next" onclick={onnext}>Next task</button>
            {/if}
          {/if}
        </section>
        <section>
          <h2>Sessions for this {session.plan?.mode === 'shared' ? 'category' : 'task'}</h2>
          <div class="sessions" aria-hidden="true">
            {#each [1, 2, 3, 4] as step}
              <span class:complete={step <= cycle} class:current={step === cycle + 1 && session.kind === 'focus'}>{step <= cycle ? '✓' : step}</span>
            {/each}
          </div>
          <p class="small">{completed} {completed === 1 ? 'session' : 'sessions'} completed</p>
        </section>
      {:else}
        <section><h2>Unassigned timer</h2></section>
      {/if}
    </div>
  </div>
</div>

<style>
  .pomodoro { background: var(--paper); min-height: calc(100vh - 135px); container-type: inline-size; }
  .heading { padding-bottom: 20px; border-bottom: 1px solid var(--rule); }
  .layout { display: grid; grid-template-columns: minmax(0, 1.45fr) minmax(0, 1fr); gap: 18px; padding-top: 18px; }
  section { margin: 0; border: 1px solid var(--rule); border-radius: 12px; padding: 18px; }
  .focus-session { min-height: 370px; display: flex; flex-direction: column; align-items: center; justify-content: space-between; gap: 18px; background: color-mix(in srgb, var(--aqua) 11%, var(--paper)); }
  .mode { padding: 3px 12px; border-radius: 7px; background: var(--tab); color: var(--tab-ink); font-size: 14px; line-height: 1.6; font-weight: 650; }
  .timer-ring { display: grid; place-items: center; width: min(220px, 100%); aspect-ratio: 1; border-radius: 50%; background: conic-gradient(var(--accent) var(--elapsed), var(--aqua) 0); padding: 10px; }
  .timer-ring > div { display: grid; align-content: center; justify-items: center; width: 100%; height: 100%; border-radius: 50%; background: var(--paper); }
  .timer-ring span { font-size: clamp(28px, 11cqw, 55px); font-weight: 650; line-height: 1.12; letter-spacing: -.05em; font-variant-numeric: tabular-nums; }
  .timer-ring p, .small { font-size: 14px; color: var(--pencil); line-height: 1.5; }
  .actions { display: flex; justify-content: center; flex-wrap: wrap; gap: 6px; }
  button { font-size: 14px; border: 1px solid var(--rule); padding: 4px 10px; border-radius: 7px; line-height: 1.6; background: var(--paper); }
  button:hover { border-color: var(--accent); }
  .primary { background: var(--tab); color: var(--tab-ink); font-weight: 650; }
  .details { display: flex; flex-direction: column; gap: 14px; overflow-wrap: anywhere; }
  h2 { margin: 0 0 12px; font-size: 17px; line-height: 1.35; }
  .category { background: var(--lilac); border-radius: 5px; display: inline-block; padding: 0 7px; font-size: 13px; line-height: 1.65; }
  .task-title { font-size: 22px; font-weight: 590; line-height: 1.4; margin-top: 7px; }
  .next { margin-top: 10px; }
  .sessions { display: flex; gap: 7px; margin-bottom: 8px; }
  .sessions span { width: 29px; height: 29px; display: grid; place-items: center; border: 1px solid var(--rule); border-radius: 50%; font-size: 14px; line-height: 1; }
  .sessions .complete { background: var(--green); border-color: transparent; }
  .sessions .current { border-color: var(--accent); color: var(--accent); font-weight: 700; }
  @container (max-width: 570px) { .layout { grid-template-columns: minmax(0, 1fr); } }
</style>
