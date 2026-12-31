export function onRequest(): Response {
  return new Response('Sample downloads have been retired.', {
    status: 404,
    headers: { 'Cache-Control': 'no-store' },
  });
}
