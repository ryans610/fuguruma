<script setup lang="ts">
import { computed, onMounted, reactive, ref } from 'vue'
import { api, messageOf, type TranslatorHint } from '../api'
import PageHeader from './PageHeader.vue'

/** 同一個系列、譯者又相同的書放在一起勾選 */
interface Group { key: string; name: string; names: string[]; books: TranslatorHint[] }
const kinds = {
  isbn: { title: 'ISBN 相同', hint: '書目裡就是這一本，已經先勾好。' },
  title: { title: '書名和集數相同', hint: 'ISBN 不同，多半是同一本的紙本或電子書。' },
  guess: { title: '照同系列的其他集推測', hint: '中途可能換過譯者，確定的再勾。' },
} as const
type Kind = keyof typeof kinds

const list = ref<TranslatorHint[] | null>(null)
const missing = ref(0)
const picked = reactive(new Set<string>())
const error = ref('')
const done = ref(0)
const busy = ref(false)

async function load() {
  error.value = ''
  try {
    const r = await api.translators()
    list.value = r.items
    missing.value = r.missing
    picked.clear()
    for (const i of r.items) if (i.kind === 'isbn') picked.add(i.bookId)
  } catch (e) { error.value = messageOf(e) }
}
onMounted(load)

const sections = computed(() => (Object.keys(kinds) as Kind[]).map((kind) => {
  const groups = new Map<string, Group>()
  for (const b of list.value ?? []) {
    if (b.kind !== kind) continue
    const name = b.series ?? b.title, key = [name, ...b.names].join('\n')
    if (!groups.has(key)) groups.set(key, { key, name, names: b.names, books: [] })
    groups.get(key)!.books.push(b)
  }
  return { kind, ...kinds[kind], groups: [...groups.values()] }
}).filter((s) => s.groups.length))

const count = (books: TranslatorHint[]) => books.filter((b) => picked.has(b.bookId)).length
const booksOf = (groups: Group[]) => groups.flatMap((g) => g.books)
/** 全部都勾了就取消，否則全部勾起來 */
function toggle(books: TranslatorHint[]) {
  const all = count(books) === books.length
  for (const b of books) if (all) picked.delete(b.bookId); else picked.add(b.bookId)
}
const basis = (books: TranslatorHint[]) => { const from = [...new Set(books.map((b) => `《${b.from}》（${b.source}）`))]; return from[0] + (from.length > 1 ? `等 ${from.length} 本` : '') }

async function save() {
  busy.value = true
  error.value = ''
  try {
    done.value = (await api.fillTranslators(list.value!.filter((b) => picked.has(b.bookId)).map((b) => ({ bookId: b.bookId, names: b.names })))).updated
    await load()
    scrollTo({ top: 0, behavior: 'smooth' })
  } catch (e) { error.value = messageOf(e) } finally { busy.value = false }
}
</script>

<template>
  <main class="fill" :class="{ linking: picked.size }">
    <PageHeader title="補譯者"><RouterLink class="button" to="/names">回到整理</RouterLink></PageHeader>
    <p class="hint">用國圖書目、出版社目錄和你自己的藏書，找出還沒有譯者的書可能是誰譯的。勾選後才會寫入，已經有譯者的書不會動。</p>
    <p v-if="done" class="notice" role="status">已補上 {{ done }} 本的譯者。</p>
    <p v-if="error" role="alert">{{ error }}</p>
    <button v-if="error && !list" @click="load">再試一次</button>
    <p v-if="!list && !error" class="empty loading">正在比對書目，可能要十幾秒…</p>
    <p v-if="list && !list.length" class="empty">沒有找到可以補的書。</p>
    <p v-if="list?.length" class="sub">{{ missing }} 本沒有譯者，其中 {{ list.length }} 本有建議。其他的可能本來就不是翻譯書，或是書目裡沒有。</p>

    <section v-for="s in sections" :key="s.kind">
      <div class="row"><h2 class="grow">{{ s.title }}<span class="sub">{{ booksOf(s.groups).length }} 本</span></h2>
        <button type="button" class="quiet" :aria-label="`${s.title}：${count(booksOf(s.groups)) === booksOf(s.groups).length ? '全部取消' : '全部勾選'}`" @click="toggle(booksOf(s.groups))">{{ count(booksOf(s.groups)) === booksOf(s.groups).length ? '全部取消' : '全部勾選' }}</button></div>
      <p class="hint">{{ s.hint }}</p>
      <ul class="plain checks">
        <li v-for="g in s.groups" :key="g.key">
          <label><input type="checkbox" :checked="count(g.books) === g.books.length" :indeterminate="count(g.books) > 0 && count(g.books) < g.books.length" @change="toggle(g.books)" />
            <span>{{ g.name }}<span class="who">{{ g.names.join('、') }} 譯</span><span class="sub">依據 {{ basis(g.books) }}</span></span></label>
          <details v-if="g.books.length > 1" class="booklist">
            <summary>{{ g.books.length }} 本{{ count(g.books) && count(g.books) < g.books.length ? `，勾了 ${count(g.books)} 本` : '' }}</summary>
            <ul>
              <li v-for="b in g.books" :key="b.bookId"><label><input type="checkbox" :checked="picked.has(b.bookId)" @change="toggle([b])" /><span>{{ b.title }}</span></label></li>
            </ul>
          </details>
        </li>
      </ul>
    </section>

    <div v-if="picked.size" class="sheet row">
      <button class="primary grow" :disabled="busy" :aria-busy="busy" @click="save">{{ busy ? '寫入中…' : `補上 ${picked.size} 本的譯者` }}</button>
    </div>
  </main>
</template>
