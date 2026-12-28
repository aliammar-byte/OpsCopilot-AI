interface Env {
  API_ORIGIN: string;
  API_PROXY_KEY: string;
}

export async function onRequest(context: { request: Request; env: Env }): Promise<Response> {
  const origin = new URL(context.env.API_ORIGIN);
  if (origin.protocol !== 'https:' || origin.pathname !== '/' || origin.search || origin.hash)
    return new Response('API origin must be an HTTPS host.', { status: 503 });
  const incoming = new URL(context.request.url);
  const target = new URL(incoming.pathname + incoming.search, origin);
  const request = new Request(target, context.request);
  request.headers.delete('X-Ops-Proxy-Key');
  request.headers.delete('X-Ops-Client-IP');
  if (context.env.API_PROXY_KEY && context.request.headers.get('CF-Connecting-IP')) {
    request.headers.set('X-Ops-Proxy-Key', context.env.API_PROXY_KEY);
    request.headers.set('X-Ops-Client-IP', context.request.headers.get('CF-Connecting-IP')!);
  }
  return fetch(request, { redirect: 'manual' });
}
