<script setup lang="ts">
import { computed, ref } from 'vue'
import { api, toShare, type Edit, type Share } from '../api'
import { linkTo, linkedOf, oneOf, type Entity, type NameKind, type Names } from '../names'
import { inGroup } from '../sharing'
import GroupEditor from './GroupEditor.vue'
import ShareSelect from './ShareSelect.vue'

/** 編輯同一人、同一家或集團。整理頁和詳細資料共用 */
const props = defineProps<{ kind: NameKind; data: Names; entity: Entity; bare?: boolean }>()
const emit = defineEmits<{ close: []; saved: [] }>()

const linked = computed(() => linkedOf(props.data))
const targetName = (id: string | null) => props.data.targets.find((t) => t.id === id)?.name
const groupId = (id: string | null) => props.data.targets.find((t) => t.id === id)?.groupId
const keyOf = (n: { id: string; targetId: string | null }) => (props.entity.group ? groupId(n.targetId) : props.entity.only ? n.id : n.targetId)
const members = computed(() => (props.entity.group
  ? linked.value.filter((t) => t.groupId === props.entity.id)
  : props.data.names.filter((n) => keyOf(n) === props.entity.id).map((n) => ({ ...n, sub: n.inBooks ? undefined : '別名' }))))
const candidates = computed(() => props.data.names.filter((n) => keyOf(n) !== props.entity.id).map((n) => {
  const now = props.entity.group ? props.data.groups.find((g) => g.id === groupId(n.targetId))?.name : targetName(n.targetId)
  return { id: n.id, name: n.name, sub: now && now !== n.name ? `目前是「${now}」` : undefined }
}))

/** 這位作者或這家出版社的書要不要開放給群組 */
const was = props.entity.group ? 'default' : toShare(props.data.names.find((n) => keyOf(n) === props.entity.id && typeof n.shared === 'number')?.shared)
const share = ref<Share>(was)

async function save(e: Edit) {
  const { id, only, group, name } = props.entity
  const kept = [...members.value.map((m) => m.id).filter((x) => !e.remove.includes(x)), ...e.add]
  // 只改開放設定時，不用替沒有整理過的名稱建立對應
  if (!only || e.add.length || e.remove.length || e.aliases.length || e.name !== name) await saveNames(e)
  if (!group && share.value !== was) await (props.kind === 'authors' ? api.shareAuthors : api.sharePublishers)(kept.length ? kept : [id], share.value)
}
function saveNames(e: Edit) {
  const { id, group, only } = props.entity
  if (only) return linkTo(props.kind, props.data, [id, ...e.add].filter((x) => !e.remove.includes(x)), e.name, e.aliases)
  if (!group) return (props.kind === 'authors' ? api.editAuthor : api.editPublisher)(id, e)
  return api.editGroup(id, { ...e, remove: props.data.names.filter((n) => n.targetId && e.remove.includes(n.targetId)).map((n) => n.id) })
}
</script>

<template>
  <GroupEditor :bare="bare" :title="entity.group ? '編輯集團' : `編輯${oneOf[kind]}`" :name="entity.name" :name-label="entity.group ? '集團名稱' : '代表名稱'"
    :options="entity.group ? undefined : data.targets.map((t) => t.name)" :members="members" :member-label="entity.group ? '出版社' : '名稱'" :candidates="candidates" :typed="!entity.group" :touched="share !== was" :save="save"
    @close="emit('close')" @saved="emit('saved')">
    <ShareSelect v-if="inGroup && !entity.group" v-model="share" :hint="kind === 'authors' ? '這位作者的書，以後加的也算，翻譯和插畫也算，推薦人不算。單獨設定過的書照書的設定，系列或出版社設成不開放的書不會開放。' : '這家出版社的書，以後加的也算。單獨設定過的書照書的設定，系列或作者設成不開放的書不會開放。'" />
  </GroupEditor>
</template>
