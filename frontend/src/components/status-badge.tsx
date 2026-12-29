import { cn } from '@/lib/utils'

export type BadgeContext =
  | 'generic'
  | 'availability'
  | 'recording'
  | 'task'
  | 'session'
  | 'cleanup'
  | 'upload'
  | 'boolean'

type Tone = 'gray' | 'green' | 'blue' | 'yellow' | 'red' | 'orange' | 'indigo'

const toneClasses: Record<Tone, string> = {
  gray: 'border-border bg-muted text-muted-foreground',
  green:
    'border-emerald-500/30 bg-emerald-500/10 text-emerald-700 dark:text-emerald-300',
  blue: 'border-sky-500/30 bg-sky-500/10 text-sky-700 dark:text-sky-300',
  yellow:
    'border-amber-500/30 bg-amber-500/10 text-amber-700 dark:text-amber-300',
  red: 'border-red-500/30 bg-red-500/10 text-red-700 dark:text-red-300',
  orange:
    'border-orange-500/30 bg-orange-500/10 text-orange-700 dark:text-orange-300',
  indigo:
    'border-indigo-500/30 bg-indigo-500/10 text-indigo-700 dark:text-indigo-300'
}

const dotClasses: Record<Tone, string> = {
  gray: 'bg-muted-foreground/60',
  green: 'bg-emerald-500',
  blue: 'bg-sky-500',
  yellow: 'bg-amber-500',
  red: 'bg-red-500',
  orange: 'bg-orange-500',
  indigo: 'bg-indigo-500'
}

function resolveToneByNumber(value: number, context: BadgeContext): Tone {
  if (context === 'availability') {
    return value === 2 ? 'green' : 'gray'
  }

  if (context === 'recording') {
    if (value === 2) return 'blue'
    if (value === 1) return 'green'
    return 'gray'
  }

  if (context === 'task' || context === 'session') {
    if (value === 2) return 'blue'
    if (value === 1 || value === 7) return 'indigo'
    if (value === 0) return 'yellow'
    if (value === 3) return 'orange'
    if (value === 4) return 'green'
    if (value === 5) return 'red'
    return 'gray'
  }

  if (context === 'upload') {
    if (value === 1) return 'green'
    if (value === 2) return 'red'
    if (value === 3) return 'blue'
    if (value === 4) return 'yellow'
    if (value === 5) return 'orange'
    return 'gray'
  }

  if (context === 'boolean') {
    return value ? 'green' : 'gray'
  }

  return 'gray'
}

function resolveToneByKeyword(value: string): Tone {
  if (
    value.includes('live') ||
    value.includes('online') ||
    value.includes('living') ||
    value.includes('开播') ||
    value.includes('直播中') ||
    value === 'started' ||
    value === 'completed' ||
    value.includes('归档') ||
    value.includes('healthy')
  ) {
    return 'green'
  }

  if (
    value.includes('recording') ||
    value.includes('录制中') ||
    value.includes('uploading') ||
    value === 'info' ||
    value === '信息'
  ) {
    return 'blue'
  }

  if (
    value.includes('pending') ||
    value.includes('queued') ||
    value.includes('待') ||
    value.includes('waiting') ||
    value.includes('warn') ||
    value.includes('storage')
  ) {
    return 'yellow'
  }

  if (value.includes('retry') || value.includes('stopping') || value.includes('停止中')) {
    return 'orange'
  }

  if (value.includes('process') || value.includes('transcod')) {
    return 'indigo'
  }

  if (
    value.includes('error') ||
    value.includes('fail') ||
    value.includes('异常') ||
    value.includes('错误') ||
    value.includes('离线') ||
    value === 'poll_failed'
  ) {
    return 'red'
  }

  return 'gray'
}

export function resolveStatusTone(
  status: string | number | boolean | null | undefined,
  context: BadgeContext = 'generic'
): Tone {
  if (typeof status === 'number') {
    return resolveToneByNumber(status, context)
  }

  if (typeof status === 'boolean') {
    return status ? 'green' : 'gray'
  }

  if (typeof status === 'string' && status.trim().length > 0) {
    return resolveToneByKeyword(status.trim().toLowerCase())
  }

  return 'gray'
}

export function StatusBadge({
  label,
  status,
  context = 'generic',
  size = 'md',
  className
}: {
  label?: string
  status?: string | number | boolean | null
  context?: BadgeContext
  size?: 'sm' | 'md'
  className?: string
}) {
  const tone = resolveStatusTone(status, context)
  const displayLabel =
    label || (status === null || status === undefined || status === '' ? '--' : String(status))

  return (
    <span
      className={cn(
        'inline-flex max-w-full items-center gap-1.5 rounded-md border font-medium whitespace-nowrap',
        size === 'sm' ? 'px-1.5 py-0.5 text-xs' : 'px-2 py-0.5 text-xs',
        toneClasses[tone],
        className
      )}
    >
      <span className={cn('size-1.5 shrink-0 rounded-full', dotClasses[tone])} />
      <span className='truncate'>{displayLabel}</span>
    </span>
  )
}
