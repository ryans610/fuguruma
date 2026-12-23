// Cloudflare Pages Function：把 /api/* 轉送到 Container Apps。
// 前後端因此是同一個網域，Safari 才不會把登入 cookie 當成第三方 cookie 擋掉。
interface Env { API_ORIGIN: string }

export const onRequest = async ({ request, env }: { request: Request; env: Env }): Promise<Response> => {
  const url = new URL(request.url)
  const target = new URL(url.pathname + url.search, env.API_ORIGIN)
  // manual：302 要原封不動交給瀏覽器，否則 Google 登入轉址會失敗
  return fetch(new Request(target, new Request(request, { redirect: 'manual' })))
}
