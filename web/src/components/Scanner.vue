<script setup lang="ts">
import { onBeforeUnmount, onMounted, ref, useTemplateRef } from 'vue'
import { BarcodeDetector, prepareZXingModule } from 'barcode-detector/ponyfill'
import wasmUrl from 'zxing-wasm/reader/zxing_reader.wasm?url'
import { isBookBarcode } from '../isbn'

// iPhone 的 Safari 沒有內建條碼偵測，所以用 WASM，並且從自己的網站載入而不是 CDN
prepareZXingModule({ overrides: { locateFile: (path: string, prefix: string) => (path.endsWith('.wasm') ? wasmUrl : prefix + path) } })

const emit = defineEmits<{ found: [isbn: string] }>()
const video = useTemplateRef('video')
const problem = ref('')
const flash = ref(false)
let stream: MediaStream | undefined
let stopped = false
let last = ''
let lastAt = 0

async function start() {
  problem.value = ''
  try {
    stream = await navigator.mediaDevices.getUserMedia({ audio: false, video: { facingMode: 'environment', width: { ideal: 1280 }, height: { ideal: 720 } } })
    if (stopped) return stop()
    video.value!.srcObject = stream
    await video.value!.play()
    loop(new BarcodeDetector({ formats: ['ean_13'] }))
  } catch (e) {
    problem.value = e instanceof DOMException && e.name === 'NotAllowedError'
      ? '沒有相機權限。請到「設定 → Safari → 相機」（iPhone、iPad）或瀏覽器的網站權限允許後，再重新整理。'
      : '相機打不開，可以改用下面的欄位輸入 ISBN。'
  }
}

async function loop(detector: BarcodeDetector) {
  while (!stopped) {
    const v = video.value
    if (v && v.readyState >= 2 && !document.hidden) {
      const codes = await detector.detect(v).catch(() => [])
      const hit = codes.map((c) => c.rawValue).find(isBookBarcode)
      const now = Date.now()
      // 同一本書停在鏡頭前不要重複觸發
      if (hit && (hit !== last || now - lastAt > 4000)) {
        flash.value = true
        setTimeout(() => (flash.value = false), 250)
        emit('found', hit)
      }
      if (hit) { last = hit; lastAt = now }
    }
    await new Promise((r) => setTimeout(r, 120))
  }
}

function stop() {
  stopped = true
  stream?.getTracks().forEach((t) => t.stop())
}
onMounted(start)
onBeforeUnmount(stop)
</script>

<template>
  <div class="scanner" :class="{ flash }">
    <video ref="video" playsinline muted aria-label="相機畫面" />
    <div v-if="!problem" class="guide" aria-hidden="true" />
    <p v-if="problem" role="alert">{{ problem }}</p>
  </div>
</template>
