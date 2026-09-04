/// <reference types="vite/client" />

interface ImportMetaEnv {
  readonly VITE_API_BASE_URL: string
  readonly VITE_TEAMS_APP_ID: string
  readonly VITE_TEAMS_BOT_ID: string
  readonly VITE_TEAMS_TAB_ENTITY_ID: string
  readonly VITE_TEAMS_TAB_BASE_URL: string
}

interface ImportMeta {
  readonly env: ImportMetaEnv
}
