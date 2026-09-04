import axios, { AxiosError } from 'axios'
import { getCurrentUserId } from '../currentUser'

/**
 * Prefer Vite proxy (relative /api) for local integration to avoid CORS friction.
 * Set VITE_API_BASE_URL only when calling the API on a different origin.
 */
const configuredBaseUrl = import.meta.env.VITE_API_BASE_URL
const baseURL =
  configuredBaseUrl === undefined || configuredBaseUrl === ''
    ? ''
    : configuredBaseUrl

export const apiClient = axios.create({
  baseURL,
  headers: {
    'Content-Type': 'application/json',
  },
  timeout: 120000,
})

apiClient.interceptors.request.use((config) => {
  const userId = getCurrentUserId()
  if (userId) {
    config.headers['X-User-Id'] = userId
  }

  if (config.data instanceof FormData) {
    // Let the browser set multipart boundary.
    if (config.headers) {
      delete config.headers['Content-Type']
    }
  }
  return config
})

export function getApiErrorMessage(error: unknown, fallback: string): string {
  if (axios.isAxiosError(error)) {
    const axiosError = error as AxiosError<{
      message?: string
      detail?: string
      title?: string
      errors?: Record<string, string[]>
    }>

    const validationErrors = axiosError.response?.data?.errors
    if (validationErrors) {
      const first = Object.values(validationErrors).flat()[0]
      if (first) return first
    }

    return (
      axiosError.response?.data?.detail ||
      axiosError.response?.data?.message ||
      axiosError.response?.data?.title ||
      axiosError.message ||
      fallback
    )
  }

  if (error instanceof Error && error.message) {
    return error.message
  }

  return fallback
}
