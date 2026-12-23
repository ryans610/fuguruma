import { createApp } from 'vue'
import { createRouter, createWebHistory } from 'vue-router'
import App from './App.vue'
import ScanView from './views/ScanView.vue'
import LibraryView from './views/LibraryView.vue'
import AliasView from './views/AliasView.vue'
import ImportView from './views/ImportView.vue'
import SettingsView from './views/SettingsView.vue'
import { startTheme } from './theme'
import './palettes.css'
import './style.css'

const router = createRouter({
  history: createWebHistory(),
  routes: [
    { path: '/', component: LibraryView },
    { path: '/scan', component: ScanView },
    { path: '/names', component: AliasView },
    { path: '/import', component: ImportView },
    { path: '/settings', component: SettingsView },
    { path: '/:rest(.*)*', redirect: '/' },
  ],
})
startTheme()
createApp(App).use(router).mount('#app')
