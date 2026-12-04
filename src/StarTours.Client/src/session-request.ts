// session_expired is returned only when antiforgery validation rejects the
// request before the endpoint performs any work. Retry that response once;
// never retry an uncertain network outcome or a rejected password.
export async function sessionRequest(send: () => Promise<Response>, renew: () => Promise<void>): Promise<Response> {
  const response = await send();
  if (response.status !== 400) return response;
  const error = await response.clone().json().catch(() => null);
  if (error?.code !== 'session_expired') return response;
  await renew();
  return send();
}
