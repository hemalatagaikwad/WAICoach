const STORAGE_KEY = 'waicoach.currentUserId'

export const DEFAULT_USER_ID = '11111111-1111-1111-1111-111111111111'

export function getCurrentUserId(): string {
  try {
    const stored = localStorage.getItem(STORAGE_KEY)
    if (stored && stored.length > 0) return stored
  } catch {
    /* ignore */
  }
  return DEFAULT_USER_ID
}

export function setCurrentUserId(userId: string) {
  localStorage.setItem(STORAGE_KEY, userId)
  window.dispatchEvent(new Event('waicoach-user-changed'))
}
