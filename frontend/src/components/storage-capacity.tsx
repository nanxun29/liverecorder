import { Tooltip, TooltipContent, TooltipTrigger } from '@/components/ui/tooltip'
import { cn } from '@/lib/utils'

interface StorageCapacityStatus {
  isEnabled: boolean
  isAvailable: boolean
  checkedPath: string
  volumeRoot?: string
  totalBytes: number
  usedBytes: number
  availableBytes: number
  usagePercent: number
  freePercent: number
  tier: string
  message: string
}

export function formatBytes(bytes?: number | null) {
  if (typeof bytes !== 'number' || !Number.isFinite(bytes) || bytes < 0) return '--'
  const units = ['B', 'KB', 'MB', 'GB', 'TB', 'PB']
  let value = bytes
  let index = 0
  while (value >= 1024 && index < units.length - 1) {
    value /= 1024
    index += 1
  }
  return `${value.toFixed(value >= 100 || index === 0 ? 0 : value >= 10 ? 1 : 2)} ${units[index]}`
}

export function StorageCapacity({ status }: { status: StorageCapacityStatus }) {
  const rawPercent = Number(status.usagePercent)
  const percentage = Number.isFinite(rawPercent) ? Math.min(100, Math.max(0, rawPercent)) : 0
  const tier = status.tier?.toLowerCase() || 'red'

  const statusLabel = !status.isAvailable
    ? '无法读取'
    : !status.isEnabled
      ? '保护未启用'
      : tier === 'green'
        ? '空间充足'
        : tier === 'yellow'
          ? '空间偏低'
          : '空间紧张'

  const tone =
    !status.isAvailable || (status.isEnabled && tier !== 'green' && tier !== 'yellow')
      ? 'text-destructive'
      : !status.isEnabled
        ? 'text-muted-foreground'
        : tier === 'green'
          ? 'text-emerald-600 dark:text-emerald-400'
          : 'text-amber-600 dark:text-amber-400'

  const barColor = !status.isAvailable
    ? 'var(--destructive)'
    : !status.isEnabled
      ? 'var(--muted-foreground)'
      : tier === 'green'
        ? 'var(--chart-2)'
        : tier === 'yellow'
          ? 'var(--chart-4)'
          : 'var(--destructive)'

  return (
    <section
      className='flex flex-col gap-4 sm:flex-row sm:items-center'
      data-testid='storage-capacity'
    >
      <div
        className='mx-auto flex size-28 shrink-0 items-center justify-center rounded-full sm:mx-0'
        style={{ background: `conic-gradient(${barColor} ${percentage}%, var(--muted) 0)` }}
        role='img'
        aria-label={`存储已使用 ${percentage.toFixed(1)}%`}
      >
        <div className='flex size-[86px] flex-col items-center justify-center rounded-full bg-card'>
          <strong className='text-lg leading-none'>
            {status.isAvailable ? `${percentage.toFixed(1)}%` : '--'}
          </strong>
          <span className='mt-1 text-xs text-muted-foreground'>已使用</span>
        </div>
      </div>

      <div className='min-w-0 flex-1 space-y-3'>
        <div className='flex flex-wrap items-center gap-2'>
          <strong className='text-sm'>
            {status.isAvailable
              ? `${formatBytes(status.usedBytes)} / ${formatBytes(status.totalBytes)}`
              : '容量不可用'}
          </strong>
          <Tooltip>
            <TooltipTrigger asChild>
              <span className={cn('text-xs font-medium', tone)} tabIndex={0}>
                {statusLabel}
              </span>
            </TooltipTrigger>
            {status.message && <TooltipContent>{status.message}</TooltipContent>}
          </Tooltip>
        </div>

        <p className='truncate text-xs text-muted-foreground' title={status.checkedPath}>
          {status.checkedPath || '未配置输出路径'}
        </p>
        {status.volumeRoot && (
          <p className='truncate text-xs text-muted-foreground' title={status.volumeRoot}>
            检测卷：{status.volumeRoot}
          </p>
        )}

        <dl className='grid grid-cols-3 gap-3 text-xs'>
          <div>
            <dt className='text-muted-foreground'>已使用</dt>
            <dd className='mt-0.5 font-medium'>
              {status.isAvailable ? formatBytes(status.usedBytes) : '--'}
            </dd>
          </div>
          <div>
            <dt className='text-muted-foreground'>可用</dt>
            <dd className='mt-0.5 font-medium'>
              {status.isAvailable ? formatBytes(status.availableBytes) : '--'}
            </dd>
          </div>
          <div>
            <dt className='text-muted-foreground'>剩余比例</dt>
            <dd className='mt-0.5 font-medium'>
              {status.isAvailable ? `${status.freePercent.toFixed(1)}%` : '--'}
            </dd>
          </div>
        </dl>
      </div>
    </section>
  )
}
