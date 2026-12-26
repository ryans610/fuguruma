import { computed, ref } from 'vue'
import { api, type Sharing } from './api'

/** 群組成員和我的預設。沒有群組的人看不到其他開放的選項 */
export const sharing = ref<Sharing>({ name: '', shared: false, peers: [] })
export const inGroup = computed(() => sharing.value.peers.length > 0)
export async function loadSharing() { sharing.value = await api.sharing() }
