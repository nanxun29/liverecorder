import { getApiErrorMessage } from '@/api/client'
import type { LiveRoom } from '@/types'

export const inheritValue = '__inherit__'

export const qualityOptions = [
  { value: 'origin', label: '原画' },
  { value: 'FULL_HD', label: '超清' },
  { value: 'HD', label: '高清' },
  { value: 'SD', label: '标清' }
] as const

export const qualitySupportHint =
  '不同平台的可选画质不同；如果目标档位不可用，系统会自动回退到当前平台最接近的可用流。'

export const outputFormatOptions = [
  { value: '0', label: 'MP4' },
  { value: '1', label: 'TS' }
] as const

export const saveModeOptions = [
  { value: '0', label: '单文件' },
  { value: '1', label: '分段' }
] as const

export const recordingTemplateOptions = [
  { value: '0', label: '直接封装' },
  { value: '1', label: '均衡 MP4' },
  { value: '2', label: '归档 TS' }
] as const

export const booleanOverrideOptions = [
  { value: inheritValue, label: '跟随全局' },
  { value: 'true', label: '开启' },
  { value: 'false', label: '关闭' }
] as const

export function nullableBooleanToInput(value?: boolean | null) {
  if (value === true) return 'true'
  if (value === false) return 'false'
  return inheritValue
}

export function parseNullableBoolean(value: string) {
  if (value === 'true') return true
  if (value === 'false') return false
  return null
}

export function nullableNumberToInput(value?: number | null) {
  return typeof value === 'number' && Number.isFinite(value) ? String(value) : ''
}

export function parseNullableInt(value: string) {
  if (!value.trim()) return null
  const parsed = Number.parseInt(value, 10)
  return Number.isFinite(parsed) ? parsed : null
}

export function nullableNumberFromSelect(value: string) {
  return value === inheritValue ? null : Number(value)
}

export function nullableStringFromSelect(value: string) {
  return value === inheritValue ? null : value
}

export function nullableString(value: string) {
  const trimmed = value.trim()
  return trimmed.length > 0 ? trimmed : null
}

export function formatPollingInterval(override?: number) {
  return typeof override === 'number' && Number.isFinite(override)
    ? `${override} 秒`
    : '跟随全局'
}

export function formatDate(value?: string) {
  return value ? new Date(value).toLocaleString() : '-'
}

export function getPlatformLabel(platform: number) {
  const map: Record<number, string> = {
    1: 'Douyin',
    2: 'Bilibili',
    3: 'Huya',
    4: 'Douyu',
    5: 'Kuaishou',
    6: 'TikTok',
    7: 'Xiaohongshu',
    8: 'YouTube',
    9: 'Twitch',
    10: 'PandaTV',
    11: 'Migu'
  }
  return map[platform] ?? '未知'
}

export function roomTitle(room: LiveRoom) {
  return room.title || room.anchorName || room.roomId
}

export function roomError(error: unknown, fallback: string) {
  return getApiErrorMessage(error, fallback)
}
