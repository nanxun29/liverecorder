import { type ReactNode } from 'react'
import { cn } from '@/lib/utils'

export function Descriptions({
  children,
  className
}: {
  children: ReactNode
  className?: string
}) {
  return (
    <dl className={cn('divide-y rounded-lg border bg-card text-sm', className)}>
      {children}
    </dl>
  )
}

export function DescriptionsItem({
  label,
  children,
  className
}: {
  label: ReactNode
  children: ReactNode
  className?: string
}) {
  return (
    <div
      className={cn(
        'grid gap-1 px-4 py-3 sm:grid-cols-[168px_minmax(0,1fr)] sm:items-start sm:gap-4',
        className
      )}
    >
      <dt className='text-xs font-medium text-muted-foreground sm:text-[13px]'>{label}</dt>
      <dd className='min-w-0 text-[13px] break-words text-foreground'>{children}</dd>
    </div>
  )
}
