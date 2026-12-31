export type ApiFailure = {
  status: number;
  message: string;
  fields: Readonly<Record<string, string>>;
  correlationId?: string;
  retryable: boolean;
};

type ResponseLike = {
  status?: unknown;
  error?: unknown;
  headers?: { get(name: string): string | null };
};

const defaults: Record<number, string> = {
  400: 'Check the highlighted fields and try again.',
  401: 'Your sign-in details are incorrect or your session has expired.',
  403: 'You do not have permission to perform this action.',
  404: 'The requested item was not found or is no longer available.',
  409: 'This action conflicts with a recent change. Refresh the page and try again.',
  413: 'The file is too large. Choose a smaller file.',
  415: 'This file type is not supported.',
  422: 'The request could not be processed. Check the entered values.',
  429: 'The request limit has been reached. Wait before trying again.',
  500: 'Something went wrong. Please try again later.',
  502: 'The service is temporarily unavailable. Please try again later.',
  503: 'The service is temporarily unavailable. Please try again later.',
  504: 'The service took too long to respond. Please try again.',
};

function record(value: unknown): Record<string, unknown> | null {
  return value !== null && typeof value === 'object' && !Array.isArray(value)
    ? (value as Record<string, unknown>)
    : null;
}

function safeText(value: unknown): string | null {
  if (typeof value !== 'string') return null;
  const text = value.trim();
  if (
    !text ||
    text.length > 300 ||
    /[<>\r\n]/.test(text) ||
    /(?:stack\s*trace|\b[A-Za-z.]+Exception\b|sql(?:exception|server)|connectionstring|password\s*=|api[_ -]?key|bearer\s|\bat\s+[A-Za-z][\w.]+\([^)]*\)|[A-Za-z]:\\|\/app\/|\/src\/)/i.test(
      text,
    )
  )
    return null;
  return text;
}

export function parseApiError(error: unknown): ApiFailure {
  const response = record(error) as ResponseLike | null;
  const status = typeof response?.status === 'number' ? response.status : 0;
  const body = record(response?.error);
  const fields: Record<string, string> = {};
  if (status >= 400 && status < 500) {
    const errors = record(body?.['errors']);
    if (errors) {
      for (const [field, messages] of Object.entries(errors)) {
        if (!/^[a-zA-Z][a-zA-Z0-9]{0,63}$/.test(field)) continue;
        const message = Array.isArray(messages) ? messages.find((x) => safeText(x)) : messages;
        const safe = safeText(message);
        if (safe) fields[field.toLowerCase()] = safe;
      }
    }
  }
  const safeBackendMessage =
    status >= 400 && status < 500
      ? (safeText(body?.['error']) ?? safeText(body?.['detail']) ?? Object.values(fields)[0])
      : null;
  const id =
    body?.['traceId'] ??
    body?.['correlationId'] ??
    (typeof response?.headers?.get === 'function'
      ? response.headers.get('x-correlation-id')
      : null);
  const correlationId = typeof id === 'string' && /^[\w.:-]{8,120}$/.test(id) ? id : undefined;
  const base =
    status === 0
      ? 'The service could not be reached. Check your connection and try again.'
      : (safeBackendMessage ?? defaults[status] ?? 'Request failed. Please try again.');
  return {
    status,
    fields,
    message: status >= 500 && correlationId ? `${base} Reference: ${correlationId}` : base,
    correlationId,
    retryable: status === 0 || status === 502 || status === 503 || status === 504,
  };
}

export function fieldError(failure: ApiFailure | null, name: string): string {
  return failure?.fields[name.toLowerCase()] ?? '';
}
