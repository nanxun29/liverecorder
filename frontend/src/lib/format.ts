export function formatDate(value?: string | null) {
  return value ? new Date(value).toLocaleString() : '-'
}

export function formatFileSize(bytes?: number | null) {
  if (typeof bytes !== 'number' || !Number.isFinite(bytes)) {
    return '-'
  }

  if (bytes < 1024) {
    return `${bytes} B`
  }

  if (bytes < 1024 * 1024) {
    return `${(bytes / 1024).toFixed(1)} KB`
  }

  if (bytes < 1024 * 1024 * 1024) {
    return `${(bytes / 1024 / 1024).toFixed(1)} MB`
  }

  return `${(bytes / 1024 / 1024 / 1024).toFixed(2)} GB`
}

export function formatDurationSeconds(seconds?: number | null) {
  return typeof seconds === 'number' && Number.isFinite(seconds) ? `${seconds.toFixed(0)}s` : '-'
}
