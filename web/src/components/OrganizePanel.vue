<script setup lang="ts">
import { inject, onMounted, ref, type Ref } from 'vue'
import { api, messageOf, type SeriesRow } from '../api'
import { entityOf, loadNames, type Entity, type NameKind, type Names } from '../names'
import { organizeTitle, type Organize } from '../organize'
import { mayLeave } from '../unsaved'
import FullPage from './FullPage.vue'
import NameEditor from './NameEditor.vue'
import SeriesEditor from './SeriesEditor.vue'

/** 從詳細資料直接整理一位作者、一家出版社或一個系列。蓋在詳細資料上面，關閉後回到那本書 */
const props = defineProps<{ target: Organize }>()
const emit = defineEmits<{ close: []; saved: [] }>()
const isAdmin = inject<Ref<boolean>>('isAdmin')!
const names = ref<{ kind: NameKind; data: Names; entity: Entity }>()
const series = ref<{ all: SeriesRow[]; one: SeriesRow }>()
const error = ref('')

onMounted(async () => {
  const { kind, name, up } = props.target
  try {
    if (kind === 'series') {
      // 書只會直接放在一般系列，同名的主系列要從上層找
      const all = await api.series()
      let one = all.find((s) => s.name === name && !s.isMain)
      for (let i = 0; i < up && one; i++) { const id = one.parentId; one = all.find((s) => s.id === id) }
      if (one) series.value = { all, one }
    } else {
      const list = kind === 'author' ? 'authors' : 'publishers', data = await loadNames(list), row = data.names.find((n) => n.name === name)
      const id = data.targets.find((t) => t.id === row?.targetId)?.groupId, group = data.groups.find((g) => g.id === id)
      const entity = !row ? undefined : kind !== 'group' ? entityOf(data, row) : group && isAdmin.value ? { ...group, group: true } : undefined
      if (entity) names.value = { kind: list, data, entity }
    }
    if (!names.value && !series.value) error.value = '找不到這個名稱，可能已經改過。'
  } catch (e) { error.value = messageOf(e) }
})
const close = () => { if (mayLeave()) emit('close') }
</script>

<template>
  <FullPage :title="organizeTitle[target.kind]" dismissable @close="close">
    <p v-if="error" role="alert">{{ error }}</p>
    <p v-else-if="!names && !series" class="empty loading">載入中…</p>
    <p v-if="names" class="hint">{{ isAdmin ? '你的設定會套用到所有人。' : '你的設定只影響自己。' }}</p>
    <NameEditor v-if="names" bare v-bind="names" @saved="emit('saved')" />
    <SeriesEditor v-if="series" bare :all="series.all" :series="series.one" @saved="emit('saved')" />
  </FullPage>
</template>
