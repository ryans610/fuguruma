<script setup lang="ts">
import { ref } from 'vue'
import { canInstall, install, standalone } from '../install'

const phone = ref<'ios' | 'android'>(/android/i.test(navigator.userAgent) ? 'android' : 'ios')
const phones = { ios: 'iPhone、iPad', android: 'Android' } as const
</script>

<template>
  <p v-if="standalone" class="hint">你現在就是從主畫面打開的。</p>
  <p v-else class="hint">放到主畫面後會像 App 一樣全螢幕打開。</p>
  <button v-if="canInstall" class="primary" @click="install">安裝到這台裝置</button>
  <details class="steps">
    <summary>看安裝步驟</summary>
    <div class="segment" role="radiogroup" aria-label="手機種類">
      <label v-for="(label, p) in phones" :key="p"><input v-model="phone" type="radio" name="phone" :value="p" />{{ label }}</label>
    </div>
    <!-- 圖只是示意，步驟都寫在文字裡 -->
    <ol v-if="phone === 'ios'">
      <li>
        <p>用 Safari 打開這個網站，點網址列右邊的「⋯」，再點「分享」。舊版 iOS 直接點工具列的分享圖示。</p>
        <svg viewBox="0 0 240 120" aria-hidden="true">
          <rect class="screen" x="1" y="1" width="238" height="118" rx="12" />
          <rect class="menu" x="118" y="12" width="110" height="56" rx="10" />
          <path class="line" d="M118 40h110" />
          <rect class="hit" x="122" y="15" width="102" height="22" rx="6" />
          <path class="icon" d="M133 25v7h10v-7M138 29v-11M135 21l3-3 3 3" /><text x="152" y="31">分享</text>
          <rect class="fill" x="133" y="50" width="70" height="7" rx="3.5" />
          <rect class="menu" x="14" y="82" width="172" height="26" rx="13" /><rect class="fill" x="62" y="91.5" width="76" height="7" rx="3.5" />
          <circle class="hit" cx="212" cy="95" r="14" /><g class="dots"><circle cx="206" cy="95" r="1.8" /><circle cx="212" cy="95" r="1.8" /><circle cx="218" cy="95" r="1.8" /></g>
        </svg>
      </li>
      <li>
        <p>往下捲，點「加入主畫面」。沒看到就先點「檢視更多」。</p>
        <svg viewBox="0 0 240 120" aria-hidden="true">
          <rect class="screen" x="1" y="1" width="238" height="118" rx="12" />
          <rect class="menu" x="14" y="14" width="212" height="112" rx="12" clip-path="inset(0 0 8px 0)" />
          <rect class="fill" x="28" y="26" width="90" height="7" rx="3.5" /><rect class="fill" x="28" y="102" width="70" height="7" rx="3.5" />
          <path class="line" d="M14 46h212M14 86h212" />
          <rect class="hit" x="18" y="50" width="204" height="32" rx="8" />
          <text x="30" y="70.5">加入主畫面</text><rect class="icon" x="194" y="58" width="16" height="16" rx="4" /><path class="icon" d="M202 62v8M198 66h8" />
        </svg>
      </li>
      <li>
        <p>保持開啟「以網頁 App 打開」（有些版本沒有這一項），點「加入」。</p>
        <svg viewBox="0 0 240 120" aria-hidden="true">
          <rect class="screen" x="1" y="1" width="238" height="118" rx="12" />
          <text class="soft" x="16" y="28">取消</text><rect class="hit" x="178" y="11" width="50" height="26" rx="13" /><text x="203" y="28.5" text-anchor="middle">加入</text>
          <rect class="menu" x="14" y="48" width="212" height="60" rx="10" /><path class="line" d="M14 78h212" />
          <image href="/icon-192.png" x="24" y="53" width="20" height="20" /><text x="54" y="68">FUGURUMA</text>
          <text x="26" y="98">以網頁 App 打開</text><rect class="on" x="184" y="84.5" width="32" height="18" rx="9" /><circle class="knob" cx="207" cy="93.5" r="7" />
        </svg>
      </li>
      <li><p>從主畫面打開 FUGURUMA，再登入一次。主畫面的 App 和 Safari 的登入是分開的。</p></li>
    </ol>
    <ol v-else>
      <li>
        <p>用 Chrome 打開這個網站，點網址列右邊的「⋮」。</p>
        <svg viewBox="0 0 240 120" aria-hidden="true">
          <rect class="screen" x="1" y="1" width="238" height="118" rx="12" />
          <rect class="menu" x="14" y="14" width="172" height="26" rx="13" /><rect class="fill" x="30" y="23.5" width="96" height="7" rx="3.5" />
          <circle class="hit" cx="212" cy="27" r="14" /><g class="dots"><circle cx="212" cy="21" r="1.8" /><circle cx="212" cy="27" r="1.8" /><circle cx="212" cy="33" r="1.8" /></g>
          <rect class="fill" x="14" y="58" width="150" height="8" rx="4" /><rect class="fill" x="14" y="76" width="200" height="8" rx="4" /><rect class="fill" x="14" y="94" width="110" height="8" rx="4" />
        </svg>
      </li>
      <li>
        <p>點「安裝並建立捷徑」。有些版本寫的是「新增至主畫面」或「安裝應用程式」。</p>
        <svg viewBox="0 0 240 120" aria-hidden="true">
          <rect class="screen" x="1" y="1" width="238" height="118" rx="12" />
          <rect class="menu" x="70" y="10" width="158" height="100" rx="8" />
          <rect class="fill" x="86" y="24" width="80" height="7" rx="3.5" /><rect class="fill" x="86" y="92" width="64" height="7" rx="3.5" />
          <rect class="hit" x="74" y="44" width="150" height="34" rx="8" />
          <rect class="icon" x="86" y="52" width="11" height="18" rx="2.5" /><path class="icon" d="M91.5 56v8M88.5 61.500l3 3 3-3" /><text x="106" y="65.5">安裝並建立捷徑</text>
        </svg>
      </li>
      <li>
        <p>點「安裝」，照畫面指示完成。</p>
        <svg viewBox="0 0 240 120" aria-hidden="true">
          <rect class="screen" x="1" y="1" width="238" height="118" rx="12" />
          <rect class="menu" x="24" y="16" width="192" height="88" rx="14" />
          <image href="/icon-192.png" x="40" y="28" width="28" height="28" /><text x="80" y="47">FUGURUMA</text>
          <text class="soft" x="112" y="85.5">取消</text><rect class="hit" x="152" y="68" width="52" height="26" rx="13" /><text x="178" y="85.5" text-anchor="middle">安裝</text>
        </svg>
      </li>
      <li><p>從主畫面打開 FUGURUMA。Android 會沿用 Chrome 的登入，不用再登入。</p></li>
    </ol>
  </details>
</template>
