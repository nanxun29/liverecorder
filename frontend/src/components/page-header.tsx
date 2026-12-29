import type { ComponentType, ReactNode } from 'react'
import { Link } from '@tanstack/react-router'
import { cn } from '@/lib/utils'

export function PageHeader({
  title,
  badge,
  description,
  actions,
  className
}: {
  title: string
  badge?: ReactNode
  description?: string
  actions?: ReactNode
  className?: string
}) {
  return (
    <div
      className={cn(
        'flex flex-wrap items-center justify-between gap-x-2 gap-y-2 sm:flex-nowrap sm:items-end sm:gap-3',
        className
      )}
    >
      <div className='min-w-0 space-y-1'>
        <div className='flex flex-wrap items-center gap-1.5 sm:gap-2'>
          <h1 className='text-xl font-bold tracking-tight sm:text-2xl'>{title}</h1>
          {badge}
        </div>
        {description && (
          <p className='text-sm text-muted-foreground'>{description}</p>
        )}
      </div>
      {actions && <div className='flex flex-wrap items-center gap-1.5 sm:gap-2'>{actions}</div>}
    </div>
  )
}

export function StatCard({
  label,
  value,
  icon: Icon,
  hint,
  to,
  className
}: {
  label: string
  value: ReactNode
  icon?: ComponentType<{ className?: string }>
  hint?: ReactNode
  to?: string
  className?: string
}) {
  const content = (
    <>
      <div className='flex items-center justify-between gap-2'>
        <span className='text-[13px] font-medium text-muted-foreground'>{label}</span>
        {Icon && (
          <span className='flex size-8 shrink-0 items-center justify-center rounded-lg bg-muted/70 text-foreground transition-colors group-hover:bg-primary/10 group-hover:text-primary'>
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
    </>
  )

  const cardClass = cn(
    'group flex flex-col justify-between gap-4 rounded-xl border bg-card p-4 text-card-foreground shadow-xs sm:p-5',
    to && 'transition-colors hover:border-foreground/20 hover:bg-accent/30 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-ring',
    className
  )

  if (to) {
    return (
      <Link to={to} className={cardClass}>
        {content}
      </Link>
    )
  }

  return <div className={cardClass}>{content}</div>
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
        'grid grid-cols-4 gap-px overflow-hidden rounded-xl border bg-border sm:grid-cols-3 lg:grid-cols-4',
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
  className,
  onClick,
  active
}: {
  label: string
  value: ReactNode
  icon?: ComponentType<{ className?: string }>
  className?: string
  onClick?: () => void
  active?: boolean
}) {
  const content = (
    <>
      {Icon && (
        <span className='hidden size-8 shrink-0 items-center justify-center rounded-lg bg-muted/70 text-muted-foreground sm:flex'>
          <Icon className='size-4' />
        </span>
      )}
      <div className='min-w-0 text-center sm:text-left'>
        <div className='truncate text-[11px] text-muted-foreground sm:text-xs'>{label}</div>
        <div className='mt-0.5 text-base leading-tight font-semibold tabular-nums sm:mt-0 sm:text-lg'>{value}</div>
      </div>
    </>
  )

  if (onClick) {
    return (
      <button
        type='button'
        onClick={onClick}
        className={cn(
          'flex flex-col items-center justify-center bg-card px-1.5 py-2 text-center transition-colors hover:bg-muted/40 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-ring focus-visible:ring-inset sm:flex-row sm:justify-start sm:gap-3 sm:px-4 sm:py-3 sm:text-left',
          active && 'bg-primary/[0.06] text-primary',
          className
        )}
      >
        {content}
      </button>
    )
  }

  return (
    <div
      className={cn(
        'flex flex-col items-center justify-center bg-card px-1.5 py-2 text-center sm:flex-row sm:justify-start sm:gap-3 sm:px-4 sm:py-3 sm:text-left',
        className
      )}
    >
      {content}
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
