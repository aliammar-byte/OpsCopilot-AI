interface Env {
  API_ORIGIN: string;
  SCHEDULER_KEY: string;
}

export default {
  async scheduled(_event: unknown, env: Env): Promise<void> {
    const origin = new URL(env.API_ORIGIN);
    if (origin.protocol !== 'https:' || origin.pathname !== '/' || !env.SCHEDULER_KEY)
      throw new Error('Scheduler origin or key is missing.');
    const response = await fetch(new URL('/internal/scheduler/tick', origin), {
      method: 'POST',
      headers: { 'X-Ops-Scheduler-Key': env.SCHEDULER_KEY },
      redirect: 'manual',
    });
    if (!response.ok) throw new Error(`Scheduler tick failed: HTTP ${response.status}`);
  },
};
