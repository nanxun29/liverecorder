import { getApiErrorMessage } from '@/api/client'
import type { LiveRoom } from '@/types'

export const inheritValue = '__inherit__'

export const qualityOptions = [
  { value: 'origin', label: '原画' },
  { value: 'FULL_HD', label: '超清' },
  { value: 'HD', label: '高清' },
  { value: 'SD', label: '标清' }
] as const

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

export function validateNullableInt(
  value: string,
  label: string,
  min?: number,
  max?: number
): { ok: true; value: number | null } | { ok: false; error: string } {
  const trimmed = value.trim()
  if (!trimmed) {
    return { ok: true, value: null }
  }
  if (!/^-?\d+$/.test(trimmed)) {
    return { ok: false, error: `“${label}”必须为整数。` }
  }
  const parsed = Number.parseInt(trimmed, 10)
  if (!Number.isFinite(parsed)) {
    return { ok: false, error: `“${label}”格式无效。` }
  }
  if (min !== undefined && parsed < min) {
    return { ok: false, error: `“${label}”不能小于 ${min}。` }
  }
  if (max !== undefined && parsed > max) {
    return { ok: false, error: `“${label}”不能大于 ${max}。` }
  }
  return { ok: true, value: parsed }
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

export function roomTitle(room: LiveRoom) {
  return room.title || room.anchorName || room.roomId
}

export function roomError(error: unknown, fallback: string) {
  return getApiErrorMessage(error, fallback)
}
