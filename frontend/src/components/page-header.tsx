import type { ComponentType, ReactNode } from 'react'
import { cn } from '@/lib/utils'

export function PageHeader({
  title,
  actions,
  className
}: {
  title: string
  actions?: ReactNode
  className?: string
}) {
  return (
    <div
      className={cn(
        'flex flex-col gap-3 sm:flex-row sm:items-center sm:justify-between',
        className
      )}
    >
      <h1 className='min-w-0 text-2xl font-bold tracking-tight'>{title}</h1>
      {actions && <div className='flex flex-wrap items-center gap-2'>{actions}</div>}
    </div>
  )
}

export function StatCard({
  label,
  value,
  icon: Icon,
  hint,
  className
}: {
  label: string
  value: ReactNode
  icon?: ComponentType<{ className?: string }>
  hint?: ReactNode
  className?: string
}) {
  return (
    <div
      className={cn(
        'flex flex-col justify-between gap-4 rounded-xl border bg-card p-4 text-card-foreground shadow-xs sm:p-5',
        className
      )}
    >
      <div className='flex items-center justify-between gap-2'>
        <span className='text-[13px] font-medium text-muted-foreground'>{label}</span>
        {Icon && (
          <span className='flex size-8 shrink-0 items-center justify-center rounded-lg bg-muted/70 text-foreground'>
            <Icon className='size-4' />
          </span>
        )}
      </div>
      <div>
        <div className='text-2xl font-semibold tracking-tight tabular-nums sm:text-[28px]'>
          {value}
        </div>
        {hint && <div className='mt-1 truncate text-xs text-muted-foreground'>{hint}</div>}
      </div>
    </div>
  )
}

/** Single-card metrics strip used above data tables. */
export function StatsStrip({
  children,
  className
}: {
  children: ReactNode
  className?: string
}) {
  return (
    <div
      className={cn(
        'grid grid-cols-2 gap-px overflow-hidden rounded-xl border bg-border sm:grid-cols-3 lg:grid-cols-4',
        className
      )}
    >
      {children}
    </div>
  )
}

export function StatsStripItem({
  label,
  value,
  icon: Icon,
  className
}: {
  label: string
  value: ReactNode
  icon?: ComponentType<{ className?: string }>
  className?: string
}) {
  return (
    <div className={cn('flex items-center gap-3 bg-card px-4 py-3', className)}>
      {Icon && (
        <span className='flex size-8 shrink-0 items-center justify-center rounded-lg bg-muted/70 text-muted-foreground'>
          <Icon className='size-4' />
        </span>
      )}
      <div className='min-w-0'>
        <div className='truncate text-xs text-muted-foreground'>{label}</div>
        <div className='text-lg leading-tight font-semibold tabular-nums'>{value}</div>
      </div>
    </div>
  )
}

/** Small inline metric chips for dense toolbars. */
export function MetricChips({
  items,
  className
}: {
  items: {
    label: string
    value: ReactNode
    tone?: 'default' | 'green' | 'amber' | 'red' | 'blue'
  }[]
  className?: string
}) {
  const tones: Record<string, string> = {
    default: 'text-foreground',
    green: 'text-emerald-600 dark:text-emerald-400',
    amber: 'text-amber-600 dark:text-amber-400',
    red: 'text-destructive',
    blue: 'text-sky-600 dark:text-sky-400'
  }
  return (
    <div className={cn('flex flex-wrap items-center gap-x-4 gap-y-1 text-xs', className)}>
      {items.map((item) => (
        <span key={item.label} className='inline-flex items-baseline gap-1 text-muted-foreground'>
          {item.label}
          <strong className={cn('text-sm font-semibold tabular-nums', tones[item.tone ?? 'default'])}>
            {item.value}
          </strong>
        </span>
      ))}
    </div>
  )
}
