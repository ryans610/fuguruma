// Cloudflare Worker：把 /api/* 轉送到 Container Apps，其他路徑交給靜態檔案。
// 前後端因此是同一個網域，Safari 才不會把登入 cookie 當成第三方 cookie 擋掉。
interface Env { API_ORIGIN?: string; ASSETS: { fetch(request: Request): Promise<Response> } }

export default {
  async fetch(request: Request, env: Env): Promise<Response> {
    const url = new URL(request.url)
    if (!url.pathname.startsWith('/api/')) return env.ASSETS.fetch(request)
    if (!env.API_ORIGIN) return new Response('API_ORIGIN 還沒設定', { status: 503 })
    const target = new URL(url.pathname + url.search, env.API_ORIGIN)
    // manual：302 要原封不動交給瀏覽器，否則 Google 登入轉址會失敗
    return fetch(new Request(target, new Request(request, { redirect: 'manual' })))
  },
}
